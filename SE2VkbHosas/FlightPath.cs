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

// Predict only short-term, translation-based conflicts with moving grids.
// The regular physics sweep still checks the real collision shapes, even for
// stationary contacts, unclassified grids, or targets with incomplete data.
internal readonly record struct FlightTraffic(Vector3D Center, Quaternion Inverse,
    Vector3D HalfSize, Vector3D Velocity)
{
    // During alignment and lock the ship can be stationary. Sweep relative
    // motion so a crossing grid still registers when own travel is zero.
    internal bool CrossesDock(Vector3D start, Vector3D shipVelocity, double radius)
    {
        var offset = Vector3D.Transform(start - Center, Inverse);
        var relative = Vector3D.Transform(shipVelocity - Velocity, Inverse);
        var half = HalfSize + new Vector3D(radius);
        double enter = 0, exit = 2;
        return Slab(offset.X,relative.X,half.X,ref enter,ref exit) &&
               Slab(offset.Y,relative.Y,half.Y,ref enter,ref exit) &&
               Slab(offset.Z,relative.Z,half.Z,ref enter,ref exit);
    }

    internal bool Crosses(Vector3D start, Vector3D travel, double radius,
        double speed, double acceleration, double limit, bool braking)
    {
        double length = travel.Length();
        if (length < .01) return false;
        var direction = Vector3D.Transform(travel / length, Inverse);
        var drift = Vector3D.Transform(Velocity, Inverse);
        var offset = Vector3D.Transform(start - Center, Inverse);
        var half = HalfSize + new Vector3D(radius);
        // Integrate in half-second chords, including acceleration from rest.
        // Expand each chord by the maximum deviation from its parabola.
        double along = 0;
        var previous = offset;
        const double dt = .5;
        for (int step = 1; step <= 24; step++)
        {
            double next = braking ? Math.Max(0, speed - acceleration * dt)
                : Math.Min(Math.Max(speed, limit), speed + acceleration * dt);
            double distance = (speed + next) * dt * .5;
            double elapsed = distance <= .0001 ? dt : dt * Math.Min(1, (length - along) / distance);
            along = Math.Min(length, along + distance);
            var end = offset + direction * along - drift * ((step - 1) * dt + elapsed);
            var delta = end - previous;
            double enter = 0, exit = 1;
            double pad = Math.Abs(speed - next) * dt / 8;
            if (Slab(previous.X,delta.X,half.X+pad,ref enter,ref exit) &&
                Slab(previous.Y,delta.Y,half.Y+pad,ref enter,ref exit) &&
                Slab(previous.Z,delta.Z,half.Z+pad,ref enter,ref exit)) return true;
            if (along >= length || next <= 0) break;
            previous = end;
            speed = next;
        }
        return false;
    }

    private static bool Slab(double origin,double movement,double half,ref double enter,ref double exit)
    {
        if (Math.Abs(movement)<1e-9) return Math.Abs(origin)<=half;
        double a=(-half-origin)/movement, b=(half-origin)/movement;
        enter=Math.Max(enter,Math.Min(a,b));
        exit=Math.Min(exit,Math.Max(a,b));
        return enter<=exit;
    }
}

internal static class FlightPath
{
    internal const double SpaceLookAhead = 2000;
    internal const double RockArrival = 250;

    // Intersect the finite leg with the surveyed gravity spheres. Merge
    // overlapping wells so the same part of the journey is never billed twice.
    internal static IEnumerable<(double Metres, bool Gravity)> ResourceLegs(
        Vector3D from, Vector3D to, IReadOnlyList<FlightZone> fields)
    {
        double length=(to-from).Length();
        if (length<.01 || fields.Count==0) { yield return (length,true); yield break; }
        var direction=(to-from)/length;
        var spans=new List<(double Start,double End)>();
        foreach (var field in fields)
        {
            var relative=field.Center-from;
            var projection=Vector3D.Dot(direction,relative);
            var squared=field.Radius*field.Radius-(relative-direction*projection).LengthSquared();
            if (squared<=0) continue;
            var half=Math.Sqrt(squared);
            var start=Math.Max(0,projection-half);
            var end=Math.Min(length,projection+half);
            if (end>start) spans.Add((start,end));
        }
        double cursor=0;
        spans.Sort();
        for (int i=0;i<spans.Count;i++)
        {
            var (start,end)=spans[i];
            while (i+1<spans.Count && spans[i+1].Start<=end)
                end=Math.Max(end,spans[++i].End);
            if (cursor<start) yield return (start-cursor,false);
            yield return (end-start,true);
            cursor=end;
        }
        if (cursor<length) yield return (length-cursor,false);
    }

    // Use the same hull and side margin for the catalog and the physics sweep.
    // The extra two kilometres are along the direction of travel only.
    internal static FlightZone Rock(Vector3D center, double radius, double clearance) =>
        new(center, radius + clearance, false);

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

    internal static FlightPlan.Envelope Envelope(Vector3D center, Vector3D course, Vector3D gravity,
        double peak, double accel, IReadOnlyList<FlightZone> fields, double margin)
    {
        var g = gravity.Length();
        double worst = (accel-Math.Max(g,peak))*.5;
        var conservative = new FlightPlan.Envelope(worst,worst,0);
        if (fields.Count==0 || course.LengthSquared()<.99) return conservative;
        double boundary = double.PositiveInfinity;
        int count=0;
        double near = accel*.5;
        foreach (var field in fields)
        {
            var inward = field.Center-center;
            double r = inward.Length();
            double along = Vector3D.Dot(course,inward);
            if (r <= field.Radius)
            {
                // Only credit direction for a single verified radial field.
                if (++count>1 || r < 1 || g<=.01 || Vector3D.Dot(gravity,inward)<.999*g*r)
                    return conservative;
                near = FlightPlan.TrackBrake(accel, Math.Max(g,peak), Math.Min(1,along/r+.05));
                continue;
            }
            if (along <= 0) continue;
            double padded = field.Radius + margin;
            double chord = padded*padded - (r*r-along*along);
            if (chord >= 0) boundary = Math.Min(boundary,Math.Max(0,along-Math.Sqrt(chord)));
        }
        if (g>.01 && count==0) return conservative;
        return new(near,worst,boundary);
    }

    internal static bool Reached(Vector3D checkpoint, Vector3D now, Vector3D? previous, double passSpeed = 0)
    {
        if (previous is not { } from) return (now-checkpoint).LengthSquared()<64;
        double missSquared=(FlightZone.Closest(from,now,checkpoint)-checkpoint).LengthSquared();
        if (missSquared<64) return true;
        // A verified fly-through can cross the checkpoint plane off centre.
        // Only advance after closest approach, then force a new corridor scan.
        var step=now-from;
        return passSpeed>8 && missSquared<Math.Pow(Math.Min(passSpeed,200),2) &&
            Vector3D.Dot(checkpoint-from,step)>0 && Vector3D.Dot(checkpoint-now,step)<=0;
    }

    // Increment the requested velocity direction on the unit sphere. Asking
    // for the full outgoing vector immediately brakes against the incoming one.
    internal static Vector3D CruiseTurn(Vector3D track, Vector3D heading, double speed, double lateral)
    {
        var dot = Math.Clamp(Vector3D.Dot(track,heading),-1,1);
        var side = heading - track*dot;
        if (dot<-.95 || side.LengthSquared()<1e-10) return heading;
        double angle = Math.Min(Math.Acos(dot), .5*lateral/Math.Max(1,speed));
        return track*Math.Cos(angle)+Vector3D.Normalize(side)*Math.Sin(angle);
    }

    internal static IEnumerable<Vector3D> HoverOffsets(Vector3D up, double radius)
    {
        var east = Vector3D.Normalize(Vector3D.Cross(up,Math.Abs(up.Y)<.9 ? Vector3D.UnitY : Vector3D.UnitX));
        var north = Vector3D.Cross(up,east);
        double step = Math.Max(120,1.6*radius);
        for (int i=0;i<8;i++)
            yield return (east*Math.Cos(i*Math.PI/4)+north*Math.Sin(i*Math.PI/4))*step;
        yield return up*step;
        yield return up*(2*step);
    }

    // Look ahead through the next second of acceleration. A long emergency
    // stopping sweep (e.g. a 1 g destination) is never a distance to fly sideways.
    internal static double Preview(double speed, double cruise, double brake, double acceleration) =>
        Math.Max(80, FlightPlan.StopSweep(Math.Max(speed,Math.Min(cruise,speed+acceleration)),brake) + cruise);

    internal static Vector3D? ClearanceExit(Vector3D goal,Vector3D up,double margin,Func<Vector3D,bool> clear)
    {
        // Prefer a short outward translation. Do not treat the departure
        // grid as invisible, even if the initial buffer overlaps it.
        var directions=new[]{goal,up,-goal}.Concat(Bypass(goal,up,default).Skip(12)).ToArray();
        foreach(double range in new[]{margin+15,2*margin+30})
            foreach(var d in directions)
                if(clear(d*range)) return d*range;
        return null;
    }

    internal static IEnumerable<Vector3D> Bypass(Vector3D direction, Vector3D vertical, Vector3D last)
    {
        var side = Vector3D.Cross(direction, vertical);
        if (side.LengthSquared() < .01)
            side = Vector3D.Cross(direction, Math.Abs(direction.X) < .9 ? Vector3D.UnitX : Vector3D.UnitZ);
        side = Vector3D.Normalize(side);
        var up = Vector3D.Normalize(Vector3D.Cross(side,direction));
        if (Vector3D.Dot(last,side)<0) side = -side;
        if (Vector3D.Dot(last,up)<0) up = -up;
        foreach (double degrees in new[]{ 2d, 6, 15, 30, 50, 70, 90, 120, 150 })
        {
            double angle = degrees * Math.PI / 180;
            var forward = direction * Math.Cos(angle);
            double s = Math.Sin(angle);
            yield return forward + side*s;
            yield return forward - side*s;
            yield return forward + up*s;
            yield return forward - up*s;
            if (degrees is 15 or 50 or 90)
            {
                double diagonal = s / Math.Sqrt(2);
                yield return forward + (side+up)*diagonal;
                yield return forward + (side-up)*diagonal;
                yield return forward - (side+up)*diagonal;
                yield return forward - (side-up)*diagonal;
            }
        }
        yield return -direction;
    }

    // Search the sky around the intended track, including sideways and
    // retreat headings. Pick a side using the whole group, not just the
    // closest rock. Keep the previous side when routes are nearly equal.
    private static Vector3D ClusterCourse(Vector3D start, Vector3D forward, Vector3D up,
        Vector3D previous, double survey, double pad, IReadOnlyCollection<FlightZone> rocks,
        Func<Vector3D,bool> clear, double test)
    {
        var side = previous - forward * Vector3D.Dot(previous, forward);
        if (side.LengthSquared() < .0001) side = Vector3D.Cross(forward, up);
        if (side.LengthSquared() < .0001)
            side = Vector3D.Cross(forward, Math.Abs(forward.X) < .9 ? Vector3D.UnitX : Vector3D.UnitZ);
        side = Vector3D.Normalize(side);
        var other = Vector3D.Cross(forward, side);

        // For a finite ray the first collision is at the tangent or at
        // its endpoint. Precompute that dot-product limit once per rock.
        // Inside a buffer, only consider non-inward motion.
        var cones = new List<(Vector3D Offset, double Limit)>();
        foreach (var zone in rocks)
        {
            var offset = zone.Center - start;
            double radius = zone.Radius + pad;
            if (offset.LengthSquared() > (survey+radius)*(survey+radius)) continue;
            double tangent2 = Math.Max(0, offset.LengthSquared() - radius*radius);
            double limit = tangent2 <= survey*survey ? Math.Sqrt(tangent2) : (tangent2 + survey*survey)/(2*survey);
            cones.Add((offset,limit));
        }
        var choices = new List<(Vector3D Heading,double Score)>(24);
        for (int i=0; i<24; i++)
        {
            double azimuth = i*Math.PI/12;
            var across = side*Math.Cos(azimuth) + other*Math.Sin(azimuth);
            for (int step=1; step<=60; step++)
            {
                double angle = step*Math.PI/60;
                var heading = step == 60 ? -forward : forward*Math.Cos(angle) + across*Math.Sin(angle);
                bool safe = true;
                foreach (var cone in cones)
                    if (Vector3D.Dot(heading,cone.Offset) > cone.Limit + 1e-7)
                    { safe = false; break; }
                if (!safe) continue;
                if (step < 60 || i == 0)
                    choices.Add((heading,angle - .32*Vector3D.Dot(heading,previous)));
                break;
            }
        }
        // Only the best candidates need full game physics casts. The
        // corridor checks still cover wells, enemies, grids and other voxels.
        foreach (var choice in choices.OrderBy(c=>c.Score).Take(6))
            if (clear(choice.Heading*test)) return choice.Heading;
        return Vector3D.Zero;
    }

    // A station can be closer to the marker than the requested hull clearance.
    // Pick a fixed point with a view of the marker. The ordinary planner still
    // has to verify the whole route to that point, including intervening grids.
    internal static Vector3D? GridView(Vector3D center, Vector3D gps, double radius, double range,
        Vector3D? previous, Func<Vector3D, bool> visible, Func<Vector3D,bool> reachable)
    {
        // A newly loaded grid can block a previously clear leg. Keep the
        // old viewpoint for a dogleg only if no direct alternative is safe.
        Vector3D? fallback=null;
        if (previous is { } point && (point-gps).Length() <= 2*radius+2*FlightPlan.ArrivalBuffer &&
            Approach(point)) return point;
        var outward = Vector3D.Normalize(center-gps);
        double distance = Math.Max(radius+FlightPlan.ArrivalBuffer, (gps-center).Length()-range);
        bool Approach(Vector3D point)
        {
            if (!visible(point)) return false;
            fallback ??= point;
            return reachable(point);
        }
        var direct = gps + outward*distance;
        if (Approach(direct)) return direct;
        // The first sweep can end just inside the grid on an oblique face.
        // Test a backed-off position, then a bounded set of viewing angles.
        distance = Math.Min(2*radius+2*FlightPlan.ArrivalBuffer,distance+FlightPlan.ArrivalBuffer);
        var far = gps + outward*distance;
        if (Approach(far)) return far;
        foreach (var angle in Bypass(outward,Vector3D.UnitY,Vector3D.Zero))
        {
            if (Vector3D.Dot(angle,outward)>.97) continue;
            var candidate = gps + angle*distance;
            if (Approach(candidate)) return candidate;
        }
        // No single clear segment. Aim for the first viable viewpoint and
        // let NextCourse test a dogleg rather than steering through a grid.
        return fallback;
    }

    internal readonly record struct Course(Vector3D? Waypoint, double Probe, FlightZone Rock, string? Failure);

    internal static Course NextCourse(Vector3D center, Vector3D target, Vector3D? waypoint,
        double preview, double stop, double speed, Vector3D vertical,
        bool finalApproach, IReadOnlyCollection<FlightZone> rocks, Func<Vector3D,bool> clear, double lastProbe = 0,
        Func<Vector3D,bool>? extraClearance = null)
    {
        double remaining = (target-center).Length();
        if (remaining < 3) return default;
        var direction = (target-center)/remaining;
        var previous = (waypoint ?? center)-center;
        if (previous.LengthSquared() > 1) previous = Vector3D.Normalize(previous);
        // Find loaded rocks before the ship is committed to braking. A slower
        // ship must still see past the obstruction while making the turn.
        // A slower ship sees a shorter stopping corridor. Keep the original
        // sight line through a bypass, or the same grid repeatedly disappears
        // and reappears as the throttle cycles. Recheck it on every scan.
        double probe = Math.Min(remaining, waypoint.HasValue ? Math.Max(preview, lastProbe) : preview);
        double survey = Math.Min(remaining, Math.Max(probe,12000));
        var end = center+direction*survey;
        var blocker = rocks.Where(w => !WellClear(w,center,end))
            .OrderBy(w => (w.Center-center).Length()-w.Radius).FirstOrDefault();
        bool rock = blocker.Radius>0;
        if (!rock && clear(direction*probe)) return new(null,probe,default,null);
        // A station or surface can be identified kilometres before arrival.
        // Keep probing the direct route every scan and allow the same verified
        // bypasses all the way to its protected stand-off point.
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
        double test=Math.Max(probe,Math.Min(remaining,Math.Max(stop+100,4000)));
        if (rock && rocks.Any(w => w != blocker &&
            (w.Center-blocker.Center).LengthSquared() <= Math.Pow(w.Radius+blocker.Radius+2*pad,2)))
        {
            var around = ClusterCourse(center,direction,vertical,previous,survey,pad,rocks,clear,test);
            if (around.LengthSquared() > .99) return new(center+around*steer,probe,blocker,null);
        }
        if (!rock || !clear(course*test))
        {
            // Prefer a stable line with room to turn. Revalidate the original
            // hull-sized corridor on every scan and fall back for narrow exits.
            var options=Bypass(course,vertical,previous);
            if (!rock && extraClearance!=null)
            {
                bool Room(Vector3D d) => clear(d*test) && extraClearance(d*test);
                var wide = previous.LengthSquared()>.99 && Vector3D.Dot(previous,direction)>.4 &&
                    Room(previous) ? previous : options.Take(36).FirstOrDefault(Room);
                if (wide.LengthSquared()>.99) return new(center+wide*steer,probe,blocker,null);
            }
            course=options.FirstOrDefault(d=>clear(d*test));
            if (course.LengthSquared()<.99) return new(null,probe,blocker,
                finalApproach ? "No clear route to approach point" : "No clear route around exclusion zones");
        }
        return new(center+course*steer,probe,blocker,null);
    }

    // The destination well is reachable. Transit through another well needs verified lift.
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
