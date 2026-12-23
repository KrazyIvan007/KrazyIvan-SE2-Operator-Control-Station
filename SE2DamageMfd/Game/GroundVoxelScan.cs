using System.Diagnostics;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed class GroundVoxelScan
{
    private const int SideCount = 6;
    private static readonly StringId VoxelLayer = StringId.Get("Voxels");
    private readonly int size, center;
    private readonly (int X, int Y)[] sampleOrder;
    private readonly Vector3D?[] samples;
    private Vector3D?[]? lastComplete;
    private Vector3D origin;
    private Quaternion orientation;
    private double scanRange;
    private int cursor;
    private long restartAt;
    private bool holdPrevious;

    private readonly double recenterFraction;

    internal GroundVoxelScan(int size = 17, double recenterFraction = .2)
    {
        this.size = size;
        this.recenterFraction = recenterFraction;
        center = size / 2;
        sampleOrder = Enumerable.Range(0, size * size)
            .Select(i => (X: i % size, Y: i / size))
            .OrderBy(point => Math.Max(Math.Abs(point.X - center), Math.Abs(point.Y - center))).ToArray();
        samples = new Vector3D?[size * size * SideCount];
    }

    internal void Reset()
    {
        if (scanRange == 0) return;
        scanRange = 0;
        lastComplete = null;
        holdPrevious = false;
        Array.Clear(samples);
    }

    internal GroundStaticPoint[][] Capture(Vector3D position, Quaternion view, double range,
        Func<Vector3D, GroundStaticPoint> project, double scanFraction) =>
        Scan(position, view, range, project, 1.7 * scanFraction, background: false,
            rayLimit: (int)Math.Ceiling(48 * scanFraction))();

    internal Func<GroundStaticPoint[][]> Scan(Vector3D position, Quaternion view, double range,
        Func<Vector3D, GroundStaticPoint> project, double budgetMs, bool background, int rayLimit = 48)
    {
        var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if (physics == null) return static () => [];
        long now = Environment.TickCount64;
        double recenterDistance = range * recenterFraction;
        if (range != scanRange || (position - origin).LengthSquared() > recenterDistance * recenterDistance)
        {
            if (range != scanRange) lastComplete = null;
            holdPrevious = lastComplete != null;
            origin = position;
            orientation = view;
            scanRange = range;
            cursor = 0;
            Array.Clear(samples);
        }
        else if (cursor == samples.Length && now >= restartAt)
        {
            if (!background)
            {
                // Never triangulate across two sweeps from different poses.
                holdPrevious = lastComplete != null;
                Array.Clear(samples);
                origin = position;
                orientation = view;
            }
            cursor = 0;
        }
        long started = Stopwatch.GetTimestamp();
        for (int count = 0; count < rayLimit && cursor < samples.Length &&
            Stopwatch.GetElapsedTime(started).TotalMilliseconds < budgetMs; count++)
        {
            int side = cursor % SideCount;
            var (x, y) = sampleOrder[cursor++ / SideCount];
            double u = (x - center) / (double)center, v = (y - center) / (double)center;
            var ray = side switch
            {
                0 => new Vector3D(u, v, -1),
                1 => new Vector3D(u, v, 1),
                2 => new Vector3D(u, -1, v),
                3 => new Vector3D(u, 1, v),
                4 => new Vector3D(-1, u, v),
                _ => new Vector3D(1, u, v)
            };
            var endpoint = origin + Vector3D.Transform(Vector3D.Normalize(ray), orientation) * range;
            samples[Index(side, x, y)] = FirstVoxel(physics, origin, endpoint);
            if (cursor == samples.Length)
            {
                restartAt = now + 500;
                holdPrevious = false;
                lastComplete = samples.Any(point => point.HasValue) ? (Vector3D?[])samples.Clone() : null;
            }
        }

        var scan = holdPrevious && lastComplete is { } complete && complete.Any(point =>
                point is { } hit && (hit - position).LengthSquared() <= range * range)
                ? complete : background ? (Vector3D?[])samples.Clone() : samples;
        return BuildMesh;

        GroundStaticPoint[][] BuildMesh()
        {
            var projected = new GroundStaticPoint?[scan.Length];
            var used = new bool[scan.Length];
            for (int i = 0; i < scan.Length; i++)
                if (scan[i] is { } point && (point - position).LengthSquared() <= range * range)
                    projected[i] = project(point);
            var faces = new List<GroundStaticPoint[]>();
            for (int side = 0; side < SideCount; side++)
            for (int y = 0; y < size - 1; y++)
            for (int x = 0; x < size - 1; x++)
            {
                int index = Index(side, x, y);
                int b = index + 1, c = index + size, d = index + size + 1;
                // Choose a supported diagonal. Keep the same edge-length test
                // so an isolated return cannot bridge two separate surfaces.
                if (projected[index] != null && projected[d] != null &&
                    (projected[b] == null || projected[c] == null ||
                     (scan[index]!.Value-scan[d]!.Value).LengthSquared() < (scan[b]!.Value-scan[c]!.Value).LengthSquared()))
                {
                    AddFace(index,b,d);
                    AddFace(index,d,c);
                }
                else
                {
                    AddFace(index,b,c);
                    AddFace(b,d,c);
                }
            }
            for (int i = 0; i < projected.Length; i++)
                if (!used[i] && projected[i] is { } point) faces.Add([point]);
            return faces.ToArray();

            void AddFace(int a, int b, int c)
            {
                if (projected[a] is not { } pa || projected[b] is not { } pb || projected[c] is not { } pc) return;
                var wa = scan[a]!.Value;
                var wb = scan[b]!.Value;
                var wc = scan[c]!.Value;
                double near = Math.Min((wa - position).Length(), Math.Min((wb - position).Length(), (wc - position).Length()));
                double maxEdge = Math.Max(3, near * .32 * 8 / center);
                if ((wa - wb).LengthSquared() > maxEdge * maxEdge || (wb - wc).LengthSquared() > maxEdge * maxEdge ||
                    (wc - wa).LengthSquared() > maxEdge * maxEdge) return;
                used[a] = used[b] = used[c] = true;
                faces.Add([pa, pb, pc]);
            }
        }
    }

    private int Index(int side, int x, int y) => (side * size + y) * size + x;

    internal static Vector3D? FirstVoxel(IPhysics physics, Vector3D start, Vector3D end) =>
        FirstVoxel(physics, start, end, out _);

    internal static Vector3D? FirstVoxel(IPhysics physics, Vector3D start, Vector3D end, out Vector3D normal)
    {
        normal = default;
        var args = RayCastArgs.CreateFromTo(start, end);
        using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS Topo Radar voxel scan");
        physics.CastRay(hits, in args, CollisionPreset.Bodies);
        double nearest = double.PositiveInfinity;
        Vector3D? point = null;
        foreach (var hit in hits)
        {
            if (!double.IsFinite(hit.Fraction) || !double.IsFinite(hit.Position.LengthSquared()) ||
                hit.Fraction < 0 || hit.Fraction > 1 || hit.Fraction >= nearest ||
                !physics.TryGetEntityLayer(hit.Body, out var layer) || layer != VoxelLayer) continue;
            nearest = hit.Fraction;
            point = hit.Position;
            normal = new Vector3D(hit.Normal.X, hit.Normal.Y, hit.Normal.Z);
        }
        return point;
    }
}
