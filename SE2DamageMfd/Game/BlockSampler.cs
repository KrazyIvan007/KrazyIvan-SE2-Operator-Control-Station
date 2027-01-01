using System.Runtime.InteropServices;
using Keen.VRage.Core.Platform;
using Keen.VRage.Library.Utils;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Simulation.GameSystems.BlockPlacement;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.StreamedUI.Categories;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Multiplayer.Sessions;
using Ocs.Building;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class PlayerToolbars
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private static readonly string samplerPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2","VkbHosas",ToolSettings.FileName);
    private static ToolSettings? tools;
    private static long nextBindingCheck;
    private static DateTime? bindingTime;
    private static readonly ToolPress shortcuts=new();
    private static Feature? sampler;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BlockPlacementAlignment,Look> looks=new();
    private sealed class Look { public long At; public CubeBlockPlacementTarget? Hit; }

    [ThreadStatic] private static BlockPlacerEntityComponent? sampling;
    [ThreadStatic] private static CubeBlockComponent? sampled;
    private static System.Reflection.FieldInfo? rotationField, resetField;
    private static void SamplePreview(BlockPlacerEntityComponent __instance, BlockPlacerEntityBundle __0)
    {
        if (!ReferenceEquals(__instance,sampling) || sampled is not {} source ||
            __0.Bundle.Builders.Count!=2) return;
        // Native single-block previews contain a root grid and its one child.
        var child=__0.Bundle.Builders[1];
        if(child.Definition<CubeBlockComponent,CubeBlockDefinition>()?.Guid==source.Definition.Guid)
            child.OB<CubeBlockComponent,CubeBlockObjectBuilder>().Color=source.Color;
    }

    internal static void DeclareSampler() => sampler=Feature.Define("Building tools", f=>{
        rotationField=f.NeedField(typeof(BlockPlacerEntityComponent),"BlockRotation");
        resetField=f.NeedField(typeof(BlockPlacerEntityComponent),"_resetRotation");
        f.Prefix(typeof(BlockPlacerEntityComponent),"LoadBundleToPreview",typeof(PlayerToolbars),nameof(SamplePreview));
        useField=f.NeedField(typeof(Keen.Game2.Client.GameSystems.Interaction.InteractorEntityComponent),"_useAction");
        f.NeedField(typeof(BlockPlacementAlignment),"_alignedBlock");
        f.NeedField(typeof(BlockPlacementAlignment),"_lookingAtGrid");
        f.Postfix(typeof(BlockPlacerEntityComponent),"OnPlaceBlock",typeof(PlayerToolbars),nameof(ObservedPlacement));
        f.Postfix(typeof(BlockPlacementAlignment),"PerformRaycast",typeof(PlayerToolbars),nameof(ObserveAim));
    });

    // Take the actual ray hit before grid alignment can retain or snap to another block.
    private static void ObserveAim(BlockPlacementAlignment __instance,WeakBlockPlacementTarget ____alignedBlock,bool ____lookingAtGrid)
    {
        var look=looks.GetOrCreateValue(__instance);
        look.Hit=____lookingAtGrid && !__instance.HitVoxel ? ____alignedBlock?.Target as CubeBlockPlacementTarget : null;
        look.At=Environment.TickCount64;
    }

    internal static void SampleInput(long now)
    {
        sampler?.Run(PollTools);
    }

    private static bool Focused()
    {
        var windows=Singleton<VRageCore>.Instance.Engine.FirstOrDefault<IPlatformWindows>();
        return windows?.WindowHandle!=0 && windows?.Window is { IsActive:true,ShowCursor:false };
    }

    private static void PollTools()
    {
        long now=Environment.TickCount64;
        if (now>=nextBindingCheck)
        {
            nextBindingCheck=now+750;
            try
            {
                var written=File.GetLastWriteTimeUtc(samplerPath);
                if(written!=bindingTime)
                {
                    tools=ToolSettings.Read(samplerPath);
                    bindingTime=written;
                    shortcuts.Reset();
                }
            }
            catch(Exception) { tools=null; bindingTime=null; }
        }
        PollCargoTools();
        if(tools==null || client==null || Token==null || !Focused()) { shortcuts.Reset(); return; }
        static bool Down(int k)=>(GetAsyncKeyState(k)&0x8000)!=0;
        bool waiting=shortcuts.Waiting;
        int triggered=shortcuts.Poll(tools,now,Down);
        if(!waiting && shortcuts.Waiting) firstPort=Port();
        if(triggered==4) QueueBlock(tools);
        else if(triggered==0) EquipLookedAt();
        else if(triggered>0 && (!waiting || SamePort(firstPort,Port()))) StartCargoTool(triggered,tools);
        if(!shortcuts.Waiting)firstPort=null;
    }

    private static void EquipLookedAt()
    {
        var session=Sessions.Client;
        if(session==null || !ReferenceEquals(session,client) || Hooks.ReadOccupiedSeat()!=null ||
            session.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not {} players ||
            players.LocalPlayerController is not {} controller || (long)players.LocalPlayerIdentity!=identity ||
            players.TryGetActiveToolbarHandler()?.CurrentToolbar is not {IsOpen:true} current ||
            !ReferenceEquals(current.Tiles,state?.Tiles) ||
            session.SessionComponents.TryGet<ProgressionSessionComponent>() is not {} progression ||
            session.SessionComponents.AsInterface<IGameMode>() is not {} mode) return;
        foreach(var item in controller.IterateControllables())
        {
            if(item is not BlockPlacerEntityComponent placer || !placer.IsActive() || placer.IsPasteMode || placer.Building!=null ||
                placer.Alignment is not {} alignment || !looks.TryGetValue(alignment,out var look) ||
                Environment.TickCount64-look.At>120 || look.Hit is not {} hit) continue;
            var id=players.LocalPlayerIdentity;
            bool creative=mode.IsCreative(id);
            var def=hit.Definition;
            if(def==null || def.Guid==Guid.Empty) return;
            foreach(var cat in DefinitionManager.Instance.GetDefinitionsOfType<CategoryDefinition>())
            {
                if(cat.Subcategories.IsDefaultOrEmpty) continue;
                foreach(var sub in cat.Subcategories)
                {
                    if(sub.Tiles.IsDefaultOrEmpty) continue;
                    foreach(var tile in sub.Tiles)
                    {
                        if(tile is not BlockGroupDefinition group) continue;
                        var block=new BlockGroupToolbarTile {BlockGroup=group};
                        foreach(var prefab in block.GetAllBlocks())
                        {
                            if(prefab.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.Guid!=def.Guid) continue;
                            if(!BlockEquipHelper.CanEquip(prefab,progression,players,creative) ||
                                (!creative && progression.IsProgressionEnabled(id) && !progression.IsBlockUnlocked(prefab,id))) return;
                            block.LastSelectedBlock=prefab;
                            block.Icon=def.UIData?.Icon;
                            if(hit.Block is not {} source)return;
                            var orientation=hit.WorldTransform.Orientation;
                            sampling=placer; sampled=source;
                            try { placer.SetTile(block); }
                            finally { sampling=null; sampled=null; }
                            if(placer.ActivePrefab?.Definition?.Guid==def.Guid)
                            {
                                rotationField?.SetValue(placer,orientation);
                                resetField?.SetValue(placer,false);
                            }
                            return;
                        }
                    }
                }
            }
        }
    }
}
