using System.Globalization;
using System.Windows;
using System.Windows.Media;
using XY = System.Windows.Point;

namespace VkbHosasControl;

internal static class AzeronViews
{
    internal const string First = "AzeronCyborg1", Second = "AzeronCyborg2";
    internal static bool IsKeypad(View view) => view.Device is First or Second;
    internal static readonly View[] All = [.. Keypad(First), .. Keypad(Second)];

    // The thumb and top keys are visible from the palm side. The remaining
    // switches sit behind the palm rest, so expand those towers in two views.
    private static IEnumerable<View> Keypad(string device)
    {
        bool two = device == Second;
        Point Key(string id, string label, double x, double y, HatLayout hat = HatLayout.Unspecified) =>
            new(device + "/" + id, label, x, y, Hat: hat);
        Point Photo(string id, string label, double x, double y, HatLayout hat = HatLayout.Unspecified)
        {
            // Source coordinates in the original product images rendered with Stretch.Uniform.
            double h = two ? 500 : 1396, w = two ? 500 : 1500;
            return Key(id, label, .5 + (x - w / 2) / h * 416 / 524, y / h, hat);
        }
        yield return new(device, "Knuckles and thumb", device, [
            Photo("pinky/top", "Pinky knuckle", two ? 150 : 435, two ? 114 : 258),
            Photo("ring/top", "Ring knuckle", two ? 207 : 615, two ? 96 : 235),
            Photo("middle/top", "Middle knuckle", two ? 257 : 815, two ? 86 : 202),
            Photo("index/top", "Index knuckle", two ? 293 : 1011, two ? 99 : 217),
            Photo("switch", "5-way switch", two ? 322 : 1080, two ? 220 : 551, HatLayout.FourWayClick),
            Photo("stick", two ? "Hall thumbstick" : "Thumbstick",
                two ? 355 : 1230, two ? 272 : 716, HatLayout.MiniStick),
            Photo("thumb", two ? "Thumb upper" : "Thumb paddle", two ? 435 : 1370, two ? 265 : 727),
            .. two ? new[] { Photo("thumb-lower", "Thumb lower", 411, 311) } : Array.Empty<Point>()
        ], ShowCustom:false);

        Point[] Finger(string finger, double x) => [
            Key(finger + "/flick", finger + " flick up", x, 92d/416),
            Key(finger + "/push", finger + " forward", x, 164d/416),
            Key(finger + "/down", finger + " press", x, 243d/416),
            Key(finger + "/pull", finger + " pull", x, 325d/416)
        ];
        yield return new(device, "Pinky and ring towers", "schematic:AzeronOuter", [
            .. Finger("Pinky", .305), .. Finger("Ring", .695), Key("side/pinky", "Pinky side", .102, 211d/416)
        ], ShowCustom:false);
        yield return new(device, "Middle and index towers", "schematic:AzeronInner", [
            .. Finger("Middle", .305), .. Finger("Index", .695), Key("side/index", "Index side", .898, 211d/416)
        ], ShowCustom:false);
    }

    // Left-hand layout, looking down with the knuckle paddles lifted away.
    public static DrawingImage Towers(View view)
    {
        bool outer = view.Photo == "schematic:AzeronOuter";
        var graphic = new DrawingGroup();
        using (var dc = graphic.Open())
        {
            static SolidColorBrush Ink(uint c) => new(Color.FromRgb((byte)(c >> 16),(byte)(c >> 8),(byte)c));
            static LinearGradientBrush Bevel(uint a,uint b) => new(Ink(a).Color, Ink(b).Color, 90);
            var rim = new Pen(Ink(0x48728B),1.2);
            var cap = Bevel(0x276D9C,0x133B5F);
            var glow = new Pen(Ink(0x69CBF5),1.3);
            var baseColor = Bevel(0x34495F,0x142638);
            void Box(double x,double y,double w,double h,double r,Brush color,Pen? pen = null) =>
                dc.DrawRoundedRectangle(color,pen,new Rect(x,y,w,h),r,r);
            void Label(string name,double x,double y,double size,Brush color)
            {
                var type = new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
                var text = new FormattedText(name,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,type,size,color,1);
                dc.DrawText(text,new XY(x-text.Width/2,y-text.Height/2));
            }
            Box(0,0,524,416,14,Ink(0x0C1825));
            foreach (var (x, name) in new[]{(160, outer ? "PINKY" : "MIDDLE"),(364, outer ? "RING" : "INDEX")})
            {
                Box(x-76,45,152,331,31,baseColor,rim);
                Box(x-61,56,122,304,22,Ink(0x08111C));
                Label(name,x,24,15,Ink(0xB9E7FE));
                foreach (int d in new[]{-1,1})
                {
                    Box(x+67*d-2,103,4,207,2,Ink(0x567088));
                    foreach(int y in new[]{78,334}) dc.DrawEllipse(Ink(0x0B1420),rim,new XY(x+67*d,y),4,4);
                }
                foreach (var (y, label) in new[]{(92,"FLICK UP"),(164,"FORWARD"),(243,"PRESS"),(325,"PULL")})
                {
                    int w = y==92 ? 82 : y==243 ? 112 : 102;
                    Box(x-w/2,y-25,w,56,13,Ink(0x09243B),rim);
                    Box(x-w/2,y-27,w,51,12,cap,glow);
                    Label(label,x,y-11,11,Brushes.White);
                    for(int n=-2;n<=2;n++) Box(x+n*7-1,y+9,2,7,1,Ink(0x437499));
                }
            }
            int sx=outer ? 54 : 470;
            Box(sx-20,152,40,118,13,baseColor,rim);
            Box(sx-14,161,28,100,10,cap,glow);
            Label(outer ? "‹" : "›",sx,188,21,Brushes.White);
            Label("SIDE",sx,291,11,Ink(0xB9E7FE));
            Label("PALM REST",262,395,12,Ink(0xA0B5C9));
        }
        graphic.Freeze();
        return new DrawingImage(graphic);
    }
}
