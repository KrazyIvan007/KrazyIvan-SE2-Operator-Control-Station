using System.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed class FpsSurfaceScan
{
    private const int Size = 13;
    private const int Middle = Size / 2;
    private static readonly int[] Order = Enumerable.Range(0, Size * Size)
        .OrderBy(i => Math.Max(Math.Abs(i % Size - Middle), Math.Abs(i / Size - Middle))).ToArray();
    private Vector3D?[] samples = new Vector3D?[Size * Size];
    private Vector3D?[] previous = [];
    private Vector3D center, right, ahead, up;
    private int cursor, range;
    private long nextCycle;

    internal void Reset()
    {
        range = 0;
        cursor = 0;
        previous = [];
        Array.Clear(samples);
    }

    internal Func<GroundStaticPoint[][]> Scan(Vector3D position, Quaternion orientation, int meters,
        Func<Vector3D, GroundStaticPoint> project, double scanFraction)
    {
        var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        if (physics == null) return static () => [];
        var vertical = Vector3D.Transform(Vector3D.UnitY, orientation);
        long now = Environment.TickCount64;
        if (meters != range || Vector3D.Dot(vertical, up) < .85)
        {
            Reset();
            Start();
        }
        else if (cursor == Order.Length && (now >= nextCycle || (position - center).LengthSquared() > meters * meters * .04))
        {
            if ((position - center).LengthSquared() > meters * meters * .04)
            {
                previous = samples;
                samples = new Vector3D?[Size * Size];
                Start();
            }
            else
            {
                // Refresh the same cells in place so unchanged terrain stays visible.
                cursor = 0;
                nextCycle = now + 400;
            }
        }

        long started = Stopwatch.GetTimestamp();
        double step = range * .98 / Middle;
        int budget = (int)(26 * scanFraction);
        double budgetMs = .85 * scanFraction;
        while (cursor < Order.Length && budget-- > 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds < budgetMs)
        {
            int index = Order[cursor++];
            double x = (index % Size - Middle) * step, y = (index / Size - Middle) * step;
            double verticalRangeSquared = range * range - x * x - y * y;
            if (verticalRangeSquared <= 0) continue;
            var axis = center + right * x + ahead * y;
            double depth = Math.Sqrt(verticalRangeSquared);
            var start = axis + up * Math.Min(1.5, depth);
            samples[index] = GroundVoxelScan.FirstVoxel(physics, start, axis - up * depth);
        }
        if (cursor == Order.Length && previous.Length != 0)
            previous = [];

        bool usePrevious = cursor < Order.Length && previous.Any(point => point.HasValue);
        var active = (Vector3D?[])(usePrevious ? previous : samples).Clone();
        return BuildMesh;

        GroundStaticPoint[][] BuildMesh()
        {
            var faces = new List<GroundStaticPoint[]>();
            var projected = new GroundStaticPoint?[active.Length];
            for (int i = 0; i < active.Length; i++)
                if (active[i] is { } point && (point - position).LengthSquared() <= meters * meters)
                    projected[i] = project(point);
            for (int row = 0; row < Size - 1; row++)
            for (int column = 0; column < Size - 1; column++)
            {
                int a = row * Size + column;
                Add(a, a + 1, a + Size);
                Add(a + 1, a + Size + 1, a + Size);
            }
            return faces.ToArray();

            void Add(int a, int b, int c)
            {
                if (projected[a] is not { } first || projected[b] is not { } second || projected[c] is not { } third)
                    return;
                double maxEdge = step * 1.72;
                if ((active[a]!.Value - active[b]!.Value).LengthSquared() > maxEdge * maxEdge ||
                    (active[a]!.Value - active[c]!.Value).LengthSquared() > maxEdge * maxEdge ||
                    (active[b]!.Value - active[c]!.Value).LengthSquared() > maxEdge * maxEdge)
                    return;
                faces.Add([first, second, third]);
            }
        }

        void Start()
        {
            center = position;
            up = vertical;
            right = Vector3D.Transform(Vector3D.UnitX, orientation);
            ahead = Vector3D.Transform(-Vector3D.UnitZ, orientation);
            range = meters;
            cursor = 0;
            nextCycle = now + 400;
        }
    }
}
