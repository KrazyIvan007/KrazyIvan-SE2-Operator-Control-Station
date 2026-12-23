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

// Require consecutive observations before increasing a braking allowance.
// Losing a sensor or direction revokes the allowance immediately.
internal struct DescentStability
{
    private long since, previous;
    private bool sampling;
    internal bool Ready { get; private set; }

    internal bool Observe(long now, bool eligible, double spinSquared)
    {
        if (!eligible || !double.IsFinite(spinSquared) || spinSquared < 0 ||
            spinSquared >= .02*.02)
        {
            this = default;
            return false;
        }
        if (sampling && (now < previous || now - previous > 150)) this = default;
        if (!Ready && spinSquared >= .012*.012)
        {
            this = default;
            return false;
        }
        if (!sampling) { since = now; sampling = true; }
        previous = now;
        return Ready = now - since >= 800;
    }
}

// Use the braking acceleration available along the measured velocity, in
// grid axes. No credit for Boost, gravity aiding a stop or a future turn.
internal readonly record struct DescentBrake(Vector3D Positive,Vector3D Negative)
{
    internal static DescentBrake From(HoverLift drive, HoverLift brakes)
    {
        static Vector3D Limit(Vector3D a,Vector3D b) =>
            new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z));
        return new(Limit(drive.Positive,brakes.Positive),Limit(drive.Negative,brakes.Negative));
    }

    internal Vector3D BestAxis(Vector3D up)
    {
        if (!double.IsFinite(Positive.LengthSquared()+Negative.LengthSquared()+up.LengthSquared()))
            return default;
        var best=Vector3D.Zero;
        double score=0;
        void Consider(Vector3D axis,double capacity)
        {
            if (capacity>score+.001 || (capacity>0 && Math.Abs(capacity-score)<=.001 &&
                Vector3D.Dot(axis,up)>Vector3D.Dot(best,up)))
            { score=capacity; best=axis; }
        }
        Consider(Vector3D.UnitX,Positive.X); Consider(-Vector3D.UnitX,Negative.X);
        Consider(Vector3D.UnitY,Positive.Y); Consider(-Vector3D.UnitY,Negative.Y);
        Consider(Vector3D.UnitZ,Positive.Z); Consider(-Vector3D.UnitZ,Negative.Z);
        return best;
    }

    internal double Available(Vector3D reverse,Vector3D up,Vector3D arrivalUp,double peak)
    {
        if (!(peak>.01 && Math.Abs(reverse.LengthSquared()-1)<.001 &&
            Math.Abs(up.LengthSquared()-1)<.001 && Math.Abs(arrivalUp.LengthSquared()-1)<.001 &&
            Vector3D.Dot(up,arrivalUp)>.98)) return 0;
        // Reserve support for the larger local or arrival gravity component.
        // Allow for small attitude changes, then use only half the net force.
        double Limit(double demand,double current,double final,double pos,double neg)
        {
            if (!(Math.Min(pos,neg)>peak+.2)) return 0;
            double margin=Math.Min(1,Math.Max(Math.Abs(current),Math.Abs(final))+.04);
            return ((demand>0 ? pos : neg)-peak*margin)/(Math.Abs(demand)+.025);
        }
        double brake=.5*Math.Min(Limit(reverse.X,up.X,arrivalUp.X,Positive.X,Negative.X),
            Math.Min(Limit(reverse.Y,up.Y,arrivalUp.Y,Positive.Y,Negative.Y),
                     Limit(reverse.Z,up.Z,arrivalUp.Z,Positive.Z,Negative.Z)));
        return double.IsFinite(brake) && brake>0 ? brake : 0;
    }

    // Unlike a lift-axis turn, measuring current thrust does not require
    // vertical flight. Keep it to descending legs of a single surveyed well.
    internal static bool Descending(Vector3D course, Vector3D down) =>
        Math.Abs(course.LengthSquared()-1)<.001 && Math.Abs(down.LengthSquared()-1)<.001 &&
        Vector3D.Dot(course,down)>.80;

    // A late heading change must not start another acceleration run once
    // the ship is close to its hover point. Preserve an established approach.
    internal static double ApproachLimit(double target, double speed, double remaining, double fallback)
    {
        if (remaining >= 1000) return target;
        return Math.Min(target, Math.Max(speed, fallback));
    }

    // A lower speed setting or unexpected overspeed may require rapid
    // braking. Ordinary scheduled deceleration alone never commands a roll.
    internal static bool RapidBrake(double speed, double target) =>
        speed >= 10 && target >= 0 && speed - target > Math.Max(3, speed*.08);

    internal static bool WorthTurning(double speed, double target, double remaining,
        double forwardBrake, double strongerBrake, double rotationBrake) =>
        RapidBrake(speed,target) && forwardBrake>0 && rotationBrake>0 &&
        double.IsFinite(remaining+speed+target+forwardBrake+strongerBrake+rotationBrake) &&
        strongerBrake>forwardBrake*1.25 &&
        remaining>FlightPlan.StopSweep(speed,rotationBrake)+speed*10;

    internal static bool StraightArrival(Vector3D toCheckpoint,Vector3D toHover,Vector3D down) =>
        toCheckpoint.LengthSquared()>1 && toHover.LengthSquared()>1 &&
        Vector3D.Dot(Vector3D.Normalize(toCheckpoint),Vector3D.Normalize(toHover))>.999 &&
        Descending(Vector3D.Normalize(toHover),down);
}

internal static class FlightGuidance
{
    // With dampeners on SE2 already supplies lift. Adding gravity a second
    // time produces a steady climb error of g / gain (4.9 m/s at 1 g).
    internal static Vector3D Drive(Vector3D heading, Vector3D velocity, double desiredSpeed) =>
        (heading * desiredSpeed - velocity) * 2;
    // Coast only along an already aligned descent. Budget another half
    // second of gravity, including hook expiry and one new collision scan.
    internal static bool GravityCoast(Vector3D gravity,Vector3D heading,Vector3D velocity,
        double requested,double remaining,double brake,double verified)
    {
        double g=gravity.Length(), speed=velocity.Length();
        if (!(g>.05 && brake>.01 && speed>1 && Vector3D.Dot(heading,gravity)>.998*g &&
            Vector3D.Dot(velocity,heading)>0 && (velocity-heading*speed).Length()<.4)) return false;
        double future=speed+g*.5;
        double sweep=FlightPlan.StopSweep(future,brake)+future*.5;
        return future<requested && sweep+20<remaining && sweep<verified;
    }

    // SE2's ComputeThrust treats each grid axis within 0.001 of neutral as
    // idle and applies inertia dampening. A proportional controller reaches
    // that band just before cruise speed, causing a repeating brake pulse.
    internal const float IdleInput = .001f;

    // Permit a neutral throttle only on a steady leg. Deviation is a vector:
    // a turn or vertical drift must immediately bring back active correction.
    internal static bool CanGlide(Vector3D target, Vector3D velocity) =>
        target.LengthSquared() >= 1 && (target - velocity).LengthSquared() <= .1 * .1;

    internal static bool SpaceCoast(Vector3D heading,Vector3D velocity,double gravity,double requested,
        double limit,double remaining,double sweep,double toGravity) =>
        gravity>=0 && gravity<.00001 && requested==limit && requested>=5 &&
        remaining>sweep+requested*3+30 && toGravity>sweep+requested*3 &&
        AtCruise(heading*requested,velocity);

    // The 300 m/s game limit can hold the ship a few tenths under
    // the set point. Relax only the error along the course.
    internal static bool AtCruise(Vector3D target,Vector3D velocity)
    {
        double limit=target.Length();
        if(!(limit>=5 && double.IsFinite(limit))) return false;
        var heading=target/limit;
        double along=Vector3D.Dot(heading,velocity);
        double side=Math.Min(.1,limit*.002);
        return along>=limit-Math.Clamp(limit*.002,.04,.6) && along<=limit+.02 &&
            (velocity-heading*along).LengthSquared()<=side*side;
    }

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
