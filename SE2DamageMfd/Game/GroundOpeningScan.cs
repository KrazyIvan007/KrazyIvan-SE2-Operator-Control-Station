using System.Diagnostics;
using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;

namespace SE2DamageMfd.Game;

internal sealed class GroundOpeningScan
{
    private readonly record struct Edge(Vector3D Low, Vector3D High, double Rise);
    private static readonly BoundingBox TestBox = new(new Vector3(-.75f), new Vector3(.75f));
    private readonly List<Vector3D> openings = [];
    private Edge[] edges = [];
    private int edgeIndex, step;
    private Vector3D low, high, entry, heading;
    private long nextProbe;
    private readonly GroundDepressionScan depressions = new();
    private bool preferNearby = true;

    internal IReadOnlyList<Vector3D> Openings => openings;

    internal void Reset()
    {
        openings.Clear();
        edges = [];
        edgeIndex = step = 0;
        nextProbe = 0;
        preferNearby = true;
        depressions.Reset();
    }

    internal void Seed(double?[] heights, int size, double range, Vector3D center, Vector3D right, Vector3D forward)
    {
        var candidates = new List<Edge>();
        for (int row = 0; row < size; row++)
        for (int column = 0; column < size; column++)
        {
            int index = row * size + column;
            if (column + 1 < size) Add(index, index + 1);
            if (row + 1 < size) Add(index, index + size);
        }
        edges = candidates.OrderByDescending(edge => edge.Rise).Take(16).ToArray();
        if (edges.Length > 0) StartEdge();

        void Add(int a, int b)
        {
            if (heights[a] is not { } h1 || heights[b] is not { } h2 || Math.Abs(h1 - h2) < 12) return;
            var p1 = Position(a);
            var p2 = Position(b);
            candidates.Add(h1 < h2 ? new(p1, p2, h2 - h1) : new(p2, p1, h1 - h2));
        }

        Vector3D Position(int i) => center + right * ((2d * (i % size) / (size - 1) - 1) * range) +
            forward * ((1 - 2d * (i / size) / (size - 1)) * range);
    }

    internal void Advance(VoxelPlanetComponent planet, Vector3D up, Func<Vector3D, Vector3D?> surface,
        Vector3D subpoint, Vector3D right, Vector3D forward)
    {
        long now = Environment.TickCount64;
        if (now < nextProbe || openings.Count >= 4) return;
        long started = Stopwatch.GetTimestamp();
        try
        {
            if ((preferNearby || edgeIndex >= edges.Length) &&
                depressions.Advance(subpoint, right, forward, up, surface, AddOpening))
            {
                preferNearby = false;
                return;
            }
            if (edgeIndex >= edges.Length) return;
            preferNearby = true;
            if (step == 0)
            {
                if (surface(low) is not { } ground) { Skip(); return; }
                entry = ground;
            }
            else if (step <= 5)
            {
                var midpoint = (low + high) / 2;
                if (surface(midpoint) is not { } ground) { Skip(); return; }
                if (Vector3D.Dot(ground - entry, up) > 5) high = midpoint;
                else low = midpoint;
            }
            else if (step == 6)
            {
                if (surface(low) is not { } ground) { Skip(); return; }
                entry = ground + up * 2.5;
            }
            else
            {
                var test = step switch
                {
                    7 => entry - heading * 3,
                    8 => entry + heading * 3,
                    9 => entry + heading * 7,
                    10 => entry + heading * 7 + up * 5,
                    _ => entry + heading * 7 - up * 3.5
                };
                var transform = new WorldTransform(test, Quaternion.Identity);
                bool solid = planet.Intersect(TestBox, in transform) != ContainmentType.Disjoint;
                if (solid != (step >= 10)) { Skip(); return; }
                if (step == 11)
                {
                    AddOpening(entry);
                    Skip();
                    return;
                }
            }
            step++;
        }
        finally
        {
            nextProbe = now + (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2 ? 2000 : 100);
        }
    }

    private void AddOpening(Vector3D candidate)
    {
        if (openings.All(point => (point - candidate).LengthSquared() > 25 * 25)) openings.Add(candidate);
    }

    private void Skip()
    {
        edgeIndex++;
        if (edgeIndex < edges.Length) StartEdge();
    }

    private void StartEdge()
    {
        low = edges[edgeIndex].Low;
        high = edges[edgeIndex].High;
        heading = Vector3D.Normalize(high - low);
        step = 0;
    }
}
