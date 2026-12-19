using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.SafeZones;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record GroundTarget(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id = null);
internal sealed record GroundRadarReport(double? Altitude, int Size, double Range, double?[] Heights,
    GroundTarget[] Contacts, double ShipX = 0, double ShipY = 0, double Heading = 0, double Pitch = 0,
    double Roll = 0, double GroundElevation = 0, long PatchId = 0, GroundStaticShape[]? StaticGrids = null,
    GroundDockingReport? Docking = null, GroundStaticPoint[][]? SpaceVoxels = null, bool InSafeZone = false,
    GroundFlight? Flight = null, GroundRock[]? Asteroids = null);

internal sealed record GroundFlight(double PitchDegrees, double? BankDegrees, double? Speed, double? Altitude)
{
    // Seat-local axes are right, up and backward. Positive bank means right wing down.
    internal static GroundFlight? FromGravity(double x, double y, double z, double? speed, double? altitude)
    {
        double horizontal = Math.Sqrt(x * x + y * y);
        double strength = Math.Sqrt(horizontal * horizontal + z * z);
        if (!double.IsFinite(strength) || strength < .01) return null;
        const double degrees = 180 / Math.PI;
        return new(Math.Atan2(z, horizontal) * degrees,
            horizontal < strength * .0001 ? null : Math.Atan2(x, -y) * degrees,
            speed is { } s && double.IsFinite(s) && s >= 0 ? s : null,
            altitude is { } a && double.IsFinite(a) && a >= 0 ? a : null);
    }
}
internal sealed record GroundDockingReport(int Range, GroundStaticShape[] Grids,
    GroundStaticPoint[][] ShipParts, GroundStaticPoint[] ShipBounds, GroundStaticPoint? ShipConnector,
    GroundStaticPoint? TargetConnector, bool Automatic = true, GroundStaticPoint[][]? Voxels = null);

internal sealed class GroundRadarTelemetry
{
    private const int Size = 15;
    private const double BaseRange = 825;
    private VoxelPlanetComponent? planet;
    private Vector3D center, right, forward, up;
    private double?[] heights = [];
    private int sample;
    private long nextOpeningScan;
    private double elevationCenter;
    private double range;
    private long patchId;
    private TerrainPatch? previous;
    private readonly GroundOpeningScan openings = new();
    private readonly GroundStaticGrids staticGrids = new();
    private readonly GroundStaticGrids spaceGrids = new();
    private readonly GroundStaticGrids dockingGrids = new();
    private readonly AsteroidMap asteroids = new();
    private readonly GroundVoxelScan spaceVoxels = new();
    private readonly GroundVoxelScan dockingVoxels = new();
    private CubeGridComponent? dockingShip;
    private long nextShipScan;
    private (Vector3D Min, Vector3D Max)[] shipBlocks = [];
    private readonly List<(Vector3D Min, Vector3D Max)> pendingShipBlocks = [];
    private Vector3D[][] shipFaces = [];
    private readonly List<Vector3D[]> pendingShipFaces = [];
    private int shipScanIndex;
    private int shipScanCount = -1;
    private bool openingScanSeeded;
    private sealed record TerrainPatch(Vector3D Center, Vector3D Right, Vector3D Forward, double Elevation, double Range,
        double?[] Heights, long Id);

    internal void Reset()
    {
        ResetTerrain();
        dockingGrids.Reset();
        spaceGrids.Reset();
        spaceVoxels.Reset();
        asteroids.Reset();
        dockingVoxels.Reset();
        dockingShip = null;
        shipBlocks = [];
        pendingShipBlocks.Clear();
        shipFaces = [];
        pendingShipFaces.Clear();
        shipScanIndex = 0;
        shipScanCount = -1;
        nextShipScan = 0;
    }

    private void ResetTerrain()
    {
        planet = null;
        heights = [];
        previous = null;
        openings.Reset();
        staticGrids.Reset();
        openingScanSeeded = false;
        nextOpeningScan = 0;
    }

    internal GroundRadarReport Capture(Vector3D position, Quaternion attitude, Vector3D nose, Vector3D wing, double altitudeLimit,
        IEnumerable<(RadarContact Contact, Vector3D Position, string? Id)> contacts, int ownGridId, double scanFraction)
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
        if (nearest == null) return CaptureSpace(position, attitude, altitudeLimit, ownGridId, scanFraction, contacts);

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
        if (Surface(position) is not { } subpoint) return CaptureSpace(position, attitude, altitudeLimit, ownGridId, scanFraction, contacts);
        double altitude = Vector3D.Dot(position - subpoint, localUp);
        if (!double.IsFinite(altitude) || altitude < -5 || altitude > altitudeLimit)
            return CaptureSpace(position, attitude, altitudeLimit, ownGridId, scanFraction, contacts);
        if (planet == null) { spaceVoxels.Reset(); asteroids.Reset(); }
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
        int quota = Math.Min(sample + (int)Math.Ceiling(18 * scanFraction), heights.Length);
        while (sample < quota && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 3 * scanFraction)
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
            long now = Environment.TickCount64;
            if (now >= nextOpeningScan && Stopwatch.GetElapsedTime(started).TotalMilliseconds < 2 * scanFraction)
            {
                nextOpeningScan = now + 100;
                openings.Advance(nearest, up, DetailedSurface, subpoint, right, forward);
            }
        }
        var display = previous ?? new(center, right, forward, elevationCenter, range, heights, patchId);
        GroundStaticPoint Project(Vector3D world)
        {
            var offset = world - display.Center;
            return new(Vector3D.Dot(offset, display.Right) / display.Range,
                Vector3D.Dot(offset, display.Forward) / display.Range,
                (world - transform.Position).Length() - display.Elevation);
        }
        var structures = staticGrids.Capture(position, display.Center, display.Range, ownGridId, Project, 0);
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
        if (planet != null) ResetTerrain();
        return new(null, 0, BaseRange, [], []);
    }

    private GroundRadarReport CaptureSpace(Vector3D position, Quaternion attitude, double range, int ownGridId, double scanFraction,
        IEnumerable<(RadarContact Contact, Vector3D Position, string? Id)> contacts)
    {
        var inverse = Quaternion.Inverse(attitude);
        GroundStaticPoint Project(Vector3D world)
        {
            var local = Vector3D.Transform(world - position, inverse);
            return new(local.X / range, -local.Z / range, local.Y);
        }
        var ore = new List<GroundTarget>();
        var rocks = asteroids.Capture(position, range, Project, ore);
        // Retain physics coverage on builds or areas without readable storage.
        var voxels = rocks.Length==0 ? spaceVoxels.Capture(position, attitude, range, Project, scanFraction) : [];
        if (voxels.Length>0 && GroundRock.FromHits(voxels) is { } partial)
        {
            var nearest=voxels.Where(face=>face.Length==3).SelectMany(face=>face)
                .Select(p=>new Vector3D(p.X*range,p.Elevation,-p.Y*range)).MinBy(v=>v.LengthSquared());
            var anchor=position+Vector3D.Transform(nearest,attitude);
            rocks=[partial with { Marker=new(anchor.X,anchor.Y,anchor.Z) }];
            voxels=voxels.Where(face=>face.Length==1).ToArray();
        }
        foreach (var (contact, world, id) in contacts)
        {
            if (contact.Kind != "Ore" || !double.IsFinite(world.LengthSquared()) ||
                (world-position).LengthSquared()>range*range) continue;
            var v=Project(world);
            ore.Add(new(v.X,v.Y,v.Elevation,"Ore",contact.Relation,contact.Name,id));
        }
        var stations = spaceGrids.Capture(position, position, range, ownGridId, Project, 0, space: true);
        return Empty() with { Range = range, SpaceVoxels = voxels, StaticGrids = stations, Asteroids=rocks, Contacts=ore.ToArray() };
    }

    internal GroundDockingReport CaptureDocking(CubeBlockComponent seat, int range, LandingTelemetry.DockingPivots? active, bool automatic, double scanFraction)
    {
        var grid = seat.Grid;
        var transform = grid.Entity.Data.GetWorldTransform();
        var view = seat.Entity.Data.GetWorldTransform();
        var bounds = grid.Entity.Data.TryGet<BoundingBoxData>(out var data) ? data.BoundingBox : default;
        var center = WorldTransform.Transform((Vector3D)bounds.Center, transform);
        var inverse = Quaternion.Inverse(view.Orientation);
        GroundStaticPoint Project(Vector3D world)
        {
            var offset = Vector3D.Transform(world - center, inverse);
            return new(offset.X / range, -offset.Z / range, offset.Y);
        }

        long now = Environment.TickCount64;
        if (grid != dockingShip)
        {
            dockingGrids.Reset();
            dockingShip = grid;
            shipBlocks = [];
            pendingShipBlocks.Clear();
            shipFaces = [];
            pendingShipFaces.Clear();
            shipScanIndex = 0;
            shipScanCount = -1;
            nextShipScan = 0;
        }
        if (now >= nextShipScan) ScanShipHull(grid.Entity.TryGet<BlockOctreeComponent>(), transform, now);
        var hull = GroundStaticGrids.Corners(transform, (Vector3D)bounds.Min, (Vector3D)bounds.Max).Select(Project).ToArray();
        var geometry = shipBlocks.Select(box =>
            GroundStaticGrids.Corners(transform, box.Min, box.Max).Select(Project).ToArray())
            .Concat(shipFaces.Select(face => face.Select(point => Project(WorldTransform.Transform(point, transform))).ToArray())).ToArray();
        var scanOrigin = active?.Ship ?? view.Position;
        var grids = dockingGrids.Capture(scanOrigin, center, range,
            GridHelper.GetGridId(grid.Data), Project, range, targetGrid: active?.TargetGrid);
        var voxels = dockingVoxels.Capture(center, view.Orientation, range, Project, scanFraction);
        return new(range, grids, geometry, hull,
            active is { } pivots ? Project(pivots.Ship) : null,
            active is { } target ? Project(target.Target) : null, automatic, voxels);
    }

    internal static bool IsFullyInSafeZone(CubeGridComponent grid)
    {
        var session = Sessions.Client ?? Sessions.Server;
        if (session == null) return false;
        foreach (var entity in session.GetEntitiesOfType<SafeZoneComponent>())
            if (entity.TryGet<SafeZoneComponent>() is { } zone &&
                zone.IsInSafeZone(grid, SafeZoneComponent.ContainmentTest.Contains))
                return true;
        return false;
    }

    private void ScanShipHull(BlockOctreeComponent? storage, WorldTransform transform, long now)
    {
        if (storage == null) return;
        if (storage.CubeBlockCount > 16_384)
        {
            shipBlocks = [];
            pendingShipBlocks.Clear();
            shipFaces = [];
            pendingShipFaces.Clear();
            shipScanIndex = 0;
            shipScanCount = -1;
            nextShipScan = now + 800;
            return;
        }
        var blocks = storage.GetAllCubeBlocks();
        if (shipScanCount != storage.CubeBlockCount || shipScanIndex > blocks.Length)
        {
            pendingShipBlocks.Clear();
            pendingShipFaces.Clear();
            shipScanIndex = 0;
            shipScanCount = storage.CubeBlockCount;
        }
        int end = Math.Min(blocks.Length, shipScanIndex + 384);
        long started = Stopwatch.GetTimestamp();
        var inverse = Quaternion.Inverse(transform.Orientation);
        for (; shipScanIndex < end; shipScanIndex++)
        {
            if (blocks[shipScanIndex] is not { } block) continue;
            var shape = Hooks.ReadRadarBlockFaces(block, 192 - pendingShipFaces.Count,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds < 1);
            if (shape.Length > 0)
            {
                pendingShipFaces.AddRange(shape.Select(face => face.Select(point =>
                    Vector3D.Transform(point - transform.Position, inverse)).ToArray()));
                continue;
            }
            var box = CubeGridCoords.GridToLocal(block.AABB);
            pendingShipBlocks.Add(((Vector3D)box.Min, (Vector3D)box.Max));
        }
        if (shipScanIndex < blocks.Length) return;

        // Keep showing the last complete scan while the next one is in progress.
        var merged = DockingGeometry.Merge(pendingShipBlocks);
        shipBlocks = merged.Length <= 2048 ? merged : [];
        shipFaces = merged.Length <= 2048 ? pendingShipFaces.ToArray() : [];
        pendingShipBlocks.Clear();
        pendingShipFaces.Clear();
        shipScanIndex = 0;
        nextShipScan = now + 800;
    }
}
