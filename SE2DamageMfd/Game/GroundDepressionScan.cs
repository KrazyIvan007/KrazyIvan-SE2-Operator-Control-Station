using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

internal sealed class GroundDepressionScan
{
    private const int Radius = 6;
    private const double Spacing = 16;
    private const double MinimumDepth = 7;
    private static readonly (int X, int Y)[] Offsets =
        (from y in Enumerable.Range(-Radius, 2 * Radius + 1)
         from x in Enumerable.Range(-Radius, 2 * Radius + 1)
         orderby x * x + y * y
         select (x, y)).ToArray();
    private static readonly (int X, int Y)[] Neighbors = [(-1, 0), (1, 0), (0, -1), (0, 1)];
    private readonly Dictionary<(int X, int Y), Vector3D?> samples = [];
    private Vector3D center;
    private int next;

    internal void Reset()
    {
        samples.Clear();
        next = 0;
    }

    internal bool Advance(Vector3D subpoint, Vector3D right, Vector3D forward, Vector3D up,
        Func<Vector3D, Vector3D?> surface, Action<Vector3D> report)
    {
        if ((subpoint - center).LengthSquared() > 48 * 48) Reset();
        if (next == Offsets.Length) return false;
        if (next == 0) center = subpoint;
        var (x, y) = Offsets[next++];
        samples[(x, y)] = surface(center + right * (x * Spacing) + forward * (y * Spacing));

        Check(x, y);
        foreach (var (dx, dy) in Neighbors) Check(x + dx, y + dy);
        return true;

        void Check(int column, int row)
        {
            if (!samples.TryGetValue((column, row), out var sample) || sample is not { } bottom) return;
            foreach (var (dx, dy) in Neighbors)
                if (!samples.TryGetValue((column + dx, row + dy), out var shoulder) ||
                    shoulder is not { } rim || Vector3D.Dot(rim - bottom, up) < MinimumDepth)
                    return;
            report(bottom);
        }
    }
}
