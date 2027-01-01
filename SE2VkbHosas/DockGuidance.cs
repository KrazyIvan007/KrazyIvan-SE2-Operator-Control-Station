using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

// All docking errors are measured at the connector, never at the seat.
// Match the two connector up directions unless a different twist was learned
// from this exact locked pair. No absolute world rotation is stored.
internal readonly record struct DockMotion(FlightTurn Turn, Vector3D Velocity, double Gap,
    double Lateral, double Angle, string Phase, bool CanLatch, bool Unsafe)
{
    internal const string Align = "Aligning ports", Center = "Centering connector",
        Close = "Closing", Brake = "Settling", Lock = "Connecting", Rise = "Clearing the deck";
}

internal static class DockGuidance
{
    internal static bool ReceiverEnabled(string? seat,string port,string[]? enabled,string[]? disabled)
    {
        if(string.IsNullOrWhiteSpace(seat) || seat.IndexOf('/')<=0 || string.IsNullOrWhiteSpace(port) ||
            enabled==null || disabled==null)return false;
        string key=seat.Split('/')[0]+"/"+port;
        return enabled.Contains(key,StringComparer.Ordinal) && !disabled.Contains(key,StringComparer.Ordinal);
    }

    internal static IOrderedEnumerable<(T Port,double Distance)> RankBerths<T>(
        IEnumerable<(T Port,double Distance)> candidates,Func<T,string> key,Func<T,bool> saved) =>
        candidates.Where(p=>InsideSearch(p.Distance)).OrderByDescending(p=>saved(p.Port))
            .ThenBy(p=>p.Distance).ThenBy(p=>key(p.Port),StringComparer.Ordinal);

    internal static bool InsideSearch(double distanceSquared) => distanceSquared is >=0 and <=500*500;

    // Rotate about the ship-side connector, including any taught roll. Verify
    // both axes before the resulting transform can be used in a collider cast.
    internal static bool FitRotation(Quaternion port,Vector3D normal,Vector3D up,out Quaternion rotation)
    {
        rotation=default;
        if (!(Math.Abs(normal.LengthSquared()-1)<.001 && Math.Abs(up.LengthSquared()-1)<.001 &&
            Math.Abs(Vector3D.Dot(normal,up))<.001)) return false;
        rotation=Quaternion.CreateFromForwardUp((Vector3)(-normal),(Vector3)up)*Quaternion.Inverse(port);
        return (Vector3D.Transform(new Vector3D(port.GetForward()),rotation)+normal).LengthSquared()<1e-6 &&
            (Vector3D.Transform(Vector3D.Transform(Vector3D.UnitY,port),rotation)-up).LengthSquared()<1e-6;
    }

    // Ignore numerical jitter only. The port's absolute position and facing
    // are checked separately for cumulative drift throughout the approach.
    internal static bool Parked(Vector3D velocity, Vector3D spin) =>
        velocity.LengthSquared() < .02 * .02 && spin.LengthSquared() < .001 * .001;

    internal static double StandOff(double hull) => Math.Max(35, 2.5 * hull + 15);

    // The grid can be parked yet drift a few millimetres per second. Track
    // the live port, bounded BOTH from the original fix and the last sample.
    internal static bool WithinDrift(Vector3D anchor, Vector3D last, Vector3D current, long elapsedMs)
    {
        double step = .004 + .02 * Math.Clamp(elapsedMs, 0, 500) / 1000;
        return (current-anchor).LengthSquared() <= .5*.5 &&
               (current-last).LengthSquared() <= step*step;
    }

    internal static bool InCaptureLane(double gap, double lateral, double hull, double speed,
        double faceCos, double twistCos) =>
        speed <= .3 && gap >= 0 && gap <= StandOff(hull)+3 &&
        lateral < Math.Max(.15, gap*.15) && faceCos >= Math.Cos(2*Math.PI/180) &&
        (gap >= 3 || twistCos >= Math.Cos(2*Math.PI/180));

    // Translation first. Hold the current attitude until the entire ship
    // has cleared the station and it is safe to turn towards the approach.
    internal static double LiftDistance(double height, double across, double hull)
    {
        double clearance = StandOff(hull);
        return height >= 0 && height < clearance-3 && across <= 3*clearance
            ? clearance-height : 0;
    }

    internal static double LiftSpeed(double remaining, double available) =>
        remaining <= .25 ? 0 : Math.Min(4,Math.Min(.8*remaining,Math.Sqrt(available*remaining*.5)));

    // Chord of the furthest hull point, assuming a pivot anywhere within
    // the hull. Include a little residual spin and translational uncertainty.
    internal static double TurnPadding(double hull, double degrees) =>
        4*hull*Math.Sin((degrees+.1)*Math.PI/360)+.03;

    // Resolve a new approach on each trip from the live receiver, without
    // persisting a world-space waypoint in the player's port assignment.
    internal static Vector3D ApproachPoint(Vector3D position, Vector3D normal, double hull) =>
        position + normal*StandOff(hull);

    internal static Vector3D RotateUp(Vector3D normal, Vector3D up, double twist) =>
        up * Math.Cos(twist) + Vector3D.Cross(normal,up) * Math.Sin(twist);

    // Signed twist about the receiving face, independent of ship and station pose.
    internal static double Twist(Vector3D normal, Vector3D from, Vector3D to) =>
        Math.Atan2(Vector3D.Dot(normal,Vector3D.Cross(from,to)),Vector3D.Dot(from,to));

    internal static DockMotion Solve(Vector3D localPort, Vector3D forward, Vector3D target,
        Vector3D normal, Quaternion seat, Vector3D velocity, Vector3D angular, double brake,
        bool nativeReady, double hull, Vector3D? portUp = null, Vector3D? desiredUp = null)
    {
        var delta = localPort - target;
        double gap = Vector3D.Dot(delta, normal);
        var offset = delta - normal * gap;
        double side = offset.Length(), speed = velocity.Length(), spin = angular.Length();
        var axis = Vector3D.Cross(forward, -normal);
        double sin = axis.Length(), cos = Math.Clamp(Vector3D.Dot(forward, -normal), -1, 1);
        double theta = Math.Atan2(sin, cos);
        if (sin > 1e-8) axis /= sin;
        else if (cos < 0)
        {
            var up = Math.Abs(forward.Y) < .9 ? Vector3D.UnitY : Vector3D.UnitX;
            axis = Vector3D.Normalize(Vector3D.Cross(forward, up));
        }
        else axis = default;

        // Compose shortest face alignment with a twist around the receiver
        // normal. This includes pure roll before closing and before locking.
        if (portUp.HasValue || desiredUp.HasValue)
        {
            if (portUp is not { } a || desiredUp is not { } b ||
                !(Math.Abs(a.LengthSquared()-1)<.001 && Math.Abs(b.LengthSquared()-1)<.001 &&
                  Math.Abs(Vector3D.Dot(a,forward))<.001 && Math.Abs(Vector3D.Dot(b,normal))<.001))
                return new(default,default,gap,side,180,DockMotion.Brake,false,true);
            var aligned = a * cos + Vector3D.Cross(axis,a) * sin + axis * (Vector3D.Dot(axis,a)*(1-cos));
            double halfRoll = Twist(normal,aligned,b) * .5;
            double c = Math.Cos(theta*.5), s = Math.Sin(theta*.5);
            var vector = axis * (s*Math.Cos(halfRoll)) + normal * (c*Math.Sin(halfRoll))
                + Vector3D.Cross(normal,axis) * (s*Math.Sin(halfRoll));
            double size = vector.Length();
            theta = 2 * Math.Atan2(size, c*Math.Cos(halfRoll));
            axis = size > 1e-9 ? vector/size : default;
        }
        double degrees = theta * 180 / Math.PI;
        DockMotion Stop(bool unsafePose) => new(default, default, gap, side, degrees, DockMotion.Brake, false, unsafePose);
        if (!double.IsFinite(gap + side + speed + spin + theta + brake + hull) || brake <= 0 || hull <= 0 ||
            !(Math.Abs(seat.X*seat.X + seat.Y*seat.Y + seat.Z*seat.Z + seat.W*seat.W - 1) < .001) ||
            Math.Abs(forward.LengthSquared()-1) > .001 || Math.Abs(normal.LengthSquared()-1) > .001 ||
            gap < -.04) return Stop(true);

        // Near the face we may make only small corrections. A half-turn
        // needs the entire swept hull clear at the outer approach point.
        var inverse = Quaternion.Inverse(seat);
        if (degrees > .25 || spin > .006)
        {
            if (gap < Math.Min(hull+1, 3) && (degrees > 2 || spin > .08)) return Stop(true);
            if (speed > .18) return Stop(false);
            // Control the combined rotation at the approach point.
            var rate = axis * Math.Min(.22, theta * .95) - angular * .65;
            rate /= Math.Max(1, rate.Length() / .25);
            var turn = HoverRecovery.CockpitTurn(Vector3D.Transform(rate, inverse), theta);
            return new(turn, default, gap, side, degrees, DockMotion.Align, false, false);
        }
        if (nativeReady && speed + 2*hull*spin <= .17 && spin <= .006 && side <= .08)
            return new(default, default, gap, side, degrees, DockMotion.Lock, true, false);

        double sideways = (velocity - normal * Vector3D.Dot(velocity, normal)).Length();
        double limit = Math.Min(2, Math.Sqrt(brake * side * .5));
        // At rest the normal proportional correction for a 57 mm error can
        // lose every velocity component to SE2's 5 mm/s simulation cutoff.
        // Give just the stalled centering phase a bounded start, never closure.
        double correction = side*.72;
        if (side > .055 && sideways < .005 && spin < .001)
            correction = Math.Max(correction,.30);
        var recenter = side > .002 ? -offset * (Math.Min(correction,limit)/side) : default;
        if (side > .055 || sideways > .08)
            return new(default, recenter, gap, side, degrees, DockMotion.Center, false, gap < .25 && side > .25);

        // Independent of cruise speed. Slow before the capture envelope and
        // never push past the mating plane while waiting for a valid pair.
        double close = Math.Min(4, Math.Min(Math.Sqrt(brake * Math.Max(0, gap) * .5),
            Math.Max(.1, (gap - .8) * .33)));
        close = Math.Min(close, Math.Max(0, gap * .6));
        if (nativeReady) close = 0;
        return new(default, recenter - normal * close, gap, side, degrees,
            close > 0 ? DockMotion.Close : DockMotion.Brake, false, false);
    }
}
