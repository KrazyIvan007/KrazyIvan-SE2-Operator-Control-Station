using System.Diagnostics;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record GroundTarget(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id = null);
internal sealed record GroundRadarReport(double? Altitude, int Size, double Range, double?[] Heights,
    GroundTarget[] Contacts, double ShipX = 0, double ShipY = 0, double Heading = 0, double Pitch = 0,
    double Roll = 0, double GroundElevation = 0, long PatchId = 0, GroundStaticShape[]? StaticGrids = null);

internal sealed class GroundRadarTelemetry
{
    private const int Size = 15;
    private const double BaseRange = 825;
    private VoxelPlanetComponent? planet;
    private Vector3D center, right, forward, up;
    private double?[] heights = [];
    private int sample;
    private double elevationCenter;
    private double range;
    private long patchId;
    private TerrainPatch? previous;
    private readonly GroundOpeningScan openings = new();
    private readonly GroundStaticGrids staticGrids = new();
    private bool openingScanSeeded;
    private sealed record TerrainPatch(Vector3D Center, Vector3D Right, Vector3D Forward, double Elevation, double Range,
        double?[] Heights, long Id);

    internal void Reset()
    {
        planet = null;
        heights = [];
        previous = null;
        openings.Reset();
        staticGrids.Reset();
        openingScanSeeded = false;
    }

    internal GroundRadarReport Capture(Vector3D position, Vector3D nose, Vector3D wing, double altitudeLimit,
        IEnumerable<(RadarContact Contact, Vector3D Position, string? Id)> contacts, int ownGridId)
    {
        var client = Sessions.Client;
        VoxelPlanetComponent? nearest = null;
        double distanceToRadius = double.PositiveInfinity;
        if (client != null)
            foreach (var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
            {
                if (entity.TryGet<VoxelPlanetComponent>() is not { } candidate) continue;
                double distance = (position - candidate.Data.GetWorldTransform().Position).Length();
                double estimate = Math.Abs(distance - candidate.Radius);
                if (distance > candidate.MaxAltimeterRadius + altitudeLimit || estimate >= distanceToRadius) continue;
                nearest = candidate;
                distanceToRadius = estimate;
            }
        if (nearest == null) return Empty();

        var transform = nearest.Data.GetWorldTransform();
        Vector3D radial = position - transform.Position;
        if (radial.LengthSquared() < 1) return Empty();
        Vector3D localUp = Vector3D.Normalize(radial);
        Vector3D? QuerySurface(Vector3D point, int lod)
        {
            var local = (Vector3)Vector3D.Transform(point - transform.Position, Quaternion.Inverse(transform.Orientation));
            return nearest.QuerySurfacePosition(local, out Vector3 terrain, lod: lod, pinned: false)
                ? transform.Position + Vector3D.Transform(new Vector3D(terrain), transform.Orientation) : null;
        }
        Vector3D? Surface(Vector3D point) => QuerySurface(point, 1);
        Vector3D? DetailedSurface(Vector3D point) => QuerySurface(point, 0);
        if (Surface(position) is not { } subpoint) return Empty();
        double altitude = Vector3D.Dot(position - subpoint, localUp);
        if (!double.IsFinite(altitude) || altitude < -5 || altitude > altitudeLimit) return Empty();
        double requestedRange = BaseRange * Math.Sqrt(Math.Clamp(altitudeLimit / 1000, .5, 10));
        Vector3D ahead = nose - localUp * Vector3D.Dot(nose, localUp);
        if (ahead.LengthSquared() < .001)
        {
            var axis = Math.Abs(localUp.Y) < .9 ? Vector3D.UnitY : Vector3D.UnitX;
            ahead = Vector3D.Cross(localUp, axis);
        }
        ahead = Vector3D.Normalize(ahead);
        if (planet != nearest || range != requestedRange ||
            (sample >= heights.Length && (center - subpoint).LengthSquared() > .24 * .24 * range * range))
        {
            previous = planet == nearest
                ? previous ?? (sample >= heights.Length
                    ? new(center, right, forward, elevationCenter, range, heights, patchId) : null)
                : null;
            var baseline = previous?.Forward ?? ahead;
            baseline -= localUp * Vector3D.Dot(baseline, localUp);
            planet = nearest;
            center = subpoint;
            up = localUp;
            forward = baseline.LengthSquared() > .001 ? Vector3D.Normalize(baseline) : ahead;
            right = Vector3D.Normalize(Vector3D.Cross(forward, up));
            elevationCenter = (subpoint - transform.Position).Length();
            range = requestedRange;
            heights = new double?[Size * Size];
            openings.Reset();
            openingScanSeeded = false;
            patchId++;
            sample = 0;
            heights[(Size * Size) / 2] = 0;
        }
        long started = Stopwatch.GetTimestamp();
        int quota = Math.Min(sample + 18, heights.Length);
        while (sample < quota && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 3)
        {
            int index = sample++;
            if (index == (Size * Size) / 2) continue;
            double x = (2d * (index % Size) / (Size - 1) - 1) * range;
            double y = (1 - 2d * (index / Size) / (Size - 1)) * range;
            if (Surface(center + right * x + forward * y) is { } terrain)
            {
                double elevation = (terrain - transform.Position).Length() - elevationCenter;
                if (double.IsFinite(elevation)) heights[index] = elevation;
            }
        }
        if (sample >= heights.Length)
        {
            previous = null;
            if (!openingScanSeeded)
            {
                openings.Seed(heights, Size, range, center, right, forward);
                openingScanSeeded = true;
            }
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 2)
                openings.Advance(nearest, up, DetailedSurface, subpoint, right, forward);
        }
        var display = previous ?? new(center, right, forward, elevationCenter, range, heights, patchId);
        GroundStaticPoint Project(Vector3D world)
        {
            var offset = world - display.Center;
            return new(Vector3D.Dot(offset, display.Right) / display.Range,
                Vector3D.Dot(offset, display.Forward) / display.Range,
                (world - transform.Position).Length() - display.Elevation);
        }
        var structures = staticGrids.Capture(position, display.Center, display.Range, ownGridId, Project);
        var targets = new List<GroundTarget>();
        foreach (var (contact, world, id) in contacts)
        {
            if (contact.Kind is not ("Ore" or "GPS") && contact.Static != true) continue;
            var offset = world - display.Center;
            double x = Vector3D.Dot(offset, display.Right) / display.Range;
            double y = Vector3D.Dot(offset, display.Forward) / display.Range;
            if (Math.Abs(x) > 1 || Math.Abs(y) > 1) continue;
            int column = (int)Math.Round((x + 1) * (Size - 1) / 2);
            int row = (int)Math.Round((1 - y) * (Size - 1) / 2);
            if (display.Heights[row * Size + column] is not { } ground) continue;
            double height = (world - transform.Position).Length() - display.Elevation;
            if (contact.Kind != "Ore" && Math.Abs(height - ground) > 150) continue;
            targets.Add(new(x, y, ground, contact.Kind, contact.Relation, contact.Name, id));
        }
        foreach (var point in openings.Openings)
        {
            var offset = point - display.Center;
            double x = Vector3D.Dot(offset, display.Right) / display.Range;
            double y = Vector3D.Dot(offset, display.Forward) / display.Range;
            if (Math.Abs(x) > 1 || Math.Abs(y) > 1) continue;
            targets.Add(new(x, y,
                (point - transform.Position).Length() - display.Elevation, "TerrainOpening", "", "Possible cave / tunnel"));
        }
        var ship = subpoint - display.Center;
        double heading = Math.Atan2(Vector3D.Dot(ahead, display.Right), Vector3D.Dot(ahead, display.Forward));
        double pitch = Math.Asin(Math.Clamp(Vector3D.Dot(nose, localUp), -1, 1));
        double roll = Math.Asin(Math.Clamp(Vector3D.Dot(wing, localUp), -1, 1));
        return new(Math.Max(0, altitude), Size, display.Range, (double?[])display.Heights.Clone(), targets.ToArray(),
            Vector3D.Dot(ship, display.Right) / display.Range, Vector3D.Dot(ship, display.Forward) / display.Range,
            heading, pitch, roll, (subpoint - transform.Position).Length() - display.Elevation, display.Id, structures);
    }

    private GroundRadarReport Empty()
    {
        Reset();
        return new(null, 0, BaseRange, [], []);
    }
}
