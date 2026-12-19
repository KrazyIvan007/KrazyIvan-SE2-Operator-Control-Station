using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.GameSystems.Relations;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using SE2Core;
using System.Text.Json;

namespace SE2DamageMfd.Game;

// Live server components must only be inspected during the simulation callback.
internal sealed class RemoteAccess(IdentityId player, PermissionsSessionComponent permissions,
    PermissionsConfiguration config, FactionsSessionComponent? factions, RelationsSessionComponent? relations,
    AntennaConnectionsSessionComponent network)
{
    internal bool AllowsGrid(CubeGridComponent grid)
    {
        if (grid.Entity.TryGet<OwnershipComponent>() is not { } ownership || (long)ownership.Owner == 0) return false;
        if (ownership.Owner.Equals(player)) return permissions.IsOwner(grid.Entity, player);
        return relations?.GetRelationFromOwners(player, ownership.Owner) == RelationState.NonHostile &&
            factions?.InSameFaction(player, ownership.Owner) == true && permissions.IsFriendly(player, grid.Entity);
    }

    internal bool AllowsBlock(CubeBlockComponent block)
    {
        if (block.Entity.TryGet<BlockPermissionsComponent>() is not { } access ||
            block.Grid.Entity.TryGet<OwnershipComponent>() is not { } ownership) return false;
        // A friendly marker alone does not grant terminal access. Require the game's
        // full control permission and never treat a public broadcast as sharing.
        if (!ownership.Owner.Equals(player) && access.AccessGroup != config.CrewAccess &&
            access.AccessGroup != config.FriendAccess && access.AccessGroup != config.EveryoneAccess) return false;
        return permissions.CanUseBlockAction(block.Entity, block.Grid.Entity, player, config.UnrestrictedUse);
    }

    internal static bool Broadcasting(AntennaComponent antenna, bool suit = false)
    {
        // A character has a real antenna, but has neither a grid power component nor a HUD marker.
        if ((!suit && antenna.Entity.TryGet<FunctionalBlockComponent>() is not { Working: true }) ||
            antenna.Data.Has<DisabledTag>() ||
            antenna.Entity.Components.OfType<IBroadcastController>().Any(controller => !controller.Broadcast))
            return false;
        var range = antenna.Definition.MaxBroadcastRange;
        return float.IsFinite(range) && range > 0;
    }

    internal bool IsOwnSuit(Entity entity) =>
        entity.TryGet<CharacterComponent>() != null && entity.TryGet<CharacterLifeComponent>()?.IsAlive == true &&
        entity.TryGet<SeatableComponent>() is { CurrentSeat: null } &&
        entity.TryGet<OwnershipComponent>() is { } owner && owner.Owner.Equals(player);

    internal bool Linked(AntennaComponent local, AntennaComponent remote, bool suit)
    {
        if (!Broadcasting(local, suit) || !Broadcasting(remote) || remote.Definition.HUDMarker == null ||
            remote.Entity.TryGet<CubeBlockComponent>() is not { } target ||
            !AllowsGrid(target.Grid) || !AllowsBlock(target))
            return false;
        if (suit)
        {
            if (!IsOwnSuit(local.Entity)) return false;
        }
        else if (local.Entity.TryGet<CubeBlockComponent>() is not { } source ||
                 !AllowsGrid(source.Grid) || !AllowsBlock(source)) return false;
        var delta = remote.Entity.Data.GetWorldTransform().Position - local.Entity.Data.GetWorldTransform().Position;
        double range = Math.Min(local.Definition.MaxBroadcastRange, remote.Definition.MaxBroadcastRange);
        return delta.LengthSquared() <= range * range &&
            network.IsConnected(local.Entity, remote.Entity) && network.IsConnected(remote.Entity, local.Entity);
    }
}

internal static partial class Hooks
{
    private sealed record RemoteChoice(string Id, string Name);
    private sealed record RemoteSnapshot(int ProcessId, long Sample, string? SeatId, RemoteChoice[] Choices,
        ControlPanelReport? Panel, string? Status = null);
    private static double nextRemoteCheck;
    private static int remoteWriting;
    private static (string Seat, CubeGridComponent Target, IdentityId Player, string Token)? remoteSelection;
    private static bool remoteWasActive;
    private static long nextRemoteWarning;
    private static string? previousRemoteStatus;

    private static void TickRemotePanel(long now)
    {
        bool active = _rates.GridManagement && _rates.RemotePanelVisible;
        if (!active && !remoteWasActive) return;
        if (active && now < Math.Round(nextRemoteCheck)) return;
        nextRemoteCheck = active ? NextMotion(now, nextRemoteCheck, 5) : 0;
        RemoteSnapshot snapshot = new(Environment.ProcessId, now, _rates.RemoteSeatId, [], null,
            "SE2 could not verify the antenna connection. Check the OCS log.");
        try
        {
            if (active) snapshot = CaptureRemotePanel(now) ?? snapshot;
        }
        catch (Exception error)
        {
            if (now >= nextRemoteWarning)
            {
                nextRemoteWarning = now + 10000;
                Log.Write($"Remote access unavailable ({error.GetType().Name}).");
            }
        }
        if (snapshot.Panel == null) remoteSelection = null;
        if (active && snapshot.Status != previousRemoteStatus && snapshot.Status != null)
            Log.Write($"Remote Control Panel: {snapshot.Status}");
        previousRemoteStatus = active ? snapshot.Status : null;
        if (Interlocked.Exchange(ref remoteWriting, 1) != 0) return;
        remoteWasActive = active;
        _ = Task.Run(() =>
        {
            string path = Telemetry + ".remote.json";
            string temp = path + "." + Environment.ProcessId + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(snapshot));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { Volatile.Write(ref remoteWriting, 0); }
        });
    }

    private static RemoteSnapshot CaptureRemotePanel(long now)
    {
        RemoteSnapshot Empty(string message) => new(Environment.ProcessId, now, _rates.RemoteSeatId, [], null, message);
        if (Sessions.Server is not { } server)
            return Empty("Remote access requires the local SE2 host to verify permissions.");
        if (Sessions.Client is not { } client ||
            client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            (long)players.LocalPlayerIdentity == 0 || players.LocalPlayerController == null)
            return Empty("Waiting for an active player.");
        if (server.SessionComponents.TryGet<AntennaConnectionsSessionComponent>() is not { } network)
            return Empty("SE2 antenna network is unavailable.");
        if (server.SessionComponents.TryGet<PermissionsSessionComponent>() is not { } permissions ||
            !DefinitionManager.Instance.TryGetConfiguration<PermissionsConfiguration>(out var config))
            return Empty("SE2 control permissions are unavailable.");
        var world = client.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID ??
            server.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID ?? Guid.Empty;
        if (world == Guid.Empty) return Empty("Waiting for the current save.");
        var player = players.LocalPlayerIdentity;
        var access = new RemoteAccess(player, permissions, config,
            server.SessionComponents.TryGet<FactionsSessionComponent>(),
            server.SessionComponents.TryGet<RelationsSessionComponent>(), network);
        // Bind the request to the active controllable, independently of Landing Assist's cached grid.
        var seat = ReadOccupiedSeat();
        bool suit = seat == null;
        string? sourceId = GridKey(seat?.Grid, world);
        string? seatId = seat == null ? $"{world:N}/suit/{(long)player}" : SeatKey(seat, sourceId);
        if (seatId == null || (_rates.RemoteSeatId != null && seatId != _rates.RemoteSeatId))
            return Empty("Waiting for the current seat or suit.");
        if (suit && !players.LocalPlayerController.IterateControllables().Any(c =>
                c.Entity.TryGet<CharacterComponent>() != null && c.Entity.TryGet<CharacterLifeComponent>()?.IsAlive == true))
            return Empty("A living player character is required for suit access.");

        var receivers = new List<AntennaComponent>();
        var candidates = new List<(CubeGridComponent Grid, AntennaComponent Antenna)>();
        bool localAntenna = false;
        foreach (var entity in server.GetEntitiesOfType<AntennaComponent>())
        {
            if (entity.TryGet<AntennaComponent>() is not { } antenna) continue;
            if (entity.TryGet<CubeBlockComponent>() is not { } block)
            {
                if (suit && access.IsOwnSuit(entity) && RemoteAccess.Broadcasting(antenna, suit: true))
                    receivers.Add(antenna);
                continue;
            }
            if (!RemoteAccess.Broadcasting(antenna)) continue;
            if (!suit && GridKey(block.Grid, world) == sourceId)
            {
                localAntenna = true;
                if (access.AllowsGrid(block.Grid) && access.AllowsBlock(block)) receivers.Add(antenna);
            }
            else if (antenna.Definition.HUDMarker != null) candidates.Add((block.Grid, antenna));
        }
        if (suit && receivers.Count != 1)
            return Empty("SE2 could not confirm an active suit antenna. Check suit broadcasting.");
        if (receivers.Count == 0)
            return Empty(localAntenna ? "SE2 could not verify control of your grid antenna." :
                "Enable a powered, broadcasting antenna on your seated grid.");
        var choices = new List<RemoteChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ControlPanelReport? panel = null;
        foreach (var (grid, transmitter) in candidates)
        {
            if (GridKey(grid, world) is not { } id || id == sourceId || seen.Contains(id)) continue;
            var receiver = receivers.Find(local => access.Linked(local, transmitter, suit));
            if (receiver == null) continue;
            // Nothing identifying a candidate leaves the plugin before authorization.
            seen.Add(id);
            choices.Add(new(id, grid.DisplayName.EvaluateText()));
            if (_rates.RemoteSeatId != seatId || _rates.RemoteGridId != id) continue;
            if (remoteSelection is not { } old || old.Seat != seatId || old.Target != grid || !old.Player.Equals(player))
                remoteSelection = (seatId, grid, player, Guid.NewGuid().ToString("N"));
            var scope = MechanicalGridScope.Collect(grid, access.AllowsGrid);
            panel = ControlPanelTelemetry.Capture(scope, id, seatId + "|" + id, Telemetry + ".remote",
                access, remoteSelection.Value.Token, () => ReferenceEquals(ReadOccupiedSeat(), seat) &&
                    players.LocalPlayerIdentity.Equals(player) && access.Linked(receiver, transmitter, suit));
        }
        return new(Environment.ProcessId, now, seatId, choices.OrderBy(item => item.Name)
            .ThenBy(item => item.Id, StringComparer.Ordinal).ToArray(), panel, choices.Count != 0 ? null :
            $"No owned or shared grids with control access in two-way range. {(suit ? "Suit" : "Grid")} antenna range up to {receivers.Max(a => a.Definition.MaxBroadcastRange):N0} m.");
    }
}
