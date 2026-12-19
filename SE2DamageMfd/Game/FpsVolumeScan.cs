using System.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using SE2Core;

namespace SE2DamageMfd.Game;

// A single first-return surface around the eye. Six angular patches share
// their boundary rays so the seams also share positions and shading normals.
internal sealed class FpsVolumeScan
{
    private const int Radius = 6;
    private readonly record struct Cell(int A, int B, int C, int D);
    private static readonly Vector3D[] Rays;
    private static readonly Cell[] Coarse, Fine;
    private static readonly int InitialCount;

    static FpsVolumeScan()
    {
        var ids = new Dictionary<(int X, int Y, int Z), int>();
        var rays = new List<Vector3D>();
        Coarse = Cells(2);
        InitialCount = rays.Count;
        Fine = Cells(1);
        Rays = rays.ToArray();

        Cell[] Cells(int step)
        {
            var cells = new List<Cell>();
            for (int y = -Radius; y < Radius; y += step)
            for (int x = -Radius; x < Radius; x += step)
            for (int side = 0; side < 6; side++)
            {
                int Index(int u, int v)
                {
                    var key = side switch
                    {
                        0 => (u, v, Radius), 1 => (u, v, -Radius),
                        2 => (u, Radius, v), 3 => (u, -Radius, v),
                        4 => (Radius, u, v), _ => (-Radius, u, v)
                    };
                    if (ids.TryGetValue(key, out var id)) return id;
                    ids.Add(key, id = rays.Count);
                    // A little more angular resolution along the six axes helps
                    // resolve distant returns when looking down a long passage.
                    static double Angle(int i)
                    {
                        double x = i / (double)Radius;
                        return Math.Tan(x * (.6 + .4 * Math.Abs(x)) * Math.PI / 4);
                    }
                    rays.Add(Vector3D.Normalize(new Vector3D(Angle(key.Item1), Angle(key.Item2), Angle(key.Item3))));
                    return id;
                }
                cells.Add(new(Index(x,y), Index(x+step,y), Index(x,y+step), Index(x+step,y+step)));
            }
            return cells.ToArray();
        }
    }

    private Vector3D?[] pending = new Vector3D?[Rays.Length];
    private Vector3D[] normals = new Vector3D[Rays.Length], completedNormals = [];
    private Vector3D?[]? complete;
    private Vector3D origin, completedOrigin;
    private Quaternion orientation;
    private int cursor;
    private long refresh;
    private bool enclosed;

    internal void Reset()
    {
        cursor = 0;
        complete = null;
        completedNormals = [];
        enclosed = false;
        Array.Clear(pending);
    }

    internal Func<GroundStaticPoint[][]> Scan(Vector3D eye, Vector3D position, Quaternion view, int range,
        Func<Vector3D, GroundStaticPoint> project, double fraction, out bool interior)
    {
        interior = false;
        var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if (physics == null) return static () => [];
        long now = Environment.TickCount64;
        double moved = (eye - origin).LengthSquared();
        if (moved > range * range) Reset();
        // Never restart in the middle of a sweep just because the player is walking.
        if (cursor == Rays.Length && (now >= refresh || moved > 2.25)) cursor = 0;
        if (cursor == 0)
        {
            origin = eye;
            // Turning in place must not move the ray lattice over static rock.
            if (complete == null) orientation = view;
            refresh = now + 800;
            Array.Clear(pending);
        }
        // Reuse the former upward scan budget. Underground the floor pass
        // is unnecessary, so spend its share on the full sphere instead.
        int limit = (int)((enclosed ? 88 : 62) * fraction);
        double budget = (enclosed ? 2.1 : 1.25) * fraction;
        long started = Stopwatch.GetTimestamp();
        while (cursor < Rays.Length && limit-- > 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds < budget)
        {
            var end = origin + Vector3D.Transform(Rays[cursor], orientation) * range;
            pending[cursor] = GroundVoxelScan.FirstVoxel(physics, origin, end, out normals[cursor]);
            cursor++;
            if ((cursor == InitialCount && complete == null) || cursor == Rays.Length)
            {
                completedOrigin = origin;
                complete = cursor == Rays.Length ? pending : pending[..InitialCount];
                completedNormals = cursor == Rays.Length ? normals : normals[..InitialCount];
                if (cursor == Rays.Length)
                {
                    pending = new Vector3D?[Rays.Length];
                    normals = new Vector3D[Rays.Length];
                }
                int above = 0;
                for (int i = 0; i < InitialCount; i++)
                    if (Rays[i].Y > .25 && complete[i].HasValue) above++;
                enclosed = above >= (enclosed ? 5 : 10);
            }
        }
        interior = enclosed;
        var captured = complete;
        var capturedNormals = completedNormals;
        var eyeAtScan = completedOrigin;
        return captured == null ? static () => [] : () => Mesh(captured, capturedNormals, eyeAtScan, position, range, project);
    }

    private static GroundStaticPoint[][] Mesh(Vector3D?[] hits, Vector3D[] normals, Vector3D eye, Vector3D position, int range,
        Func<Vector3D, GroundStaticPoint> project)
    {
        var points = new GroundStaticPoint?[hits.Length];
        var distances = new double[hits.Length];
        var used = new bool[hits.Length];
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] is not { } hit || (hit - position).LengthSquared() > range * range) continue;
            distances[i] = (hit - eye).Length();
            if (distances[i] > .025) points[i] = project(hit);
        }
        var cells = hits.Length == InitialCount ? Coarse : Fine;
        var faces = new List<GroundStaticPoint[]>(cells.Length * 2);
        foreach (var (a,b,c,d) in cells)
        {
            // Split along the shorter valid diagonal. A missing corner should
            // not discard the other three, or stretch a sheet across an opening.
            if (Span(a,d) < Span(b,c))
            {
                Add(a,b,d); Add(a,d,c);
            }
            else
            {
                Add(a,b,c); Add(b,d,c);
            }
        }
        for (int i = 0; i < points.Length; i++)
            if (!used[i] && points[i] is { } p) faces.Add([p]);
        return faces.ToArray();

        double Span(int a, int b) => points[a] == null || points[b] == null || !Connected(a,b) ? double.PositiveInfinity
            : (hits[a]!.Value - hits[b]!.Value).LengthSquared();

        bool Connected(int a, int b)
        {
            double near = Math.Min(distances[a], distances[b]);
            double spacing = near * (Rays[a] - Rays[b]).Length();
            double jump = Math.Abs(distances[a] - distances[b]);
            if (jump <= Math.Clamp(.12 + 2.5 * spacing, .18, near * .5 + .18)) return true;
            // A grazing ray can land far down the same tunnel wall. Both
            // measured normals must agree and be nearly tangent to the edge.
            if (jump > near * .88 || Vector3D.Dot(normals[a], normals[b]) < .68) return false;
            var edge = hits[a]!.Value - hits[b]!.Value;
            double tolerance = .12 + .19 * edge.Length();
            return Math.Abs(Vector3D.Dot(normals[a], edge)) < tolerance &&
                Math.Abs(Vector3D.Dot(normals[b], edge)) < tolerance;
        }

        void Add(int a, int b, int c)
        {
            if (points[a] is not { } pa || points[b] is not { } pb || points[c] is not { } pc ||
                !Connected(a,b) || !Connected(a,c) || !Connected(b,c)) return;
            used[a] = used[b] = used[c] = true;
            faces.Add([pa,pb,pc]);
        }
    }
}
