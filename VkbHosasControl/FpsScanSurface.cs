using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class FpsRadarWindow
{
    // Only the desktop MFD touches this buffer. Resolve solids by actual depth,
    // then let the existing equipment and hazard overlays draw through them.
    private sealed partial class ScanSurface
    {
        internal static readonly Brush Background = Paint(255, 5, 11, 17);
        private readonly record struct Vertex(float X, float Y, float InvDepth, float Light);
        private readonly record struct Return(Vector3 Normal, (ScreenPoint Screen, double Depth) Projection, int Support);
        private readonly Dictionary<RadarPoint, Return> returns = new();
        private readonly List<(RadarPoint A, RadarPoint B, RadarPoint C, Vector3 Normal, bool NearShell)> facets = [];
        private readonly int[] rock = new int[256], station = new int[256], ship = new int[256];
        private WriteableBitmap? bitmap;
        private float[] depth = [], foregroundDepth = [];
        private int[] pixels = [], foreground = [];
        private int width, height;
        private float sx, sy, range;
        private float chestX, chestY, chestDepth, radiusSquared;
        private bool hasForeground;

        internal void SetColors(Color terrain, Color fixedGrid, Color mobileGrid)
        {
            for (int i = 0; i < 256; i++)
            {
                rock[i] = Tint(terrain, i / 190d);
                station[i] = Tint(fixedGrid, i / 190d);
                ship[i] = Tint(mobileGrid, i / 190d);
            }
            static int Tint(Color color, double brightness)
            {
                int Channel(byte c) => (int)Math.Min(255, c * brightness);
                return unchecked((int)0xff000000) | (Channel(color.R) << 16) | (Channel(color.G) << 8) | Channel(color.B);
            }
        }

        internal void Begin(Rect bounds, int meters)
        {
            // Bound work on maximized displays, including multi-monitor setups.
            double scale = Math.Min(1, Math.Sqrt(540000 / (bounds.Width * bounds.Height)));
            int w = Math.Max(1, (int)Math.Round(bounds.Width * scale));
            int h = Math.Max(1, (int)Math.Round(bounds.Height * scale));
            if (w != width || h != height)
            {
                width = w; height = h;
                bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
                depth = new float[w * h];
                foregroundDepth = new float[w * h];
                pixels = new int[w * h];
                foreground = new int[w * h];
            }
            sx = (float)(width / bounds.Width);
            sy = (float)(height / bounds.Height);
            range = meters;
            Array.Clear(depth);
            Array.Clear(pixels);
            if (hasForeground) Array.Clear(foregroundDepth);
            hasForeground = false;
        }

        internal void Terrain(RadarPoint[][] mesh, Func<RadarPoint,(ScreenPoint Screen, double Depth)> project,
            Vector3 toCamera)
        {
            returns.Clear();
            facets.Clear();
            var chest = project(new RadarPoint(0, 0, .9));
            chestX = (float)chest.Screen.X * sx;
            chestY = (float)chest.Screen.Y * sy;
            chestDepth = 1 / (1 + ((float)chest.Depth - .18f) / range);
            float radius = .26f * Math.Min(width, height);
            radiusSquared = radius * radius;
            // Orient normals toward the player. Orbiting outside the tunnel
            // then cuts away the near shell and reveals the inside of the far wall.
            var eye = new Vector3(0, 0, 1.55f);
            foreach (var face in mesh)
            {
                if (face.Length != 3) continue;
                var a = Position(face[0]);
                var n = Vector3.Cross(Position(face[1]) - a, Position(face[2]) - a);
                float length = n.Length();
                if (length < 1e-6f) continue;
                n /= length;
                if (Vector3.Dot(n, eye - a) < 0) n = -n;
                Accumulate(face[0], n); Accumulate(face[1], n); Accumulate(face[2], n);
                facets.Add((face[0], face[1], face[2], n, Vector3.Dot(n, toCamera * range - a) <= 0));
            }
            foreach (var (a,b,c,n,shell) in facets)
                Triangle(Lit(a,n), Lit(b,n), Lit(c,n), rock, shell);
            // Unsupported returns stay as faint samples, never filled strips.
            foreach (var face in mesh)
            {
                if (face.Length != 1) continue;
                var p = Project(project(face[0]), 0);
                int x = (int)p.X, y = (int)p.Y;
                if ((uint)x < width && (uint)y < height && depth[y * width + x] == 0)
                    pixels[y * width + x] = rock[136];
            }

            static Vector3 Position(RadarPoint p) => new((float)p.X, (float)p.Y, (float)p.Elevation);
            void Accumulate(RadarPoint point, Vector3 normal)
            {
                if (returns.TryGetValue(point, out var old))
                    returns[point] = new(old.Normal + normal, old.Projection, old.Support + 1);
                else returns.Add(point, new(normal, project(point), 1));
            }
            Vertex Lit(RadarPoint point, Vector3 face)
            {
                var sample = returns[point];
                float length = sample.Normal.Length();
                var normal = length > .001f ? sample.Normal / length : face;
                if (Vector3.Dot(normal, face) < .55f) normal = face;
                float key = Vector3.Dot(normal, new(-.48f, -.33f, .81f));
                float facing = Math.Max(0, Vector3.Dot(normal, toCamera));
                float reach = Math.Min(1, (Position(point) - eye).Length() / range);
                float light = (119 + 64 * key + 34 * facing) * (1 - .58f * reach);
                // Let isolated edges fall away gradually at the end of a scan.
                if (sample.Support < 4) light *= 1 - Math.Min(1, reach * 2) * (4 - sample.Support) * .22f;
                return Project(sample.Projection, light);
            }
        }

        internal void GridTriangle((ScreenPoint Screen, double Depth) a, (ScreenPoint Screen, double Depth) b,
            (ScreenPoint Screen, double Depth) c, Vector3 u, Vector3 v, bool mobile)
        {
            // Hard normals on machinery preserve steps, sloped panels and corners.
            var normal = Vector3.Cross(u,v);
            float light = 82 + 114 * Math.Abs(Vector3.Dot(normal, new(-.48f, -.33f, .81f))) /
                Math.Max(1e-6f, normal.Length());
            Triangle(Project(a, light), Project(b, light), Project(c, light), mobile ? ship : station);
        }

        private Vertex Project((ScreenPoint Screen, double Depth) p, float light)
        {
            float inverse = 1 / Math.Max(.1f, 1 + (float)p.Depth / range);
            return new((float)p.Screen.X * sx, (float)p.Screen.Y * sy, inverse, light * inverse);
        }

        private void Triangle(Vertex a, Vertex b, Vertex c, int[] palette, bool shell = false)
        {
            // Increment barycentric weights across scanlines. Inverse depth
            // keeps lighting continuous even on long foreshortened surfaces.
            float ux = b.X-a.X, uy = b.Y-a.Y, vx = c.X-a.X, vy = c.Y-a.Y;
            float det = ux*vy - uy*vx;
            if (!float.IsFinite(det) || Math.Abs(det) < .001f) return;
            int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.X,Math.Min(b.X,c.X))));
            int x1 = Math.Min(width-1, (int)MathF.Ceiling(Math.Max(a.X,Math.Max(b.X,c.X))));
            int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y,Math.Min(b.Y,c.Y))));
            int y1 = Math.Min(height-1, (int)MathF.Ceiling(Math.Max(a.Y,Math.Max(b.Y,c.Y))));
            if (x0 > x1 || y0 > y1) return;
            float du = vy/det, dv = -uy/det;
            bool grid = ReferenceEquals(palette, station) || ReferenceEquals(palette, ship);
            bool cutaway = false;
            if (grid && Math.Max(a.InvDepth, Math.Max(b.InvDepth,c.InvDepth)) > chestDepth)
            {
                // Evaluate the face plane at the engineer, not the centre of each
                // block. Coplanar deck tiles then agree even near the camera.
                float uChest = (chestX-a.X)*du - (chestY-a.Y)*vx/det;
                float vChest = (chestX-a.X)*dv + (chestY-a.Y)*ux/det;
                cutaway = a.InvDepth + uChest*(b.InvDepth-a.InvDepth) + vChest*(c.InvDepth-a.InvDepth) > chestDepth;
            }
            for (int y = y0; y <= y1; y++)
            {
                float u = (x0+.5f-a.X)*du - (y+.5f-a.Y)*vx/det;
                float v = (x0+.5f-a.X)*dv + (y+.5f-a.Y)*ux/det;
                int k = y*width+x0;
                for (int x = x0; x <= x1; x++, k++, u+=du, v+=dv)
                {
                    if (u < -.00005f || v < -.00005f || u+v > 1.00005f) continue;
                    float z = a.InvDepth + u*(b.InvDepth-a.InvDepth) + v*(c.InvDepth-a.InvDepth);
                    if (z <= depth[k]) continue;
                    // Keep only the nearest occluder in a separate layer. A stack of
                    // near walls must never accumulate opacity and hide the passage.
                    if (shell && z <= chestDepth) continue;
                    bool inFront = shell || (cutaway && z > chestDepth);
                    if (inFront && z <= foregroundDepth[k]) continue;
                    float light = (a.Light + u*(b.Light-a.Light) + v*(c.Light-a.Light)) / z;
                    // Subtle stationary grain avoids bands on long gradients.
                    uint noise = unchecked((uint)k * 0x9e3779b9u);
                    noise = unchecked((noise ^ noise >> 16) * 0x85ebca6bu);
                    int grain = grid ? (int)(noise >> 30) - 1 : (int)(noise >> 28) - 7;
                    int color = palette[Math.Clamp((int)(light + .5f) + grain, 0, 255)];
                    if (inFront)
                    {
                        hasForeground = true;
                        foregroundDepth[k] = z;
                        float r2 = (x-chestX)*(x-chestX) + (y-chestY)*(y-chestY);
                        float t = Math.Min(1, r2 / radiusSquared);
                        float fade = t*t*(3-2*t);
                        int alpha = (int)(12 + (grid ? 243 : 67) * fade);
                        foreground[k] = (color & 0xffffff) | (alpha << 24);
                    }
                    else
                    {
                        pixels[k] = color;
                        depth[k] = z;
                    }
                }
            }
        }

        internal void Draw(DrawingContext drawing, Rect bounds)
        {
            ResolvePixels();
            bitmap!.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
            drawing.DrawImage(bitmap, bounds);
        }

        private void ResolvePixels()
        {
            // Outline only silhouettes and actual steps in depth, never mesh edges.
            for (int i = width+1; i < pixels.Length-width-1; i++)
            {
                float z = depth[i];
                if (z == 0) continue;
                // Inverse depth varies linearly across a plane, even viewed at a
                // shallow angle. Highlight a change in slope rather than the slope itself.
                float threshold = .026f * z * z;
                if (2*z - depth[i-1] - depth[i+1] <= threshold &&
                    2*z - depth[i-width] - depth[i+width] <= threshold) continue;
                var rgb = pixels[i];
                if ((rgb & 255) > 40 || (rgb & 0xff0000) > 0x390000)
                    pixels[i] = rgb + (((~rgb) & 0x00f8f8f8) >> 3);
            }
            if (hasForeground)
            {
                for (int i = 0; i < pixels.Length; i++)
                {
                    // An adjoining side wall can tie the deck depth at a shared edge.
                    if (foregroundDepth[i] <= depth[i] + .0002f) continue;
                    int front = foreground[i];
                    int back = pixels[i] == 0 ? 0x050b11 : pixels[i];
                    int a = (int)((uint)front >> 24);
                    int rb = (((front & 0xff00ff) * a + (back & 0xff00ff) * (256-a)) >> 8) & 0xff00ff;
                    int g = (((front & 0xff00) * a + (back & 0xff00) * (256-a)) >> 8) & 0xff00;
                    pixels[i] = unchecked((int)0xff000000) | rb | g;
                }
            }
        }
    }
}
