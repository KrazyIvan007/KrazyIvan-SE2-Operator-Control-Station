using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private sealed class LocalRoute(Vector3D goal, long now)
    {
        internal readonly Vector3D Goal = goal;
        internal Vector3D[]? Points;
        internal HullSearch? Search;
        internal int Index;
        internal readonly ApproachSearch Attempts = new(now);
        internal int TurnedAt = -1;
        internal long TurnStarted;
        internal bool Turning;
        internal long Progress = now, LastCheck;
        internal double Best = double.MaxValue;
        internal Vector3D Aim => Points?[Index] ?? Goal;
    }

    private LocalRoute? localRoute;
    private ArrivalTraffic shipWait;
    private long nextShipCheck;
    private DockSelection? provisionalPort;
    private long nextPortPreview;

    private readonly record struct LocalHull(IPhysics Physics,CubeGridComponent Grid,Entity? Passenger)
    {
        internal bool Fits(Vector3D from,Vector3D travel,Action<DEntity>? hit=null,bool turning=false)
            => SweepHull(Physics,Grid,Passenger,from,travel,turning ? 1f : .35f,hit,turning);
    }

    // The port and berth checks use server entities. Never mix a client's
    // grid/pilot IDs with the authoritative physics scene. Guests have only
    // their replicated scene and use that for GPS guidance.
    private LocalHull? ReadLocalHull(CubeBlockComponent seat)
    {
        if (Sessions.Server is not { } server)
            return Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault() is { } client
                ? new(client,seat.Grid,pilot) : null;
        if (server.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault() is not { } physics ||
            simulationGrid is not { } grid || !SameShip(seat) ||
            grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return null;
        using var seats=Keen.VRage.Library.Memory.Buffer.Inline4<CubeBlockComponent>("OCS local pilot");
        storage.GetCubeBlocks(seat.AABB,seats);
        foreach (var block in seats)
            if (block.AABB.Min==seat.AABB.Min && block.Entity.TryGet<SeatComponent>() is { } chair)
                return new(physics,grid,chair.Pilot);
        return null;
    }

    // Traffic is classified only on the actual leg. A hit on an exploratory
    // ray, a station, a voxel or the receiving grid itself cannot start a wait.
    private Vector3D? WaitForTraffic(CubeBlockComponent seat,long now,Action toggle,
        Vector3D center,Vector3D aim,Vector3D marker,double hull)
    {
        double metres=(marker-center).Length();
        if (!shipWait.Waiting && !ArrivalTraffic.Nearby(metres)) return null;
        if (now<nextShipCheck) return shipWait.Waiting ? Vector3D.Zero : null;
        nextShipCheck=now+100;
        if (ReadLocalHull(seat) is not { } probe)
            return Hold(seat,now,toggle,"Traffic check unavailable · Braking",allowRecovery:false);
        bool blocked=false;
        int? receiver=dock!=null ? GridHelper.GetGridId(dock.Station.Grid.Data) : null;
        HashSet<int>? ships=null;
        void Inspect(DEntity body)
        {
            var hit=Entity.TryGetFromDataEntity((Scene:probe.Grid.Entity.Scene,Entity:body));
            var grid=hit?.TryGet<CubeGridComponent>() ?? hit?.TryGet<CubeBlockComponent>()?.Grid;
            if (grid!=null && grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType==BodyArgs.Motion.Dynamic)
                (ships??=[]).Add(GridHelper.GetGridId(grid.Data));
        }
        probe.Fits(center,aim-center,Inspect);
        if (ships!=null)
        {
            if (dock==null && walkingSeat==null && flight is { Action:"Start",Dock.NearGps:true,Home:false } trip)
            {
                if (now>=nextPortPreview)
                {
                    provisionalPort=FindBerth(seat,trip,center,hull,preview:true);
                    nextPortPreview=now+1000;
                }
                if (provisionalPort is { } pick && int.TryParse(pick.Station.Split('/')[0],out int id))
                    receiver=id;
            }
            // This affects only the wait timer. Every grid, including the
            // receiver, still participates in all hull and braking tests.
            blocked=ships.Any(id=>ArrivalTraffic.ShouldWait(id,receiver,true));
        }
        bool wasWaiting=shipWait.Waiting;
        var state=shipWait.Check(now,metres,blocked,out int seconds);
        if (state==ShipWait.Clear)
        {
            if (wasWaiting)
            {
                Log.Write("Arrival traffic cleared · Rechecking path");
                nextScan=nextGravity=0;
                if (dock!=null) dock.LastCheck=0;
                if (localRoute!=null) localRoute.LastCheck=0;
                return Vector3D.Zero;
            }
            return null;
        }
        if (state==ShipWait.Expired)
            return Hold(seat,now,toggle,"Another ship still blocks arrival after 25 seconds · Braking",allowRecovery:false);
        if (!wasWaiting) Log.Write($"Arrival traffic · Waiting up to 25 seconds at {metres:F1} m");
        FlightGuard.Clear();
        cruise=default;
        EnsureDampeners(seat,true,now,toggle);
        nextScan=Math.Min(nextScan,now+100);
        if (dock!=null)
        {
            dock.LastProgress=dock.LastLiftProgress=now;
            dock.LastCheck=0;
        }
        if (localRoute!=null) localRoute.Progress=now;
        gridProgressTime=now;
        Report($"Ship blocking approach · Waiting {seconds} s",targetSpeed:0);
        return Vector3D.Zero;
    }

    private string? localBlock;
    private bool LocalClear(LocalHull probe,Vector3D a,Vector3D b)
    {
        var leg=b-a;
        if (!double.IsFinite(leg.LengthSquared()) || leg.LengthSquared()<.01) return false;
        if (!EnemyClear(a,b,4)) { localBlock??="hostile exclusion"; return false; }
        if (transitWells.Any(w=>!FlightPath.WellClear(w,a,b))) { localBlock??="gravity exclusion"; return false; }
        if (localBlock!=null) return probe.Fits(a,leg);
        return probe.Fits(a,leg,body=>
        {
            if(localBlock!=null) return;
            var hit=Entity.TryGetFromDataEntity((Scene:probe.Grid.Entity.Scene,Entity:body));
            var grid=hit?.TryGet<CubeGridComponent>() ?? hit?.TryGet<CubeBlockComponent>()?.Grid;
            localBlock=$"body={body}, grid={ (grid==null ? -1 : GridHelper.GetGridId(grid.Data)) }, length={leg.Length():F1}";
        });
    }

    private bool PlanDockPath(DockRun run,CubeBlockComponent seat,Vector3D center)
    {
        if (ReadLocalHull(seat) is not { } probe) return false;
        localBlock=null;
        run.ApproachPath=HullPath.Find(center,run.Approach,run.Normal,DockGuidance.StandOff(run.Hull),
            (a,b)=>LocalClear(probe,a,b));
        return run.ApproachPath!=null;
    }

    private Vector3D BeginLocal(Vector3D goal,CubeBlockComponent seat,long now,Action toggle)
    {
        FlightGuard.Clear();
        cruise=default;
        waypoint=null;
        initialClearance=false;
        localRoute=new(goal,now);
        EnsureDampeners(seat,true,now,toggle);
        nextScan=0;
        Report("Checking close approach · Braking",targetSpeed:0);
        return Vector3D.Zero;
    }

    private Vector3D FollowLocal(LocalRoute route,CubeBlockComponent seat,long now,Action toggle,
        Vector3D center,Vector3D velocity,Vector3D spin,double accel,Vector3D gravity,double hull,double maximum)
    {
        Vector3D Stop(string why) => Hold(seat,now,toggle,why+" · Braking",allowRecovery:false);
        if (!EnsureDampeners(seat,true,now,toggle)) return default;
        if (ReadLocalHull(seat) is not { } probe || !double.IsFinite(spin.LengthSquared()) ||
            seat.Grid.GetAllGridsInShip().Any(e=>e!=seat.Grid.Entity))
            return Stop("Ship or local physics changed");
        var shipSpeed=velocity.Length();
        double available=accel-gravity.Length();
        sensorPlan=FlightScanPlan.Dock((route.Goal-center).Length());
        nextScan=Math.Min(nextScan,now+100);
        Vector3D Retry(string reason,bool pathBlocked=false)
        {
            FlightGuard.Clear();
            cruise=default;
            route.Turning=false;
            route.TurnedAt=-1;
            route.Points=null;
            route.Search=null;
            route.Index=0;
            route.Best=double.MaxValue;
            route.Progress=now;
            route.LastCheck=nextScan=nextShipCheck=0;
            if (!route.Attempts.Retry(now,pathBlocked)) return Stop($"No verified approach after {ApproachSearch.Minutes} minutes");
            Log.Write($"Close approach pass {route.Attempts.Pass}: {reason}, {localBlock??"no hit detail"}.");
            Report($"Searching another approach · {route.Attempts.SecondsLeft(now)} s left",targetSpeed:0);
            return default;
        }
        if (route.Points==null)
        {
            FlightGuard.Clear();
            cruise=default;
            if (route.Attempts.Expired(now)) return Stop($"No verified approach after {ApproachSearch.Minutes} minutes");
            if (!route.Attempts.Ready(now)) return default;
            if (shipSpeed>.12 || spin.Length()>.006)
            {
                route.Search=null;
                Report("Settling before close approach",targetSpeed:0);
                return default;
            }
            var up=dock?.Normal ?? (gravity.LengthSquared()>.0001 ? -Vector3D.Normalize(gravity) : Vector3D.UnitY);
            if (route.Search==null)
            {
                localBlock=null;
                route.Search=new HullSearch(center,route.Goal,up,hull,route.Attempts.Pass);
            }
            var clock=Stopwatch.GetTimestamp();
            for (int i=0;i<8 && !route.Search.Complete;i++)
            {
                route.Search.Step((a,b)=>LocalClear(probe,a,b));
                if (Stopwatch.GetElapsedTime(clock).TotalMilliseconds>=1.5) break;
            }
            if (!route.Search.Complete)
            {
                Report($"Looking for a clear approach · {route.Attempts.SecondsLeft(now)} s left",targetSpeed:0);
                return default;
            }
            route.Points=route.Search.Result(dock!=null);
            Log.Write($"Local route: {route.Search.Expanded} probes, {route.Points?.Length??0} legs, docking={dock!=null}.");
            route.Search=null;
            if (route.Points==null)
            {
                return Retry("no clear legs");
            }
            route.Progress=now;
            nextShipCheck=nextScan=0;
            return default; // Verify traffic on the selected leg before any thrust.
        }

        var vector=route.Aim-center;
        double distance=vector.Length();
        if (!double.IsFinite(distance)) return Stop("Invalid close approach distance");
        if (route.Turning || route.TurnedAt!=route.Index && distance>Math.Max(25,hull*2) && shipSpeed<.15 &&
            preferences.AutopilotFaceTravel && now>=yieldTurnUntil && FlightGuidance.CanTurn(accel,gravity.Length(),available*.5))
        {
            // Rotate only in clear space. In a narrow passage keep the
            // proven orientation and translate sideways around the obstacle.
            if (!route.Turning)
            {
                route.TurnStarted=now;
                route.TurnedAt=route.Index;
                route.Turning=probe.Fits(center,vector,turning:true);
            }
            if (route.Turning)
            {
                var inverse=Quaternion.Inverse(seat.Entity.Data.GetWorldTransform().Orientation);
                var heading=Vector3D.Transform(vector/distance,inverse);
                route.Progress=now;
                if (now-route.TurnStarted<12000 && now>=yieldTurnUntil && heading.Z>-.999 &&
                    probe.Fits(center,vector,turning:true))
                {
                    steeringEnabled=true;
                    turn=cruise.Aim(heading,Vector3D.Transform(spin,inverse),Vector3D.Zero);
                    Report("Turning toward clear approach",targetSpeed:0);
                    return default;
                }
                cruise=default;
                route.LastCheck=0;
                if (spin.Length()>.006 && now-route.TurnStarted<16000) return default;
                route.Turning=false;
            }
        }
        if (spin.Length()>.02) return Retry("rotation during close approach");
        if (distance<route.Best-.05)
        {
            // The initial distance is a baseline, not evidence of movement.
            if (route.Best<double.MaxValue) route.Attempts.MadeProgress();
            route.Best=distance;
            route.Progress=now;
        }
        if (now-route.Progress>12000) return Retry("no progress");
        if (distance<.55)
        {
            if (shipSpeed>.10) return default;
            if (++route.Index==route.Points.Length) return FinishLocal(center,seat,now,toggle);
            route.Attempts.MadeProgress();
            route.Best=double.MaxValue;
            route.LastCheck=0;
            nextScan=nextShipCheck=0;
            return default;
        }

        double desired=HullPath.Speed(distance,available,maximum);
        var velocityGoal=vector*(desired/distance);
        if (route.LastCheck==0 || now-route.LastCheck>=100)
        {
            route.LastCheck=now;
            var braking=velocity*(.35+shipSpeed/available);
            bool Clear(Vector3D leg) => LocalClear(probe,center,center+leg);
            if (braking.Length()>=.1 && !Clear(braking)) return Stop("Local braking path obstructed");
            var sources=GravitySources();
            if (sources.Count==0) return Stop("Gravity check unavailable");
            for (int i=0,n=(int)Math.Ceiling(distance/20); i<=n; i++)
                if (GravityAt(sources,center+vector*((double)i/n)) is not { } field ||
                    !FlightPlan.CanSustain(accel,field.Length())) return Stop("Insufficient verified lift for local approach");
            if (!Clear(vector) || traffic.Any(t=>t.Crosses(center,vector,hull,shipSpeed,available,desired,false) ||
                    t.CrossesDock(center,velocity,hull)))
            {
                return Retry("approach changed",pathBlocked:true);
            }
            if (dock!=null)
            {
                var motion=new DockMotion(default,velocityGoal,0,0,0,"Local route",false,false);
                if (CheckDockCorridor(dock,motion,seat,center,velocity,available,translation:vector) is { } risk)
                    return risk=="Docking route path obstructed" ? Retry(risk,pathBlocked:true) : Stop(risk);
            }
            route.Attempts.LegVerified();
        }
        if (startAlertPending)
        {
            startAlertPending=false;
            Play(flight?.Started,flight?.Sounds?.Started);
        }
        reportedLeg=distance;
        reportedBrake=available*.5;
        Report($"Close approach · Leg {route.Index+1} of {route.Points.Length}",targetSpeed:desired);
        return DockThrust(seat,velocityGoal,velocity,accel);
    }

    private Vector3D FinishLocal(Vector3D center,CubeBlockComponent seat,long now,Action toggle)
    {
        localRoute=null;
        nextScan=nextGravity=nextShipCheck=0;
        if (dock!=null)
        {
            if ((dock.Approach-center).Length()>2) return Hold(seat,now,toggle,"Port shifted · Braking",allowRecovery:false);
            dock.LastCheck=0;
            return default;
        }
        var offset=(destination!.Value-center).Length();
        surface=null;
        gridApproach=center;
        arrivalPending=true;
        return Hold(seat,now,toggle,offset<=1 ? "GPS arrival" : $"Closest verified stop · {offset:F1} m from GPS",
            normal:true,allowRecovery:false);
    }
}
