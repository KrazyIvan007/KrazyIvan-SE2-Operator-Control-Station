using System.Diagnostics;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Relations;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private sealed record DockSelection(string Ship, string Station, double? Twist = null, bool NearGps=false);
    private sealed record DockItem(string Key, string Grid, string Name, string State, bool Own, double Distance)
    {
        public bool Verified => true;
        public string? ConnectedTo { get; set; }
        public double? Twist { get; set; }
    }
    private sealed record DockPort(DockItem Item, CubeBlockComponent Block, ConnectorComponent Port, CubeGridComponent Grid)
    {
        internal bool Current => Live(Grid.Entity) && Live(Block.Entity) && Block.Grid == Grid &&
            Block.Entity.TryGet<ConnectorComponent>() == Port && PortKey(Block) == Item.Key;
    }
    private sealed record DockRun(DockPort Ship, DockPort Station, Vector3D Anchor, Vector3D InitialNormal, double Hull, Vector3D InitialUp, double Twist)
    {
        internal Vector3D? Marker;
        internal Vector3D Position = Anchor, Normal = InitialNormal;
        internal Vector3D DesiredUp = DockGuidance.RotateUp(InitialNormal,InitialUp,Twist);
        internal double? IndoorStandOff;
        internal Vector3D Approach => IndoorStandOff is { } distance ? Position+Normal*distance :
            DockGuidance.ApproachPoint(Position,Normal,Hull);
        internal long LastFix = Environment.TickCount64;
        internal bool Final, LoggedRefinement, Lift, Resume, LocalCheck, Departing;
        internal Vector3D[]? ApproachPath;
        internal bool SearchApproach;
        internal Vector3D? LiftPoint;
        internal long LiftSince;
        internal ReleaseStability Release;
        internal double BestLift = double.MaxValue;
        internal long LastLiftProgress;
        internal DockPart[] ClearanceParts = [];
        internal long Since, LastCheck, LastProgress, Requested;
        internal string Phase = "";
        internal double Best = double.MaxValue, BestAngle = double.MaxValue;
        internal bool Locked => Ship.Port.IsConnected && Station.Port.IsConnected &&
            Ship.Port.ConnectedEntity == Station.Port.Entity && Station.Port.ConnectedEntity == Ship.Port.Entity;
    }

    private DockRun? dock;
    private static string DockRequestPath => Path.Combine(Folder, "docking-ports-request.json");
    private Guid lastPortRequest;
    private static string DockResponsePath => Path.Combine(Folder, "docking-ports.json");

    // Port discovery cannot consume, clear or overwrite a pending flight or emergency stop.
    private void ReadPortRequest(CubeBlockComponent seat)
    {
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(DockRequestPath) > TimeSpan.FromSeconds(4)) return;
            using var file = File.Open(DockRequestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (JsonSerializer.Deserialize<Command>(file) is not { Action:"Ports" } request ||
                request.Id == lastPortRequest || request.IssuedUtc > DateTimeOffset.UtcNow ||
                DateTimeOffset.UtcNow-request.IssuedUtc > TimeSpan.FromSeconds(4) ||
                request.ProcessId != Environment.ProcessId || request.SeatId != SeatKey(seat)) return;
            lastPortRequest = request.Id;
            var list = new Dictionary<string,DockPort>();
            var source = FindSimulationGrid(seat.Grid);
            var result = source == null ? "Ship simulation unavailable" :
                ReadPorts(seat, source, seat.Entity.Data.GetWorldTransform().Position, list);
            Log.Write($"Docking scan: {list.Values.Count(p=>p.Item.Own)} local, {list.Values.Count(p=>!p.Item.Own)} remote. {result}");
            string temp = DockResponsePath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { ProcessId = Environment.ProcessId,
                request.SeatId, Command = request.Id, Status = result, Ports = list.Values.Select(p => p.Item) }));
            File.Move(temp, DockResponsePath, true);
        }
        catch (Exception ex) { Log.Write($"Docking port scan failed: {ex.Message}"); }
    }

    private static string PortKey(CubeBlockComponent block)
    {
        var p = block.AABB.Min;
        return FormattableString.Invariant($"{GridHelper.GetGridId(block.Grid.Data)}/{p.X},{p.Y},{p.Z}");
    }

    private static string PortName(CubeBlockComponent block)
    {
        string? name = block.Entity.TryGet<FunctionalBlockComponent>()?.DisplayName.EvaluateText();
        return string.IsNullOrWhiteSpace(name) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : name;
    }

    private static string PortState(ConnectorComponent port) =>
        port.IsConnected ? "Occupied" :
        port.Entity.TryGet<PowerableBlockComponent>() is not { Functional:true, Enabled:true, Supplied:true }
            ? "Offline" : "Available";

    private static bool Stationary(CubeGridComponent grid)
    {
        var motion=grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType;
        return motion==BodyArgs.Motion.Static || motion==BodyArgs.Motion.Dynamic &&
            grid.Data.TryGet<RigidBodyData>(out var body) &&
            DockGuidance.Parked(new Vector3D(body.LinearVelocity),new Vector3D(body.AngularVelocity));
    }

    private bool ReceiverEnabled(string port) =>
        DockGuidance.ReceiverEnabled(seatId,port,preferences.DockingReceivers,preferences.DisabledPorts);

    // A provisional pick can identify which parked ship is the GPS receiver.
    // Rebuild the list after stopping before committing to any port.
    private DockSelection? FindBerth(CubeBlockComponent seat, Command command, Vector3D center,double hull,
        bool preview=false)
    {
        if (command.Dock is not { NearGps:true } pick || simulationGrid==null || !ReadSettings() ||
            SeatKey(seat)!=command.SeatId || walkingSeat!=null || SeatedPilotLost(seat) ||
            seat.Grid.GetAllGridsInShip().Any(e=>e!=seat.Grid.Entity)) return null;
        var ports=new Dictionary<string,DockPort>();
        ReadPorts(seat,simulationGrid,center,ports);
        if (!ports.TryGetValue(pick.Ship,out var local) || !local.Item.Own || !local.Current ||
            PortState(local.Port)!="Available") return null;
        var gps=new Vector3D(command.X,command.Y,command.Z);
        var candidates=ports.Values.Where(p=>!p.Item.Own && p.Current && p.Item.State=="Available" &&
                ReceiverEnabled(p.Item.Key))
            .Select(p=>(Port:p,Distance:(p.Port.WorldSpacePivotTransform.Position-gps).LengthSquared()));
        string prefix=command.SeatId.Split('/')[0]+"/"+pick.Ship+"→";
        var ranked=DockGuidance.RankBerths(candidates,p=>p.Item.Key,
            p=>preferences.SavedDockPairs?.Contains(prefix+p.Item.Key,StringComparer.Ordinal)==true);
        DockSelection? needsSearch=null;
        var started=Stopwatch.GetTimestamp();
        foreach(var (remote,_) in ranked)
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds>35) break;
            var face=remote.Port.WorldSpacePivotTransform;
            var key=prefix+remote.Item.Key;
            var angle=preferences.DockAngles?.GetValueOrDefault(key)??0;
            if (!(Math.Abs(angle)<=Math.PI)) continue;
            var candidate=new DockRun(local,remote,face.Position,new Vector3D(face.Orientation.GetForward()),hull,
                Vector3D.Transform(Vector3D.UnitY,face.Orientation),angle) { Marker=gps };
            if (ValidateDock(seat,candidate,hull)!=null || CheckBerth(candidate,seat,center)!=null) continue;
            if (preview) return new(pick.Ship,remote.Item.Key,angle,true);
            // A free mating face can be on the opposite side of a solid grid.
            // Test access before choosing it, while we can still try another port.
            if (!NearDock(candidate,0) && (candidate.Approach-center).Length()>=3 &&
                !PlanDockPath(candidate,seat,center))
            {
                needsSearch??=new(pick.Ship,remote.Item.Key,angle,true);
                continue;
            }
            return new(pick.Ship,remote.Item.Key,angle,true);
        }
        return needsSearch;
    }

    // The server validates both ports. Merely having seen a station, or a radar
    // contact with a friendly label, does not confer block access.
    internal static bool MayDock(CubeBlockComponent block)
    {
#if SE2_PLAYTEST
        // Use the same owner and block-action checks as hosted flight alerts.
        return Sessions.Server is { IsUnloading:false } server &&
            ReferenceEquals(block.Grid.Entity.Scene,server.Scene) && MayUse(block);
#else
        return Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is { } players &&
            players.LocalPlayerController != null && (long)players.LocalPlayerIdentity != 0 &&
            Sessions.Server?.SessionComponents.TryGet<PermissionsSessionComponent>() is { } permissions &&
            DefinitionManager.Instance.TryGetConfiguration<PermissionsConfiguration>(out var config) &&
            block.Entity.TryGet<BlockPermissionsComponent>() != null &&
            permissions.CanUseBlockAction(block.Entity, block.Grid.Entity, players.LocalPlayerIdentity, config.UnrestrictedUse);
#endif
    }

    // Public access alone is insufficient. Never infer faction membership from
    // a radar color, a recorded alias or a previous connection.
    private static bool MayReceive(CubeBlockComponent block)
    {
        if (Sessions.Server is not { IsUnloading:false } server ||
            !ReferenceEquals(block.Grid.Entity.Scene,server.Scene) ||
            Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>() is not { } players ||
            players.LocalPlayerController == null || (long)players.LocalPlayerIdentity == 0 ||
            server.SessionComponents.TryGet<PermissionsSessionComponent>() is not { } permissions ||
            !DefinitionManager.Instance.TryGetConfiguration<PermissionsConfiguration>(out var config) ||
            block.Entity.TryGet<BlockPermissionsComponent>() is not { } access ||
            block.Grid.Entity.TryGet<OwnershipComponent>() is not { } owner || (long)owner.Owner == 0) return false;
        var me=players.LocalPlayerIdentity;
        if (owner.Owner.Equals(me))
        {
            if (!permissions.IsOwner(block.Grid.Entity,me)) return false;
        }
#if SE2_PLAYTEST
        // Temporary shared team for the Play Test only. Replace with the faction
        // branch when competitive teams ship. A private port still requires access.
        else if (server.SessionComponents.TryGet<Keen.Game2.Simulation.GameSystems.Identities.IdentitiesSessionComponent>() is not {} identities ||
            !identities.IsPlayerIdentity(owner.Owner) || identities.IsNPC(owner.Owner) ||
            server.SessionComponents.TryGet<RelationsSessionComponent>()?.GetRelationFromOwners(me,owner.Owner)==RelationState.Hostile ||
            (access.AccessGroup!=config.CrewAccess && access.AccessGroup!=config.FriendAccess && access.AccessGroup!=config.EveryoneAccess)) return false;
#else
        else if (server.SessionComponents.TryGet<RelationsSessionComponent>()?.GetRelationFromOwners(me,owner.Owner) != RelationState.NonHostile ||
            server.SessionComponents.TryGet<FactionsSessionComponent>()?.InSameFaction(me,owner.Owner) != true ||
            !permissions.IsFriendly(me,block.Grid.Entity) ||
            (access.AccessGroup!=config.CrewAccess && access.AccessGroup!=config.FriendAccess && access.AccessGroup!=config.EveryoneAccess)) return false;
#endif
        return permissions.CanUseBlockAction(block.Entity,block.Grid.Entity,me,config.UnrestrictedUse);
    }

    private static string ReadPorts(CubeBlockComponent seat, CubeGridComponent source, Vector3D center, Dictionary<string,DockPort> portList)
    {
#if SE2_PLAYTEST
        if (PlaytestDocking.CheckPilot(seat,source) is { } denial) return denial;
#endif
        if (Sessions.Server is not { } server) return "No local ship simulation";
        var start = Stopwatch.GetTimestamp();
        foreach (var entity in server.GetEntitiesOfType<ConnectorComponent>())
        {
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 30 || portList.Count >= 1024)
            {
                portList.Clear();
                return "Connector scan incomplete · Refresh connectors";
            }
            if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                entity.TryGet<ConnectorComponent>() is not { } port) continue;
            var grid = block.Grid;
            bool own = grid == source;
            if (GridHelper.GetGridId(grid.Data) < 0 || !(own ? MayDock(block) : MayReceive(block))) continue;
            double distance = (port.WorldSpacePivotTransform.Position - center).Length();
            if (!double.IsFinite(distance)) continue;
            string label = grid.DisplayName.EvaluateText();
            var item = new DockItem(PortKey(block), string.IsNullOrWhiteSpace(label) ? "Unnamed grid" : label,
                PortName(block), !own && !Stationary(grid) ? "Moving" : PortState(port), own, distance);
            if (!portList.TryAdd(item.Key, new(item, block, port, grid)))
            {
                portList.Clear();
                return "Ambiguous connector identity · Refresh connectors";
            }
        }
        // Only a reciprocal SE2 lock between two accessible ports can teach
        // an orientation. A nearby or merely aligned pair is not sufficient.
        foreach (var local in portList.Values.Where(p=>p.Item.Own && p.Port.IsConnected))
        {
            var remote = portList.Values.FirstOrDefault(p=>!p.Item.Own && local.Port.ConnectedEntity==p.Port.Entity);
            if (remote == null || !remote.Port.IsConnected || remote.Port.ConnectedEntity!=local.Port.Entity ||
                !Stationary(remote.Grid) || !local.Current || !remote.Current) continue;
            var sourcePose=local.Port.WorldSpacePivotTransform.Orientation;
            var targetPose=remote.Port.WorldSpacePivotTransform.Orientation;
            var axis=new Vector3D(targetPose.GetForward());
            if (!(Vector3D.Dot(axis,new Vector3D(sourcePose.GetForward())) < -.999)) continue;
            double twist=DockGuidance.Twist(axis,Vector3D.Transform(Vector3D.UnitY,targetPose),
                Vector3D.Transform(Vector3D.UnitY,sourcePose));
            if (!double.IsFinite(twist)) continue;
            local.Item.ConnectedTo=remote.Item.Key;
            remote.Item.ConnectedTo=local.Item.Key;
            local.Item.Twist=twist;
        }
        var publishedPorts = portList.Values.Select(p => p.Item).ToArray();
        return !publishedPorts.Any(p => p.Own) ? "No accessible ship connectors" :
            !publishedPorts.Any(p => !p.Own) ? "No accessible station connectors loaded" :
            "Select both connectors · Stay seated";
    }

    private string? PrepareDock(CubeBlockComponent seat, Command command, Vector3D center, double hull, out DockRun? run, DockRun? releasing)
    {
        run = null;
        if (command.Walk || walkingSeat != null) return "Docking requires a seated pilot";
        if (simulationGrid == null || command.Dock is not { } pick ||
            string.IsNullOrEmpty(pick.Ship) || string.IsNullOrEmpty(pick.Station)) return "Select a pair in Docking Manager";
        if (!ReceiverEnabled(pick.Station)) return "Receiving port is not enabled in Docking Manager";
        var portList = new Dictionary<string,DockPort>();
        string status = ReadPorts(seat, simulationGrid, center, portList);
        if (portList.Count == 0) return status;
        if (!portList.TryGetValue(pick.Ship, out var ship) || !ship.Item.Own ||
            !portList.TryGetValue(pick.Station, out var station) || station.Item.Own ||
            !ship.Current || !station.Current)
            return "Connector unavailable · Check that the grid is loaded and you have access";
        if (station.Port.IsConnected || ship.Port.IsConnected && releasing?.Ship.Port != ship.Port)
            return "Selected connector is occupied";
        var face = station.Port.WorldSpacePivotTransform;
        var normal = new Vector3D(face.Orientation.GetForward());
        if (!double.IsFinite((face.Position-center).Length()) || !(Math.Abs(normal.LengthSquared()-1) < .001))
            return "Invalid docking target";
        Log.Write($"Dock {command.Action}: {ship.Item.Key} to {station.Item.Key}, range={station.Item.Distance:F1}, hull={hull:F1}, standoff={DockGuidance.StandOff(hull):F1}");
        var stationUp=Vector3D.Transform(Vector3D.UnitY,face.Orientation);
        double twist=pick.Twist??0;
        if (!(Math.Abs(twist)<=Math.PI && Math.Abs(stationUp.LengthSquared()-1)<.001))
            return "Invalid docking orientation";
        var candidate = new DockRun(ship, station, face.Position, normal, hull, stationUp,twist);
        if (pick.NearGps) candidate.Marker=new Vector3D(command.X,command.Y,command.Z);
        if (ValidateDock(seat,candidate, hull,releasing) is { } error) return error;
        if (CheckBerth(candidate,seat,center) is { } blocked) return blocked;
        run = candidate;
        return null;
    }

    private string? ValidateDock(CubeBlockComponent seat, DockRun run, double hull, DockRun? releasing=null)
    {
        var ship = run.Ship;
        var station = run.Station;
#if SE2_PLAYTEST
        if (PlaytestDocking.CheckPilot(seat,ship.Grid) is { } denial) return denial;
#endif
        if (ship.Grid != simulationGrid || !ship.Current || !station.Current)
            return "Docking target changed or lost";
        if (!ReceiverEnabled(station.Item.Key)) return "Receiving port disabled";
        if (run.Marker is { } marker && !DockGuidance.InsideSearch((station.Port.WorldSpacePivotTransform.Position-marker).LengthSquared()))
            return "Receiving port outside GPS search radius";
        if (!Stationary(station.Grid)) return "Receiving grid moving · Wait until parked";
        if (!MayDock(ship.Block) || !MayReceive(station.Block)) return "Connector ownership, faction or access changed";
        var face = station.Port.WorldSpacePivotTransform;
        long tick = Environment.TickCount64;
        var normal = new Vector3D(face.Orientation.GetForward());
        var up = Vector3D.Transform(Vector3D.UnitY,face.Orientation);
        if (!(Math.Abs(hull-run.Hull) < .05)) return "Ship dimensions changed";
        if (!(Vector3D.Dot(run.InitialNormal,normal) > .99999 &&
              Vector3D.Dot(run.InitialUp,up) > .99999)) return "Receiving port rotated";
        if (!DockGuidance.WithinDrift(run.Anchor,run.Position,face.Position,tick-run.LastFix))
        {
            Log.Write($"Dock {station.Item.Key} drift: total={(face.Position-run.Anchor).Length():F4} m, step={(face.Position-run.Position).Length():F4} m in {tick-run.LastFix} ms");
            return "Receiving port shifted · Wait until parked";
        }
        run.Position = face.Position;
        run.Normal = normal;
        run.DesiredUp = DockGuidance.RotateUp(normal,up,run.Twist);
        run.LastFix = tick;
        if (run.Locked) return null;
        bool changingBerth = releasing?.Ship.Port==ship.Port && releasing.Locked;
        if (!changingBerth && PortState(ship.Port) != "Available") return $"Ship connector {PortState(ship.Port).ToLowerInvariant()}";
        if (PortState(station.Port) != "Available") return $"{station.Item.Name} is {PortState(station.Port).ToLowerInvariant()}";
        if ((!changingBerth && !ship.Port.CanConnectTo(station.Port)) || !ship.Port.IsAllowedCounterpart(station.Port) ||
            !station.Port.IsAllowedCounterpart(ship.Port)) return "Connectors incompatible or link not permitted";
        return null;
    }
}
