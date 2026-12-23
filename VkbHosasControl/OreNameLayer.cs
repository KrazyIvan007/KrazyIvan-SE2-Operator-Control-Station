using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ScanPixel = System.Windows.Point;

namespace VkbHosasControl;

// The same screen coordinates drive the scan raster, hover targets and callouts.
// Draw in device-independent units so zooming the rock doesn't enlarge the text.
internal sealed class OreNameLayer : FrameworkElement
{
    private readonly List<(ScanPixel At, string Name, bool Sample)> marks = [];
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Detected = new SolidColorBrush(Color.FromRgb(118,255,173));
    private static readonly Brush Possible = new SolidColorBrush(Color.FromRgb(255,184,76));
    private static readonly Brush Back = new SolidColorBrush(Color.FromArgb(239,8,21,32));

    internal void Clear() { marks.Clear(); InvalidateVisual(); }
    internal void Add(ScanPixel at,string mineral,bool sample) => marks.Add((at,mineral,sample));
    internal int Count => marks.Count;

    protected override void OnRender(DrawingContext dc)
    {
        if (marks.Count==0 || ActualWidth<72 || ActualHeight<26) return;
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var bounds=new Rect(2,2,ActualWidth-4,ActualHeight-4);
        var occupied=new List<Rect>();
        // Detector returns take priority over estimates when labels compete for space.
        foreach (var (at,name,sample) in marks.OrderBy(m=>m.Sample))
        {
            if (occupied.Count>=40) break;
            if (name.Equals("Ore",StringComparison.OrdinalIgnoreCase) || name.Equals("Unknown",StringComparison.OrdinalIgnoreCase)) continue;
            var ink=sample ? Possible : Detected;
            var text=new FormattedText(name+(sample ? " ?" : ""),CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,Face,12,ink,dpi) { MaxLineCount=1,MaxTextWidth=Math.Min(160,ActualWidth-18),
                Trimming=TextTrimming.CharacterEllipsis };
            double width=Math.Ceiling(text.Width)+12, height=Math.Ceiling(text.Height)+4;
            // If neither side is free, keep the hover details and dot rather than cover another deposit.
            foreach (var offset in new[]{ 0,-1,1,-2,2,-3,3 })
            {
                bool placed=false;
                foreach (bool right in new[]{ at.X<ActualWidth*.5,at.X>=ActualWidth*.5 })
                {
                    double edge=at.X+(right ? 17 : -17);
                    var box=new Rect(right ? edge : edge-width, at.Y-height*.5+offset*(height+4), width,height);
                    if (!bounds.Contains(box) || occupied.Any(b=>b.IntersectsWith(box))) continue;
                    var padded=Rect.Inflate(box,9,9);
                    if (marks.Any(m=>padded.Contains(m.At))) continue;
                    var end=new ScanPixel(edge,box.Y+height*.5);
                    var delta=end-at;
                    delta.Normalize();
                    dc.DrawLine(new Pen(ink,1),at+delta*8,end);
                    dc.DrawRoundedRectangle(Back,null,box,4,4);
                    dc.DrawText(text,new ScanPixel(box.X+6,box.Y+2));
                    occupied.Add(Rect.Inflate(box,2,2));
                    placed=true;
                    break;
                }
                if (placed) break;
            }
        }
    }
}
