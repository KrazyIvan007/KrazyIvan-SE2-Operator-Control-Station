using System.Diagnostics;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

internal static partial class Hooks
{
    // All cell data crossing to the writer is immutable and in grid coordinates.
    // Never pass a live SE2 entity or world-space points from an earlier pose.
    private sealed record RoomPart(Vector3D Min, Vector3D Max, string Category,
        Vector3D[][] Faces, ConveyorSegment[] Routes, Vector3D? Access, string? Label, bool Damaged);
    private const int PartsPerBand = 8192;
    private sealed record RoomSnapshot(WorldTransform Transform, Vector3D Local, RoomPart[][] Cells, int Range, bool Mobile,
        RoomPart[][]? OuterCells = null);
    private static Dictionary<BlockOctreeComponent, RoomScan> fpsRooms = new();
    private static Dictionary<BlockOctreeComponent, RoomScan> fpsWide = new();
    private static RoomSnapshot[] roomFrames = [];
    private static RoomSnapshot[]? mergedRooms;
    private static int nextRoom, nextWide;

    private readonly record struct Cell(int X, int Y, int Z, int Size)
    {
        public Vector3D Min => new(X * Size, Y * Size, Z * Size);
        public Vector3D Max => new((X + 1) * Size, (Y + 1) * Size, (Z + 1) * Size);
        public static Cell At(Vector3D v, int size) => new((int)Math.Floor(v.X / size), (int)Math.Floor(v.Y / size),
            (int)Math.Floor(v.Z / size), size);
        public double Distance(Vector3D v) => (Vector3D.Min(Vector3D.Max(v, Min), Max) - v).LengthSquared();
    }

    private sealed class RoomTile
    {
        public RoomPart[]? Completed;
        public RoomPart[]? Initial;
        public long LastRefresh;
        public long ShortReadAt;
        // Only used on the simulation thread during a partial read.
        public Dictionary<CubeBlockComponent, RoomPart>? Pending;
    }

    private sealed class RoomScan
    {
        private readonly Dictionary<Cell, RoomTile> tiles = new();
        private Cell[] priority = [];
        private Vector3D center, previousMin, previousMax;
        private int plannedRange;
        public int Range = 10;
        public bool Mobile;
        private bool Wide => Range > 10;
        private bool changed;
        private RoomPart[][] published = [];
        public WorldTransform Transform;
        public Vector3D Local;
        public BlockOctreeComponent Storage = null!;

        public void Position(BlockOctreeComponent storage, WorldTransform transform, Vector3D local, Vector3D eye,
            Vector3D gridMin, Vector3D gridMax)
        {
            Storage = storage;
            Transform = transform;
            Local = local;
            int margin = Wide ? 5 : 2;
            if (priority.Length != 0 && Range == plannedRange && (center - local).LengthSquared() < margin * margin &&
                previousMin.Equals(gridMin) && previousMax.Equals(gridMax)) return;
            plannedRange = Range;
            center = local;
            previousMin = gridMin;
            previousMax = gridMax;
            int size = Wide ? 20 : 5;
            int reach = Range + margin + 2;
            var extent = new Vector3D(reach, reach, reach);
            var min = Cell.At(Vector3D.Max(gridMin, local - extent), size);
            var max = Cell.At(Vector3D.Min(gridMax, local + extent), size);
            var wanted = new HashSet<Cell>();
            for (int x = min.X; x <= max.X; x++)
            for (int y = min.Y; y <= max.Y; y++)
            for (int z = min.Z; z <= max.Z; z++)
            {
                var cell = new Cell(x, y, z, size);
                if (cell.Distance(local) <= reach * reach) wanted.Add(cell);
            }
            foreach (var cell in tiles.Keys.ToArray())
                if (!wanted.Contains(cell)) tiles.Remove(cell);
            foreach (var cell in wanted)
                if (!tiles.ContainsKey(cell)) tiles.Add(cell, new RoomTile());
            // Cover the entire body first, including a ceiling just over the eyes.
            priority = wanted.OrderBy(c => Math.Min(c.Distance(eye), c.Distance(local)))
                .ThenBy(c => ((c.Min + c.Max) * .5 - eye).LengthSquared()).ToArray();
            // Drop the far end of the working set when the player walks into
            // a new area. Allow overlap for blocks that straddle cell seams.
            int retained = 0;
            foreach (var cell in priority)
            {
                var tile = tiles[cell];
                if (retained >= PartsPerBand * 3) tiles[cell] = new RoomTile();
                else retained += tile.Completed?.Length ?? tile.Initial?.Length ?? 0;
            }
            changed = true;
        }

        private Cell? NextCell(long now)
        {
            // One crowded tile should not delay a first look at the other side
            // of the room. Leave a distant sweep until the closest tiles finish.
            Cell? pending = null, oldest = null, refreshing = null;
            long age = 0;
            int retained = 0;
            foreach (var key in priority)
            {
                var tile = tiles[key];
                if (tile.ShortReadAt > 0)
                {
                    if (now == tile.ShortReadAt) continue;
                    return key;
                }
                bool close = key.Distance(Local) <= (Wide ? 400 : 16);
                long interval = Wide ? (close ? 1400 : 3500) : (close ? 700 : 2100);
                if (tile.Completed == null)
                {
                    if (tile.Initial == null) return close ? key : pending ?? key;
                    pending ??= key;
                    retained += tile.Initial.Length;
                    if (retained >= PartsPerBand * 3) break;
                    continue;
                }
                if (tile.Pending != null) refreshing ??= key;
                long overdue = now - tile.LastRefresh - interval;
                if (overdue > age) { oldest = key; age = overdue; }
                retained += tile.Completed.Length;
                if (retained >= PartsPerBand * 3) break;
            }
            return pending ?? refreshing ?? oldest;
        }

        public bool ReadNext(long now, long started)
        {
            if (NextCell(now) is not { } cell) return false;
            var target = tiles[cell];
            var progress = target.Pending ??= new();
            using var nearby = Keen.VRage.Library.Memory.Buffer.Inline4<CubeBlockComponent>("OCS FPS room");
            Storage.GetCubeBlocks(CubeGridCoords.LocalToGrid(new BoundingBox((Vector3)cell.Min, (Vector3)cell.Max)), nearby);
            var parts = new List<RoomPart>();
            int added = 0;
            foreach (var block in nearby)
            {
                if (block == null || block.IsDestroyed) continue;
                if (parts.Count >= PartsPerBand) break;
                if (!progress.TryGetValue(block, out var part))
                {
                    // Keep the full tile. The pilot can cross the 10 m boundary
                    // several times before the outer sweep refreshes this cell.
                    if (added > 0 && (added >= 96 || Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 1))
                    {
                        // Publish growing initial coverage only. Never replace a
                        // complete tile with a partial pass during a refresh.
                        if (target.Completed == null)
                        {
                            target.Initial = progress.Values.ToArray();
                            changed = true;
                        }
                        return true;
                    }
                    part = ReadRoomPart(block, Transform, !Wide);
                    progress.Add(block, part);
                    added++;
                }
                parts.Add(part);
            }
            target.Pending = null;
            target.Initial = null;
            // Confirm a shrinking or empty tile on a different scan tick.
            // An octree update can briefly omit a strip of an intact deck.
            // Genuine removals are accepted on the next completed read.
            if (target.Completed is { } previous && parts.Count < previous.Length && target.ShortReadAt == 0)
            {
                target.ShortReadAt = now;
                return true;
            }
            target.ShortReadAt = 0;
            target.LastRefresh = now;
            if (parts.Count != 0 || target.Completed is { Length: > 0 }) changed = true;
            target.Completed = parts.ToArray();
            return true;
        }

        public RoomSnapshot Snapshot()
        {
            if (changed)
            {
                published = priority.Select(c => tiles[c].Completed ?? tiles[c].Initial).OfType<RoomPart[]>()
                    .Where(parts => parts.Length > 0).ToArray();
                changed = false;
            }
            return new(Transform, Local, published, Range, Mobile);
        }
    }

    private static RoomPart ReadRoomPart(CubeBlockComponent block, WorldTransform transform, bool detailed)
    {
        var box = CubeGridCoords.GridToLocal(block.AABB);
        var min = (Vector3D)box.Min;
        var max = (Vector3D)box.Max;
        var center = (min + max) * .5;
        var inverse = Quaternion.Inverse(transform.Orientation);
        Vector3D Local(Vector3D world) => Vector3D.Transform(world - transform.Position, inverse);
        string key = DefinitionKey(block);
        string category = IsConveyorPath(block) ? "Conveyors" : BlockCategory(key);
        ConveyorSegment[] routes = [];
        if (category == "Conveyors")
        {
            routes = ReadConveyorRoute(block,transform,center,out bool isolated);
            if (routes.Length!=0) category="Conveyor housing";
            else if (isolated) category="Disconnected conveyors";
        }
        var faces = category.Length == 0 ? ReadRadarBlockFaces(block, 192, detailed) : [];
        foreach (var face in faces)
            for (int i = 0; i < face.Length; i++) face[i] = Local(face[i]);
        bool cargo = CargoManager.IsDedicatedCargoDefinition(block.Definition.Guid, block.Definition.BlockKind?.Guid);
        Vector3D? access = block.Entity.TryGet<ConnectorComponent>() is { } connector
            ? Local(connector.WorldSpacePivotTransform.Position) : cargo ? center : null;
        string? label = null;
        if (cargo || key.Contains("locker") || key.Contains("chest"))
            label = block is FunctionalBlockComponent component && !string.IsNullOrWhiteSpace(component.DisplayName.RawText)
                ? component.DisplayName.EvaluateText() : key.Contains("locker") ? "Locker" : key.Contains("chest") ? "Chest" : "Cargo container";
        return new(min, max, category, faces, routes, access, label,
            block.HealthIntegrity < 1f || block.BuildProgress < 1f);
    }

    // Physical routing block kinds in the SP and Play Test catalogs. A machine
    // with cargo ports (or a user-defined name containing "conveyor") isn't a pipe.
    private static readonly HashSet<Guid> ConveyorKinds =
    [
        new("b99381b9-7254-485e-af82-ab19e7a89fcb"), // end adapter
        new("3f3f7f14-593f-48fb-a997-6ee2b65604c4"), // short adapter (Play Test)
        new("70342282-3666-47da-a240-fe5d5b644aad"), // straight adapter
        new("9db7b498-a93f-4af1-a84f-a07d713c9b38"), new("688e06af-e4ca-46de-9cc2-5becf68ef45a"), // bends
        new("64a7c995-0e05-42af-b55e-00330861200a"), new("12ea3c39-28e4-4e82-ae37-68d4cb9d16ce"), // crosses
        new("83b65b40-dcd3-4ac7-92b7-a3b011ca61db"), new("69608a4e-b212-4517-83fd-77cc3ac3ba28"), // junctions
        new("26eb5c6c-e166-44dc-8309-e256a7a7d10f"), new("4a21cad3-bc97-4cfe-ac62-01cbf5f67694"), // tees
        new("06ad0dd8-f803-4da9-82ff-d9d367b1a869"), // short
        new("d03f77c8-5821-4fce-9685-0620424e8bba"), new("4047c031-7fe0-4c10-a688-773718bddaba"), // slices
        new("23b640ab-15de-4ed4-ab2d-9ab5835800bb"), new("23ee109d-a3df-4716-bdc2-38b0cf97242e"), // straight
        new("3bb68f8c-5939-40b5-9f57-0c8b1abb425f"), // wall insert
        new("1e416f89-bd91-4bae-b348-9179b04f6333") // sorter
    ];

    private static readonly Guid SorterLarge=new("633e6a92-7629-4da5-aa7a-5e42c728be32");
    private static readonly Guid SorterSmall=new("b80ca429-e79e-4424-ab47-9cb8eab6bf37");
    private static bool IsConveyorPath(CubeBlockComponent block) =>
        block.Definition.BlockKind?.Guid is Guid id && ConveyorKinds.Contains(id) ||
        block.Definition.Guid==SorterLarge || block.Definition.Guid==SorterSmall;

    private static string BlockCategory(string key) => key.Contains("assembler") || key.Contains("fabricator") ? "Assemblers"
        : key.Contains("refinery") ? "Refineries"
        : key.Contains("door") || key.Contains("airlock") ? "Doors" : "";

    private static void AdvanceRooms(long now)
    {
        // Independent time slices keep a large station from starving the cabin.
        var near = fpsRooms.Values.ToArray();
        var far = fpsWide.Values.ToArray();
        Advance(near, ref nextRoom);
        Advance(far, ref nextWide);
        // Pair only scans of the same grid. Keep live game objects off the worker.
        var updated = new List<RoomSnapshot>(near.Length + far.Length);
        foreach (var room in near)
        {
            var snapshot = room.Snapshot();
            if (fpsWide.TryGetValue(room.Storage, out var wide))
                snapshot = snapshot with { Range = wide.Range, OuterCells = wide.Snapshot().Cells };
            updated.Add(snapshot);
        }
        foreach (var room in far)
            if (!fpsRooms.ContainsKey(room.Storage)) updated.Add(room.Snapshot());
        if (!updated.SequenceEqual(roomFrames)) roomFrames = updated.ToArray();

        void Advance(RoomScan[] scans, ref int cursor)
        {
            long started = Stopwatch.GetTimestamp();
            int idle = 0;
            for (int i = 0; i < 16 && idle < scans.Length; i++)
            {
                cursor %= scans.Length;
                if (scans[cursor++].ReadNext(now, started)) idle = 0;
                else idle++;
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 1) break;
            }
        }
    }

    // Worker thread. Deduplicate large blocks which straddle cells, then spend
    // the face budget on the closest real shapes before falling back to boxes.
    private static IEnumerable<FpsGrid> RoomGeometry(RoomSnapshot[] rooms)
    {
        int remainingFaces = 1280;
        foreach (var room in rooms)
        {
            var seen = new HashSet<(Vector3D, Vector3D)>();
            var boxes = new List<(string,Vector3D,Vector3D,bool)>();
            var access = new List<Vector3D>();
            var storage = new List<(Vector3D,string)>();
            var routes = new List<ConveyorSegment>();
            var faces = new List<Vector3D[]>();
            var damagedFaces = new List<Vector3D[]>();
            Vector3D World(Vector3D cell) => WorldTransform.Transform(cell, room.Transform);
            double Distance(RoomPart part) =>
                (Vector3D.Min(Vector3D.Max(room.Local, part.Min), part.Max) - room.Local).LengthSquared();
            // One ownership decision per snapshot. Prefer detailed inner samples,
            // use the wide pass during handoff, and merge decks across the seam.
            var candidates = room.Cells.SelectMany(items => items);
            if (room.OuterCells != null)
                candidates = candidates.Concat(room.OuterCells.SelectMany(items => items));
            int inner = 0, outer = 0;
            foreach (var part in candidates.Where(p => seen.Add((p.Min,p.Max)))
                         .Where(p => Distance(p) <= room.Range * room.Range).OrderBy(Distance))
            {
                if (Distance(part) <= 100)
                {
                    if (++inner > PartsPerBand) continue;
                }
                else if (++outer > PartsPerBand) break;
                if (part.Faces.Length > 0 && part.Faces.Length <= remainingFaces)
                {
                    var target = part.Damaged ? damagedFaces : faces;
                    foreach (var face in part.Faces) target.Add(face.Select(World).ToArray());
                    remainingFaces -= part.Faces.Length;
                }
                else boxes.Add((part.Category,part.Min,part.Max,part.Damaged));
                if (part.Access is { } marker) access.Add(World(marker));
                if (part.Label != null) storage.Add((World((part.Min + part.Max) * .5), part.Label));
                foreach (var segment in part.Routes)
                    routes.Add(new(World(segment.Start), World(segment.End), segment.Radius, segment.Isolated));
            }
            yield return new(room.Transform, boxes.ToArray(), access.ToArray(), routes.ToArray(), faces.ToArray(), damagedFaces.ToArray(),
                storage.ToArray(), room.Mobile);
        }
    }
}
