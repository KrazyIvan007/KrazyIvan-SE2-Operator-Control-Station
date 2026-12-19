namespace SE2DamageMfd.Game;

internal static class FpsVoxelMesh
{
    internal static GroundStaticPoint[][] Combine(GroundStaticPoint[][] floor, GroundStaticPoint[][] ceiling,
        GroundStaticPoint[][] surrounding, int range)
    {
        var mesh = new List<GroundStaticPoint[]>(floor.Length + ceiling.Length + surrounding.Length);
        mesh.AddRange(floor);
        mesh.AddRange(ceiling);
        if (mesh.Count == 0) return surrounding;

        // Both scans can hit the same ground. Index the height-field triangles and
        // retain radial faces only when they add coverage or show a separate surface.
        double cell = Math.Max(2, range / 6d);
        double tolerance = Math.Clamp(range * .025, .35, 1.5);
        var index = new Dictionary<(int, int), List<GroundStaticPoint[]>>();
        foreach (var face in mesh)
        {
            if (face.Length != 3) continue;
            int left = Bin(face.Min(point => point.X)), right = Bin(face.Max(point => point.X));
            int bottom = Bin(face.Min(point => point.Y)), top = Bin(face.Max(point => point.Y));
            for (int x = left; x <= right; x++)
            for (int y = bottom; y <= top; y++)
            {
                if (!index.TryGetValue((x, y), out var triangles)) index[(x, y)] = triangles = [];
                triangles.Add(face);
            }
        }
        foreach (var face in surrounding)
        {
            if (face.Length == 0) continue;
            if (face.All(Covered) && Covered(new(face.Average(point => point.X), face.Average(point => point.Y),
                    face.Average(point => point.Elevation)))) continue;
            mesh.Add(face);
        }
        return mesh.ToArray();

        int Bin(double value) => (int)Math.Floor(value / cell);

        bool Covered(GroundStaticPoint point)
        {
            if (!index.TryGetValue((Bin(point.X), Bin(point.Y)), out var triangles)) return false;
            foreach (var triangle in triangles)
            {
                var a = triangle[0];
                var b = triangle[1];
                var c = triangle[2];
                double ux = b.X - a.X, uy = b.Y - a.Y;
                double vx = c.X - a.X, vy = c.Y - a.Y;
                double d = ux * vy - uy * vx;
                if (Math.Abs(d) < 1e-5) continue;
                double x = point.X - a.X, y = point.Y - a.Y;
                double u = (x * vy - y * vx) / d, v = (ux * y - uy * x) / d;
                if (u < -.015 || v < -.015 || u + v > 1.015) continue;
                double height = a.Elevation + u * (b.Elevation - a.Elevation) + v * (c.Elevation - a.Elevation);
                if (Math.Abs(height - point.Elevation) <= tolerance) return true;
            }
            return false;
        }
    }
}
