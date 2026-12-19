using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record GroundStaticPoint(double X, double Y, double Elevation);
internal sealed record GroundStaticShape(GroundStaticPoint[] Corners, GroundStaticPoint[] Connectors,
    GroundStaticPoint[][]? Parts = null, GroundStaticPoint[][]? DockingParts = null, bool Mobile = false);

internal sealed class GroundStaticGrids
{
    private const double ConnectorRange = 500;
    private sealed record Structure(CubeGridComponent Source, bool Mobile, WorldTransform Transform,
        Vector3D Min, Vector3D Max, Vector3D[] Corners, Vector3D[] Connectors,
        Vector3D[][]? Parts = null, Vector3D[][]? DockingParts = null);
    private readonly Dictionary<int, Structure> structures = [];
    private long nextScan;
    private int lastDockingRange;
    private double lastRange;
    private int lastOwnGrid;
    private int? lastTarget;

    internal void Reset()
    {
        structures.Clear();
        nextScan = 0;
    }

    private static bool Include(int id, int ownId, BodyArgs.Motion? motion) =>
        id != ownId && motion is BodyArgs.Motion.Static or BodyArgs.Motion.Dynamic;

    internal GroundStaticShape[] Capture(Vector3D ship, Vector3D center, double range, int ownGridId,
        Func<Vector3D, GroundStaticPoint> project, int dockingRange, bool space = false, CubeGridComponent? targetGrid = null)
    {
        int? targetId = targetGrid == null ? null : GridHelper.GetGridId(targetGrid.Data);
        long now = Environment.TickCount64;
        double rangeSquared = range * range;
        var origin = dockingRange > 0 ? ship : center;
        double limit = dockingRange > 0 || space ? rangeSquared : 3 * rangeSquared;
        if (now >= nextScan || dockingRange != lastDockingRange || range != lastRange ||
            lastOwnGrid != ownGridId || lastTarget != targetId)
        {
            lastDockingRange = dockingRange;
            lastRange = range;
            lastOwnGrid = ownGridId;
            lastTarget = targetId;
            nextScan = now + (dockingRange > 0 ? 400 : 1500);
            structures.Clear();
            var session = Sessions.Server ?? Sessions.Client;
            if (session == null) return [];
            var started = Stopwatch.GetTimestamp();
            // Collect bounds before spending the detail budget on any one grid.
            // Independent ships and docked ships come from the same index as stations.
            var candidates = new List<(int Id, double Distance, Structure Shape)>();
            // Include the selected counterpart even if the discovery budget runs out.
            if (targetGrid != null) Consider(targetGrid);
            foreach (var entity in session.GetEntitiesOfType<CubeGridComponent>())
            {
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2) break;
                if (entity.TryGet<CubeGridComponent>() is { } grid && grid != targetGrid) Consider(grid);
            }

            void Consider(CubeGridComponent grid)
            {
                var entity = grid.Entity;
                int id = GridHelper.GetGridId(entity.Data);
                var motion = entity.TryGet<GridPhysicsComponent>()?.GridMotionType;
                if (!Include(id, ownGridId, motion) || !entity.Data.TryGet<BoundingBoxData>(out var bounds)) return;
                var world = entity.Data.GetWorldTransform();
                var min = (Vector3D)bounds.BoundingBox.Min;
                var max = (Vector3D)bounds.BoundingBox.Max;
                double distance = DistanceSquared(origin, world, min, max);
                if (id != targetId && distance > limit) return;
                candidates.Add((id, distance, new(grid, motion == BodyArgs.Motion.Dynamic, world, min, max,
                    Corners(world, min, max), [])));
            }
            foreach (var item in candidates.OrderByDescending(g => g.Id == targetId).ThenBy(g => g.Distance).Take(32))
                structures[item.Id] = item.Shape;

            // Use the connector index directly, never a full block walk to find ports.
            var markers = new Dictionary<int, List<Vector3D>>();
            double radius = dockingRange > 0 ? dockingRange : ConnectorRange;
            if (structures.Count > 0)
                foreach (var entity in session.GetEntitiesOfType<ConnectorComponent>())
                {
                    if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2) break;
                    if (entity.TryGet<CubeBlockComponent>() is not { } block) continue;
                    int id = GridHelper.GetGridId(block.Grid.Data);
                    if (!structures.ContainsKey(id) || entity.TryGet<ConnectorComponent>() is not { } port) continue;
                    var point = port.WorldSpacePivotTransform.Position;
                    if ((point - ship).LengthSquared() > radius * radius) continue;
                    if (!markers.TryGetValue(id, out var points)) markers[id] = points = [];
                    if (points.Count < 32) points.Add(point);
                }

            foreach (int id in structures.Keys.ToArray())
            {
                var grid = structures[id];
                if (markers.TryGetValue(id, out var points)) grid = grid with { Connectors = points.ToArray() };
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds < (dockingRange > 0 ? 1.5 : 1))
                {
                    var storage = grid.Source.Entity.TryGet<BlockOctreeComponent>();
                    grid = dockingRange > 0
                        ? grid with { DockingParts = ReadDockingParts(storage, grid, ship, dockingRange, started) }
                        : grid with { Parts = ReadParts(storage, grid, started) };
                }
                structures[id] = grid;
            }
        }
        return structures.Select(entry =>
        {
            var grid = entry.Value;
            if (grid.Source.Entity is not { } entity || entity.TryGet<CubeGridComponent>() != grid.Source) return null;
            var world = grid.Mobile ? entity.Data.GetWorldTransform() : grid.Transform;
            if (entry.Key != targetId && DistanceSquared(origin, world, grid.Min, grid.Max) > limit) return null;
            // The expensive block/shape scan runs slowly. Reuse it at the current
            // pose on every frame without accumulating rounding errors.
            bool moved = grid.Mobile && (world.Position != grid.Transform.Position || world.Orientation != grid.Transform.Orientation);
            var inverse = moved ? Quaternion.Inverse(grid.Transform.Orientation) : Quaternion.Identity;
            Vector3D Current(Vector3D point) => moved ? MovePoint(point, grid.Transform.Position, inverse, world) : point;
            GroundStaticPoint Project(Vector3D point) => project(Current(point));
            var corners = grid.Corners.Select(Project).ToArray();
            if (dockingRange == 0 && (corners.All(p => p.X < -1) || corners.All(p => p.X > 1) ||
                corners.All(p => p.Y < -1) || corners.All(p => p.Y > 1))) return null;
            double radius = dockingRange > 0 ? dockingRange : ConnectorRange;
            var markers = grid.Connectors.Select(Current).Where(p => (p - ship).LengthSquared() <= radius * radius)
                .Select(project).Where(p => dockingRange > 0 || Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1).ToArray();
            return new GroundStaticShape(corners, markers,
                grid.Parts?.Select(part => part.Select(Project).ToArray()).ToArray(),
                grid.DockingParts?.Select(part => part.Select(Project).ToArray()).ToArray(), grid.Mobile);
        }).OfType<GroundStaticShape>().ToArray();
    }

    private static Vector3D MovePoint(Vector3D point, Vector3D oldCenter, Quaternion oldInverse, WorldTransform current) =>
        WorldTransform.Transform(Vector3D.Transform(point - oldCenter, oldInverse), current);

    private static Vector3D[][]? ReadDockingParts(BlockOctreeComponent? storage, Structure grid,
        Vector3D ship, double range, long started)
    {
        if (storage == null) return null;
        var localShip = Vector3D.Transform(ship - grid.Transform.Position, Quaternion.Inverse(grid.Transform.Orientation));
        var nearby = new List<(Vector3D Min, Vector3D Max)>();
        var faces = new List<Vector3D[]>();
        int inspected = 0;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if (nearby.Count == 256 || ((inspected++ & 31) == 0 &&
                Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 1.5)) break;
            if (block == null) continue;
            var bounds = CubeGridCoords.GridToLocal(block.AABB);
            var nearest = Vector3D.Min(Vector3D.Max(localShip, (Vector3D)bounds.Min), (Vector3D)bounds.Max);
            if ((localShip - nearest).LengthSquared() > range * range) continue;
            var shape = Hooks.ReadRadarBlockFaces(block, 144 - faces.Count,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds < 1);
            if (shape.Length > 0) faces.AddRange(shape);
            else nearby.Add(((Vector3D)bounds.Min, (Vector3D)bounds.Max));
        }
        return DockingGeometry.Merge(nearby).Select(box => Corners(grid.Transform, box.Min, box.Max)).Concat(faces).ToArray();
    }

    private static Vector3D[][]? ReadParts(BlockOctreeComponent? storage, Structure grid, long started)
    {
        if (storage == null) return null;
        var blocks = storage.GetAllCubeBlocks();
        if (blocks.Length == 0 || blocks.Length > 2048) return null;
        bool group = blocks.Length > 48;
        var parts = new List<Vector3D[]>();
        int detailedFaces = 0;
        var groups = new Dictionary<(int X, int Y, int Z), (Vector3D Min, Vector3D Max)>();
        int inspected = 0;
        foreach (var block in blocks)
        {
            if ((inspected++ & 15) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 1)
                return null;
            if (block == null) continue;
            var bounds = CubeGridCoords.GridToLocal(block.AABB);
            var min = (Vector3D)bounds.Min;
            var max = (Vector3D)bounds.Max;
            var shape = Hooks.ReadRadarBlockFaces(block, 96 - detailedFaces,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds < .55);
            if (shape.Length > 0)
            {
                parts.AddRange(shape);
                detailedFaces += shape.Length;
                continue;
            }
            if (!group)
            {
                parts.Add(Corners(grid.Transform, min, max));
                continue;
            }
            var center = (min + max) / 2;
            var key = (Bucket(center.X, grid.Min.X, grid.Max.X), Bucket(center.Y, grid.Min.Y, grid.Max.Y),
                Bucket(center.Z, grid.Min.Z, grid.Max.Z));
            groups[key] = groups.TryGetValue(key, out var existing)
                ? (Vector3D.Min(existing.Min, min), Vector3D.Max(existing.Max, max)) : (min, max);
        }
        foreach (var bounds in groups.Values)
            parts.Add(Corners(grid.Transform, bounds.Min, bounds.Max));
        return parts.Count > 0 ? parts.ToArray() : null;

        static int Bucket(double coordinate, double min, double max) =>
            Math.Clamp((int)((coordinate - min) * 4 / Math.Max(.25, max - min)), 0, 3);
    }

    internal static Vector3D[] Corners(WorldTransform transform, Vector3D min, Vector3D max)
    {
        var corners = new Vector3D[8];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = WorldTransform.Transform(new Vector3D(
                (i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y,
                (i & 4) == 0 ? min.Z : max.Z), transform);
        return corners;
    }

    private static double DistanceSquared(Vector3D point, WorldTransform transform, Vector3D min, Vector3D max)
    {
        var local = Vector3D.Transform(point - transform.Position, Quaternion.Inverse(transform.Orientation));
        var nearest = new Vector3D(Math.Clamp(local.X, min.X, max.X),
            Math.Clamp(local.Y, min.Y, max.Y), Math.Clamp(local.Z, min.Z, max.Z));
        return (local - nearest).LengthSquared();
    }
}
