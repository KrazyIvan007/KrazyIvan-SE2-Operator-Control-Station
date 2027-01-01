using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

// Intermediate points only. For docking the target is the stand-off, never
// the mating face. Every edge must pass an oriented hull cast.
internal static class HullPath
{
    internal static Vector3D[]? Find(Vector3D from, Vector3D approach, Vector3D normal,
        double standOff, Func<Vector3D,Vector3D,bool> clear)
    {
        var line = approach-from;
        double distance = line.Length();
        if (!(Math.Abs(normal.LengthSquared()-1)<.001 && standOff>0 &&
            double.IsFinite(distance+standOff) && distance>=.1)) return null;
        if (clear(from,approach)) return [];

        // Try translating out to the plane in front of the port, then across.
        // This covers a ship parked low beside the edge of the landing deck.
        var outward = normal*Vector3D.Dot(line,normal);
        var above = from+outward;
        if (outward.LengthSquared()>1 && (above-approach).LengthSquared()>1 &&
            clear(from,above) && clear(above,approach)) return [above];

        // For a ship behind the receiver, probe around its rim. Use a basis
        // attached to the connector, so a sideways or inverted port works too.
        var radial = above-approach;
        if (radial.LengthSquared()<.01)
            radial = Vector3D.Cross(normal,Math.Abs(normal.Y)<.9 ? Vector3D.UnitY : Vector3D.UnitX);
        radial = Vector3D.Normalize(radial);
        var tangent = Vector3D.Cross(normal,radial);
        double reach = Math.Max(standOff,distance*.5);
        foreach (double scale in new[] { 1.0, 2.0, 4.0 })
        {
            // Test the near edge first, alternating around the port. Stop
            // after a bounded number of angles rather than stalling a tick.
            for (int i=0; i<8; i++)
            {
                double angle = (i%2==0 ? -i/2 : (i+1)/2)*Math.PI/4;
                var offset = (radial*Math.Cos(angle)+tangent*Math.Sin(angle))*(reach*scale);
                var far = approach+offset;
                if (!clear(far,approach)) continue;
                if (clear(from,far)) return [far];
                var near = far-outward;
                if (outward.LengthSquared()>1 && (near-from).LengthSquared()>1 &&
                    clear(from,near) && clear(near,far)) return [near,far];
            }
        }
        return null;
    }

    // Approach each bend at rest. No chord across an untested corner.
    internal static double Speed(double distance, double available, double maximum) =>
        Math.Min(Math.Min(maximum,12),Math.Min(.8*distance,Math.Sqrt(.5*available*distance)));
}

internal enum ShipWait { Clear, Waiting, Expired }

// One deadline per obstruction. Searching from another angle is still the
// same blockage. Time spent flying a verified leg costs the next one nothing.
internal sealed class ApproachSearch(long started)
{
    internal const int Minutes=3;
    private const int LimitMs=Minutes*60_000;
    internal int Pass { get; private set; }
    private long? blockedSince=started;
    private bool verifiedLeg;
    private long retryAt;
    internal bool Expired(long now) => blockedSince is long since && now-since>=LimitMs;
    internal bool Ready(long now) => now>=retryAt;
    internal long SecondsLeft(long now) => Math.Max(0,((blockedSince??now)+LimitMs-now+999)/1000);

    // A proposed path can still fail hull, traffic or port checks. Only call
    // this after those checks, before issuing thrust along the new leg.
    internal void LegVerified() => verifiedLeg=true;

    internal void MadeProgress()
    {
        blockedSince=null;
        Pass=0;
        retryAt=0;
    }

    internal bool Retry(long now,bool pathBlocked=false)
    {
        // A previously clear path can close before the ship even moves.
        // A stationary ship repeatedly failing to turn or move cannot use
        // that exception to extend the same search indefinitely.
        if (pathBlocked && verifiedLeg) MadeProgress();
        verifiedLeg=false;
        blockedSince??=now;
        if (Expired(now)) return false;
        Pass++;
        retryAt=now+(Pass<4 ? 250 : 1250);
        return true;
    }
}

internal struct ArrivalTraffic
{
    private long? since;
    internal bool Waiting => since.HasValue;
    internal static bool Nearby(double metres) => metres is >=0 and <=1000;
    internal static bool ShouldWait(int hitId,int? receiverId,bool dynamicGrid) =>
        dynamicGrid && (hitId<0 || hitId!=receiverId);
    internal ShipWait Check(long now, double metres, bool obstructed, out int seconds)
    {
        seconds = 0;
        if (!obstructed || (!Waiting && !Nearby(metres)))
        {
            since = null;
            return ShipWait.Clear;
        }
        since ??= now;
        long elapsed = now-since.Value;
        seconds = Math.Max(0,25-(int)(elapsed/1000));
        return elapsed >= 25000 ? ShipWait.Expired : ShipWait.Waiting;
    }
}
