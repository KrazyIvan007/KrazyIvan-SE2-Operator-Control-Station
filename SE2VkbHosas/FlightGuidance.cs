using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

internal readonly record struct FlightTurn(float Pitch, float Yaw, double Error, float Roll = 0);

// Keep the pilot's head toward the sky without flattening the flight path.
// This is per flight, so a previous ship cannot influence a half-turn.
internal struct CruiseAttitude
{
    private Vector3D previousAxis;
    internal bool Upright { get; private set; }

    internal FlightTurn Aim(Vector3D travel, Vector3D spin, Vector3D up)
    {
        if (!double.IsFinite(travel.LengthSquared() + spin.LengthSquared() + up.LengthSquared()) ||
            travel.LengthSquared() < .01 || up.LengthSquared() < .01)
        {
            this = default;
            return FlightGuidance.Aim(travel, spin);
        }
        travel = Vector3D.Normalize(travel);
        up = Vector3D.Normalize(up);
        double slope = Vector3D.Dot(travel, up);
        // Engage within 45 degrees of horizontal. Release past 55 degrees
        // so a noisy reading at the boundary cannot alternate steering modes.
        if (Math.Abs(slope) > (Upright ? .819152 : .707107))
        {
            this = default;
            return FlightGuidance.Aim(travel, spin);
        }

        // Solve pitch, yaw and roll together. After climbing vertically this
        // lets the ship turn upright as it takes the next leg, instead of
        // first pitching over the top and then performing a separate roll.
        Upright = true;
        var sky = Vector3D.Normalize(up - travel * slope);
        var q = Quaternion.CreateFromForwardUp((Vector3)travel, (Vector3)sky);
        var axis = new Vector3D(q.X, q.Y, q.Z);
        double length = axis.Length();
        if (length < .000001 && spin.LengthSquared() < .0004) return default;
        // q and -q describe the same attitude. Near a half-turn keep the
        // chosen direction even if successive measurements straddle 180°.
        bool flip = Math.Abs(q.W) < .04 && previousAxis.LengthSquared() > .5
            ? Vector3D.Dot(axis, previousAxis) < 0 : q.W < 0;
        double angle = 2 * Math.Atan2(length, flip ? -q.W : q.W);
        axis = length > .000001 ? axis * ((flip ? -1 : 1) / length) : Vector3D.Zero;
        previousAxis = axis;
        if (angle < .012 && spin.LengthSquared() < .0004) return default;
        var command = axis * (Math.Max(0, angle - .008) * .9) - spin * .65;
        command /= Math.Max(1, command.Length() / .32);
        // The existing MFD error measures the nose only, not the bank.
        return HoverRecovery.CockpitTurn(command, Math.Acos(Math.Clamp(-travel.Z, -1, 1)));
    }
}

internal static class FlightGuidance
{
    // With dampeners on SE2 already supplies lift. Adding gravity a second
    // time produces a steady climb error of g / gain (4.9 m/s at 1 g).
    internal static Vector3D Drive(Vector3D heading, Vector3D velocity, double desiredSpeed) =>
        (heading * desiredSpeed - velocity) * 2;

    // SE2's ComputeThrust treats each grid axis within 0.001 of neutral as
    // idle and applies inertia dampening. A proportional controller reaches
    // that band just before cruise speed, causing a repeating brake pulse.
    internal const float IdleInput = .001f;

    // Permit a neutral throttle only on a steady leg. Deviation is a vector:
    // a turn or vertical drift must immediately bring back active correction.
    internal static bool CanGlide(Vector3D target, Vector3D velocity) =>
        target.LengthSquared() >= 1 && (target - velocity).LengthSquared() <= .1 * .1;

    internal static Vector3D CruiseTrim(Vector3D input, Vector3D target, Vector3D velocity)
    {
        // No opposing trim pulses around the setpoint. Use the real velocity
        // error, not a fraction of available thrust on an overpowered ship.
        return (target - velocity).LengthSquared() <= .02 * .02 ? Vector3D.Zero : input;
    }

    // Remove the inertial brake along the course only. Project in grid space
    // so vertical drift is still damped on a horizontal leg even when the
    // cockpit is banked or pitched. Gravity compensation is a separate term.
    internal static Vector3 CruiseDamping(Vector3 brake, Vector3D target, Vector3 velocity)
    {
        if (!CanGlide(target, new Vector3D(velocity))) return brake;
        var force = new Vector3D(brake);
        return (Vector3)(force - target * (Vector3D.Dot(force, target) / target.LengthSquared()));
    }

    internal static bool CanTurn(double weakest, double gravity, double braking) =>
        FlightPlan.CanSustain(weakest, gravity) && braking > 0 && weakest >= gravity + braking + .2;

    // Shortest pitch/yaw correction in the occupied seat's frame. No roll
    // command, including near vertical where a horizon-based up vector flips.
    internal static FlightTurn Aim(Vector3D local, Vector3D spin)
    {
        if (!double.IsFinite(local.LengthSquared() + spin.LengthSquared()) || local.LengthSquared() < .01)
            return default;
        double radial = Math.Sqrt(local.X * local.X + local.Y * local.Y);
        double angle = Math.Atan2(radial, -local.Z);
        if (angle < .012 && spin.X * spin.X + spin.Y * spin.Y < .0004) return default;
        double gain = Math.Max(0, angle - .008) * .9;
        double pitch = radial > .0001 ? gain * local.Y / radial : 0;
        double yaw = radial > .0001 ? gain * local.X / radial : gain;
        // Positive pitch rotates around +X, right yaw around -Y.
        pitch -= spin.X * .65;
        yaw += spin.Y * .65;
        double scale = Math.Max(1, Math.Sqrt(pitch * pitch + yaw * yaw) / .32);
        return new((float)(pitch / scale), (float)(yaw / scale), angle * 180 / Math.PI);
    }
}
