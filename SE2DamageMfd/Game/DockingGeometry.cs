using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

internal static class DockingGeometry
{
    internal static (Vector3D Min, Vector3D Max)[] Merge(List<(Vector3D Min, Vector3D Max)> blocks)
    {
        // Join only touching boxes with matching cross-sections, leaving gaps and the hull profile intact.
        int previousCount;
        do
        {
            previousCount = blocks.Count;
            for (int axis = 0; axis < 3; axis++)
            {
                var rotated = blocks.Select(box => (Min: Rotate(box.Min, axis), Max: Rotate(box.Max, axis)));
                var merged = new List<(Vector3D Min, Vector3D Max)>(blocks.Count);
                foreach (var stripe in rotated.GroupBy(box => (box.Min.Y, box.Min.Z, box.Max.Y, box.Max.Z)))
                {
                    (Vector3D Min, Vector3D Max)? run = null;
                    foreach (var box in stripe.OrderBy(box => box.Min.X))
                    {
                        if (run is { } prior && box.Min.X == prior.Max.X)
                            run = (prior.Min, box.Max);
                        else
                        {
                            if (run is { } complete) Add(complete);
                            run = box;
                        }
                    }
                    if (run is { } final) Add(final);
                }
                blocks = merged;
                void Add((Vector3D Min, Vector3D Max) box)
                    => merged.Add((Rotate(box.Min, (3 - axis) % 3), Rotate(box.Max, (3 - axis) % 3)));
            }
        } while (blocks.Count < previousCount);
        return blocks.ToArray();
    }

    private static Vector3D Rotate(Vector3D vector, int shift) => shift switch
    {
        1 => new(vector.Y, vector.Z, vector.X),
        2 => new(vector.Z, vector.X, vector.Y),
        _ => vector
    };
}
