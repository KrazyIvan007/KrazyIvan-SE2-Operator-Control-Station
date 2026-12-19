using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class FpsRadarWindow
{
    private sealed partial class ScanSurface
    {
        private (double Yaw, double Pitch, bool Female)? lastSuit;
        private readonly BitmapSource?[] stride = new BitmapSource?[StrideFrames+1];
        private static readonly int[] Ceramic = Material(222,235,246), Joint = Material(40,54,70),
            Rim = Material(104,129,149), Glass = Material(11,35,55), Beacon = Material(82,233,255),
            Cobalt = Material(37,106,246), Crimson = Material(225,54,49);
        private static int[] Material(int r, int g, int b) => Enumerable.Range(0,256)
            .Select(i => unchecked((int)0xff000000) | (Math.Min(255, i*r/179)<<16) |
                (Math.Min(255, i*g/179)<<8) | Math.Min(255, i*b/179)).ToArray();

        // Cache one stride and the resting pose for just the current view and suit.
        internal void DrawSuit(DrawingContext drawing, ScreenPoint feet, double yaw, double pitch,
            double scale, bool female, int step)
        {
            double size = 2.4 * scale;
            var target = new Rect(feet.X-size/2, feet.Y-.96*scale*Math.Cos(pitch)-size/2, size, size);
            if (lastSuit != (yaw,pitch,female))
            {
                Array.Clear(stride);
                lastSuit = (yaw,pitch,female);
            }
            if (stride[step+1] is { } cached)
            {
                drawing.DrawImage(cached, target);
                return;
            }
            Begin(new Rect(0,0,192,192), 4);
            bool walking = step >= 0;
            double phase = Math.Tau * step / StrideFrames;
            double swing = walking ? Math.Sin(phase) : 0, lift = walking ? Math.Cos(phase) : 0;
            // Lower the hips as the planted leg reaches out. Keep the sole level.
            double bob = -.71*(1-Math.Cos(.35*swing));
            double pivot = 0, offsetY = 0, offsetZ = 0, sin = 0, cos = 1;
            void Hinge(double height, double angle, double forward = 0, double up = 0)
            {
                pivot = height;
                offsetY = forward;
                offsetZ = up;
                (sin,cos) = Math.SinCos(angle);
            }
            double sn = Math.Sin(yaw), cs = Math.Cos(yaw), sp = Math.Sin(pitch), cp = Math.Cos(pitch);
            var accent = female ? Crimson : Cobalt;
            double shoulder = female ? .285 : .336, waist = female ? .164 : .209;
            double hips = female ? .242 : .225;

            // Pressure suit, waist seal, chest shell, harness and utility belt.
            Part(0,0,1.1, waist,.157,.30, Joint);
            Part(0,0,.88, hips,.171,.144, Rim);
            Part(0,0,.976, hips+.014,.18,.055, Joint);
            Part(0,.163,.97, .088,.038,.046, Ceramic);
            Part(0,.008,1.30, shoulder-.042,.196,.245, Ceramic);
            Part(0,.183,1.315,.061,.026,.19,accent);
            Part(0,.201,1.245,.112,.017,.043,Joint);
            Part(0,.219,1.248,.070,.01,.012,Beacon);
            Part(0,0,1.505,.196,.181,.06,Joint);
            Part(0,0,1.543,.197,.181,.029,Rim);

            // Life support with a recessed battery, two tanks and illuminated gauge.
            Part(0,-.218,1.263, .225,.122,.277, Joint);
            Part(0,-.295,1.262, .155,.082,.228, Ceramic);
            Part(0,-.356,1.258, .116,.033,.186, accent);
            Part(0,-.382,1.286, .09,.018,.068, Joint);
            Part(0,-.399,1.305, .07,.01,.018, Beacon);
            foreach (int side in new[] { -1, 1 })
            {
                double a = side*shoulder, leg = side*(female ? .128 : .146);
                Part(side*.19,-.259,1.263,.055,.08,.225,Rim);
                Part(side*.19,-.26,1.41,.056,.082,.039,accent);
                Part(side*(shoulder-.136),.14,1.329,.034,.036,.181,Joint);
                double arm = -.46*side*swing;
                Hinge(1.42, arm);
                Part(a,0,1.283,.106,.132,.187,Joint);
                Part(a,-.004,1.40,.125,.164,.127,Ceramic);
                Part(a+side*.017,0,1.439,.122,.165,.081,accent);
                Part(a+side*.023,0,1.186,.095,.107,.094,Joint);
                Hinge(1.18, arm + (walking ? .22 : 0), .24*Math.Sin(arm), .24*(1-Math.Cos(arm)));
                Part(a+side*.042,.026,1.043,.098,.113,.139,Ceramic);
                Part(a+side*.046,.038,1.076,.101,.114,.039,accent);
                Part(a+side*.048,.063,.907,.088,.103,.052,Rim);
                Part(a+side*.047,.075,.834,.076,.099,.097,Joint,true);
                double knee = Math.Max(0,side*lift);
                double thigh = .35*side*swing + .48*knee, shin = .35*side*swing - .56*knee;
                double kneeY = .36*Math.Sin(thigh), kneeZ = .36*(1-Math.Cos(thigh));
                Hinge(.86,thigh);
                Part(leg,0,.69,.114,.144,.22,Joint);
                Part(leg,.019,.708,.117,.142,.151,Ceramic);
                Part(leg+side*.077,.032,.702,.052,.125,.108,accent);
                Hinge(.50,shin,kneeY,kneeZ);
                Part(leg,.014,.502,.114,.138,.1,Joint);
                Part(leg,.117,.514,.086,.063,.089,Rim);
                Part(leg+side*.017,0,.331,.111,.129,.154,Ceramic);
                Part(leg+side*.017,0,.388,.113,.132,.045,accent);
                Hinge(.15,0,kneeY+.35*Math.Sin(shin),kneeZ+.35*(1-Math.Cos(shin)));
                Part(leg+side*.018,.035,.15,.117,.184,.115,Joint);
                Part(leg+side*.018,.062,.063,.123,.193,.054,Rim);
                Hinge(0,0);
            }
            // A rounded helmet, wraparound smoked visor and side comms.
            Part(0,0,1.726,.213,.229,.207,Ceramic,true);
            Part(0,0,1.788,.087,.226,.154,accent,true);
            Part(0,.132,1.727,.213,.14,.138,Joint,true);
            Part(0,.152,1.727,.203,.131,.117,Glass,true);
            Part(-.047,.26,1.779,.097,.015,.012,Beacon,true);
            for (int s=-1; s<=1; s+=2)
            {
                Part(s*.196,-.005,1.715,.038,.10,.093,Joint,true);
                Part(s*.221,-.005,1.715,.023,.067,.062,accent,true);
                Part(s*.238,-.005,1.715,.009,.033,.034,Beacon,true);
            }
            ResolvePixels();
            var pose = BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
            RenderOptions.SetBitmapScalingMode(pose, BitmapScalingMode.HighQuality);
            pose.Freeze();
            stride[step+1] = pose;
            drawing.DrawImage(pose,target);

            void Part(double x, double y, double z, double rx, double ry, double rz, int[] material, bool round = false)
            {
                const int segments = 12;
                Span<Vertex> ring = stackalloc Vertex[segments];
                Span<Vertex> prev = stackalloc Vertex[segments];
                int rings = round ? 8 : 5;
                for (int j=0; j<=rings; j++)
                {
                    double latitude = Math.PI * (j/(double)rings - .5);
                    double h = round ? Math.Sin(latitude) : j switch {0=>-1,1=>-.94,2=>-.68,3=>.68,4=>.94,_=>1};
                    double radius = round ? Math.Cos(latitude) : j is 0 or 5 ? 0 : j is 1 or 4 ? .78 : 1;
                    for (int i=0; i<segments; i++)
                    {
                        double angle = Math.Tau*i/segments, nx = Math.Cos(angle), ny = Math.Sin(angle);
                        double px=x+rx*radius*nx, dy=y+ry*radius*ny, dz=z+rz*h-pivot;
                        double py=offsetY+dy*cos-dz*sin, pz=pivot+offsetZ+dy*sin+dz*cos+bob-.96;
                        double f = px*sn+py*cs;
                        double lx=nx*Math.Cos(latitude), ly=ny*Math.Cos(latitude), lz=Math.Sin(latitude);
                        (ly,lz) = (ly*cos-lz*sin,ly*sin+lz*cos);
                        double light = .47*lz-.36*(lx*cs-ly*sn) + .54*(lz*sp-(lx*sn+ly*cs)*cp);
                        float l = material == Beacon ? 235 : (float)Math.Clamp(134+98*light,64,248);
                        float inv = (float)(1-(f*cp-pz*sp)*.19);
                        ring[i] = new((float)(96+80*(px*cs-py*sn)),(float)(96-80*(pz*cp+f*sp)),inv,l*inv);
                    }
                    if (j > 0)
                        for (int i=0; i<segments; i++)
                        {
                            int k=(i+1)%segments;
                            Triangle(prev[i],prev[k],ring[i],material);
                            Triangle(prev[k],ring[k],ring[i],material);
                        }
                    ring.CopyTo(prev);
                }
            }
        }
    }
}
