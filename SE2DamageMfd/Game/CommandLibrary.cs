using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarState;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.StreamedUI.Categories;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Multiplayer.Sessions;
using Ocs.Toolbars;
using SE2Core;
using TaskAwaiter = Keen.VRage.Library.Threading.TaskAwaiter;

namespace SE2DamageMfd.Game;

internal static partial class PlayerToolbars
{
    // The desktop can only refer to entries issued by this character's current catalog.
    // The code below runs on the game thread. No definition, entity or file comes from a drag payload.
    private static readonly Dictionary<Guid,TileDefinition> libraryDefinitions=[];
    private static LibraryItem[]? libraryItems;
    private static Guid libraryVersion;
    private static long refreshed;
    private static bool libraryCreative;
    private sealed record SlotWrite(int Page,int Slot,ToolbarSlot Before,ToolbarSlot After,bool Undo,
        long Started,TaskAwaiter Completion)
    {
        internal bool Accepted;
    }
    private sealed record PreviousSlot(int Page,int Slot,ToolbarSlot Before,ToolbarSlot After);
    private static SlotWrite? writing;
    private static PreviousSlot? previous;
    private static string? writeMessage;

    private static void ClearCatalog()
    {
        libraryItems=null;
        libraryVersion=Guid.Empty;
        libraryDefinitions.Clear();
        previous=null;
        writeMessage=null;
        ToolbarArtwork.ReleaseLibrary();
    }

    private static ToolbarTile? CreateItem(TileDefinition definition,Guid? requested,ClientPlayersSessionComponent players,
        ProgressionSessionComponent progression,bool creative)
    {
        if(definition is VoxelHandTileDefinition && !creative) return null;
        if(definition is not BlockGroupDefinition group)
            return requested==null ? definition.TryCreateToolbarTile() : null;

        var block=new BlockGroupToolbarTile{BlockGroup=group};
        var selected=block.GetAllBlocks().FirstOrDefault(b=>(requested==null || b.Guid==requested) &&
            BlockEquipHelper.CanEquip(b,progression,players,creative));
        if(selected==null) return null;
        block.LastSelectedBlock=selected;
        block.Icon=selected.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.UIData?.Icon;
        return block;
    }

    private static void ReadCatalog(ClientPlayersSessionComponent players,ProgressionSessionComponent progression,bool creative)
    {
        if(libraryItems!=null && libraryCreative==creative && Environment.TickCount64-refreshed<30000) return;
        try { BuildCatalog(players,progression,creative); }
        catch(Exception ex)
        {
            // A malformed mod category must not interrupt the player's existing toolbar.
            ClearCatalog();
            libraryItems=[];
            libraryVersion=Guid.NewGuid();
            libraryCreative=creative;
            refreshed=Environment.TickCount64;
            writeMessage="Item library unavailable. OCS will retry.";
            Log.Write("Toolbar categories unavailable: "+ex.Message);
        }
    }

    private static void BuildCatalog(ClientPlayersSessionComponent players,ProgressionSessionComponent progression,bool creative)
    {
        var found=new List<LibraryItem>();
        var definitions=new Dictionary<Guid,TileDefinition>();
        var pairs=new HashSet<(Guid,Guid)>();
        var categories=DefinitionManager.Instance.GetDefinitionsOfType<CategoryDefinition>().OrderBy(c=>c.Order);
        foreach(var cat in categories)
        {
            string name;
            try { name=cat.Name.EvaluateText()?.Trim()??""; }
            catch(Exception ex){Log.Write("Skipping toolbar category: "+ex.Message);continue;}
            if(name.Length is 0 or >96 || cat.Subcategories.IsDefaultOrEmpty)continue;
            foreach(var sub in cat.Subcategories.OrderBy(s=>s.Order))
            {
                if(sub.Tiles.IsDefaultOrEmpty)continue;
                foreach(var def in sub.Tiles.OrderBy(d=>d.Order))
                {
                    if(found.Count>=2048 || def.Guid==Guid.Empty || !pairs.Add((cat.Guid,def.Guid)))continue;
                    try
                    {
                        var tile=CreateItem(def,null,players,progression,creative);
                        if(tile==null || tile is EmptyToolbarTile)continue;
                        var shown=Describe(tile,players,progression,creative);
                        if(tile is not BlockToolbarTile && def.Name.EvaluateText()?.Trim() is {Length:>0 and <=256} title)
                            shown=shown with {Label=title};
                        found.Add(new(def.Guid,name,shown));
                        definitions[def.Guid]=def;
                    }
                    catch(Exception ex){Log.Write($"Toolbar item {def.Guid} unavailable: {ex.Message}");}
                }
            }
        }
        libraryDefinitions.Clear();
        foreach(var entry in definitions)libraryDefinitions.Add(entry.Key,entry.Value);
        ToolbarArtwork.RetainLibrary();
        libraryCreative=creative;
        refreshed=Environment.TickCount64;
        if(libraryItems!=null && libraryItems.Length==found.Count && libraryItems.Zip(found).All(e=>
            e.First.Id==e.Second.Id && e.First.Category==e.Second.Category &&
            e.First.Tile.Label==e.Second.Tile.Label && e.First.Tile.Icon==e.Second.Tile.Icon &&
            e.First.Tile.Overlays.SequenceEqual(e.Second.Tile.Overlays) &&
            (e.First.Tile.Variants??[]).SequenceEqual(e.Second.Tile.Variants??[])))return;
        libraryItems=found.ToArray();
        libraryVersion=Guid.NewGuid();
    }

    private static bool StillMatches(PlayerToolbarStateSessionComponent toolbar,int page,int slot,ToolbarSlot expected)=>
        page>=0 && page<toolbar.Tiles.Count && slot>=0 && slot<toolbar.Tiles[page].Count &&
        Capture(toolbar.Tiles[page][slot]).Matches(expected);

    private static string? UseLibrary(BuildingRequest request,LibraryCommand action,ClientPlayersSessionComponent players,
        PlayerToolbarStateSessionComponent toolbar,ProgressionSessionComponent? progression,bool creative)
    {
        if(request.Revision!=buildingRevision || buildingRows==null || !action.Fits(buildingRows) ||
            request.LibraryVersion!=libraryVersion || progression==null || client==null ||
            Hooks.ReadOccupiedSeat()!=null || players.TryGetActiveToolbarHandler() is not {} handler ||
            !ReferenceEquals(handler.CurrentToolbar?.Tiles,toolbar.Tiles)) return "Toolbar changed. Choose again.";
        var page=action.Page;
        var slot=action.Slot;
        ToolbarTile? tile;
        if(action.Undo)
        {
            if(previous is not {} saved || !StillMatches(toolbar,saved.Page,saved.Slot,saved.After))
                return "This slot changed in SE2. Undo canceled.";
            page=saved.Page;slot=saved.Slot;
            tile=Materialize(saved.Before);
            if(tile==null && saved.Before.Kind!="Empty")return "Previous item is no longer available.";
            if(tile is BlockToolbarTile block)
            {
                var allowed=block.GetAllBlocks().FirstOrDefault(b=>
                    (block.LastSelectedBlock==null || b==block.LastSelectedBlock) && BlockEquipHelper.CanEquip(b,progression,players,creative));
                if(allowed==null)return "Previous block unavailable.";
                block.Icon=allowed.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.UIData?.Icon;
            }
        }
        else
        {
            if(!libraryDefinitions.TryGetValue(action.Item,out var definition) ||
                CreateItem(definition,action.Variant,players,progression,creative) is not {} fresh)
                return "SE2 cannot use this item here.";
            tile=fresh;
            if(!action.Drop)
            {
                if(tile.AllowLightSelection)toolbar.OnLightSelection(tile);
                else handler.SetSelection(tile);
                return null;
            }
        }

        var before=Capture(toolbar.Tiles[page][slot]);
        var after=Capture(tile);
        if(before.Kind=="Keep")return "SE2 manages this slot. Choose a different slot.";
        if(after.Kind=="Keep")return "Use this item directly. SE2 cannot verify it as a saved slot.";
        if(before.Matches(after) && !before.MissingIcon)return "Already assigned.";
        var replication=client.Get<IObservableReplication>();
        var released=replication.Release<ToolbarTile>(tile!);
        var completion=PlayerToolbarServerSessionComponent.RequestSetTile(client,new ToolbarSelection(page,slot),released).GetAwaiter();
        previous=null;
        writing=new(page,slot,before,after,action.Undo,Environment.TickCount64,completion);
        return null;
    }

    private static void ConfirmSlot(PlayerToolbarStateSessionComponent toolbar)
    {
        if(writing is not {} change)return;
        try
        {
            if(Environment.TickCount64-change.Started>5000)throw new TimeoutException();
            if(!change.Accepted)
            {
                if(!change.Completion.IsCompleted)return;
                change.Completion.GetResult();
                change.Accepted=true;
            }
            if(!StillMatches(toolbar,change.Page,change.Slot,change.After)) return;
            if(change.After.Kind!="Empty" && Capture(toolbar.Tiles[change.Page][change.Slot]).MissingIcon)return;
            if(!change.Undo && Hooks.ReadOccupiedSeat()==null)
                previous=new(change.Page,change.Slot,change.Before,change.After);
            writeMessage=$"Row {change.Page+1}, slot {change.Slot+1} "+(change.Undo?"restored.":"updated.");
            writing=null;
        }
        catch(Exception e)
        {
            Log.Write("Toolbar assignment: "+e.Message);
            writeMessage="SE2 did not confirm that slot. Check your toolbar before retrying.";
            writing=null;
        }
    }
}
