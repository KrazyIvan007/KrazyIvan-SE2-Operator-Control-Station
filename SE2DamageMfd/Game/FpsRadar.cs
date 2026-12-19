using System.Runtime.CompilerServices;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Physics.Character;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Game.Components.Models;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Colliders;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Geometry;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class Hooks
{
    private sealed record FpsBlock(string Category, GroundStaticPoint[] Corners, bool Mobile);
    private sealed record FpsConveyor(GroundStaticPoint Start, GroundStaticPoint End, double Radius, bool Isolated);
    private sealed record ConveyorSegment(Vector3D Start, Vector3D End, double Radius, bool Isolated);
    private sealed record FpsGrid(WorldTransform Transform, (string Category, Vector3D Min, Vector3D Max)[] Blocks,
        Vector3D[] AccessPoints, ConveyorSegment[] Conveyors, Vector3D[][] DetailedFaces,
        (Vector3D Position, string Label)[] StoragePoints, bool Mobile);
    private sealed record FpsShape(Vector3D[][] Faces);
    private static readonly ConditionalWeakTable<IPhysicsCollider, FpsShape> FpsShapes = new();
    private static readonly FpsVolumeScan FpsVoxels = new();
    private static readonly FpsSurfaceScan FpsSurface = new();
    private static string FpsRadarPath => Path.Combine(Path.GetDirectoryName(Telemetry)!, "fps-radar.json");
    private static double nextFpsFrame;
    private static long lastFpsRoom;
    private static int fpsWriting, fpsRange, fpsRate;
    private static Entity? fpsCharacter;
    private sealed record FpsProjectileHit(Entity Character, Vector3D SourceDirection, long At);
    private static FpsProjectileHit? fpsProjectileHit;
    // Used only by the single frame writer.
    private static (string Category, Vector3D[] Corners, bool Mobile)[] mergedBlocks = [];
    private static Vector3D[] mergedAccessPoints = [];
    private static (Vector3D Position, string Label)[] mergedStoragePoints = [];
    private static ConveyorSegment[] conveyorRoutes = [];
    private static Vector3D[][] detailedFaces = [];
    private static Vector3D[][] mobileFaces = [];
    private static FpsGridOcclusion? gridOcclusion;
    private static void DeclareFpsHitIndicator()
    {
        Feature.Define("FPS Radar incoming fire indicator", feature =>
            feature.Postfix(typeof(CharacterHitReceiverComponent), nameof(CharacterHitReceiverComponent.OnProjectileHitReceived),
                typeof(Hooks), nameof(ObserveFpsProjectileHit)));
    }

    private static void ObserveFpsProjectileHit(CharacterHitReceiverComponent __instance, Vector3 __1, float __2)
    {
        if (__2 <= 0 || Volatile.Read(ref fpsCharacter) is not { } character || character != __instance.Entity) return;
        var direction = (Vector3D)__1;
        double lengthSquared = direction.LengthSquared();
        if (!double.IsFinite(lengthSquared) || lengthSquared < 1e-5) return;
        Volatile.Write(ref fpsProjectileHit, new(character, -Vector3D.Normalize(direction), Environment.TickCount64));
    }

    // SE2's GroundVelocity is relative to the supporting surface. Deck motion,
    // turning in place, pushing on a wall and drifting must not drive the legs.
    private static double FpsWalkingSpeed(bool grounded, double inputSquared, double across, double backward)
    {
        if (!grounded || !double.IsFinite(inputSquared) || inputSquared <= .0001) return 0;
        double speed = Math.Sqrt(across*across + backward*backward);
        if (!double.IsFinite(speed) || speed < .12) return 0;
        return backward > Math.Abs(across) ? -speed : speed;
    }

    private static bool FpsFrameDue(long now, int hertz)
    {
        int rate = Math.Clamp(hertz, 5, MaxStreamHz);
        if (rate == fpsRate && now < Math.Round(nextFpsFrame)) return false;

        // Keep fractional deadlines for rates such as 30 Hz. Skip missed frames after a stall.
        nextFpsFrame = NextMotion(now, rate == fpsRate ? nextFpsFrame : 0, rate);
        fpsRate = rate;
        return true;
    }

    private static void PublishFpsRadar(int range, int hertz, bool hideSeated, long now)
    {
        if (hertz <= 0 || range is < 10 or > 100 || range % 10 != 0)
        {
            fpsRate = 0;
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        if (Volatile.Read(ref fpsWriting) != 0 || !FpsFrameDue(now, hertz)) return;
        var client = Sessions.Client;
        if (client == null)
        {
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        var seat = ReadOccupiedSeat();
        if (hideSeated && seat != null)
        {
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        var controller = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        Entity? character = null;
        if (controller != null)
            foreach (var item in controller.IterateControllables())
                if (item.Entity.TryGet<CharacterComponent>() != null)
                {
                    character = item.Entity;
                    break;
                }
        var anchor = seat?.Entity ?? character;
        if (anchor == null || (seat == null && character?.TryGet<CharacterLifeComponent>()?.IsAlive == false))
        {
            ResetFpsRadar();
            return;
        }
        if (fpsCharacter != anchor)
        {
            ResetFpsRadar();
            fpsCharacter = anchor;
        }
        if (fpsRange != range)
        {
            // Keep the inner grid samples while the range-dependent terrain and tile passes restart.
            fpsRange = range;
            ResetFpsScans();
        }
        var pose = anchor.Data.GetWorldTransform();
        var origin = pose.Position;
        var eye = seat == null ? CharacterComponent.GetEyePosition(anchor) : origin;
        var inverse = Quaternion.Inverse(pose.Orientation);
        GroundStaticPoint Project(Vector3D world)
        {
            var local = Vector3D.Transform(world - origin, inverse);
            return new(local.X, -local.Z, local.Y);
        }
        if (lastFpsRoom == 0 || now - lastFpsRoom >= 90)
        {
            CaptureFpsBlocks(origin, eye, range, now);
            lastFpsRoom = now;
        }
        // Spread the 20 Hz physics budget over more frames without doubling raycasts.
        double scanFraction = Math.Min(1, 20d / fpsRate);
        var surrounding = FpsVoxels.Scan(eye, origin, pose.Orientation, range, Project, scanFraction, out bool interior);
        // Parallel height probes start inside rock at tunnel walls. They
        // can return the far side of a mountain instead of the passage.
        var surface = interior ? null : FpsSurface.Scan(origin, pose.Orientation, range, Project, scanFraction);
        if (interior) FpsSurface.Reset();
        var rooms = roomFrames;
        bool seated = seat != null;
        // Only send the signed walking speed. No entity reads on the scan worker.
        double walkingSpeed = 0;
        if (!seated && anchor.TryGet<CharacterMovementComponent>()?.CurrentMovementState == CharacterMovementState.Ground &&
            anchor.Data.TryGet<CharacterPhysicsState>(out var physics) && anchor.Data.TryGet<ControlData>(out var control))
        {
            var relative = Vector3D.Transform(new Vector3D(physics.GroundVelocity),inverse);
            walkingSpeed = FpsWalkingSpeed(physics.State == CharacterState.OnGround && physics.Supported,
                control.Movement.X*control.Movement.X + control.Movement.Z*control.Movement.Z, relative.X, relative.Z);
        }
        var captured = DateTimeOffset.UtcNow;
        GroundStaticPoint? incomingFire = null;
        if (!seated && Volatile.Read(ref fpsProjectileHit) is { } impact &&
            impact.Character == anchor && now - impact.At is >= 0 and < 1600)
        {
            var heading = Vector3D.Transform(impact.SourceDirection, inverse);
            incomingFire = new(heading.X, -heading.Z, heading.Y);
        }
        Volatile.Write(ref fpsWriting, 1);
        _ = Task.Run(() =>
        {
            try
            {
                var nearbyVoxels = surrounding();
                var voxels = surface == null ? nearbyVoxels : FpsVoxelMesh.Combine(surface(), [], nearbyVoxels, range);
                if (!ReferenceEquals(rooms, mergedRooms))
                {
                    var geometry = RoomGeometry(rooms).ToArray();
                    mergedBlocks = geometry.SelectMany(grid => grid.Blocks
                        .GroupBy(block => block.Category)
                        .SelectMany(category => DockingGeometry.Merge(category.Select(block => (block.Min, block.Max)).ToList())
                            .Select(box => (category.Key, GroundStaticGrids.Corners(grid.Transform, box.Min, box.Max), grid.Mobile))))
                        .ToArray();
                    mergedAccessPoints = geometry.SelectMany(grid => grid.AccessPoints).ToArray();
                    mergedStoragePoints = geometry.SelectMany(grid => grid.StoragePoints).ToArray();
                    conveyorRoutes = geometry.SelectMany(grid => grid.Conveyors).ToArray();
                    detailedFaces = geometry.Where(grid => !grid.Mobile).SelectMany(grid => grid.DetailedFaces).ToArray();
                    mobileFaces = geometry.Where(grid => grid.Mobile).SelectMany(grid => grid.DetailedFaces).ToArray();
                    gridOcclusion = new FpsGridOcclusion(mergedBlocks.Select(block => block.Corners),
                        [.. detailedFaces, .. mobileFaces]);
                    mergedRooms = rooms;
                }
                if (!seated && gridOcclusion != null)
                    voxels = gridOcclusion.Visible(voxels, eye, origin, pose.Orientation);
                var blocks = mergedBlocks.Where(block => WithinScan(block.Corners, origin, range)).Select(block =>
                    new FpsBlock(block.Category, block.Corners.Select(Project).ToArray(), block.Mobile)).ToArray();
                var accessPoints = mergedAccessPoints.Where(point => (point - origin).LengthSquared() <= range * range)
                    .Select(Project).ToArray();
                var storagePoints = mergedStoragePoints.Where(point => (point.Position - origin).LengthSquared() <= Math.Min(range, 30) * Math.Min(range, 30))
                    .Select(point => new { Position = Project(point.Position), point.Label }).ToArray();
                var conveyors = conveyorRoutes.Where(route =>
                        (route.Start - origin).LengthSquared() <= range * range ||
                        (route.End - origin).LengthSquared() <= range * range).Select(route =>
                    new FpsConveyor(Project(route.Start), Project(route.End), route.Radius, route.Isolated)).ToArray();
                GroundStaticPoint[][] Surfaces(Vector3D[][] faces) => faces
                    .Where(face => face.Any(point => (point - origin).LengthSquared() <= range * range))
                    .Select(face => face.Select(Project).ToArray()).ToArray();
                string destination = FpsRadarPath;
                string temporary = destination + "." + Environment.ProcessId + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    ProcessId = Environment.ProcessId, CapturedUtc = captured,
                    Range = range, Seated = seated, WalkingSpeed = walkingSpeed, Voxels = voxels, Blocks = blocks, AccessPoints = accessPoints,
                    Conveyors = conveyors, DetailedFaces = Surfaces(detailedFaces), MobileFaces = Surfaces(mobileFaces),
                    IncomingFire = incomingFire, StoragePoints = storagePoints,
                    Pose = new { origin.X, origin.Y, origin.Z, Qx = pose.Orientation.X, Qy = pose.Orientation.Y,
                        Qz = pose.Orientation.Z, Qw = pose.Orientation.W }
                }));
                PublishMotionFile(temporary,destination);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { Volatile.Write(ref fpsWriting, 0); }
        });
    }

    private static void ResetFpsRadar()
    {
        fpsRange = 0;
        fpsCharacter = null;
        Volatile.Write(ref fpsProjectileHit, null);
        fpsWide.Clear();
        fpsRooms.Clear();
        roomFrames = [];
        nextRoom = 0;
        nextWide = 0;
        ResetFpsScans();
    }

    private static void ResetFpsScans()
    {
        lastFpsRoom = 0;
        FpsVoxels.Reset();
        FpsSurface.Reset();
    }

    private static bool WithinScan(Vector3D[] corners, Vector3D origin, int range)
    {
        // The box's bounding sphere conservatively keeps sections that cross the scan edge.
        var center = (corners[0] + corners[7]) * .5;
        double reach = range + (corners[7] - center).Length();
        return (center - origin).LengthSquared() <= reach * reach;
    }

    private static void CaptureFpsBlocks(Vector3D origin, Vector3D eye, int range, long now)
    {
        var session = Sessions.Server ?? Sessions.Client;
        if (session == null) { fpsRooms.Clear(); fpsWide.Clear(); roomFrames = []; return; }
        var grids = new List<(WorldTransform Transform, Vector3D Local, BlockOctreeComponent Storage, double Distance,
            bool Static, Vector3D Min, Vector3D Max)>();
        double squared = range * range;
        foreach (var entity in session.GetEntitiesOfType<CubeGridComponent>())
        {
            if (!entity.Data.TryGet<BoundingBoxData>(out var gridBounds) ||
                entity.TryGet<BlockOctreeComponent>() is not { } storage) continue;
            var transform = entity.Data.GetWorldTransform();
            var local = Vector3D.Transform(origin - transform.Position, Quaternion.Inverse(transform.Orientation));
            var closest = Vector3D.Min(Vector3D.Max(local, (Vector3D)gridBounds.BoundingBox.Min),
                (Vector3D)gridBounds.BoundingBox.Max);
            double distance = (local - closest).LengthSquared();
            if (distance <= squared)
                grids.Add((transform, local, storage, distance,
                    entity.TryGet<GridPhysicsComponent>()?.GridMotionType == BodyArgs.Motion.Static,
                    (Vector3D)gridBounds.BoundingBox.Min, (Vector3D)gridBounds.BoundingBox.Max));
        }
        var nearest = grids.OrderBy(grid => grid.Distance).ToArray();
        int stationIndex = Array.FindIndex(nearest, grid => grid.Static);
        var ordered = (stationIndex >= 16 ? nearest.Take(15).Append(nearest[stationIndex]) : nearest.Take(16)).ToArray();
        var activeRooms = new Dictionary<BlockOctreeComponent, RoomScan>();
        var activeWide = new Dictionary<BlockOctreeComponent, RoomScan>();
        foreach (var grid in ordered)
        {
            var localEye = Vector3D.Transform(eye - grid.Transform.Position, Quaternion.Inverse(grid.Transform.Orientation));
            if (grid.Distance <= 100)
            {
                if (!fpsRooms.TryGetValue(grid.Storage, out var room)) room = new RoomScan();
                room.Mobile = !grid.Static;
                room.Position(grid.Storage, grid.Transform, grid.Local, localEye, grid.Min, grid.Max);
                activeRooms.Add(grid.Storage, room);
            }
            if (range > 10)
            {
                if (!fpsWide.TryGetValue(grid.Storage, out var wide)) wide = new RoomScan();
                wide.Mobile = !grid.Static;
                wide.Range = range;
                wide.Position(grid.Storage, grid.Transform, grid.Local, localEye, grid.Min, grid.Max);
                activeWide.Add(grid.Storage, wide);
            }
        }
        fpsRooms = activeRooms;
        fpsWide = activeWide;
        AdvanceRooms(now);
    }

    internal static Vector3D[][] ReadRadarBlockFaces(CubeBlockComponent block, int capacity, bool allowRead)
    {
        if (capacity <= 0 || block.Entity.TryGet<ModelComponent>() is not { Collider: { } collider } model) return [];
        if (!FpsShapes.TryGetValue(collider, out var shape))
        {
            if (!allowRead) return [];
            shape = FpsShapes.GetValue(collider, static candidate =>
            {
                try { return ReadShape(candidate); }
                catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException)
                {
                    return new FpsShape([]);
                }
            });
        }
        if (shape.Faces.Length == 0 || shape.Faces.Length > capacity) return [];
        var pose = model.Entity.Data.GetWorldTransform();
        return shape.Faces.Select(face => face.Select(point => WorldTransform.Transform(point, pose)).ToArray()).ToArray();
    }

    private static FpsShape ReadShape(IPhysicsCollider collider)
    {
        if (collider.GetNumberOfVertices() is <= 0 or > 192) return new([]);
        using var mesh = new SimpleGeometry();
        var bounds = collider.GetBoundingBox(Quaternion.Identity);
        collider.AppendGeometry(mesh, in bounds);
        if (mesh.Triangles.Count is <= 0 or > 192 || mesh.Vertices.Count == 0) return new([]);
        var points = new Vector3D[mesh.Vertices.Count];
        int index = 0;
        foreach (var point in mesh.Vertices) points[index++] = new(point.X, point.Y, point.Z);
        if (points.Any(point => !double.IsFinite(point.LengthSquared()))) return new([]);
        var min = points.Aggregate((a, b) => Vector3D.Min(a, b));
        var max = points.Aggregate((a, b) => Vector3D.Max(a, b));
        // Rectangular colliders are already covered by the merged block renderer.
        bool allAtCorners = points.All(p => AtEnd(p.X, min.X, max.X) && AtEnd(p.Y, min.Y, max.Y) && AtEnd(p.Z, min.Z, max.Z));
        if (allAtCorners && points.Select(p => (p.X > (min.X + max.X) * .5,
                p.Y > (min.Y + max.Y) * .5, p.Z > (min.Z + max.Z) * .5)).Distinct().Count() == 8)
            return new([]);
        var faces = new List<Vector3D[]>();
        foreach (var triangle in mesh.Triangles)
            if ((uint)triangle.V0 < points.Length && (uint)triangle.V1 < points.Length && (uint)triangle.V2 < points.Length)
                faces.Add([points[triangle.V0], points[triangle.V1], points[triangle.V2]]);
        return new(faces.ToArray());

        static bool AtEnd(double value, double min, double max) =>
            Math.Abs(value - min) < .001 || Math.Abs(value - max) < .001;
    }

    private static void ReadConveyorRoute(CubeBlockComponent block, Vector3D center, List<ConveyorSegment> routes)
    {
        if (block.Entity.TryGet<ConveyorComponent>() is not { IsRegistered: true } conveyor ||
            conveyor.ConveyorSystem is not { } system ||
            !system.ConveyorGraph.TryGetNodeIndices(conveyor.DEntity, out var nodes) ||
            nodes == null || nodes.Count == 0) return;

        var graph = system.ConveyorGraph;
        bool isolated = true;
        foreach (int index in nodes)
        {
            var node = graph.GetNode(index);
            if (graph.TryGetLinkedConveyorSystem(index) != null ||
                (node.Edges != null && node.Edges.Keys.Any(other => graph.GetNode(other).Owner != node.Owner)))
            {
                isolated = false;
                break;
            }
        }

        var model = conveyor.Model;
        if (model == null) return;
        var world = model.Entity.Data.GetWorldTransform();
        var ports = new Dictionary<int, List<(Vector3D Point, double Radius)>>();
        foreach (var type in system.Configuration.PipeableDummies)
        foreach (var dummy in model.GetDummies(type))
        {
            if (system.TryGetConveyorNodeFromDummy(conveyor.Entity, dummy) is not int node) continue;
            if (!ports.TryGetValue(node, out var group)) ports.Add(node, group = []);
            double radius = Math.Clamp(Math.Max(dummy.Scale.X, Math.Max(dummy.Scale.Y, dummy.Scale.Z)) * .36, .075, .45);
            group.Add((WorldTransform.Transform((Vector3D)dummy.GetMatrix().Translation, world), radius));
        }
        foreach (var group in ports.Values)
        {
            if (group.Count == 2 && (group[0].Point + group[1].Point - center * 2).LengthSquared() < .04)
            {
                routes.Add(new(group[0].Point, group[1].Point, Math.Min(group[0].Radius, group[1].Radius), isolated));
                continue;
            }
            foreach (var (point, radius) in group)
                if ((point - center).LengthSquared() > .0001) routes.Add(new(center, point, radius, isolated));
        }
    }
}
