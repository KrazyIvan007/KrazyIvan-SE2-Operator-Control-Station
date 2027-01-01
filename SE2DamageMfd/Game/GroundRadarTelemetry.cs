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

internal sealed record GroundTarget(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    float? OreFraction = null);
internal sealed record GroundRadarReport(double? Altitude, int Size, double Range, double?[] Heights,
    GroundTarget[] Contacts, double ShipX = 0, double ShipY = 0, double Heading = 0, double Pitch = 0,
    double Roll = 0, double GroundElevation = 0, long PatchId = 0, GroundStaticShape[]? StaticGrids = null,
    GroundDockingReport? Docking = null, GroundStaticPoint[][]? SpaceVoxels = null, bool InSafeZone = false,
    GroundFlight? Flight = null, GroundRock[]? Asteroids = null, Ocs.Lcd.TopoShip? ShipModel = null);

internal sealed record GroundFlight(double PitchDegrees, double? BankDegrees, double? Speed, double? Altitude, double? GravityG = null)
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
            altitude is { } a && double.IsFinite(a) && a >= 0 ? a : null, strength / 9.81);
    }
}
internal sealed record GroundDockingReport(int Range, GroundStaticShape[] Grids,
    GroundStaticPoint[][] ShipParts, GroundStaticPoint[] ShipBounds, GroundStaticPoint? ShipConnector,
    GroundStaticPoint? TargetConnector, bool Automatic = true, GroundStaticPoint[][]? Voxels = null,
    GroundStaticPoint? RockOrigin = null, double RockRadius = 0, bool PartialHull = false);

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
    private GroundStaticGrids.Detail shipScan = new();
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
        shipScan = new();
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

    private Vector3D[][]? modelParts;
    private CubeBlockComponent? modelSeat;
    private Ocs.Lcd.TopoShip? model;

    internal Ocs.Lcd.TopoShip? CaptureShip(CubeBlockComponent seat, BlockOctreeComponent? storage, long now)
    {
        var grid=seat.Grid;
        if (grid!=dockingShip)
        {
            dockingGrids.Reset();
            dockingShip=grid;
            dockingVoxels.Reset();
            shipScan=new();
            modelParts=null;
            modelSeat=null;
            model=null;
        }
        // Use the same grid space as the docking camera, including on a host
        // where the simulation grid may be separate from the observed grid.
        storage=grid.Entity.TryGet<BlockOctreeComponent>() ?? storage;
        if (storage==null) return null;
        var world=grid.Entity.Data.GetWorldTransform();
        var view=seat.Entity.Data.GetWorldTransform();
        shipScan.Advance(storage,world,view.Position,true,now,Stopwatch.GetTimestamp());
        if (modelParts==shipScan.Parts && modelSeat==seat) return model;
        if (shipScan.Parts.Length==0 || !grid.Entity.Data.TryGet<BoundingBoxData>(out var data)) return null;
        var bounds=data.BoundingBox;
        var size=(Vector3D)bounds.Max-(Vector3D)bounds.Min;
        double span=Math.Max(size.X,Math.Max(size.Y,size.Z));
        if (!(span>0 && double.IsFinite(span))) return null;
        var inverse=Quaternion.Inverse(view.Orientation);
        var boxes=new List<(System.Numerics.Vector3,System.Numerics.Vector3)>(shipScan.Parts.Length);
        var triangles=new List<(System.Numerics.Vector3,System.Numerics.Vector3,System.Numerics.Vector3)>();
        System.Numerics.Vector3 ProjectPoint(Vector3D local)
        {
            var v=Vector3D.Transform(Vector3D.Transform(local-(Vector3D)bounds.Center,world.Orientation),inverse)/span;
            return new((float)v.X,(float)-v.Z,(float)v.Y);
        }
        foreach (var part in shipScan.Parts)
        {
            if (part.Length==0) continue;
            if (part.Length==3)
            {
                triangles.Add((ProjectPoint(part[0]),ProjectPoint(part[1]),ProjectPoint(part[2])));
                continue;
            }
            var low=new System.Numerics.Vector3(float.PositiveInfinity);
            var high=new System.Numerics.Vector3(float.NegativeInfinity);
            foreach (var local in part)
            {
                var p=ProjectPoint(local);
                low=System.Numerics.Vector3.Min(low,p);
                high=System.Numerics.Vector3.Max(high,p);
            }
            boxes.Add((low,high));
        }
        model=Ocs.Lcd.TopoShip.Build(boxes,triangles);
        modelParts=shipScan.Parts;
        modelSeat=seat;
        return model;
    }

    internal GroundDockingReport CaptureDocking(CubeBlockComponent seat, int range, LandingTelemetry.DockingPivots? active, bool automatic, double scanFraction, GroundRadarReport map, bool manual)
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

        var scanOrigin = active?.Ship ?? view.Position;
        var hull = GroundStaticGrids.Corners(transform, (Vector3D)bounds.Min, (Vector3D)bounds.Max).Select(Project).ToArray();
        var geometry = shipScan.Parts.Select(part => part.Select(point =>
            Project(WorldTransform.Transform(point, transform))).ToArray()).ToArray();
        // Manual flight can keep the close camera active between ports. Zooming out
        // should reveal the surveyed space without changing the port trigger.
        double survey = manual && map.Altitude == null ? Math.Max(range, map.Range) : range;
        var grids = dockingGrids.Capture(scanOrigin, center, survey,
            GridHelper.GetGridId(grid.Data), Project, range, targetGrid: active?.TargetGrid);
        // The space mesh is in seat coordinates. Docking uses the same axes
        // but is centered on the hull. Send only the translation, never a
        // second mesh. Keep the physics fallback for uncharted surfaces.
        double radius = survey + (scanOrigin - view.Position).Length();
        bool mapped = map.Asteroids?.Any(rock => !rock.Partial && InReach(rock.Points)) == true;
        bool InReach(float[] points)
        {
            for (int i = 0; i+2 < points.Length; i+=3)
            {
                double x = points[i]*map.Range, y = points[i+1]*map.Range, h = points[i+2];
                if (x*x + y*y + h*h <= radius*radius) return true;
            }
            return false;
        }
        if (mapped) dockingVoxels.Reset();
        var voxels = mapped ? [] : dockingVoxels.Capture(center, view.Orientation, range, Project, scanFraction);
        return new(range, grids, geometry, hull,
            active is { } pivots ? Project(pivots.Ship) : null,
            active is { } target ? Project(target.Target) : null, automatic, voxels,
            mapped ? Project(view.Position) : null, mapped ? radius : 0, shipScan.Partial);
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
}
