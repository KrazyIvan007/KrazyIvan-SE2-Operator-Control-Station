#if SE2_PLAYTEST
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core.Services.GameSessions;
using Keen.VRage.Core.Services.Networking;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Utils;

namespace SE2Core;

// The desktop advertises only what this session can do. A telemetry flag
// never authorizes flight. Recheck the live simulation on every operation.
internal static class PlaytestDocking
{
    internal static bool IsHost()
    {
        try
        {
            if (Sessions.Server is not { IsUnloading:false } server ||
                Sessions.Client is not { IsUnloading:false } client ||
                client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
                players.LocalPlayerController == null || (long)players.LocalPlayerIdentity == 0 ||
                server.ExternalServices.TryGet<IHostedGameSessionProvider>() is not { } provider ||
                !provider.HostedGameSession.TryGetResult(out var game) || game == null ||
                game.IsDedicated || !game.IsLobby || game is DummyGameSession ||
                game.Server.Id == Guid.Empty ||
                server.SessionComponents.TryGet<IdentitiesSessionComponent>()?.TryGetUserOf(players.LocalPlayerIdentity)
                    is not { } user || user.Id != game.Server.Id) return false;
            var serverId = server.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID;
            var clientId = client.SessionComponents.TryGet<GameSaveInfoSessionComponent>()?.PersistentID;
            return serverId.HasValue && serverId != Guid.Empty && (clientId == null || clientId == serverId);
        }
        catch (Exception) { return false; } // Session transition or unavailable host service.
    }

    internal static string? CheckPilot(CubeBlockComponent seat, CubeGridComponent source)
    {
        if (!IsHost() || Sessions.Server is not { } server || Sessions.Client is not { } client ||
            !ReferenceEquals(source.Entity.Scene,server.Scene) || !ReferenceEquals(seat.Entity.Scene,client.Scene) ||
            GridHelper.GetGridId(source.Data) < 0 || GridHelper.GetGridId(source.Data) != GridHelper.GetGridId(seat.Grid.Data))
            return "Auto-docking requires a local Play Test host and a loaded grid";
        var players=client.SessionComponents.TryGet<ClientPlayersSessionComponent>();
        if (players?.LocalPlayerController is not { } controller ||
            server.SessionComponents.TryGet<PermissionsSessionComponent>() is not { } permissions ||
            !permissions.IsOwner(source.Entity,players.LocalPlayerIdentity))
            return "The Play Test host must own this grid";
        bool seated=false;
        foreach (var item in controller.IterateControllables())
        {
            var occupied=item.Entity.TryGet<SeatableComponent>()?.CurrentSeat;
            if (occupied != null && (occupied.Entity==seat.Entity || occupied.Parent==seat.Entity))
            { seated=true;break; }
        }
        if (!seated || source.Entity.TryGet<BlockOctreeComponent>() is not { } blocks)
            return "Stay seated on the selected grid";
        using var seats=Keen.VRage.Library.Memory.Buffer.Inline4<CubeBlockComponent>("OCS host seat check");
        blocks.GetCubeBlocks(seat.AABB,seats);
        foreach (var block in seats)
            if (block.Grid==source && block.AABB.Min==seat.AABB.Min &&
                block.Entity.TryGet<SeatComponent>()?.Pilot != null) return null;
        return "Waiting for the host seat to be confirmed by SE2";
    }
}
#endif
