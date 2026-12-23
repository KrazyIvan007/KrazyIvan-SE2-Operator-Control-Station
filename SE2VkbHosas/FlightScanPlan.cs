namespace SE2VkbHosas;

// Per-ship guidance inputs only. No display, camera, pilot or stream-rate state.
// The physics sweep covers the actual braking path, independently of the
// client-visible grid/radio survey and the optional loaded asteroid catalog.
internal readonly record struct FlightScanPlan(string Phase, int IntervalMs,
    double LookAheadMeters, double AsteroidMeters)
{
    internal const double GridRange = 20000;
    public double GridMeters => GridRange;

    // A transition to a faster scan may bring a deadline forward. Recomputing
    // the plan (for example, when re-centering) must not defer a pending check.
    internal long NextSurvey(long now, long deadline) =>
        deadline <= now ? now + IntervalMs : Math.Min(deadline,now + IntervalMs);

    internal static FlightScanPlan Route(double forward, double stop, double hull, bool space,
        double? berthDistance, double clearance)
    {
        var phase = "Transit";
        int interval = 250;
        if (berthDistance is { } remaining)
        {
            // Avoid sweeping the distant berth as a transit obstacle. Never
            // truncate the braking sweep. Increase cadence before handoff.
            if (clearance + 3 > DockGuidance.StandOff(hull))
                forward = Math.Min(forward, Math.Max(stop + 1, remaining * .6));
            if (remaining <= stop + Math.Max(250,4 * DockGuidance.StandOff(hull)))
            {
                phase = "Approach";
                interval = 125;
            }
        }
        return new(phase,interval,forward,space ? Math.Max(12000,forward+3000+hull) : 0);
    }

    // During capture the server sweeps the hull all the way to the matching
    // connector, plus a separate braking path. Keep tracking surrounding grids.
    internal static FlightScanPlan Dock(double portDistance) => new("Dock",100,portDistance,0);
}

// One late simulation frame is recoverable. Never steer using an incomplete
// pass, or let repeated timeouts silently disable the radar guard.
internal struct RadarRetry
{
    private int misses;
    private long first;
    internal readonly int BudgetMs => 12 + 6 * misses;
    internal readonly bool Pending => misses != 0;
    internal readonly bool Expired(long now) => Pending && now - first >= 250;
    internal bool Retry(long now)
    {
        if (misses == 0) first = now;
        if (misses >= 2 || Expired(now)) return false;
        misses++;
        return true;
    }
}
