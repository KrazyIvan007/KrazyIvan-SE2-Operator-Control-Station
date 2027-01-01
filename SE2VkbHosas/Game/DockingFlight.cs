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
    private double? dockGap, dockOffset;

    private string? CheckBerth(DockRun run,CubeBlockComponent seat,Vector3D center)
    {
        var reason=CheckDockCorridor(run,default,seat,center,default,0,previewFit:true);
        // A hangar roof may intersect the normal outdoor starting position.
        // Try a shorter straight-in run, retaining the full mated hull sweep
        // and enough room for the independent turn check before closing.
        if (reason!="Docking berth fit path obstructed") return reason;
        run.IndoorStandOff=Math.Max(6,run.Hull+2);
        reason=CheckDockCorridor(run,default,seat,center,default,0,previewFit:true);
        if (reason==null) Log.Write($"Dock {run.Station.Item.Key} verified short approach {run.IndoorStandOff:F1} m.");
        return reason;
    }

    private static bool NearDock(DockRun run, double speed)
    {
        if (speed > .3 || !run.Ship.Current) return false;
        var face = run.Ship.Port.WorldSpacePivotTransform;
        var delta = face.Position - run.Position;
        double gap = Vector3D.Dot(delta, run.Normal);
        var up = Vector3D.Transform(Vector3D.UnitY, face.Orientation);
        return DockGuidance.InCaptureLane(gap, (delta - run.Normal*gap).Length(), run.Hull, speed,
            -Vector3D.Dot(new Vector3D(face.Orientation.GetForward()),run.Normal), Vector3D.Dot(up,run.DesiredUp));
    }

    // CheckDock and Dock share the same launch geometry. Estimate only the
    // portion we can verify now. The final turn and closure are checked again
    // at the actual pose, including after any interruption.
    private string? CheckDockEntry(DockRun run, CubeBlockComponent seat, Vector3D center,
        Vector3D velocity, Vector3D angular, double available, double cruiseSpeed)
    {
        if (!(available > 0)) return "Insufficient thrust for docking";
        double speed = velocity.Length();
        var target = run.Approach;
        if (legs.Count != 0 || (center-target).Length() > Math.Max(250,4*DockGuidance.StandOff(run.Hull)))
            return null; // Long routes use the normal collision planner until the local approach.
        run.LocalCheck = true;
        if (!EnemyClear(center,center,4)) return "Enemy near docking corridor";
        if (NearDock(run,speed))
        {
            var pose = run.Ship.Port.WorldSpacePivotTransform;
            var motion = DockGuidance.Solve(pose.Position,new Vector3D(pose.Orientation.GetForward()),
                run.Position,run.Normal,seat.Entity.Data.GetWorldTransform().Orientation,velocity,angular,
                available*.5,false,run.Hull,Vector3D.Transform(Vector3D.UnitY,pose.Orientation),run.DesiredUp);
            if (motion.Unsafe) return "Outside docking corridor";
            run.Resume = true;
            routeType = "Resume at connector";
            plannedMetres = (pose.Position-run.Position).Length();
            return CheckDockCorridor(run,motion,seat,center,velocity,available);
        }

        // A padded cruise corridor can hit a station even when the ship fits.
        // Never waive that hit for normal flight. Switch to verified, fixed-
        // attitude translations, starting from the actual pose before any lift.
        string? Alternate(string failure)
        {
            if (speed>.35 || angular.Length()>.02) return failure;
            run.Lift = false;
            run.LiftPoint = null;
            if (!PlanDockPath(run,seat,center))
            {
                run.SearchApproach=true;
                routeType="Search for docking approach";
                Log.Write($"Dock {run.Station.Item.Key} needs local search: {failure}");
                return null;
            }
            routeType = "Hull-checked docking approach";
            plannedMetres = 0;
            var start = center;
            foreach (var point in run.ApproachPath!.Append(target))
            {
                plannedMetres += (point-start).Length();
                start = point;
            }
            Log.Write($"Dock {run.Station.Item.Key} alternate approach: {run.ApproachPath!.Length} bends, {plannedMetres:F1} m.");
            return null;
        }
        if (run.IndoorStandOff.HasValue && (center-target).Length()>=3)
            return Alternate("Stop the ship before a confined approach");
        var delta = center-run.Position;
        double height = Vector3D.Dot(delta,run.Normal);
        double across = (delta-run.Normal*height).Length();
        double lift = DockGuidance.LiftDistance(height,across,run.Hull);
        var origin = center;
        if (lift > 0)
        {
            if (speed > .3 || angular.Length() > .006) return "Stop the ship before clearing the deck";
            var motion = LiftMotion(run,lift,available);
            if (CheckDockCorridor(run,motion,seat,center,velocity,available) is { } blocked) return Alternate(blocked);
            origin += run.Normal*lift;
            run.Lift = true;
            run.LiftPoint = origin;
            routeType = "Clear deck before approach";
            plannedMetres = lift + (target-origin).Length();
        }

        var leg = target-origin;
        if (leg.Length() < 3) return null;
        double radius = DockClearance(run.Hull,leg.Length());
        if (!EnemyClear(origin,target) || transitWells.Any(w=>!FlightPath.WellClear(w,origin,target)))
            return Alternate("Dock approach crosses an exclusion zone");
        if (traffic.Any(grid=>grid.Crosses(origin,leg,radius,speed,available,cruiseSpeed,false)))
            return Alternate("Moving grid crossing docking approach");
        var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if (physics == null) return "Docking physics unavailable";
        corridorReason = null;
        var scan = Scan(physics,seat.Grid,origin,leg,radius,null);
        if (!scan.Available) return "Docking clearance unavailable";
        if (!scan.Clear) return Alternate($"Dock approach blocked · {corridorReason ?? "Clearance unavailable"}");
        return null;
    }

    private static double DockClearance(double hull, double distance) =>
        Math.Min(hull + Math.Max(4,distance*.2), DockGuidance.StandOff(hull)-4);

    private static DockMotion LiftMotion(DockRun run, double lift, double available) =>
        new(default,run.Normal*DockGuidance.LiftSpeed(lift,available),lift,0,0,DockMotion.Rise,false,false);

    // Follow the outward connector normal, even for side-mounted ports.
    // No turn and no mating allowance during this translation.
    private Vector3D ClearDeck(DockRun run, CubeBlockComponent seat, long now, Action toggle,
        Vector3D center, Vector3D velocity, Vector3D angular, double accel, double g)
    {
        Vector3D Stop(string reason) => Hold(seat,now,toggle,reason+" · Braking",allowRecovery:false);
        if (!EnsureDampeners(seat,true,now,toggle)) return default;
        if (run.LiftSince == 0)
        {
            run.LiftSince = run.LastLiftProgress = now;
            FlightGuard.Clear();
            cruise = default;
            Log.Write($"Dock {run.Station.Item.Key} clearing deck before approach");
        }
        double lift = Vector3D.Dot((run.LiftPoint??run.Approach)-center,run.Normal);
        if (!double.IsFinite(lift) || angular.Length() > .02) return Stop("Unstable deck departure");
        if (lift < run.BestLift-.02) { run.LastLiftProgress=now; run.BestLift=lift; }
        if (now-run.LastLiftProgress>12000 || now-run.LiftSince>180000) return Stop("Deck departure stalled");
        var motion = LiftMotion(run,lift,accel-g);
        sensorPlan = FlightScanPlan.Dock(Math.Max(0,lift));
        if (now >= nextScan)
        {
            if (seat.Grid.GetAllGridsInShip().Any(e=>e != seat.Grid.Entity)) return Stop("Ship configuration changed");
            if (CheckDockCorridor(run,motion,seat,center,velocity,accel-g) is { } block) return Stop(block);
            nextScan = now + 100;
        }
        if (startAlertPending)
        {
            startAlertPending=false;
            Play(flight?.Started,flight?.Sounds?.Started);
        }
        Report(run.Departing ? "Undocked · Clearing departure path" : "Docking · "+DockMotion.Rise,targetSpeed:motion.Velocity.Length());
        if (motion.Velocity == default)
        {
            if (velocity.Length() <= .15)
            {
                run.Lift=false;
                nextScan=0; // Recheck before turning towards the approach point.
            }
            return default;
        }
        return DockThrust(seat,motion.Velocity,velocity,accel);
    }

    private static Vector3D DockThrust(CubeBlockComponent seat, Vector3D desired, Vector3D velocity, double accel)
    {
        if (desired == default) return default;
        var orientation = seat.Entity.Data.GetWorldTransform().Orientation;
        var local = Vector3D.Transform((desired-velocity)*2,Quaternion.Inverse(orientation))/accel;
        return new Vector3D(local.X,-local.Z,local.Y)/Math.Max(1,local.Length());
    }

    private Vector3D Docked(DockRun run)
    {
        FlightGuard.Clear();
        EndRecovery();
        turn = default;
        // Keep older profiles' arrival assignment until a docking block is chosen.
        if (flight is { } mission && mission.Docked!="silent")
        {
            if (!string.IsNullOrWhiteSpace(mission.Docked)) Play(mission.Docked,mission.Sounds?.Docked);
            else Play(mission.Arrival,mission.Sounds?.Arrival);
        }
        Log.Write($"Dock verified {run.Ship.Item.Key} to {run.Station.Item.Key}");
        string message = $"Docked · {run.Station.Item.Grid} · {run.Station.Item.Name}";
        ResetFlight();
        Report(message, force:true);
        return Vector3D.Zero;
    }

    private Vector3D GuideDock(DockRun run, CubeBlockComponent seat, long now, Action toggle,
        Vector3D center, Vector3D velocity, Vector3D angular, double accel, double g, double hull)
    {
        Vector3D Stop(string message) => Hold(seat, now, toggle, message + " · Braking", allowRecovery:false);
        if (!EnsureDampeners(seat, true, now, toggle)) return Vector3D.Zero;
        if (!run.Final)
        {
            run.Final = true;
            run.Since = run.LastProgress = now;
            waypoint = null;
            cruise = default;
            FlightGuard.Clear();
            if (startAlertPending)
            {
                startAlertPending = false;
                Play(flight?.Started, flight?.Sounds?.Started);
            }
        }
        if (now-run.Since > 180000) return Stop("Docking timeout");
        var ship = run.Ship.Port;
        var station = run.Station.Port;
        if (!run.Ship.Current || !run.Station.Current) return Stop("Docking pair lost");
        var pose = ship.WorldSpacePivotTransform;
        var orientation = seat.Entity.Data.GetWorldTransform().Orientation;
        var counterpart = ship.Entity.TryGet<MechanicalBlockCounterpartDetectionComponent>()?.TryGetCounterpart();
        if (counterpart != null && counterpart != station) return Stop("SE2 detected another connector");
        bool aligned = counterpart == station && ship.IsAlignedWellEnoughToConnectWith(station);
        var motion = DockGuidance.Solve(pose.Position, new Vector3D(pose.Orientation.GetForward()),
            run.Position, run.Normal, orientation, velocity, angular, (accel-g)*.5, aligned, hull,
            Vector3D.Transform(Vector3D.UnitY,pose.Orientation),run.DesiredUp);
        if (motion.Unsafe) return Stop("Outside docking corridor");
        dockGap = motion.Gap;
        dockOffset = motion.Lateral;
        var scan = FlightScanPlan.Dock((run.Position-pose.Position).Length());
        sensorPlan = scan;
        // A phase change can force an extra hull sweep. It must never postpone
        // the independent pilot, receiver, radar and radio checks in Control.
        nextScan = scan.NextSurvey(now,nextScan);
        if (run.LastCheck == 0 || now-run.LastCheck >= scan.IntervalMs || run.Phase != motion.Phase || motion.CanLatch)
        {
            run.LastCheck = now;
            if (ValidateDock(seat,run, hull) is { } reason) return Stop(reason);
            if (run.Locked) return Docked(run);
            if (seat.Grid.GetAllGridsInShip().Any(e => e != seat.Grid.Entity)) return Stop("Ship configuration changed");
            if (!EnemyClear(center, run.Position, 4)) return Stop("Enemy near docking corridor");
            if (CheckDockCorridor(run, motion, seat, center, velocity, accel-g) is { } blocked)
                return Stop(blocked);
        }

        // Require measurable progress. Don't restart the timer just because
        // guidance oscillated between two phases near an alignment boundary.
        double error = motion.Gap + motion.Lateral + motion.Angle * .1;
        if (error < run.Best - .015 || motion.Angle < run.BestAngle - .5)
        {
            run.Best = error;
            run.BestAngle = Math.Min(run.BestAngle, motion.Angle);
            run.LastProgress = now;
        }
        if (now-run.LastProgress > 12000) return Stop("Docking stalled · Check alignment and clearance");
        if (run.Phase != motion.Phase)
        {
            run.Phase = motion.Phase;
            Log.Write($"Dock {run.Station.Item.Key} {run.Phase}: gap={motion.Gap:F3}, side={motion.Lateral:F3}, angle={motion.Angle:F2}");
        }
        if (motion.CanLatch)
        {
            // Use SE2's normal detection and its exact two-port connect check.
            // Never use the global parking toggle, which could lock another port.
            if (!ReadSettings() || !ReceiverEnabled(run.Station.Item.Key)) return Stop("Receiving permission lost");
            // The receiver can be claimed or move between the clearance sweep and lock.
            if (ValidateDock(seat,run,hull) is { } denied) return Stop(denied);
            if (run.Locked) return Docked(run);
#if SE2_PLAYTEST
            if (ship.Entity.TryGet<MechanicalBlockCounterpartDetectionComponent>()?.TryGetCounterpart()!=station ||
                !ship.IsAlignedWellEnoughToConnectWith(station)) return Stop("Connector alignment changed");
#endif
            if (!ship.TryConnect(station)) return Stop("SE2 declined the connection");
            run.Requested = now;
            if (run.Locked) return Docked(run);
            Report("Verifying connector lock", force:true);
            return Vector3D.Zero;
        }

        turn = motion.Turn;
        steeringEnabled = motion.Phase == DockMotion.Align;
        Report("Docking · " + motion.Phase, targetSpeed:motion.Velocity.Length());
        return DockThrust(seat,motion.Velocity,velocity,accel);
    }

    // Large turns need the full turning sphere. For a fine correction near
    // the port, sweep padded hull bounds instead of the surrounding void.
    private string? CheckDockCorridor(DockRun run, DockMotion motion, CubeBlockComponent seat, Vector3D center,
        Vector3D velocity, double available, bool previewFit=false, Vector3D? translation=null)
    {
        string? Fail(string reason)
        {
            Log.Write($"Dock {run.Station.Item.Key} {motion.Phase}: gap={motion.Gap:F3}, side={motion.Lateral:F3}, {reason}");
            return reason;
        }
        var physics = Sessions.Server?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if (physics == null || !run.Ship.Current || !run.Station.Current) return Fail("Docking physics unavailable");
        var grid = run.Ship.Grid;
        var pose = grid.Data.GetWorldTransform();
        if (!grid.Data.TryGet<BoundingBoxData>(out var bounds) ||
            grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return Fail("Ship bounds unavailable");
        var hull = new DockPart(bounds.BoundingBox.Min,bounds.BoundingBox.Max);
        if (!hull.Valid) return Fail("Invalid hull dimensions");
        var serverCenter = WorldTransform.Transform((Vector3D)hull.Center, pose);
        using var seats = Keen.VRage.Library.Memory.Buffer.Inline4<CubeBlockComponent>("OCS docking pilot");
        storage.GetCubeBlocks(seat.AABB, seats);
        Entity? passenger = null;
        foreach (var block in seats)
            if (block.AABB.Min == seat.AABB.Min && block.Entity.TryGet<SeatComponent>()?.Pilot is { } occupant)
                passenger = occupant;
        if (!((serverCenter-center).Length() <= .8)) return Fail("Ship position out of sync");
        var local = run.Ship.Port.WorldSpacePivotTransform.Position;
        var delta = run.Position-local;
        string? detail = null;
        if (previewFit)
        {
            // Place the actual hull at the outer end of the final approach in
            // the intended locked orientation, without moving anything in SE2.
            var port=run.Ship.Port.WorldSpacePivotTransform;
            if (!DockGuidance.FitRotation(port.Orientation,run.Normal,run.DesiredUp,out var rotation))
                return Fail("Cannot verify docking orientation");
            var start=run.Approach;
            pose=new WorldTransform(start+Vector3D.Transform(pose.Position-local,rotation),rotation*pose.Orientation);
            delta=run.Position-start;
            if (!double.IsFinite(pose.Position.LengthSquared()) || !(delta.Length()>0)) return Fail("Invalid berth geometry");
            return CheckTranslation(delta,true,"berth fit");
        }
        var sideways = delta + run.Normal*motion.Gap;
        var speed = velocity.Length();
        var braking = velocity * (.3 + speed/available);
        if (!EnemyClear(center,center+braking,1)) return Fail("Enemy near braking path");
        if (traffic.Any(t => t.CrossesDock(center,velocity,run.Hull) ||
                             t.CrossesDock(center,motion.Velocity,run.Hull)))
            return Fail("Moving grid crossing docking corridor");

        if (translation is { } leg)
        {
            // No connector contact allowance along a route or during braking.
            if (braking.Length()>.01 && CheckTranslation(braking,false,"route braking",.20) is { } risk) return risk;
            return leg.Length()<.01 ? null : CheckTranslation(leg,false,"route",.20);
        }
        if (motion.Phase == DockMotion.Rise)
        {
            var movement = run.Normal*Math.Max(0,motion.Gap);
            if (!EnemyClear(center,center+movement,4) ||
                traffic.Any(grid=>grid.Crosses(center,movement,run.Hull,speed,available,4,false)))
                return Fail("Traffic near deck departure");
            if (braking.Length() > .01 && CheckTranslation(braking,run.Departing,"braking") is { } risk) return risk;
            return movement.Length() < .01 ? null : CheckTranslation(movement,run.Departing,"deck departure");
        }
        if (motion.Phase == DockMotion.Align)
        {
            if (motion.Angle <= 2 && motion.Gap < run.Hull+1)
            {
                double padding = DockGuidance.TurnPadding(run.Hull,motion.Angle);
                return CheckTranslation(braking.LengthSquared() < .0001 ? -run.Normal*.01 : braking,
                    false,"fine alignment",padding);
            }
            using var sphere = physics.Colliders.AllocateSphere(new SphereColliderArgs((float)(run.Hull+.2)));
            return Cast(sphere,serverCenter,braking.LengthSquared() < .0001 ? run.Normal*.02 : braking,false)==DockContact.Clear
                ? null : Fail("Docking turn obstructed");
        }

        if (braking.Length() > .01 && CheckTranslation(braking,true,"braking") is { } reason) return reason;
        if (motion.Phase == DockMotion.Center && sideways.Length() > .005)
            return CheckTranslation(sideways,false,"centering");
        if (motion.Phase == DockMotion.Brake) return null;
        return CheckTranslation(delta.Length() < .005 ? -run.Normal*.005 : delta,true,"approach");

        string? CheckTranslation(Vector3D travel, bool mating, string phase, double padding=0)
        {
            DockContact Probe(DockPart part)
            {
                var origin = WorldTransform.Transform((Vector3D)part.Center,pose);
                using var box = physics.Colliders.AllocateBox(new BoxColliderArgs(part.Half + new Vector3((float)padding)));
                return Cast(box,origin,travel,mating && part.Connector);
            }

            detail = null;
            var result = Probe(hull);
            if (result == DockContact.Clear) return null;
            int queries = 0;
            if (result == DockContact.Receiver)
            {
                // The active server octree includes the full grid, even if the
                // radar is closed, cropped, or several frames behind the ship.
                int count = storage.CubeBlockCount;
                if (count < 1) return Fail("No ship blocks for docking clearance");
                if (run.ClearanceParts.Length != count) run.ClearanceParts = new DockPart[count];
                int written = 0;
                foreach (var block in storage.GetAllCubeBlocks())
                {
                    if (block == null) continue;
                    if (written >= count || block.Grid != grid) return Fail("Ship changed during clearance check");
                    var blockBounds = CubeGridCoords.GridToLocal(block.AABB);
                    run.ClearanceParts[written++] = new(blockBounds.Min,blockBounds.Max,block.Entity == run.Ship.Block.Entity);
                }
                if (written != count || storage.CubeBlockCount != count) return Fail("Incomplete docking hull scan");
                result = DockHull.Refine(run.ClearanceParts,Probe,out queries);
                if (result == DockContact.Clear)
                {
                    if (!run.LoggedRefinement)
                    {
                        run.LoggedRefinement = true;
                        Log.Write($"Dock {run.Station.Item.Key} {phase} clear after refinement: {count} ship blocks, {queries} casts, gap={motion.Gap:F3}");
                    }
                    return null;
                }
            }
            Log.Write($"Dock {phase} {result}: {queries} detailed casts, {detail}");
            return Fail(result == DockContact.Unverified ? "Docking clearance unverified" : $"Docking {phase} path obstructed");
        }

        DockContact Cast(IPhysicsCollider shape, Vector3D origin, Vector3D travel, bool shipConnector)
        {
            var cast = new ColliderCastArgs(new WorldTransform(origin, pose.Orientation), (Vector3)travel, shape);
            try
            {
                cast.IgnoredEntities = new Keen.VRage.Library.Memory.Buffer<DEntity>(2,
                    Keen.VRage.Library.Memory.Allocator.Pool, "OCS docking ship");
                cast.IgnoredEntities.Add(grid.Entity.DEntity);
                if (passenger != null && Live(passenger)) cast.IgnoredEntities.Add(passenger.DEntity);
                using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS docking corridor");
                physics.CastCollider(hits, in cast, CollisionPreset.Bodies);
                var result = DockContact.Clear;
                foreach (var hit in hits)
                {
                    if (hit.Body == grid.Entity.DEntity) continue;
                    if (hit.Body != run.Station.Grid.Entity.DEntity)
                    {
                        detail = $"external body={hit.Body}, fraction={hit.Fraction:R}";
                        return DockContact.Blocked;
                    }
                // A touching connector may report an initial overlap rather than a
                // fraction. Only the known, matching port can recede through that contact.
                if (run.Departing && shipConnector && DockHull.MovingOffPort(delta,travel,run.Normal,hit.Fraction,
                            run.LiftSince!=0 && !run.Ship.Port.IsConnected && !run.Station.Port.IsConnected) &&
                    run.Station.Grid.Entity.TryGet<GridPhysicsComponent>()?.TryGetEntityFromSubCollider(hit.SubCollider)
                        == run.Station.Port.Entity) continue;
                    if (hit.Fraction is not (>= 0 and <= 1))
                    {
                        result = DockContact.Receiver;
                        detail = $"station overlap, fraction={hit.Fraction:R}, ship port={shipConnector}";
                        continue;
                    }
                    var gap = (delta - travel*hit.Fraction).Length();
                    // Only the exact, selected pair gets the existing 15 cm
                    // mating allowance. No other ship block may use it.
                    bool receivingPort = shipConnector &&
                        run.Station.Grid.Entity.TryGet<GridPhysicsComponent>()?.TryGetEntityFromSubCollider(hit.SubCollider)
                            == run.Station.Port.Entity;
                    if (DockHull.AtMatingFace(shipConnector,receivingPort,delta,travel,hit.Fraction)) continue;
                    result = DockContact.Receiver;
                    detail = $"station hit, projected gap={gap:F3}, ship port={shipConnector}, selected target={receivingPort}";
                }
                return result;
            }
            finally { cast.Dispose(); }
        }
    }
}
