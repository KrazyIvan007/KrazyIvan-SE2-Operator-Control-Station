using TaskAwaiter = Keen.VRage.Library.Threading.TaskAwaiter;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.UI.HUD.Toolbar.ToolbarState;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.StreamedUI.Categories;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Multiplayer.Sessions;
using Ocs.Toolbars;
using SE2Core;

namespace SE2DamageMfd.Game;

// Use the local character's toolbar, including when a cockpit has its own
// action bar. Only SE2's normal per-client tile requests may change a slot.
internal static partial class PlayerToolbars
{
    private sealed record Edit(int Page, int Index, ToolbarSlot Before, ToolbarSlot After, ToolbarTile? Tile);
    private sealed class Restore(ToolbarRequest request, long started)
    {
        internal readonly ToolbarRequest Request = request;
        internal readonly Queue<Edit> Edits = new();
        internal readonly long Deadline = started + 45000;
        internal TaskAwaiter? InFlight;
        internal long Sent;
        internal bool Acknowledged;
        internal int Verified, Skipped;
    }

    private static Session? client;
    private static PlayerToolbarStateSessionComponent? state;
    private static long identity, nextPoll;
    private static Restore? restore;
    private static Guid lastId;
    internal static Guid? Token { get; private set; }

    internal static void Tick(string telemetry, long now)
    {
        if (restore == null && now < nextPoll) return;
        nextPoll = now + 250;
        string root = Path.GetDirectoryName(telemetry)!;
        ToolbarRequest? request = restore?.Request;
        try
        {
            var current = Sessions.Client;
            var players = current?.SessionComponents?.TryGet<ClientPlayersSessionComponent>();
            var toolbar = current?.SessionComponents?.TryGet<PlayerToolbarStateSessionComponent>();
            long local = players?.LocalPlayerController != null ? (long)players.LocalPlayerIdentity : 0;
            if (!ReferenceEquals(client, current) || !ReferenceEquals(state, toolbar) || local != identity)
            {
                client = current;
                state = toolbar;
                identity = local;
                writing=null;
                ClearCatalog();
                ToolbarArtwork.Reset();
                ResetBuilding();
                Token = null;
                if (request != null) throw new InvalidOperationException("SE2 changed players or sessions. Check the toolbar.");
            }
            if (current == null || local == 0 || toolbar?.Tiles is not { Count: > 0 })
            {
                Token = null;
                if (request != null) throw new InvalidOperationException("SE2 closed the player toolbar.");
                return;
            }
            Token ??= Guid.NewGuid();
            ConfirmSlot(toolbar);
            PollBuilding(root, players!, toolbar, Token.Value);
            if (restore != null)
            {
                Advance(current, toolbar, restore, root, now);
                return;
            }

            string path = ToolbarFiles.Inbox(root, Environment.ProcessId);
            if (!File.Exists(path)) return;
            try { request = ToolbarFiles.Read<ToolbarRequest>(path); }
            finally { File.Delete(path); }
            if (request.Id == lastId || !request.Current(Token.Value, DateTimeOffset.UtcNow)) return;
            lastId = request.Id;
            var snapshot = new ToolbarLayout(toolbar.Tiles.Select(row => row.Select(Capture).ToArray()).ToArray());
            if (!snapshot.Valid) throw new InvalidDataException("This SE2 toolbar format is unsupported.");
            if (request.Operation == "Read")
            {
                Reply(root, request, null, snapshot);
                return;
            }
            if(writing!=null)throw new InvalidOperationException("Wait for the Command Panel slot change to finish.");
            previous=null;
            if (!snapshot.Matches(request.Expected!))
                throw new InvalidOperationException("Toolbar changed since backup. Try loading again.");
            var plan = new Restore(request, now);
            var progression = current.SessionComponents.TryGet<ProgressionSessionComponent>();
            foreach (var (page, index, from, to) in snapshot.Changes(request.Desired!))
            {
                if (from.Kind == "Keep" || to.Kind == "Keep") { plan.Skipped++; continue; }
                var tile = Materialize(to);
                if (tile == null && to.Kind != "Empty") { plan.Skipped++; continue; }
                if (tile is BlockToolbarTile block)
                {
                    var blocks = block.GetAllBlocks();
                    if (progression == null || blocks.IsDefaultOrEmpty ||
                        progression.IsProgressionEnabled(players!.LocalPlayerIdentity) &&
                        (!blocks.Any(b => progression.IsBlockUnlocked(b, players.LocalPlayerIdentity)) ||
                         block.LastSelectedBlock is { } selected && !progression.IsBlockUnlocked(selected, players.LocalPlayerIdentity)))
                    { plan.Skipped++; continue; }
                    // The HUD reads ToolbarTile.Icon separately from the equipped definition.
                    var shown = block.LastSelectedBlock ?? blocks.First(b =>
                        !progression.IsProgressionEnabled(players!.LocalPlayerIdentity) ||
                        progression.IsBlockUnlocked(b, players.LocalPlayerIdentity));
                    block.Icon = shown.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>()?.UIData?.Icon;
                }
                if (to.Kind != "Empty" && tile?.Icon == null) { plan.Skipped++; continue; }
                plan.Edits.Enqueue(new(page, index, from, to, tile));
            }
            restore = plan;
        }
        catch (Exception error)
        {
            if (request != null) Reply(root, request, error.Message);
            else Log.Write("Player toolbar read: " + error.Message);
        }
    }

    private static void Advance(Session session, PlayerToolbarStateSessionComponent toolbar, Restore plan, string root, long now)
    {
        if (now > plan.Deadline) throw new TimeoutException("SE2 timed out during restore.");
        if (!plan.Edits.TryPeek(out var edit))
        {
            Reply(root, plan.Request, null);
            return;
        }
        if (plan.InFlight is { } pending)
        {
            if (now - plan.Sent > 5000)
                throw new TimeoutException($"SE2 did not confirm toolbar {edit.Page+1}, slot {edit.Index+1}.");
            if (!plan.Acknowledged)
            {
                if (!pending.IsCompleted) return;
                pending.GetResult();
                plan.Acknowledged = true;
            }
            var applied = Capture(toolbar.Tiles[edit.Page][edit.Index]);
            if (!applied.Matches(edit.After) || applied.MissingIcon) return;
            plan.InFlight = null;
            plan.Verified++;
            plan.Edits.Dequeue();
            return;
        }

        if (!Capture(toolbar.Tiles[edit.Page][edit.Index]).Matches(edit.Before))
            throw new InvalidOperationException("Toolbar changed while loading. Check the affected slots.");
        var replication = session.Get<IObservableReplication>();
        var released = replication.Release<ToolbarTile>(edit.Tile!);
        plan.Sent = now;
        plan.Acknowledged = false;
        plan.InFlight = PlayerToolbarServerSessionComponent.RequestSetTile(session,
            new ToolbarSelection(edit.Page, edit.Index), released).GetAwaiter();
    }

    private static void Reply(string root, ToolbarRequest request, string? error, ToolbarLayout? layout = null)
    {
        var reply = new ToolbarReply(request.Id, request.Session, error, layout, restore?.Verified ?? 0, restore?.Skipped ?? 0);
        restore = null;
        try { ToolbarFiles.Write(ToolbarFiles.Reply(root, request.Id), reply); }
        catch (Exception ex) { Log.Write("Toolbar response: " + ex.Message); }
    }

    private static ToolbarSlot Capture(ToolbarTile? tile)
    {
        if (tile == null || tile is EmptyToolbarTile) return new("Empty", [], null, "Empty");
        var variant = (tile as BlockToolbarTile)?.LastSelectedBlock;
        string label;
        try { label = tile.GetLabel()?.Trim() ?? ""; }
        catch { label = ""; }
        if (label.Length > 256) label = label[..256];
        ToolbarSlot One(string kind, Definition definition) =>
            new(kind, [definition.Guid], variant?.Guid, label.Length > 0 ? label : definition.DebugNameShort, tile.Icon == null);
        return tile switch
        {
            BlockKindToolbarTile { BlockKind: { } d } => One("Kind", d),
            BlockGroupToolbarTile { BlockGroup: { } d } => One("Group", d),
            BlockListToolbarTile { Blocks: { Count: > 0 } blocks } =>
                new("Blocks", blocks.Select(b => b.Guid).ToArray(), variant?.Guid,
                    label.Length > 0 ? label : blocks[0].DebugNameShort, tile.Icon == null),
            ToolToolbarTile { ToolPrefab: { } d } => One("Tool", d),
            MultiToolToolbarTile { MultiTool: { } d } => One("MultiTool", d),
            ConsumableToolbarTile { Consumable: { } d } => One("Consumable", d),
            _ => new("Keep", [], null, "Save-specific slot")
        };
    }

    private static ToolbarTile? Materialize(ToolbarSlot slot)
    {
        static T? Find<T>(Guid id) where T : Definition =>
            DefinitionManager.Instance.TryGetDefinition<T>(id, out var def) ? def : null;
        var id = slot.Definitions.FirstOrDefault();
        ToolbarTile? tile = slot.Kind switch
        {
            "Kind" when Find<BlockKindDefinition>(id) is { } d => new BlockKindToolbarTile { BlockKind = d },
            "Group" when Find<BlockGroupDefinition>(id) is { } d => new BlockGroupToolbarTile { BlockGroup = d },
            "Blocks" => BlockList(slot.Definitions),
            "Tool" => DefinitionManager.Instance.GetDefinitionsOfType<ToolTileDefinition>()
                .FirstOrDefault(t => t.ToolPrefab?.Guid == id)?.TryCreateToolbarTile(),
            "MultiTool" when Find<MultiToolTileDefinition>(id) is { } d => d.TryCreateToolbarTile(),
            "Consumable" => DefinitionManager.Instance.GetDefinitionsOfType<ConsumableTileDefinition>()
                .FirstOrDefault(t => t.Consumable?.Guid == id)?.TryCreateToolbarTile(),
            _ => null
        };
        if (tile is BlockToolbarTile block && slot.Variant is Guid variant)
        {
            var selected = block.GetAllBlocks().FirstOrDefault(b => b.Guid == variant);
            if (selected == null) return null;
            block.LastSelectedBlock = selected;
        }
        return tile;

        static BlockListToolbarTile? BlockList(Guid[] ids)
        {
            var definitions = new List<EntityCompositeDefinition>();
            foreach (var blockId in ids)
            {
                if (Find<EntityCompositeDefinition>(blockId) is not { } block) return null;
                definitions.Add(block);
            }
            return new BlockListToolbarTile { Blocks = definitions };
        }
    }
}
