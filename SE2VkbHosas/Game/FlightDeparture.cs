using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Physics.Data;
using Keen.VRage.Library.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.DCS.Components;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Colliders;
using Keen.VRage.Physics.Queries;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private DockRun? departure;
    private bool initialClearance;
    private Vector3D? exitPoint;
    private long exitStarted;
    private double bestExit;
    private long lastExitProgress;
    private string? expectedLock;
    private long wakeUntil;

    // Capture exactly one reciprocal lock. Never release all attached grids.
    private string? ReadDeparture(CubeBlockComponent seat, CubeGridComponent grid, Vector3D center,
        double hull, bool wake, long now, Action toggle, out DockRun? run, out bool waiting)
    {
        run=null;
        waiting=false;
        if (grid.Entity.TryGet<BlockOctreeComponent>() is not { } blocks)
            return "Ship connection data unavailable";
        ConnectorComponent? connected=null;
        foreach(var block in blocks.GetAllCubeBlocks())
        {
            if (block?.Entity.TryGet<ConnectorComponent>() is not { IsConnected:true } port) continue;
            if (connected!=null) return "Multiple connectors locked · Release extra connections first";
            connected=port;
        }
        if (connected==null) return expectedLock!=null ? "Connection changed during departure" : null;
        if (Sessions.Server==null) return "Automatic departure requires the host · Undock manually";
        var ports=new Dictionary<string,DockPort>();
        var status=ReadPorts(seat,grid,center,ports);
        var ship=ports.Values.FirstOrDefault(p=>p.Port==connected && p.Item.Own);
        if(ship==null || ship.Item.ConnectedTo is not { } key || !ports.TryGetValue(key,out var receiver))
            return ports.Count==0 ? status : "Cannot verify a stationary, accessible connector pair";
        var face=receiver.Port.WorldSpacePivotTransform;
        var normal=new Vector3D(face.Orientation.GetForward());
        var candidate=new DockRun(ship,receiver,face.Position,normal,hull,
            Vector3D.Transform(Vector3D.UnitY,face.Orientation),0) { Lift=true, Departing=true };
        var pair=ship.Item.Key+"→"+key;
        if(!candidate.Locked || (expectedLock!=null && expectedLock!=pair) ||
            !Stationary(grid) || !SingleAttachment(seat,candidate))
            return "Check ship motion and attachments before undocking";
        if(!(Math.Abs(normal.LengthSquared()-1)<.001)) return "Invalid departure direction";
        expectedLock=pair;
        run=candidate;
        if(!wake) return null;
        if (!OwnEngines(grid,out var engines,out var denial)) return denial;
        foreach(var engine in engines) engine.Enabled=true;
        if(engines.Count!=0) wakeUntil=now+250;
        if (!EnsureDampeners(seat,true,now,toggle) || now<wakeUntil || engines.Count!=0)
            waiting=true;
        return null;
    }

    private static bool SingleAttachment(CubeBlockComponent seat,DockRun run) =>
        seat.Grid.GetAllGridsInShip().All(e=> e==seat.Grid.Entity ||
            e.TryGet<CubeGridComponent>() is { } other &&
            Keen.Game2.Simulation.GameSystems.GridId.GridHelper.GetGridId(other.Data)==
            Keen.Game2.Simulation.GameSystems.GridId.GridHelper.GetGridId(run.Station.Grid.Data));

    // Do not alter thrust overrides, the Boost group, subgrids or the station.
    private static bool OwnEngines(CubeGridComponent grid,out List<PowerableBlockComponent> cold,out string reason)
    {
        cold=[];
        reason="Ship thruster data unavailable";
        if (grid.Entity.TryGet<BlockOctreeComponent>() is not { } blocks) return false;
        var boost=new HashSet<Entity>();
        void Collect(GridGroup group,bool reserved)
        {
            reserved |= string.Equals(group.DisplayName,"Boost Thrusters",StringComparison.Ordinal);
            if(reserved) foreach(var e in group.Blocks) boost.Add(e);
            foreach(var child in group.SubGroups) Collect(child,reserved);
        }
        if(grid.Entity.TryGet<CubeGridGroupsComponent>() is { } groups)
            foreach(var root in groups.RootGroups) Collect(root,false);
        int count=0;
        foreach(var block in blocks.GetAllCubeBlocks())
        {
            if(block==null || block.Grid!=grid || block.Entity.TryGet<ThrusterComponent>() is not { } thruster) continue;
            if(thruster.ThrustOverride!=0) { reason="Clear thrust overrides before undocking"; return false; }
            if(boost.Contains(block.Entity) || block.Entity.TryGet<PowerableBlockComponent>() is not { Functional:true } power) continue;
            count++;
            if(power.Enabled) continue;
            if(!MayDock(block)) { reason="Cannot enable ship thrusters · Check access"; return false; }
            cold.Add(power);
        }
        return count>0;
    }

    private static double SetLiftPoint(DockRun run,Vector3D center)
    {
        double distance=Math.Max(DockGuidance.StandOff(run.Hull),run.Hull+62)-
            Vector3D.Dot(center-run.Position,run.Normal);
        run.LiftPoint=center+run.Normal*distance;
        return distance;
    }

    private string? CheckLift(DockRun run,CubeBlockComponent seat,Vector3D center,Vector3D velocity,double available)
    {
        if(!(available>0)) return "Insufficient departure thrust";
        double distance=SetLiftPoint(run,center);
        if(!(distance>0)) return "Invalid deck position";
        return CheckDockCorridor(run,LiftMotion(run,distance,available),seat,center,velocity,available);
    }

    private Vector3D LeavePort(DockRun run,CubeBlockComponent seat,long now,Action toggle,
        Vector3D center,Vector3D velocity,Vector3D angular,double accel,double g,double hull)
    {
        Vector3D Stop(string reason)=>Hold(seat,now,toggle,reason+" · Braking",allowRecovery:false);
        if(!DampenersOn(seat) || !run.Ship.Current || !run.Station.Current || run.Ship.Grid!=simulationGrid ||
            !Stationary(run.Station.Grid) || Math.Abs(hull-run.Hull)>.05)
            return Stop("Departure configuration changed");
        var face=run.Station.Port.WorldSpacePivotTransform;
        if(!((face.Position-run.Anchor).Length()<.25 &&
             Vector3D.Dot(new Vector3D(face.Orientation.GetForward()),run.Normal)>.99999))
            return Stop("Departure port moved");
        if(run.Requested==0)
        {
            if(!run.Locked || !SingleAttachment(seat,run) || !MayDock(run.Ship.Block) ||
                !MayReceive(run.Station.Block) || !Stationary(run.Ship.Grid) ||
                flight==null || DateTimeOffset.UtcNow-flight.IssuedUtc>TimeSpan.FromSeconds(3))
                return Stop("Cannot verify departure lock");
            if(!OwnEngines(run.Ship.Grid,out var cold,out var reason) || cold.Count!=0) return Stop(reason);
            run.Requested=now;
            if(!run.Ship.Port.TryDisconnect(run.Station.Port.Entity)) return Stop("SE2 refused to unlock");
            Log.Write($"Departure unlocking {run.Ship.Item.Key} from {run.Station.Item.Key}");
            Report("Undocking · Waiting for release",force:true);
            return default;
        }
        if(run.Ship.Port.IsConnected || run.Station.Port.IsConnected ||
            seat.Grid.GetAllGridsInShip().Any(e=>e!=seat.Grid.Entity))
        {
            if(run.LiftSince!=0 || now-run.Requested>3000) return Stop("Ship still attached");
            return default;
        }
        if (run.LiftSince==0)
        {
            switch (run.Release.Observe(now,velocity.Length(),angular.Length()))
            {
                case ReleaseStability.Result.Unsafe:
                    return Stop("Ship did not settle after unlock");
                case ReleaseStability.Result.Waiting:
                    Report("Undocked · Waiting for ship to settle",targetSpeed:0);
                    return default;
            }
            // Recheck the new pose with a full hull sweep before powered lift.
            if (!MayDock(run.Ship.Block) || !MayReceive(run.Station.Block) ||
                !OwnEngines(run.Ship.Grid,out var disabled,out _) || disabled.Count!=0)
                return Stop("Departure permission or thrusters changed");
            var distance=SetLiftPoint(run,center);
            if (!(distance>0)) return Stop("Invalid deck position");
            nextScan=0;
            Log.Write($"Departure settled after {now-run.Requested} ms · spin={angular.Length():F4} rad/s · lift={distance:F1} m");
        }
        var move=ClearDeck(run,seat,now,toggle,center,velocity,angular,accel,g);
        if(!run.Lift)
        {
            departure=null;
            nextGravity=nextScan=0;
            checkpointSample=null;
            Log.Write("Departure clear · Rechecking route");
        }
        return move;
    }
    // When a dock, terrain or a nearby grid already occupies the selected
    // margin, translate without rotating. Cast the oriented ship, including
    // its corners, and require the full flight envelope at the far end.
    private static bool FreeTranslation(IPhysics physics,CubeBlockComponent seat,Entity? pilot,
        Vector3D center,Vector3D travel,float padding=.15f,Action<DEntity>? blocked=null)
        => SweepHull(physics,seat.Grid,pilot,center,travel,padding,blocked);

    private static bool SweepHull(IPhysics physics,CubeGridComponent grid,Entity? passenger,
        Vector3D center,Vector3D travel,float padding,Action<DEntity>? blocked=null, bool turning=false)
    {
        if(!grid.Data.TryGet<BoundingBoxData>(out var data) || travel.LengthSquared()<.01 ||
            !double.IsFinite(center.LengthSquared()+travel.LengthSquared())) return false;
        var shape=new DockPart(data.BoundingBox.Min,data.BoundingBox.Max);
        if (!shape.Valid) return false;
        using IPhysicsCollider collider=turning
            ? physics.Colliders.AllocateSphere(new SphereColliderArgs(shape.Half.Length()+padding))
            : physics.Colliders.AllocateBox(new BoxColliderArgs(shape.Half+new Vector3(padding)));
        var query=new ColliderCastArgs(new WorldTransform(center,grid.Data.GetWorldTransform().Orientation),(Vector3)travel,collider);
        try
        {
            query.IgnoredEntities=new Keen.VRage.Library.Memory.Buffer<DEntity>(2,
                Keen.VRage.Library.Memory.Allocator.Pool,"OCS departure hull");
            query.IgnoredEntities.Add(grid.Entity.DEntity);
            bool seated=passenger!=null && Live(passenger) && passenger.Scene==grid.Entity.Scene;
            if (seated) query.IgnoredEntities.Add(passenger!.DEntity);
            using var hits=Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS deck clearance");
            physics.CastCollider(hits,in query,CollisionPreset.Bodies);
            bool free=true;
            foreach(var hit in hits)
            {
                if (hit.Body==grid.Entity.DEntity || seated && hit.Body==passenger!.DEntity) continue;
                var entity=Entity.TryGetFromDataEntity((Scene:grid.Entity.Scene,Entity:hit.Body));
                if (entity?.TryGet<CubeBlockComponent>()?.Grid==grid) continue;
                if (blocked==null) return false;
                // The results aren't sorted. A station hit must not hide an
                // unrelated ship that is also crossing the active leg.
                blocked(hit.Body);
                free=false;
            }
            return free;
        }
        finally { query.Dispose(); }
    }

    private Vector3D ClearMargin(CubeBlockComponent seat,long now,Action toggle,Vector3D center,
        Vector3D velocity,Vector3D spin, double accel,double available,double maximum)
    {
        if(!EnsureDampeners(seat,true,now,toggle)) return default;
        var vector=exitPoint!.Value-center;
        var distance=vector.Length();
        if(distance<bestExit-.1) { bestExit=distance; lastExitProgress=now; }
        if(spin.Length()>.02 || now-lastExitProgress>10000 || now-exitStarted>600000)
            return Hold(seat,now,toggle,"Unstable departure or no progress",allowRecovery:false);
        if(startAlertPending)
        {
            startAlertPending=false;
            Play(flight?.Started,flight?.Sounds?.Started);
        }
        double requested=Math.Min(Math.Min(maximum,20),FlightPlan.FinalSpeed(distance,available*.5,maximum));
        if(distance<3)
        {
            if(velocity.Length()<.2)
            {
                exitPoint=null;
                initialClearance=false;
                nextScan=nextGravity=0;
            }
            return default;
        }
        Report("Clearing departure area",targetSpeed:requested);
        return DockThrust(seat,vector*(requested/distance),velocity,accel);
    }
}
