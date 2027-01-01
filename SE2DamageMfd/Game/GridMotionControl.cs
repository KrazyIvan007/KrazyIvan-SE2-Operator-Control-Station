using System.Reflection;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Core.Services.GameSessions;
using Keen.VRage.Core.Services.Networking;
#if SE2_PLAYTEST
using Keen.Game2.Simulation.GameSystems.Identities;
#endif
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class GridMotionControl
{
    private const string Unavailable = "SE2 could not verify the grid’s motion. Conversion is unavailable.";

    private static readonly ConditionalWeakTable<CubeGridComponent, GridMotionPermit> Permits = new();
    // SE2 exposes the motion setter but no public anchor status. Read only, and
    // fail closed on an unfamiliar game build. Never change world support rules.
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type AnchorType = typeof(ConvertGridToDynamicWhenNotAnchoredComponent);
    private static readonly FieldInfo? Voxel = AnchorType.GetField("_anchoringVoxel", Fields);
    private static readonly FieldInfo? Running = AnchorType.GetField("_anchoringTestIsCurrentlyRunning", Fields);
    private static readonly FieldInfo? Restart = AnchorType.GetField("_restartAnchoringTest", Fields);

    private sealed class Attachments
    {
        private readonly List<Func<bool>> checks = [];
        private readonly Dictionary<CubeGridComponent, BodyArgs.Motion> peers = [];
        internal int Count => checks.Count;
        internal long Started { get; } = Environment.TickCount64;
        internal string? Result;
        internal void Track(Func<bool> test, Entity peer)
        {
            checks.Add(test);
            var other = peer.TryGet<CubeBlockComponent>()?.Grid ?? peer.TryGet<CubeGridComponent>();
            if (other?.Entity.TryGet<GridPhysicsComponent>() is { } physics)
                peers.TryAdd(other, physics.GridMotionType);
        }
        internal bool Intact()
        {
            try
            {
                return checks.All(check => check()) && peers.All(pair =>
                    pair.Key.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType == pair.Value);
            }
            catch (Exception) { return false; }
        }
    }

    private static readonly ConditionalWeakTable<CubeGridComponent, Attachments> Watches = new();
    private static string? lastFailure;
    private static (Guid World,long Owner) scope;
    private static SavedGridMotion? desired;
    private static long nextRestore;
    private static readonly Dictionary<int,(long Since,long Next)> waiting = new();

    // This runs on the server simulation thread, independently of any MFD.
    // Never infer a preference from the currently observed motion kind.
    internal static void Maintain(Guid world, int occupiedId)
    {
        var server=Sessions.Server;
        var players=Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>();
        long owner=players==null ? 0 : (long)players.LocalPlayerIdentity;
        if (server==null || server.IsUnloading || world==Guid.Empty || owner==0)
        {
            scope=default;
            desired=null;
            waiting.Clear();
            return;
        }
        long now=Environment.TickCount64;
        if (scope!=(world,owner))
        {
            desired=null;
            waiting.Clear();
            nextRestore=now+2000;
            desired=new SavedGridMotion(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SpaceEngineers2","VkbHosas","GridMotion"),world,owner);
            scope=(world,owner);
        }
        if (desired==null || !desired.Any || now<nextRestore) return;
        nextRestore=now+1000;
        foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (entity.TryGet<CubeGridComponent>() is not { } grid) continue;
            int id=GridHelper.GetGridId(grid.Data);
            if (desired.For(id) is not { } requested) continue;
#if SE2_PLAYTEST
            // Do not change an unoccupied or guest-controlled grid on a host.
            if (id!=occupiedId) continue;
#endif
            if (grid.Entity.TryGet<GridPhysicsComponent>() is not { } physics) continue;
            bool station=requested=="Station";
            if (physics.GridMotionType==(station ? BodyArgs.Motion.Static : BodyArgs.Motion.Dynamic))
            {
                waiting.Remove(id);
                continue;
            }
            // Never release a station unattended or while gravity can drop it.
            if (!station && (id!=occupiedId || !grid.Data.TryGet<GravityEffectData>(out var gravity) ||
                new Vector3D(gravity.GravitySum).LengthSquared()>.0001)) continue;
            if (physics.GridMotionType!=(station ? BodyArgs.Motion.Dynamic : BodyArgs.Motion.Static) ||
                Restriction(grid,station ? "Ship" : "Station")!=null)
            {
                waiting.Remove(id);
                continue;
            }
            if (!waiting.TryGetValue(id,out var timer))
            {
                waiting[id]=(now,now+1000);
                continue;
            }
            if (timer.Next>now) continue;
            waiting[id]=(timer.Since,now+15000);
            if (Watches.TryGetValue(grid,out var recent) && now-recent.Started<1500) continue;
            var reason=SetMotion(grid,physics,station,$"restore {world:N}/{id}");
            if (reason!=null) Log.Write($"Grid motion restore deferred for {id}: {reason}");
            // At most one conversion per survey, even when several grids load.
            return;
        }
    }

    private static Attachments CaptureAttachments(CubeGridComponent grid)
    {
        var links = new Attachments();
        foreach (var block in grid.Entity.Get<BlockOctreeComponent>().GetAllCubeBlocks())
        {
            if (block == null) continue;
            var entity = block.Entity;
            MechanicalBlockComponent? joint = entity.TryGet<ConnectorComponent>();
            joint ??= entity.TryGet<ToppedMechanicalBlockComponent>();
            joint ??= entity.TryGet<MechanicalTopComponent>();
            if (joint is { IsConnected: true })
            {
                if (joint.ConnectedEntity is not { } peer) throw new InvalidOperationException("Connection updating.");
                links.Track(() => joint.IsConnected && ReferenceEquals(joint.ConnectedEntity, peer), peer);
            }
        }
        // Include magnetic plates on either side of a connection.
        foreach (var entity in Sessions.Server!.GetEntitiesOfType<MagneticBlockComponent>())
        {
            if (entity.TryGet<MagneticBlockComponent>() is not { IsLocked: true } plate) continue;
            var target = plate.LockedEntity;
            bool ours = ReferenceEquals(entity.TryGet<CubeBlockComponent>()?.Grid, grid);
            if (!ours && !ReferenceEquals(target, grid.Entity) &&
                !ReferenceEquals(target?.TryGet<CubeBlockComponent>()?.Grid, grid)) continue;
            if (target == null) throw new InvalidOperationException("Lock updating.");
            links.Track(() => plate.IsLocked && ReferenceEquals(plate.LockedEntity, target), ours ? target : entity);
        }
        return links;
    }

    private static string? CheckAttachments(CubeGridComponent grid, ref string? restriction)
    {
        if (!Watches.TryGetValue(grid, out var links)) return null;
        long age = Environment.TickCount64 - links.Started;
        if (links.Result == null)
        {
            if (!links.Intact())
                links.Result = "A link or connected grid type changed. Check the attached grids in SE2.";
            else if (age >= 1500)
                links.Result = $"SE2 retained all monitored attachments ({links.Count}) and connected grid types.";
            else
            {
                restriction ??= "Verifying attached grids in SE2…";
                return null;
            }
            Log.Write($"Grid type verification: {links.Result}");
        }
        if (age >= 12000) { Watches.Remove(grid); return null; }
        return links.Result;
    }

    private static string? Restriction(CubeGridComponent grid, string kind)
    {
        if (kind == "Unknown") return Unavailable;
        if (Sessions.Server is not { IsUnloading: false } server || !ReferenceEquals(grid.Entity.Scene, server.Scene))
            return "Waiting for the local simulation to confirm this grid.";
        if (Sessions.Client is not { IsUnloading: false } client ||
            client.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            players.LocalPlayerController == null || (long)players.LocalPlayerIdentity == 0)
            return "Waiting for SE2 to identify the seated player.";
        // SE2 4.1 creates transport components even in an offline world. Check the
        // hosted game itself on the simulation that owns the grid. Never wait on it.
        var host = server.ExternalServices.TryGet<IHostedGameSessionProvider>();
        if (host == null || !host.HostedGameSession.TryGetResult(out var game) || game == null)
            return "Waiting for SE2 to confirm the local host session.";
        if (game is not DummyGameSession || game.Communication is not DummyPeerToPeerSession)
        {
#if SE2_PLAYTEST
            // Only the actual lobby host, sitting on their own grid. There is
            // no conversion request from a remote player or a dedicated client.
            if (game.IsDedicated || !game.IsLobby || game.Server.Id == Guid.Empty ||
                server.SessionComponents.TryGet<IdentitiesSessionComponent>()?.TryGetUserOf(players.LocalPlayerIdentity)
                    is not { } localUser || localUser.Id != game.Server.Id)
                return "Only the multiplayer host can change the type of their own grid.";
#else
            return "Grid conversion in this build requires an offline Single Player save.";
#endif
        }
        if (server.SessionComponents.TryGet<PermissionsSessionComponent>() is not { } permissions ||
            !permissions.IsOwner(grid.Entity, players.LocalPlayerIdentity))
            return "You must own the occupied grid to convert it.";
        if (!permissions.CanPlaceBlock(grid.Entity, players.LocalPlayerIdentity))
            return "You need permission to build on the occupied grid.";
        if (AppDomain.CurrentDomain.GetData("KrazyIvan.SE2OCS.FlightActive.1") is not Func<bool> flight)
            return "Waiting for the OCS flight controller.";
        if (flight()) return "Finish autopilot and braking before converting this grid.";
        if (kind == "Ship")
        {
            if (!grid.Data.TryGet<RigidBodyData>(out var body)) return Unavailable;
            if (!GridMotionPermit.Stopped(new Vector3D(body.LinearVelocity).LengthSquared(),
                new Vector3D(body.AngularVelocity).LengthSquared()))
                return "Stop this ship’s movement and rotation before converting.";
        }
        if (grid.Entity.TryGet<ConvertGridToDynamicWhenNotAnchoredComponent>() is not { } anchor ||
            Voxel == null || Running == null || Restart == null)
            return "SE2 could not verify the terrain anchor. Conversion is unavailable.";
        if (Running.GetValue(anchor) is not false || Restart.GetValue(anchor) is not false)
            return "Waiting for SE2 to finish checking terrain support.";
        if (Voxel.GetValue(anchor) != null)
            return "This grid is anchored to terrain. Clear the anchor in SE2 first.";
        return null;
    }

    internal static GridMotionReport? Read(CubeGridComponent grid, string seat)
    {
        try
        {
            string kind = grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType switch
            {
                BodyArgs.Motion.Dynamic => "Ship",
                BodyArgs.Motion.Static => "Station",
                _ => "Unknown"
            };
            string? restriction = Restriction(grid, kind);
            lastFailure = null;
            string? notice = CheckAttachments(grid, ref restriction);
            var preference = desired?.For(GridHelper.GetGridId(grid.Data));
            var status = preference == null
                ? "Conversions save automatically. Use Remember type to keep the current type without converting."
                : preference == kind ? $"{kind} saved for this grid in this world."
                : $"{preference} saved. Waiting for safe conditions to restore it.";
            return Permits.GetOrCreateValue(grid).Observe(seat, kind, restriction) with
            {
                Notice = notice == null ? status : $"{notice} {status}",
                SavedKind = preference
            };
        }
        catch (Exception error)
        {
            Permits.Remove(grid);
            if (lastFailure != error.Message) Log.Write($"Grid type unavailable: {error.Message}");
            lastFailure = error.Message;
            return new("Unknown", Unavailable, null);
        }
    }

    // Called only during the simulation-thread Control Panel capture. Read all
    // guards again here, never act on a previously published desktop report.
    internal static string? Apply(CubeGridComponent grid, string seat,
        string? expected, string? target, string? token, TimeSpan age, bool rememberOnly=false)
    {
        if (Read(grid, seat) is not { } state ||
            !Permits.TryGetValue(grid, out var permit) || grid.Entity.TryGet<GridPhysicsComponent>() is not { } physics)
            return Unavailable;
        if (permit.Consume(seat, state, expected, target, token, age, rememberOnly) is { } reason) return reason;
        int id=GridHelper.GetGridId(grid.Data);
        if (desired==null || id<0 || !seat.StartsWith($"{scope.World:N}/{id}/",StringComparison.Ordinal) ||
            Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } local ||
            (long)local.LocalPlayerIdentity!=scope.Owner)
            return "Waiting for the occupied grid and owner to be verified.";
        if (!rememberOnly && SetMotion(grid,physics,target=="Station",seat) is { } error) return error;
        waiting.Remove(id);
        try { desired.Remember(id,target!); }
        catch (Exception failure)
        {
            Log.Write($"Grid type preference could not be saved: {failure.Message}");
            return "OCS could not save this grid’s type for the next session.";
        }
        return null;
    }

    private static string? SetMotion(CubeGridComponent grid,GridPhysicsComponent physics,bool station,string seat)
    {
        string expected=station ? "Ship" : "Station", target=station ? "Station" : "Ship";
        // Never call SetGridMotion on peer grids or release a connection.
        Attachments links;
        try { links = CaptureAttachments(grid); }
        catch (Exception error)
        {
            Log.Write($"Grid conversion held for attachment check: {error.Message}");
            return "SE2 could not verify the attachments. Wait for the connections to settle and try again.";
        }
        if (!links.Intact()) return "An attachment changed. Wait for it to settle and try again.";
        Watches.Remove(grid);
        physics.SetGridMotion(station);
        if (links.Count > 0) Watches.Add(grid, links);
        var actual = physics.GridMotionType;
        Log.Write($"Control Panel grid motion {seat}: {expected} -> {target}, SE2 reported {actual}.");
        return actual == (station ? BodyArgs.Motion.Static : BodyArgs.Motion.Dynamic)
            ? null : "SE2 did not confirm the requested grid type. Check the current type before retrying.";
    }
}
