namespace SE2VkbHosas;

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

    internal static double ApproachSpeed(double remaining, double brake) =>
        Math.Min(Math.Max(1, remaining * .25), Math.Sqrt(4 * brake * brake + 2 * brake * remaining) - 2 * brake);

    internal static double LegSpeed(double remaining, double brake, double cruise, bool finalLeg)
    {
        double speed = FinalSpeed(remaining, brake, cruise);
        return finalLeg ? Math.Min(speed, ApproachSpeed(remaining, brake)) : speed;
    }

    internal static bool InReach(double metresSquared) => double.IsFinite(metresSquared) && metresSquared is >= 0 and <= 6.25;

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
