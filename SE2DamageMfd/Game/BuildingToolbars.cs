using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.Game2.Simulation.WorldObjects.Shared.Toolbar;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.DCS.Components;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarState;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Library.Extensions;
using Keen.VRage.DCS.ObjectBuilders;
using Ocs.Toolbars;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class PlayerToolbars
{
    private static Guid buildingRevision, buildingLastId;
    private static BuildingTile[][]? buildingRows;
    private static ToolbarTile?[][]? buildingTiles;
    private static object? activeHud;
    private static CubeBlockComponent? activeSeat;

    private static void ResetBuilding()
    {
        ClearCatalog();
        buildingRevision = buildingLastId = Guid.Empty;
        buildingRows = null;
        buildingTiles = null;
        activeHud = activeSeat = null;
    }

    private static BuildingTile Describe(ToolbarTile? tile, ClientPlayersSessionComponent players,
        ProgressionSessionComponent? progression, bool creative)
    {
        if (tile == null || tile is EmptyToolbarTile) return new("", null, [], true);
        bool group=false;
        try { group=tile.IsGroup(); }
        catch (Exception) { /* An unresolved mod group can still expose a label. */ }
        string label = "";
        string? path = null;
        var overlays = new List<string>();
        try { label = tile.GetLabel()?.Trim() ?? ""; }
        catch (Exception) { /* A save-specific tile can lose its definition. */ }
        try
        {
            var icon = tile.Icon;
            // SE2's BlockToolbarTileViewModel uses the selected block's icon first.
            if (tile is BlockToolbarTile { LastSelectedBlock: { } selected })
                icon = selected.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.UIData?.Icon ?? icon;
            if (icon is { } image && image.TryGetFileHandle(out var file))
            {
                path = ToolbarArtwork.Resolve(file);
                if (label.Length==0) label=Path.GetFileNameWithoutExtension(file.GetName()).Replace("_Icon","");
            }
            if (tile.Overlays != null)
                foreach (var layer in tile.Overlays)
                    if (overlays.Count<32 && layer.TryGetFileHandle(out var extra) && ToolbarArtwork.Resolve(extra) is { } overlay)
                        overlays.Add(overlay);
        }
        catch (Exception) { /* Keep the label for unsupported resources. */ }
        BuildingVariant[]? variants=null;
        Guid? chosen=null;
        if (tile is BlockToolbarTile block && progression!=null)
        {
            try
            {
                // Only expose entries in this live slot that SE2 allows the local player to equip.
                var list=new List<BuildingVariant>();
                foreach (var prefab in block.GetAllBlocks().DistinctBy(b=>b.Guid))
                {
                    if (!BlockEquipHelper.CanEquip(prefab,progression,players,creative)) continue;
                    var def=prefab.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>();
                    if (def?.UIData==null) continue;
                    var name=def.UIData.Name.EvaluateText()?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) name=label.Length>0 ? label : prefab.DebugNameShort;
                    var size=def.DisplaySize>0 ? $"{def.DisplaySize:0.##} m" : "";
                    string? image=null;
                    try { if (def.UIData.Icon.TryGetFileHandle(out var art)) image=ToolbarArtwork.Resolve(art); }
                    catch (Exception) { /* A variant can be selected by name alone. */ }
                    list.Add(new(prefab.Guid,name.Length>256 ? name[..256] : name,image,size));
                    if (list.Count==256) break;
                }
                if (list.Count>1) variants=list.ToArray();
                if (list.FirstOrDefault(v=>v.Id==block.LastSelectedBlock?.Guid) is { } selected)
                {
                    chosen=selected.Id;
                    label=selected.Title;
                    path=selected.Icon ?? path;
                }
            }
            catch (Exception) { /* A modded or incomplete block definition still has its base tile. */ }
        }
        if (string.IsNullOrWhiteSpace(label))
            label=tile switch
            {
                ToolToolbarTile { ToolPrefab: { } tool } => tool.DebugNameShort,
                MultiToolToolbarTile { MultiTool: { } multi } => multi.DebugNameShort,
                ConsumableToolbarTile { Consumable: { } item } => item.DebugNameShort,
                BlockKindToolbarTile { BlockKind: { } kind } => kind.DebugNameShort,
                BlockGroupToolbarTile { BlockGroup: { } set } => set.DebugNameShort,
                _ => tile.GetType().Name.Replace("ToolbarTile","")
            };
        if (string.IsNullOrWhiteSpace(label)) label="Item";
        return new(label.Length > 256 ? label[..256] : label, path, overlays.ToArray(), false,variants,chosen,group);
    }

    private static int PageOf(ToolbarSelection selected) =>
#if SE2_PLAYTEST
        selected.Group;
#else
        selected.ToolbarIndexIndex;
#endif

    private static int SlotOf(ToolbarSelection selected) =>
#if SE2_PLAYTEST
        selected.Tile;
#else
        selected.TileIndex;
#endif

    private static void PollBuilding(string root, ClientPlayersSessionComponent players,
        PlayerToolbarStateSessionComponent toolbar, Guid session)
    {
        string inbox = ToolbarFiles.BuildingInbox(root, Environment.ProcessId);
        if (!File.Exists(inbox)) return;
        try
        {
            // Claim the file first, so a tap submitted as we finish reading
            // the previous passive poll cannot be deleted with that poll.
            string claimed = inbox + ".reading";
            File.Move(inbox,claimed,true);
            BuildingRequest req;
            try { req = ToolbarFiles.Read<BuildingRequest>(claimed, 4096); }
            finally { File.Delete(claimed); }
            if (req.Id == buildingLastId || !req.Current(session, DateTimeOffset.UtcNow)) return;
            buildingLastId = req.Id;
            var seat=Hooks.ReadOccupiedSeat();
            bool grid=seat!=null;
            var handler=players.TryGetActiveToolbarHandler();
            var current=handler?.CurrentToolbar;
            string output=ToolbarFiles.BuildingView(root, Environment.ProcessId);
            // Never fall back to character data when SE2 is switching seats.
            if (req.Grid!=grid || current is not {IsOpen:true} || current.Tiles is not {Count:>0 and <=32} live ||
                ReferenceEquals(live,toolbar.Tiles)==grid || live.Any(row=>row.Count is <1 or >32) ||
                current.TryGetCurrentSelection()==null)
            {
                ResetBuilding();
                ToolbarFiles.Write(output,new BuildingReply(req.Id,session,Guid.Empty,-1,-1,false,
                    grid ? "Waiting for the grid toolbar" : "Waiting for the FPS toolbar",null,grid));
                return;
            }
            var progression=grid ? null : client?.SessionComponents.TryGet<ProgressionSessionComponent>();
            bool creative=progression!=null && client?.SessionComponents.AsInterface<IGameMode>()?.IsCreative(players.LocalPlayerIdentity)==true;
            var tiles = live.Select(row=>row.ToArray()).ToArray();
            ToolbarArtwork.BeginRead();
            if(grid && libraryItems!=null)ClearCatalog();
            if(!grid && req.LibraryVersion!=null && progression!=null)
                ReadCatalog(players,progression,creative);
            var rows = tiles.Select(row=>row.Select(t=>Describe(t,players,progression,creative)).ToArray()).ToArray();
            ToolbarArtwork.EndRead();
            if (!ReferenceEquals(activeHud,current) || !ReferenceEquals(activeSeat,seat) ||
                buildingRows == null || buildingTiles == null || rows.Length != buildingRows.Length ||
                rows.Where((row,p)=>row.Length != buildingRows[p].Length ||
                    row.Where((item,s)=>!ReferenceEquals(tiles[p][s],buildingTiles[p][s]) ||
                        item.Label != buildingRows[p][s].Label || item.Empty != buildingRows[p][s].Empty ||
                        item.Icon != buildingRows[p][s].Icon || !item.Overlays.SequenceEqual(buildingRows[p][s].Overlays) ||
                        item.SelectedVariant!=buildingRows[p][s].SelectedVariant || item.IsGroup!=buildingRows[p][s].IsGroup ||
                        !(item.Variants??[]).SequenceEqual(buildingRows[p][s].Variants??[])).Any()).Any())
            {
                activeHud=current;
                activeSeat=seat;
                buildingRevision = Guid.NewGuid();
                buildingRows = rows;
                buildingTiles = tiles;
            }

            if(previous is {} saved && !StillMatches(toolbar,saved.Page,saved.Slot,saved.After))previous=null;
            bool active = restore == null && writing==null;
            string? notice = restore != null ? "Loading toolbar state…" : writing!=null ? "Updating slot…" : writeMessage;
            writeMessage=null;
            if (req.Select)
            {
                if (!active) notice ??= "Toolbar unavailable.";
                else if (req.Command is {} action)
                {
                    notice=UseLibrary(req,action,players,toolbar,progression,creative);
                    if(writing!=null){active=false;notice="Updating slot…";}
                }
                else if (!req.Matches(buildingRevision,grid,rows)) notice = "Toolbar changed. Choose again.";
                else if (req.RowOnly)
                {
                    // RestoreSelection goes through the HUD. A negative tile changes
                    // only the visible page. Never pass it to the state setter.
                    current.RestoreSelection(new ToolbarSelection(req.Page,-1));
                    if (current.TryGetCurrentSelection() is not { } shown || PageOf(shown)!=req.Page)
                        notice="SE2 did not switch toolbars.";
                }
                else if (grid)
                {
                    var tile=tiles[req.Page][req.Slot]!;
                    var target=handler!.Entity.AsInterface<IToolbarStateHandler>(s=>ReferenceEquals(s.Tiles,live)) ??
                        handler.Entity.TryGet<EntityAdapterComponent>()?.ObservedEntity?.AsInterface<IToolbarStateHandler>(s=>ReferenceEquals(s.Tiles,live)) ??
                        seat?.Entity.AsInterface<IToolbarStateHandler>(s=>ReferenceEquals(s.Tiles,live));
                    if (target==null) notice="Grid toolbar is changing. Try again.";
                    else
                    {
                        current.RestoreSelection(new ToolbarSelection(req.Page,-1));
                        if (current.TryGetCurrentSelection() is not { } shown || PageOf(shown)!=req.Page)
                            notice="SE2 did not switch toolbars.";
                        else if (tile.AllowLightSelection) target.OnLightSelection(tile);
                        else { target.ExplicitSelection=true; target.Selection=new ToolbarSelection(req.Page,req.Slot); }
                    }
                }
                else
                {
                    if (req.Variant is Guid variant)
                    {
                        if (tiles[req.Page][req.Slot] is not BlockToolbarTile block ||
                            block.GetAllBlocks().FirstOrDefault(d=>d.Guid==variant) is not { } choice ||
                            progression==null || !BlockEquipHelper.CanEquip(choice,progression,players,creative))
                            notice="This block variant is unavailable.";
                        else block.LastSelectedBlock=choice;
                    }
                    // Select via the native character toolbar. Never place a
                    // block, trigger primary fire, edit a slot or send a key.
                    if (notice==null && tiles[req.Page][req.Slot] is {AllowLightSelection:true} instant)
                    {
                        current.RestoreSelection(new ToolbarSelection(req.Page,-1));
                        if (current.TryGetCurrentSelection() is { } shown && PageOf(shown)==req.Page)
                            toolbar.OnLightSelection(instant);
                        else notice="SE2 did not switch toolbars.";
                    }
                    else if (notice==null)
                    {
                        toolbar.Selection = new ToolbarSelection(req.Page, req.Slot);
                        if (toolbar.Selection != new ToolbarSelection(req.Page,req.Slot))
                            notice = "SE2 did not accept this selection.";
                    }
                }
            }
            var selected = current.TryGetCurrentSelection();
            ToolbarFiles.Write(output,new BuildingReply(req.Id,session,buildingRevision,
                selected is { } sel ? PageOf(sel) : -1,selected is { } slot ? SlotOf(slot) : -1,
                active,notice,req.Revision == buildingRevision ? null : rows,grid,libraryVersion,
                !grid && req.LibraryVersion!=null && req.LibraryVersion!=libraryVersion ? libraryItems : null,
                previous!=null && !grid));
        }
        catch (Exception ex) { Log.Write("Building toolbar: " + ex.Message); }
    }
}
