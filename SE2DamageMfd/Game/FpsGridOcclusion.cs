using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

// Built on the frame writer from the very same boxes and shaped faces sent to
// the MFD. Never query physics here. Orbiting the display cannot see through
// the deck, but the equipment overlays retain their through-wall view.
internal sealed class FpsGridOcclusion
{
    private readonly record struct Bounds(Vector3D Low, Vector3D High)
    {
        internal bool Intersects(Vector3D start, Vector3D ray)
        {
            double enter = .00001, exit = .99999;
            return Clip(start.X, ray.X, Low.X, High.X, ref enter, ref exit) &&
                   Clip(start.Y, ray.Y, Low.Y, High.Y, ref enter, ref exit) &&
                   Clip(start.Z, ray.Z, Low.Z, High.Z, ref enter, ref exit);
        }

        private static bool Clip(double start, double delta, double min, double max, ref double enter, ref double exit)
        {
            if (Math.Abs(delta) < 1e-10) return start >= min && start <= max;
            double a = (min - start) / delta, b = (max - start) / delta;
            enter = Math.Max(enter, Math.Min(a, b));
            exit = Math.Min(exit, Math.Max(a, b));
            return enter <= exit;
        }
    }

    private readonly record struct Obstacle(Bounds Box, Vector3D Origin, Vector3D X, Vector3D Y, Vector3D Z, bool Triangle)
    {
        internal bool Blocks(Vector3D eye, Vector3D ray)
        {
            if (!Box.Intersects(eye, ray)) return false;
            var offset = eye - Origin;
            if (!Triangle)
            {
                var start = Local(offset);
                // A coarse block enclosure can contain the player, e.g. an open doorway.
                if (start.X is > 0 and < 1 && start.Y is > 0 and < 1 && start.Z is > 0 and < 1) return false;
                return UnitBox.Intersects(start, Local(ray));
            }
            // Double-sided intersection with an actual collision triangle.
            var p = Vector3D.Cross(ray, Y);
            double det = Vector3D.Dot(X, p);
            if (Math.Abs(det) < 1e-10) return false;
            double u = Vector3D.Dot(offset, p) / det;
            if (u is < -1e-8 or > 1.00000001) return false;
            var q = Vector3D.Cross(offset, X);
            double v = Vector3D.Dot(ray, q) / det;
            if (v < -1e-8 || u + v > 1.00000001) return false;
            double t = Vector3D.Dot(Y, q) / det;
            return t is > .00001 and < .99999;
        }

        private static readonly Bounds UnitBox = new(new(0, 0, 0), new(1, 1, 1));
        private Vector3D Local(Vector3D v) => new(Vector3D.Dot(v, X), Vector3D.Dot(v, Y), Vector3D.Dot(v, Z));
    }

    private sealed record Node(Bounds Box, int Start, int End, Node? Left, Node? Right);
    private readonly Obstacle[] obstacles;
    private readonly Node? root;

    internal FpsGridOcclusion(IEnumerable<Vector3D[]> boxes, IEnumerable<Vector3D[]> faces)
    {
        var items = new List<Obstacle>();
        foreach (var box in boxes)
        {
            var x = box[1] - box[0];
            var y = box[2] - box[0];
            var z = box[4] - box[0];
            if (Math.Min(x.LengthSquared(), Math.Min(y.LengthSquared(), z.LengthSquared())) < 1e-10) continue;
            items.Add(new(Enclose(box), box[0], x / x.LengthSquared(), y / y.LengthSquared(), z / z.LengthSquared(), false));
        }
        foreach (var face in faces)
            if (face.Length == 3)
                items.Add(new(Enclose(face), face[0], face[1] - face[0], face[2] - face[0], default, true));
        obstacles = items.ToArray();
        root = obstacles.Length == 0 ? null : Build(0, obstacles.Length);

        static Bounds Enclose(Vector3D[] points)
        {
            var low = points[0];
            var high = low;
            foreach (var point in points)
            {
                low = Vector3D.Min(low, point);
                high = Vector3D.Max(high, point);
            }
            return new(low, high);
        }
    }

    private Node Build(int start, int end)
    {
        var bounds = obstacles[start].Box;
        for (int i = start + 1; i < end; i++)
        {
            var other = obstacles[i].Box;
            bounds = new(Vector3D.Min(bounds.Low, other.Low), Vector3D.Max(bounds.High, other.High));
        }
        if (end - start <= 6) return new(bounds, start, end, null, null);
        var size = bounds.High - bounds.Low;
        int axis = size.X >= Math.Max(size.Y, size.Z) ? 0 : size.Y >= size.Z ? 1 : 2;
        double Center(Bounds b) => axis == 0 ? b.Low.X + b.High.X : axis == 1 ? b.Low.Y + b.High.Y : b.Low.Z + b.High.Z;
        Array.Sort(obstacles, start, end - start, Comparer<Obstacle>.Create((a,b) => Center(a.Box).CompareTo(Center(b.Box))));
        int middle = (start + end) / 2;
        return new(bounds, start, end, Build(start, middle), Build(middle, end));
    }

    private bool Blocked(Node node, Vector3D eye, Vector3D ray)
    {
        if (!node.Box.Intersects(eye, ray)) return false;
        if (node.Left != null) return Blocked(node.Left, eye, ray) || Blocked(node.Right!, eye, ray);
        for (int i = node.Start; i < node.End; i++)
            if (obstacles[i].Blocks(eye, ray)) return true;
        return false;
    }

    internal GroundStaticPoint[][] Visible(GroundStaticPoint[][] mesh, Vector3D eye, Vector3D origin, Quaternion orientation)
    {
        if (root == null || mesh.Length == 0) return mesh;
        var result = new List<GroundStaticPoint[]>(mesh.Length);
        var samples = new Dictionary<GroundStaticPoint, bool>();
        foreach (var face in mesh)
        {
            if (face.Length == 3) Add(face, 0);
            else if (face.Length > 0 && !Hidden(face[0])) result.Add(face);
        }
        return result.ToArray();

        bool Hidden(GroundStaticPoint point)
        {
            if (samples.TryGetValue(point, out var hidden)) return hidden;
            var offset = Vector3D.Transform(new Vector3D(point.X, point.Elevation, -point.Y), orientation);
            return samples[point] = Blocked(root, eye, (origin - eye) + offset);
        }

        static GroundStaticPoint Mid(GroundStaticPoint a, GroundStaticPoint b) =>
            new((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Elevation + b.Elevation) / 2);

        void Add(GroundStaticPoint[] face, int depth)
        {
            var a = face[0]; var b = face[1]; var c = face[2];
            var center = new GroundStaticPoint((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3,
                (a.Elevation + b.Elevation + c.Elevation) / 3);
            bool covered = Hidden(center);
            // Split only across a silhouette. Whole-triangle rejection otherwise
            // removes large swathes of open terrain at the longer scan ranges.
            if (depth < 2 && (Hidden(a) != covered || Hidden(b) != covered || Hidden(c) != covered))
            {
                var ab = Mid(a, b); var bc = Mid(b, c); var ca = Mid(c, a);
                Add([a, ab, ca], depth + 1);
                Add([ab, b, bc], depth + 1);
                Add([ca, bc, c], depth + 1);
                Add([ab, bc, ca], depth + 1);
            }
            else if (!covered) result.Add(face);
        }
    }
}
