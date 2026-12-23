namespace Ocs.Flight;

internal enum DetourCue { None, Routing, Rejoined }

internal sealed class ObstacleCallouts
{
    private bool avoiding;
    private long next;
    private const long Interval = 20_000;

    // If another sound was playing, start the quiet period at actual playback.
    internal void Played(long now) => Interlocked.Exchange(ref next, now + Interval);
    private volatile DetourCue current;
    internal bool Current(DetourCue cue) => current == cue;
    private long? alignedSince;

    internal void Reset()
    {
        avoiding=false;
        alignedSince=null;
        current=DetourCue.None;
        Interlocked.Exchange(ref next,0);
    }

    // The planner continually replaces the waypoint. Announce a maneuver once
    // and rearm only after a stable return to the planned flight path.
    internal DetourCue Update(long now, bool physicalTurn, bool waypoint, bool hostile, double speed, double along)
    {
        if (hostile) { avoiding=false; alignedSince=null; return current=DetourCue.None; }
        if (waypoint && current==DetourCue.Rejoined || !waypoint && current==DetourCue.Routing)
            current=DetourCue.None;
        // Group close obstacles into one detour. A continuation due during
        // the quiet period must still be aligned when it becomes eligible.
        bool ready = now >= Interlocked.Read(ref next);
        if (physicalTurn && waypoint && !avoiding && ready)
        {
            avoiding=true;
            Played(now);
            return current=DetourCue.Routing;
        }
        if (!avoiding || waypoint || !(speed>.5 && along>=speed*.985))
        {
            alignedSince=null;
            return DetourCue.None;
        }
        alignedSince ??= now;
        if (!ready || now-alignedSince.Value < 1000) return DetourCue.None;
        avoiding=false;
        alignedSince=null;
        Played(now);
        return current=DetourCue.Rejoined;
    }
}
