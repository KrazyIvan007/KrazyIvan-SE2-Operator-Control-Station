using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class GroundRadarView
{
    private readonly ReliefSurface reliefSurface = new();

    // The map is an orthographic survey. Fit the projected samples around the ship,
    // reserving the bottom strip for the altitude key. Never invent terrain past a scan.
    private sealed class ReliefSurface
    {
        private readonly record struct Sample(float X, float Y, float Height, float Tone);
        private readonly record struct Camera(Size Area, Pose Ship, TopoOrbit Orbit, double Center, double Relief,
            double Range, double Lift, double Depth);
        private Camera? lastCamera;
        private double?[] lastHeights = [];
        private WriteableBitmap? image;
        private int[] pixels = [];
        private float[] heights = [];
        private int width, height;
        private double scale;
        private static readonly int[] Tones = BuildTones();

        internal double Draw(DrawingContext dc, Size area, Snapshot map, Pose ship, TopoOrbit orbit,
            double center, double relief, double lift, double depth, Func<Vertex,double,WpfPoint> project)
        {
            var camera = new Camera(area, ship, orbit, center, relief, map.Range, lift, depth);
            if (area.Width <= 0 || area.Height <= 0) return 1;
            if (image == null || camera != lastCamera || !map.Heights.AsSpan().SequenceEqual(lastHeights))
            {
                // Bound the desktop work even on a full-monitor MFD. Overlay text,
                // grid shapes and markers are drawn separately at display resolution.
                double ratio = Math.Min(1.5, 960 / Math.Max(1, Math.Max(area.Width, area.Height)));
                int w = Math.Max(1, (int)Math.Ceiling(area.Width * ratio));
                int h = Math.Max(1, (int)Math.Ceiling(area.Height * ratio));
                if (image == null || w != width || h != height)
                {
                    width = w;
                    height = h;
                    pixels = new int[w*h];
                    heights = new float[w*h];
                    image = new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
                }
                Array.Clear(pixels);
                Array.Fill(heights, float.NegativeInfinity);
                scale = Render(map, area, center, relief, project, orbit.Zoom, orbit.Pan.Offset(area,orbit.Zoom));
                image.WritePixels(new Int32Rect(0,0,w,h), pixels, w*4, 0);
                lastCamera = camera;
                lastHeights = map.Heights;
            }
            dc.DrawImage(image, new Rect(area));
            return scale;
        }

        internal double? Elevation(WpfPoint point,Size area)
        {
            int x=(int)(point.X*width/area.Width),y=(int)(point.Y*height/area.Height);
            if ((uint)x>=width || (uint)y>=height) return null;
            float value=heights[y*width+x];
            return float.IsFinite(value) ? value : null;
        }

        internal static double Fit(Snapshot map, Size area, double center, Func<Vertex,double,WpfPoint> project, double zoom, Vector pan)
        {
            int n=map.Size;
            double step=2d/(n-1);
            double fit = Math.Max(area.Width, area.Height);
            double inset = Math.Min(13, Math.Min(area.Width,area.Height)*.05);
            double bottom = area.Height - Math.Min(34, area.Height*.12);
            Vertex Point(int i) => new((i%n)*step-1, 1-(i/n)*step, map.Heights[i] ?? center);
            for (int i = 0; i < n*n; i++)
            {
                var v = Point(i);
                if (!double.IsFinite(v.Elevation)) continue;
                var start = project(v,0);
                var delta = project(v,1) - start;
                start -= pan; // Fit independently of the camera offset.
                if (Math.Abs(delta.X) > 1e-6)
                    fit = Math.Min(fit, ((delta.X > 0 ? area.Width-inset : inset)-start.X)/delta.X);
                if (Math.Abs(delta.Y) > 1e-6)
                    fit = Math.Min(fit, ((delta.Y > 0 ? bottom : inset)-start.Y)/delta.Y);
            }
            return Math.Max(1,fit)*zoom;
        }

        private double Render(Snapshot map, Size area, double center, double relief, Func<Vertex,double,WpfPoint> project, double zoom, Vector pan)
        {
            int n = map.Size;
            double step = 2d / (n-1);
            Vertex Point(int i) => new((i%n)*step-1, 1-(i/n)*step, map.Heights[i] ?? center);
            double fit = Fit(map,area,center,project,zoom,pan);

            // Estimate slope from adjacent readings. The light stays fixed on the
            // survey while the pilot orbits. Only measured heights generate contours.
            Span<Sample> points = stackalloc Sample[n*n];
            double spacing = Math.Max(1, step*map.Range);
            for (int i = 0; i < points.Length; i++)
            {
                var v = Point(i);
                double z = v.Elevation;
                double Neighbor(int index) => map.Heights[index] is double h && double.IsFinite(h) ? h : z;
                double dx = Neighbor(i%n == n-1 ? i : i+1) - Neighbor(i%n == 0 ? i : i-1);
                double dy = Neighbor(i/n == n-1 ? i : i+n) - Neighbor(i < n ? i : i-n);
                double tone = .5 + .82*(z-center)/relief + SlopeLight(dx,dy,spacing);
                var p = project(v,fit);
                points[i] = new((float)(p.X*width/area.Width), (float)(p.Y*height/area.Height),
                    (float)(map.Heights[i] ?? double.NaN), (float)(tone*255));
            }
            for (int row = 0; row < n-1; row++)
            for (int col = 0; col < n-1; col++)
            {
                int i = row*n+col;
                Fill(points[i], points[i+1], points[i+n+1]);
                Fill(points[i], points[i+n+1], points[i+n]);
            }
            return fit;
        }

        private static double SlopeLight(double dx, double dy, double spacing) =>
            .25 * Math.Tanh((dx*.8 + dy*.6)*3/spacing);

        // Interpolate lighting and altitude continuously across the scan. At low
        // camera angles the higher of two overlapping samples is the near one.
        private void Fill(Sample a, Sample b, Sample c)
        {
            if (!float.IsFinite(a.Height+b.Height+c.Height)) return;
            float bx = b.X-a.X, by = b.Y-a.Y, cx = c.X-a.X, cy = c.Y-a.Y;
            float det = bx*cy - by*cx;
            if (MathF.Abs(det) < .0001f) return;
            int x0 = Math.Max(0,(int)MathF.Min(a.X,MathF.Min(b.X,c.X)));
            int x1 = Math.Min(width-1,(int)MathF.Max(a.X,MathF.Max(b.X,c.X)));
            int y0 = Math.Max(0,(int)MathF.Min(a.Y,MathF.Min(b.Y,c.Y)));
            int y1 = Math.Min(height-1,(int)MathF.Max(a.Y,MathF.Max(b.Y,c.Y)));
            float ux = cy/det, uy = -cx/det, vx = -by/det, vy = bx/det;
            float dzB = b.Height-a.Height, dzC = c.Height-a.Height;
            float zx = ux*dzB+vx*dzC, zy = uy*dzB+vy*dzC;
            float slope = MathF.Sqrt(zx*zx+zy*zy);
            for (int y=y0; y<=y1; y++)
            {
                float u = (x0+.5f-a.X)*ux + (y+.5f-a.Y)*uy;
                float v = (x0+.5f-a.X)*vx + (y+.5f-a.Y)*vy;
                for (int x=x0; x<=x1; x++, u+=ux, v+=vx)
                {
                    if (u < -.0001f || v < -.0001f || u+v > 1.0001f) continue;
                    int index = y*width+x;
                    float z = a.Height + u*dzB + v*dzC;
                    if (z <= heights[index]) continue;
                    heights[index] = z;
                    int tone = (int)(a.Tone + u*(b.Tone-a.Tone) + v*(c.Tone-a.Tone));
                    int level = (int)MathF.Round(z/PlanetaryContourMeters);
                    bool major = level%5 == 0;
                    float distance = MathF.Abs(z-level*PlanetaryContourMeters);
                    int ink = Tones[Math.Clamp(tone,0,255)];
                    if (slope > .0001f && distance < Math.Min(4, slope*(major ? 1.55f : 1.1f)))
                    {
                        float alpha = Math.Clamp((major ? 1.55f : 1.1f) - distance/slope,0,1);
                        ink = Mix(ink,major ? 0xafe8eb : 0x86bfc9,alpha*(major ? .92f : .72f));
                    }
                    pixels[index] = ink;
                }
            }
        }

        private static int[] BuildTones()
        {
            int[] colors = Palette.Cast<SolidColorBrush>().Select(p =>
                (p.Color.R << 16) | (p.Color.G << 8) | p.Color.B).ToArray();
            return Enumerable.Range(0,256).Select(i =>
            {
                float index = (colors.Length-1)*i/255f;
                int low = Math.Min((int)index,colors.Length-2);
                return Mix(colors[low],colors[low+1],index-low);
            }).ToArray();
        }

        private static int Mix(int a,int b,float f)
        {
            int Channel(int shift) => (int)(((a>>shift)&255)*(1-f) + ((b>>shift)&255)*f + .5f);
            return unchecked((int)0xff000000) | (Channel(16)<<16) | (Channel(8)<<8) | Channel(0);
        }
    }
}
