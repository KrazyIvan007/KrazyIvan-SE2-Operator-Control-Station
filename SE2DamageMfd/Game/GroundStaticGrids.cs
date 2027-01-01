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
    GroundStaticPoint[][]? Parts = null, GroundStaticPoint[][]? DockingParts = null, bool Mobile = false, bool Partial = false);

internal sealed class GroundStaticGrids
{
    private const double ConnectorRange = 500;
    private sealed record Structure(CubeGridComponent Source, bool Mobile, WorldTransform Transform,
        Vector3D Min, Vector3D Max, Vector3D[] Corners, Vector3D[] Connectors, Detail Scan);
    private readonly Dictionary<int, Structure> structures = [];
    private int cursor;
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
            var previous = structures.ToDictionary();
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
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2)
                {
                    // A time slice ending early does not mean every remaining grid vanished.
                    var seen = candidates.Select(c => c.Id).ToHashSet();
                    foreach (var (id, old) in previous)
                        if (!seen.Contains(id) && old.Source.Entity?.TryGet<CubeGridComponent>() == old.Source)
                            Consider(old.Source);
                    break;
                }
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
                    Corners(world, min, max), [], previous.TryGetValue(id, out var last) &&
                    last.Source == grid ? last.Scan : new Detail())));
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
                structures[id] = grid;
            }
        }
        // Discovery and geometry have separate budgets. A busy connector list
        // cannot starve the hull pass or replace its last complete snapshot.
        var ordered = structures.Values.ToArray();
        long slice = Stopwatch.GetTimestamp();
        for (int count = 0; count < ordered.Length; count++)
        {
            cursor %= ordered.Length;
            var next = ordered[cursor++];
            if (next.Source.Entity is { } live && live.TryGet<CubeGridComponent>() == next.Source &&
                live.TryGet<BlockOctreeComponent>() is { } storage)
                next.Scan.Advance(storage, live.Data.GetWorldTransform(), ship, dockingRange > 0, now, slice);
            if (Stopwatch.GetElapsedTime(slice).TotalMilliseconds >= .85) break;
        }
        int remaining = dockingRange > 0 ? 3072 : 2048;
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
            var parts = grid.Scan.Parts;
            GroundStaticPoint[][]? detail = null;
            if (parts.Length > 0 && parts.Length <= remaining)
            {
                remaining -= parts.Length;
                detail = parts.Select(part => part.Select(local =>
                    project(WorldTransform.Transform(local, world))).ToArray()).ToArray();
            }
            return new GroundStaticShape(corners, markers, dockingRange == 0 ? detail : null,
                dockingRange > 0 ? detail : null, grid.Mobile, grid.Scan.Partial || detail == null);
        }).OfType<GroundStaticShape>().ToArray();
    }

    private static Vector3D MovePoint(Vector3D point, Vector3D oldCenter, Quaternion oldInverse, WorldTransform current) =>
        WorldTransform.Transform(Vector3D.Transform(point - oldCenter, oldInverse), current);

    // Store only grid-local geometry between slices. Mobile vessels may turn
    // during a scan. Only immutable coordinates go to the merge worker.
    internal sealed class Detail
    {
        internal Vector3D[][] Parts { get; private set; } = [];
        private int index, count;
        private long refresh;
        private Vector3D focus;
        private List<(Vector3D Min,Vector3D Max)> boxes = [];
        private List<Vector3D[]> faces = [];
        private readonly List<Vector3D[]> panes=[];
        private int paneFaces;
        internal bool Partial { get; private set; }
        private bool cropped;
        private Task<(Vector3D[][] Parts, bool Partial)>? pending;

        internal void Advance(BlockOctreeComponent storage, WorldTransform world, Vector3D ship,
            bool docking, long now, long slice)
        {
            if (pending != null)
            {
                if (!pending.IsCompleted) return;
                var ready = pending;
                pending = null;
                (Parts, Partial) = ready.GetAwaiter().GetResult();
                refresh = now + (docking ? 650 : 1800);
            }
            if (now < refresh && count == storage.CubeBlockCount) return;
            var blocks = storage.GetAllCubeBlocks();
            var inverse = Quaternion.Inverse(world.Orientation);
            Vector3D Local(Vector3D v) => Vector3D.Transform(v-world.Position, inverse);
            if (index == 0 || count != storage.CubeBlockCount || index > blocks.Length)
            {
                index = 0;
                count = storage.CubeBlockCount;
                focus = Local(ship);
                cropped = false;
                boxes.Clear();
                faces.Clear();
                panes.Clear();
                paneFaces=0;
            }
            int end = Math.Min(index+384,blocks.Length);
            for (; index < end; index++)
            {
                if ((index & 15) == 15 && Stopwatch.GetElapsedTime(slice).TotalMilliseconds >= .85) break;
                if (blocks[index] is not { } block) continue;
                var bounds = CubeGridCoords.GridToLocal(block.AABB);
                var min = (Vector3D)bounds.Min;
                var max = (Vector3D)bounds.Max;
                if (count > 16384 && Distance(min, max, focus) > 250*250)
                {
                    cropped = true;
                    continue;
                }
                if(Hooks.IsAngledPane(block) && paneFaces<(docking ? 768 : 384))
                {
                    var glass=Hooks.PaneFaces(block,min,max,Local);
                    if(glass.Length>0 && paneFaces+glass.Length<=(docking ? 768 : 384))
                    {
                        panes.AddRange(glass);
                        paneFaces+=glass.Length;
                        continue;
                    }
                }
                var shape = Hooks.ReadRadarBlockFaces(block, (docking ? 512 : 256)-faces.Count,
                    Stopwatch.GetElapsedTime(slice).TotalMilliseconds < .55);
                if (shape.Length == 0) boxes.Add((min,max));
                else foreach (var face in shape) faces.Add(face.Select(Local).ToArray());
            }
            if (index < blocks.Length) return;
            var captured = boxes;
            var triangles = faces;
            triangles.AddRange(panes);
            panes.Clear();
            var center = focus;
            bool clipped = cropped;
            boxes = [];
            faces = [];
            index = 0;
            pending = Task.Run(() =>
            {
                var merged = DockingGeometry.Merge(captured);
                int capacity = (docking ? 2048 : 1024) - triangles.Count;
                IEnumerable<(Vector3D Min,Vector3D Max)> selected = merged;
                if (merged.Length > capacity)
                    selected = merged.OrderBy(box => Distance(box.Min,box.Max,center)).Take(capacity);
                return (selected.Select(box => LocalCorners(box.Min,box.Max)).Concat(triangles).ToArray(),
                    clipped || merged.Length > capacity);
            });
        }

        private static double Distance(Vector3D min,Vector3D max,Vector3D point) =>
            (Vector3D.Min(Vector3D.Max(point,min),max)-point).LengthSquared();
    }

    private static Vector3D[] LocalCorners(Vector3D min, Vector3D max)
    {
        var corners = new Vector3D[8];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = new Vector3D((i & 1) == 0 ? min.X : max.X,
                (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        return corners;
    }

    internal static Vector3D[] Corners(WorldTransform transform, Vector3D min, Vector3D max)
    {
        var corners = LocalCorners(min,max);
        for (int i = 0; i < corners.Length; i++)
            corners[i] = WorldTransform.Transform(corners[i], transform);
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
