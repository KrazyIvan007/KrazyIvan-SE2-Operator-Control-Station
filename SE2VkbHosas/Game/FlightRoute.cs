using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private sealed record Contact(FlightZone Zone, Vector3D Velocity, long Seen);
    private readonly Dictionary<int, Contact> contacts = new();
    private readonly List<FlightTraffic> traffic = new();
    private readonly Queue<Vector3D> legs = new();
    private readonly List<FlightZone> transitWells = new();
    private Vector3D? exitWell;
    private FlightZone[] surveyedFields = [];
    private bool sourcesMissing;
    private Vector3D? checkpointSample;
    private bool flyThrough, clearTurn;
    private string routeType = "";
    private Vector3D peakGravity;
    private double distanceToGravity;
    private long nextWarning;
    private bool routeKnown;
    private RadarRetry gravityRetry;
    private string gravityProblem = "";
    private double plannedMetres;

    private RadarRetry radarRetry;
    private readonly Dictionary<int,Contact> radarContacts = new();
    private readonly List<FlightTraffic> radarTraffic = new();

    // A null result means the survey exceeded its frame budget. Publish only
    // full passes so a failed attempt cannot consume a new hostile alert.
    private bool? ObserveEnemies(CubeBlockComponent seat, Vector3D center, double hull, long now, int budgetMs)
    {
        if (Sessions.Client is not { } client || simulationGrid == null ||
            AppDomain.CurrentDomain.GetData("KrazyIvan.SE2OCS.FlightSensors.1") is not
                ValueTuple<Func<Entity, string>, Action<CubeGridComponent, CubeBlockComponent, Action<CubeGridComponent>>> sensors)
            throw new InvalidOperationException("OCS flight sensors unavailable.");
        var (relation, broadcasts) = sensors;
        var own = seat.Grid.GetAllGridsInShip().ToHashSet();
        own.Add(seat.Grid.Entity);
        radarContacts.Clear();
        radarTraffic.Clear();
        bool added = false;
        void Observe(CubeGridComponent grid)
        {
            var entity = grid.Entity;
            int id = GridHelper.GetGridId(grid.Data);
            if (radarContacts.ContainsKey(id) || relation(entity) != "Hostile") return;
            var pose = grid.Data.GetWorldTransform();
            var position = pose.Position;
            double radius = 0;
            if (grid.Data.TryGet<BoundingBoxData>(out var bounds))
            {
                position = WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, pose);
                radius = ((Vector3D)bounds.BoundingBox.Max - (Vector3D)bounds.BoundingBox.Min).Length() * .5;
            }
            var velocity = grid.Data.TryGet<RigidBodyData>(out var rb) ? new Vector3D(rb.LinearVelocity) : Vector3D.Zero;
            if (!double.IsFinite(position.LengthSquared() + velocity.LengthSquared() + radius))
                throw new InvalidOperationException("Invalid hostile track.");
            added |= !contacts.ContainsKey(id);
            radarContacts[id] = new(new(position, FlightZone.Exclusion + radius + hull + 100, true), velocity, now);
        }

        // Only the same client-visible 20 km radar envelope and mutually
        // receivable radio broadcasts. No search for hidden server grids.
        var started = Stopwatch.GetTimestamp();
        foreach (var item in client.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > budgetMs) return null;
            if (own.Contains(item) || (item.Data.GetWorldTransform().Position - center).LengthSquared() > FlightScanPlan.GridRange * FlightScanPlan.GridRange) continue;
            if (item.TryGet<CubeGridComponent>() is not { } grid) continue;
            Observe(grid);
            if (grid.Data.TryGet<RigidBodyData>(out var body) &&
                body.LinearVelocity.LengthSquared() > .01 && grid.Data.TryGet<BoundingBoxData>(out var box))
            {
                var pose = grid.Data.GetWorldTransform();
                var middle = WorldTransform.Transform((Vector3D)box.BoundingBox.Center,pose);
                var half = ((Vector3D)box.BoundingBox.Max - (Vector3D)box.BoundingBox.Min) * .5;
                var motion = new Vector3D(body.LinearVelocity);
                if (!double.IsFinite(middle.LengthSquared()+half.LengthSquared()+motion.LengthSquared()))
                    throw new InvalidOperationException("Invalid moving grid track.");
                radarTraffic.Add(new(middle,Quaternion.Inverse(pose.Orientation),half,motion));
            }
        }
        broadcasts(simulationGrid, seat, Observe);
        foreach (var (id, track) in radarContacts) contacts[id] = track;
        traffic.Clear();
        traffic.AddRange(radarTraffic);
        foreach (var id in contacts.Where(k => now - k.Value.Seen > 15000).Select(k => k.Key).ToArray())
            contacts.Remove(id);
        if (added && Flying && now >= nextWarning)
        {
            Play(flight?.Hostile, flight?.Sounds?.Hostile);
            nextWarning = now + 5000;
        }
        return added;
    }

    private bool EnemyClear(Vector3D start, Vector3D end, double seconds = 0)
    {
        foreach (var track in contacts.Values)
        {
            // Relative motion prevents a fast closing track crossing the
            // braking corridor between successive checks.
            if (track.Zone.Blocks(start, end) ||
                track.Zone.Blocks(start, end - track.Velocity * seconds)) return false;
        }
        return true;
    }

    private bool PlanRoute(Vector3D start, Vector3D gps, double hull, double accel)
    {
        legs.Clear();
        transitWells.Clear();
        checkpointSample = null;
        flyThrough = clearTurn = false;
        sourcesMissing = false;
        exitWell = null;
        waypoint = null;
        surface = null;
        gridApproach = null;
        var zones = contacts.Values.Select(c => c.Zone with { Radius = c.Zone.Radius + c.Velocity.Length() * 2 }).ToList();
        if (Sessions.Client is not { } client) return false;
        foreach (var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
        {
            if (entity.TryGet<VoxelPlanetComponent>() is not { } planet) continue;
            double altitude = Math.Clamp(preferences.AutopilotSurfaceClearance, 25, 500) + hull + 500;
            zones.Add(new(planet.Data.GetWorldTransform().Position, planet.Radius + altitude, false));
        }
        var sources = GravitySources();
        if (sources.Count == 0) { sourcesMissing=true; return false; }
        bool destinationInWell = false;
        foreach (var source in sources)
        {
            var well = FlightPath.ProtectWell(source.Center, source.Radius, gps,
                hull + Math.Clamp(preferences.AutopilotSpaceClearance, 50, 2000));
            if (well is not { } avoid) { destinationInWell = true; continue; }
            // Keep the normal escape leg when departing a well. Permit a
            // fly-through only on a checked chord that clears the terrain shell.
            var closest = FlightZone.Closest(start, gps, source.Center);
            if (avoid.Blocks(start,start) || !avoid.Blocks(start,gps) ||
                zones.Any(z => !z.Enemy && z.Blocks(start,gps)) ||
                GravityAt(sources,closest) is not { } peak || !FlightPlan.CanSustain(accel,peak.Length()))
                transitWells.Add(avoid);
        }
        var path = FlightPath.PlotGps(start, gps, zones, transitWells, out exitWell);
        if (path == null) return false;
        routeType = (exitWell.HasValue, destinationInWell) switch
        {
            (true, true) => "Exit gravity → destination well",
            (true, false) => "Exit gravity → space",
            (false, true) => "Destination in gravity",
            _ => "Space transit"
        };
        foreach (var p in path.Skip(1).SkipLast(1)) legs.Enqueue(p);
        return true;
    }

    private string DescribeRoute() =>
        $"{routeType} · {plannedMetres / 1000:N2} km · {legs.Count+1} {(legs.Count == 0 ? "leg" : "legs")}";

    private double RouteLength(Vector3D start, Vector3D end)
    {
        double length = 0;
        foreach (var p in legs) { length += (p - start).Length(); start = p; }
        return length + (end - start).Length();
    }

    private void SurveyGravity(Vector3D start, Vector3D gps, Vector3D current)
    {
        peakGravity = current;
        arrivalGravity = null;
        routeKnown = false;
        gravityProblem = "No confirmed ship gravity sources";
        var sources = GravitySources();
        if (sources.Count == 0) return;
        distanceToGravity = sources.Min(source => (source.Center-start).Length() - source.Radius);
        var origin = GravityAt(sources, start);
        // A missing well or a disabled/artificial source can otherwise give
        // a convincing but wrong zero-g estimate for an entire journey.
        if (origin == null || (origin.Value - current).Length() > Math.Max(.5, current.Length() * .1))
        {
            gravityProblem=$"Ship gravity mismatch · predicted {origin?.Length():F2} vs actual {current.Length():F2} m/s²";
            return;
        }
        arrivalGravity = GravityAt(sources, gps);
        if (arrivalGravity == null) { gravityProblem="Destination gravity unresolved"; return; }
        if (arrivalGravity.Value.Length() > peakGravity.Length()) peakGravity = arrivalGravity.Value;
        var began = Stopwatch.GetTimestamp();
        foreach (var end in legs.Append(gps))
        {
            // Include closest approach to each gravity source. Uniformly
            // spaced samples alone miss a small well on a long space leg.
            foreach (var p in sources.Select(s => FlightZone.Closest(start, end, s.Center))
                .Append((start + end) * .5).Append(end))
            {
                if (Stopwatch.GetElapsedTime(began).TotalMilliseconds > 12)
                { gravityProblem="Gravity scan delayed"; return; }
                if (GravityAt(sources, p) is not { } reading)
                { gravityProblem="Gravity sample unavailable"; return; }
                if (reading.LengthSquared() > peakGravity.LengthSquared()) peakGravity = reading;
            }
            start = end;
        }
        surveyedFields = sources.Select(s => new FlightZone(s.Center,s.Radius,false)).ToArray();
        gravityProblem="";
        routeKnown = true;
    }
}
