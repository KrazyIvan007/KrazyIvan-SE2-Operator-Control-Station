namespace SE2VkbHosas;

// Keep dampeners in control while connector release impulses decay.
internal struct ReleaseStability
{
    private long releasedAt, quietSince, previous;
    private bool started, quiet;
    internal enum Result { Waiting, Stable, Unsafe }

    internal Result Observe(long now, double speed, double spin)
    {
        if (!started) { started = true; releasedAt = now; }
        if (!double.IsFinite(speed+spin) || speed > 1 || spin > 1 || now < previous ||
            now-releasedAt >= 3000) return Result.Unsafe;
        if (now-previous > 150) quiet=false;
        previous=now;
        if (spin > .01 || speed > .1) quiet=false;
        else if (!quiet) { quietSince=now; quiet=true; }
        return quiet && now-quietSince>=350 && now-releasedAt>=600 ? Result.Stable : Result.Waiting;
    }
}

// All values are in metres, seconds and simulation resource-flow units.
// The controller uses half the acceleration left after reserving gravity support.
internal readonly record struct FlightPlan(double Seconds, double Accelerating, double Braking)
{
    internal static FlightPlan Estimate(double metres, double cruise, double speed, double brake)
    {
        if (!(brake > 0 && cruise > 0 && metres >= 0 && speed >= 0) ||
            !double.IsFinite(metres + cruise + speed + brake)) throw new ArgumentOutOfRangeException();
        // Budget a stop of existing motion before a fresh two-burn leg. This
        // intentionally does not credit unknown initial cross-track velocity.
        double peak = Math.Min(cruise, Math.Sqrt(metres * brake));
        double burn = peak / brake;
        double coast = Math.Max(0, metres - peak * burn) / cruise;
        return new(2 * burn + coast + speed / brake, burn, burn + speed / brake);
    }

    internal static bool CanSustain(double weakest, double gravity) =>
        double.IsFinite(weakest) && double.IsFinite(gravity) && gravity >= 0 && weakest > gravity + .2;

    internal static double FinalSpeed(double remaining, double brake, double cruise) =>
        Math.Min(cruise, Math.Sqrt(2 * brake * Math.Max(0, remaining - 2)));

    // The arrival point is independent of the cruise limit. Allow room for
    // the hull and the last braking sweep even on very large grids.
    internal const double ArrivalBuffer = 15;
    internal static double SurfaceHeight(double protectedRadius) =>
        Math.Max(250, protectedRadius + ArrivalBuffer);

    internal static double StopSweep(double speed, double brake) =>
        speed * speed / (2 * brake) + speed + 10;

    // Only reserve lift for gravity that can affect this braking maneuver.
    // The route survey still validates the full trip and arrival separately.
    internal static double LocalBrake(double accel, double gravity, double peak,
        double distanceToGravity, double speed, double limit)
    {
        double space = accel * .5;
        double fastest = Math.Max(speed,limit);
        if (gravity <= .01 && distanceToGravity > StopSweep(fastest,space) + 3*fastest)
            return space;
        return (accel - Math.Max(gravity,peak)) * .5;
    }

    internal static bool AffectsShip(int? shipTypes, int generatedTypes) =>
        shipTypes is not int mask || (mask & generatedTypes)!=0;

    internal const double FlyThroughDistance = 10000;
    // Reserve lift perpendicular to travel and subtract only gravity pulling
    // along travel. Never depend on helpful gravity continuing through an exit.
    internal static double TrackBrake(double thrust, double field, double downCos)
    {
        double along = field * Math.Clamp(downCos, -1, 1);
        double available = Math.Sqrt(Math.Max(0, thrust*thrust - field*field + along*along));
        return .5 * (available - Math.Max(0,along));
    }

    // Integrate stopping energy on either side of the next well boundary.
    // A distant descent should not cost an entire space leg its braking power.
    internal readonly record struct Envelope(double Near, double Far, double Boundary)
    {
        internal double Brake(double speed)
        {
            double v2 = speed*speed;
            if (v2 <= 2*Near*Boundary || v2 == 0) return Near;
            return v2 / (2*Boundary + (v2 - 2*Near*Boundary)/Far);
        }

        internal double Speed(double metres, double cruise, bool arrive)
        {
            double d = Math.Max(0, metres);
            double average = d <= Boundary ? Near : Far + (Near-Far)*Boundary/d;
            return LegSpeed(d, average, cruise, arrive);
        }
    }

    internal static double TravelSeconds(double metres, double speed, double cruise, double brake)
    {
        double d = Math.Max(0, metres);
        double v = Math.Max(0, speed);
        if (v*v >= 2*brake*d) return v/brake;
        double peak = Math.Min(cruise, Math.Sqrt(brake*d + .5*v*v));
        double thrustTime = Math.Abs(peak-v)/brake;
        double coast = Math.Max(0, d - .5*(v+peak)*thrustTime - .5*peak*peak/brake);
        return thrustTime + coast/peak + peak/brake;
    }

    // Start surveying the actual destination before its clearance envelope
    // reaches the mandatory braking corridor, including at 300 m/s.
    internal static double ArrivalSurveyRange(double stop, double speed, double clearance, double surfaceRadius) =>
        Math.Max(3000, stop + 3 * speed + 2 * clearance + SurfaceHeight(surfaceRadius));

    // A cast fraction already accounts for the hull and full space clearance.
    // Only a resolved grid near the GPS qualifies. Other hits remain obstacles.
    internal static double? GridApproachDistance(double range, double radius, double fraction, double hitToGps)
    {
        if (!(range > 0 && radius > 0 && fraction > 0 && fraction <= 1 &&
            hitToGps >= 0 && hitToGps <= radius && double.IsFinite(range + radius))) return null;
        return Math.Max(0, range * fraction - ArrivalBuffer);
    }

    // The cast radius already includes the entire hull and arrival stand-off.
    internal static double RockApproachDistance(double fraction, double length) =>
        Math.Max(0, fraction*length-3);

    // The transit sphere is wider than the stand-off gap on a long
    // docking leg. Leave that sphere and a response allowance in front
    // of the approach point until the local capture corridor takes over.
    internal static double BerthRun(double remaining,double radius,double standOff)
    {
        double reserve = Math.Max(0,radius + 20 - standOff);
        return Math.Max(remaining*.5,remaining - reserve);
    }

    internal static double ApproachSpeed(double remaining, double brake) =>
        Math.Min(Math.Max(1, remaining * .25), Math.Sqrt(4 * brake * brake + 2 * brake * remaining) - 2 * brake);

    internal static double LegSpeed(double remaining, double brake, double cruise, bool finalLeg)
    {
        double speed = FinalSpeed(remaining, brake, cruise);
        return finalLeg ? Math.Min(speed, ApproachSpeed(remaining, brake)) : speed;
    }
    // Leave steering slack where a straight, exactly tangent cast would
    // immediately become obstructed by a small amount of residual drift.
    internal static double GridPad(double gap,double speed) =>
        Math.Min(Math.Max(0,gap)*.35,Math.Clamp(70+speed*.4,70,190));

    // A clear steering ray does not mean the velocity vector has turned yet.
    // Reserve most of the available distance for lateral thrust. StopSweep
    // includes one second of response time plus ten metres of fixed margin.
    internal static double TurnLimit(double gap, double brake)
    {
        double budget = Math.Max(0, .25 * gap - 10);
        return Math.Max(5, Math.Sqrt(brake * brake + 2 * brake * budget) - brake);
    }

    // A distant, measured grid hit should not request an abrupt stop
    // when a lateral course is already available. Hold existing speed only
    // while we could brake to rest with two seconds of response distance.
    // Keep the original conservative acceleration budget for a slow start.
    internal static double GridTurnLimit(double gap, double brake, double speed)
    {
        double hold = Math.Sqrt(4 * brake * brake + 2 * brake * Math.Max(0, gap - 10)) - 2 * brake;
        return Math.Max(TurnLimit(gap, brake), Math.Min(speed, hold));
    }

    // A single clear probe mid-turn must not request full forward thrust.
    // Drive uses a 2/s gain, so 2.5 m/s of lead requests at most 5 m/s²
    // along the course while leaving control authority for lateral correction.
    internal static double TurnSpeed(double desired, double speed, double limit) =>
        Math.Min(desired, Math.Min(limit, speed + 2.5));

    internal const double PilotReach = 200;
    internal static double PilotDistance(double setting) => setting is >= 1 and <= 2000 ? setting : PilotReach;
    internal static bool InReach(double metresSquared, double reach = PilotReach) =>
        double.IsFinite(metresSquared) && metresSquared >= 0 && metresSquared <= reach * reach;

    internal static bool Fresh(long elapsed) => elapsed is >= 0 and <= 250;

    internal readonly record struct Budget(double Required, double Stored, double Peak, double Output)
    {
        internal bool Enough => Required <= Stored && Peak <= Output;
        internal string Verdict => Peak > Output ? "low output" : Required > Stored ? "low reserve" : "sufficient";
    }

    // SE2 charges containers by flow * simulation seconds for both resources.
    // Base excludes the modelled thruster load. Credit only observed production.
    internal Budget Usage(double stored, double output, double baseline, double production,
        double forward, double reverse, double lift)
    {
        double running = baseline + lift;
        double need = Math.Max(0, running + forward - production) * Accelerating +
            Math.Max(0, running + reverse - production) * Braking +
            Math.Max(0, running - production) * Math.Max(0, Seconds - Accelerating - Braking);
        return new(need, stored, running + Math.Max(forward, reverse), output);
    }
}
