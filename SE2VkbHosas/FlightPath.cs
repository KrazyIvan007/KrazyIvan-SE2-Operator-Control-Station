using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

internal readonly record struct FlightZone(Vector3D Center, double Radius, bool Enemy)
{
    public const double Exclusion = 10000;

    public static Vector3D Closest(Vector3D start, Vector3D end, Vector3D center)
    {
        var leg = end - start;
        if (leg.LengthSquared() < .0001) return start;
        return start + leg * Math.Clamp(Vector3D.Dot(center - start, leg) / leg.LengthSquared(), 0, 1);
    }

    public bool Blocks(Vector3D start, Vector3D end) =>
        (Closest(start, end, Center) - Center).LengthSquared() <= Radius * Radius;
}

internal static class FlightPath
{
    internal const double RockMargin = 2000;
    internal const double RockArrival = 250;

    // A swept sphere and the tangent both include the hull. The small extra
    // ring accommodates controller latency and the chord between steering ticks.
    internal static FlightZone Rock(Vector3D center, double radius, double hull) =>
        new(center, radius + hull + RockMargin, false);

    // Recompute from the real position each scan. If initially inside the
    // margin leave radially, even when the destination is on the opposite side.
    // At the tangent favour continuing on the same side of a head-on encounter.
    internal static Vector3D Around(FlightZone rock, Vector3D start, Vector3D direction,
        Vector3D previous, double pad)
    {
        var inward = rock.Center - start;
        double distance = inward.Length();
        if (distance < .01) return Vector3D.Zero;
        inward /= distance;
        if (distance < rock.Radius) return -inward;
        var across = direction - inward * Vector3D.Dot(direction, inward);
        if (across.LengthSquared() < .0001)
            across = previous - inward * Vector3D.Dot(previous, inward);
        if (across.LengthSquared() < .0001)
            across = Vector3D.Cross(inward, Math.Abs(inward.Y) < .9 ? Vector3D.UnitY : Vector3D.UnitX);
        double r = rock.Radius + pad;
        double cosine = distance > r ? Math.Sqrt(1 - r*r / (distance*distance)) :
            -Math.Min(.45,(r-distance) / Math.Max(1,2*pad));
        return inward*cosine + Vector3D.Normalize(across)*Math.Sqrt(1-cosine*cosine);
    }

    // Look ahead through the next second of acceleration. A long emergency
    // stopping sweep (e.g. a 1 g destination) is never a distance to fly sideways.
    internal static double Preview(double speed, double cruise, double brake, double acceleration) =>
        Math.Max(80, FlightPlan.StopSweep(Math.Max(speed,Math.Min(cruise,speed+acceleration)),brake) + cruise);

    internal static IEnumerable<Vector3D> Bypass(Vector3D direction, Vector3D vertical, Vector3D last)
    {
        var side = Vector3D.Cross(direction, vertical);
        if (side.LengthSquared() < .01)
            side = Vector3D.Cross(direction, Math.Abs(direction.X) < .9 ? Vector3D.UnitX : Vector3D.UnitZ);
        side = Vector3D.Normalize(side);
        var up = Vector3D.Normalize(Vector3D.Cross(side,direction));
        if (Vector3D.Dot(last,side)<0) side = -side;
        if (Vector3D.Dot(last,up)<0) up = -up;
        foreach (double degrees in new[]{ 2d, 6, 15, 30, 50, 70, 90 })
        {
            double angle = degrees * Math.PI / 180;
            var forward = direction * Math.Cos(angle);
            double s = Math.Sin(angle);
            yield return forward + side*s;
            yield return forward - side*s;
            yield return forward + up*s;
            yield return forward - up*s;
        }
    }

    internal readonly record struct Course(Vector3D? Waypoint, double Probe, FlightZone Rock, string? Failure);

    internal static Course NextCourse(Vector3D center, Vector3D target, Vector3D? waypoint,
        double priorProbe, double preview, double stop, double speed, Vector3D vertical,
        bool finalApproach, IReadOnlyCollection<FlightZone> rocks, Func<Vector3D,bool> clear)
    {
        double remaining = (target-center).Length();
        if (remaining < 3) return default;
        var direction = (target-center)/remaining;
        var previous = (waypoint ?? center)-center;
        if (previous.LengthSquared() > 1) previous = Vector3D.Normalize(previous);
        // Find loaded rocks before the ship is committed to braking. A slower
        // ship must still see past the obstruction while making the turn.
        double probe = Math.Min(remaining, Math.Max(preview, waypoint.HasValue ? priorProbe : 0));
        double survey = Math.Min(remaining, Math.Max(probe,12000));
        var end = center+direction*survey;
        var blocker = rocks.Where(w => !WellClear(w,center,end))
            .OrderBy(w => (w.Center-center).Length()-w.Radius).FirstOrDefault();
        bool rock = blocker.Radius>0;
        if (!rock && clear(direction*probe)) return new(null,probe,default,null);
        if (finalApproach && !rock) return new(null,probe,default,"Final approach obstructed");
        if (rock && blocker.Blocks(target,target))
            return new(null,probe,blocker,"Target inside asteroid margin · Surface unconfirmed");
        double pad=100+speed*.5;
        var course=rock ? Around(blocker,center,direction,previous,pad) : direction;
        if (course.LengthSquared()<.99) return new(null,probe,blocker,"No safe asteroid departure");

        // Steer along the tangent, with sufficient acceleration in reserve
        // to follow the arc. The look-ahead is never a waypoint to chase.
        double steer=Math.Min(remaining,Math.Clamp(probe,400,3000));
        if (rock)
        {
            double gap=(blocker.Center-center).Length()-blocker.Radius;
            steer=Math.Min(remaining,Math.Clamp(gap+blocker.Radius*.42,400,3000));
        }
        double test=Math.Max(steer,Math.Min(remaining,Math.Max(stop+100,4000)));
        if (!rock || !clear(course*test))
        {
            course=Bypass(course,vertical,previous).FirstOrDefault(d=>clear(d*Math.Max(test,probe)));
            if (course.LengthSquared()<.99) return new(null,probe,blocker,"No clear route around exclusion zones");
        }
        return new(center+course*steer,probe,blocker,null);
    }

    // The destination well is reachable. Other wells are closed to transit.
    // Near a boundary, trim only the extra buffer so a GPS just outside is
    // still a valid endpoint. Keep the planet's separate terrain shell.
    internal static FlightZone? ProtectWell(Vector3D center, double radius, Vector3D gps, double clearance)
    {
        double gap = (gps - center).Length() - radius;
        if (gap <= 0) return null;
        return new(center, radius + Math.Min(clearance, gap * .5), false);
    }

    internal static bool WellClear(FlightZone well, Vector3D start, Vector3D end)
    {
        if (!well.Blocks(start, end)) return true;
        var radial = start - well.Center;
        return radial.LengthSquared() <= well.Radius * well.Radius &&
            Vector3D.Dot(radial, end - start) >= 0;
    }

    internal static List<Vector3D>? PlotGps(Vector3D start, Vector3D gps, IReadOnlyList<FlightZone> obstacles,
        IReadOnlyList<FlightZone> wells, out Vector3D? departure)
    {
        departure = null;
        // Route around the outer well first. Plotting around the inner
        // surface first would leave intermediate waypoints inside the well.
        var zones = wells.ToList();
        foreach (var well in wells)
        {
            if (well.Blocks(gps, gps)) return null;
            if (well.Blocks(start, start))
            {
                // Overlapping departure wells need a separately verified escape.
                var radial = start - well.Center;
                if (departure.HasValue || radial.LengthSquared() < 1) return null;
                double altitude = well.Radius + Math.Max(150, well.Radius * .009);
                departure = well.Center + Vector3D.Normalize(radial) * altitude;
                // Do not overshoot a nearby outbound marker to reach a clearance buffer.
                if ((gps - well.Center).Length() < altitude && WellClear(well,start,gps))
                    departure = gps;
            }
        }
        zones.AddRange(obstacles);
        var path = Plot(departure ?? start, gps, zones);
        if (path == null) return null;
        if (departure is { } exit)
        {
            var climb = Plot(start, exit, obstacles);
            if (climb == null) return null;
            path.RemoveAt(0);
            if ((exit - gps).LengthSquared() < .01) path.Clear();
            path.InsertRange(0, climb);
        }
        for (int i=1; i<path.Count; ++i)
            foreach (var well in wells)
                if (!WellClear(well,path[i-1],path[i])) return null;
        return path;
    }

    // A piecewise tangent/arc route. The chord between samples must remain
    // outside the protected sphere even at its midpoint.
    internal static List<Vector3D>? Plot(Vector3D start, Vector3D end, IReadOnlyList<FlightZone> zones)
    {
        var path = new List<Vector3D> { start, end };
        for (int pass = 0; pass < 24 && path.Count <= 96; pass++)
        {
            bool changed = false;
            for (int i = 1; i < path.Count && !changed; i++)
            foreach (var zone in zones)
            {
                var a = path[i - 1] - zone.Center;
                var b = path[i] - zone.Center;
                double da = a.Length(), db = b.Length(), r = zone.Radius;
                if (!double.IsFinite(da + db + r) || da < 1 || db < 1 || r <= 0) return null;
                if (!zone.Blocks(path[i-1], path[i])) continue;
                if (zone.Enemy && (da <= r || db <= r)) return null;
                // Radial departure/arrival inside the planetary shell is
                // checked against local voxel physics by the flight controller.
                var u = a / da;
                var v = b / db;
                double cosine = Math.Clamp(Vector3D.Dot(u, v), -1, 1);
                if (!zone.Enemy && cosine > .999999999 && (da <= r || db <= r)) continue;
                double high = r + Math.Max(150, r * .009);
                double angle = Math.Acos(cosine);
                double entry = Math.Acos(Math.Min(1, high / da));
                double exit = angle - Math.Acos(Math.Min(1, high / db));
                var side = v - u * cosine;
                if (side.LengthSquared() < 1e-12)
                    side = Vector3D.Cross(u, Math.Abs(u.Y) < .9 ? Vector3D.UnitY : Vector3D.UnitX);
                side = Vector3D.Normalize(side);
                var points = new List<Vector3D>();
                if (da < high) points.Add(zone.Center + u * high);
                if (exit > entry)
                {
                    int n = Math.Max(1, (int)Math.Ceiling((exit - entry) / (1.6 * Math.Acos(r / high))));
                    for (int j = 0; j <= n; j++)
                    {
                        double t = entry + (exit - entry) * j / n;
                        var point = zone.Center + (u * Math.Cos(t) + side * Math.Sin(t)) * high;
                        if ((point - (points.Count == 0 ? path[i-1] : points[^1])).Length() > 1 &&
                            (point - path[i]).Length() > 1) points.Add(point);
                    }
                }
                if (db < high && (points.Count == 0 || (points[^1] - (zone.Center + v * high)).Length() > 1))
                    points.Add(zone.Center + v * high);
                if (points.Count == 0) return null;
                path.InsertRange(i, points);
                changed = true;
                break;
            }
            if (!changed) return path;
        }
        return null;
    }
}
