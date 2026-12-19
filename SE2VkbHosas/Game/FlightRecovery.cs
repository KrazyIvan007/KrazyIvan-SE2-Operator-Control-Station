using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private bool recover;
    private HoverPlan hover;
    private Vector3 walkRate;
    private long turnStarted, lastProgress, stableSince, nextTurnCheck, nextConnectionCheck;
    private double bestError, recoveryError;
    private string recoveryResult = "";

    private bool EndRecovery(string result = "")
    {
        if (recover && turnStarted != 0 && result.Length == 0) result = "Leveling released";
        if (recover && result.Length > 0)
        {
            recoveryResult = " · " + result;
            Log.Write($"GPS recovery: {result}");
            if (result != "Level" && result != "Best lift")
                Report($"{stopReason} · {result} · Braking");
        }
        recover = false;
        hover = default;
        turn = default;
        walkRate = default;
        turnStarted = lastProgress = stableSince = nextTurnCheck = nextConnectionCheck = 0;
        bestError = double.MaxValue;
        recoveryError = 0;
        return false;
    }

    // A gravity well can extend far beyond the air. Prefer the simulation's
    // air sample, using the planet's outer atmosphere only for grids without it.
    private bool InAtmosphere(CubeBlockComponent seat, Vector3D center, double gravity)
    {
        if (simulationGrid!.Data.TryGet<AirData>(out var air) || seat.Grid.Data.TryGet(out air) ||
            seat.Entity.Data.TryGet(out air))
            return HoverRecovery.InAir(gravity, air.Density);
#if !SE2_PLAYTEST
        if (Sessions.Client is not { } client || gravity <= .01) return false;
        foreach (var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
        {
            if (entity.TryGet<VoxelPlanetComponent>() is not { } planet) continue;
            double radius = planet.AtmosphereRadius;
            if (double.IsFinite(radius) && radius > planet.Radius &&
                (center - planet.Data.GetWorldTransform().Position).LengthSquared() < radius * radius)
                return true;
        }
#endif
        return false;
    }

    // Remain in the braking state until SE2's dampeners have arrested motion
    // and the ship has settled. Never turn after cancellation or lost authority.
    private bool RecoverAttitude(CubeBlockComponent seat, bool rover, long now, double speed, Vector3D spin)
    {
        walkRate = default;
        if (rover || now < yieldTurnUntil || flight == null || simulationGrid == null ||
            !SameShip(seat) || walkingSeat != null && (!Aboard(seat) || !FlightGuard.CanRotate) ||
            seat.Grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType != BodyArgs.Motion.Dynamic)
            return EndRecovery();
        if (now >= nextConnectionCheck)
        {
            nextConnectionCheck = now + 400;
            if (!ReadSettings()) return EndRecovery();
        }
        var data = seat.Grid.Data;
        var server = simulationGrid.Data;
        if ((!server.TryGet<GravityEffectData>(out var field) && !data.TryGet(out field)) ||
            !data.TryGet<BoundingBoxData>(out var bounds)) return EndRecovery();
        var gravity = new Vector3D(field.GravitySum);
        double g = gravity.Length();
        if (!(g > .01) || !double.IsFinite(g + spin.LengthSquared())) return EndRecovery();
        var pose = data.GetWorldTransform();
        var center = WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, pose);
        if (!double.IsFinite(center.LengthSquared())) return EndRecovery();
        bool check = now >= nextTurnCheck;
        if (check)
        {
            if (!InAtmosphere(seat, center, g)) return EndRecovery();
            nextTurnCheck = now + 250;
        }
        if ((!server.TryGet<RigidBodyMassProperties>(out var mass) && !data.TryGet(out mass)) ||
            !float.IsFinite(mass.Mass) || mass.Mass <= 0 ||
            (!server.TryGet<MaxThrustData>(out var thrust) && !data.TryGet(out thrust)))
            return EndRecovery("Lift unknown");

        var lift = HoverLift.FromThrust(thrust.Regular.Positive, thrust.Regular.Negative, mass.Mass, g);
        var inverse = Quaternion.Inverse(pose.Orientation);
        var up = Vector3D.Transform(-gravity / g, inverse);
        var seatPose = seat.Entity.Data.GetWorldTransform().Orientation;
        var cockpitUp = Vector3D.Transform(Vector3D.Transform(Vector3D.UnitY, seatPose), inverse);
        bool supported = lift.CanHold(up);
        // If inverted with weak reverse thrusters, waiting for zero velocity
        // would never work. Start the recovery as soon as dampeners engage.
        if (supported && speed > .35 && turnStarted == 0)
        {
            Report(status);
            return true;
        }

        if (!hover.Valid || !lift.CanHold(hover.Target) || supported && hover.Via.HasValue && !lift.CanHold(hover.Aim)
            || !hover.Level && !hover.Stay && lift.CanHold(cockpitUp))
        {
            hover = lift.Plan(up, cockpitUp);
            if (!hover.Valid)
            {
                Interrupted();
                return EndRecovery("Insufficient lift");
            }
            if (hover.Stay) return EndRecovery("Holding supported attitude");
            lastProgress = now;
            bestError = double.MaxValue;
            stableSince = 0;
            check = true;
        }
        if (check)
        {
            nextTurnCheck = now + 250;
            if ((server.TryGet<MaxTorqueData>(out var torque) || data.TryGet(out torque)) &&
                !(torque.MaxTorque > 0)) return EndRecovery("No gyro torque");
            // Verify the whole rotating hull, not just the travel direction.
            double radius = ((Vector3D)bounds.BoundingBox.Max - (Vector3D)bounds.BoundingBox.Min).Length() * .5;
            var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
            if (physics == null || !(radius > 0 && radius <= 5000) ||
                !Clear(physics, seat.Grid, center, -gravity / g * .15, radius + 1))
                return EndRecovery("Turn clearance unavailable");
            if (supported && !lift.SafeArc(up, hover.Aim))
                return EndRecovery("Holding supported attitude");
        }

        if (turnStarted == 0)
        {
            turnStarted = now;
            Log.Write($"GPS recovery: {(hover.Level ? "level" : "best lift")}, supported={supported}, gravity={g:F2}.");
        }
        if (hover.PastVia(up, supported))
        {
            hover = hover with { Via = null };
            nextTurnCheck = 0;
            lastProgress = now;
            bestError = double.MaxValue;
            return true;
        }
        var localSpin = Vector3D.Transform(spin, inverse);
        var rate = HoverRecovery.Rate(hover.Aim, up, localSpin, out double angle);
        if (!double.IsFinite(rate.LengthSquared() + angle)) return EndRecovery("Attitude unavailable");
        recoveryError = Math.Acos(Math.Clamp(Vector3D.Dot(up, hover.Target), -1, 1)) * 180 / Math.PI;
        if (angle + .005 < bestError) { bestError = angle; lastProgress = now; }
        if (now - turnStarted > 30000 || now - lastProgress > 4000)
            return EndRecovery("Turn incomplete");
        if (supported && angle < .0175 && localSpin.LengthSquared() < .0004 && !hover.Via.HasValue)
        {
            if (stableSince == 0) stableSince = now;
            if (now - stableSince >= 350)
                return EndRecovery(hover.Level ? "Level" : "Best lift");
        }
        else
        {
            stableSince = 0;
            if (walkingSeat == null)
            {
                var seatRate = Vector3D.Transform(Vector3D.Transform(rate, pose.Orientation), Quaternion.Inverse(seatPose));
                turn = HoverRecovery.CockpitTurn(seatRate, angle);
            }
            else walkRate = (Vector3)rate;
        }
        Report(hover.Level ? "Leveling with horizon" : "Turning for best lift");
        return true;
    }
}
