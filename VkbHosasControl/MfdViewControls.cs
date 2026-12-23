using System.Windows;
using System.Windows.Input;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

// Store a fraction of the unzoomed view so a saved pan survives DPI changes,
// resize and wheel zoom. Older camera records deserialize with a centered pan.
internal readonly record struct ViewPan(double X, double Y)
{
    private static double Limit(double value) => double.IsFinite(value) ? Math.Clamp(value,-1,1) : 0;
    internal Vector Offset(Size area, double zoom) =>
        new(Limit(X)*area.Width*zoom,Limit(Y)*area.Height*zoom);
    internal ViewPan Move(Vector delta, Size area, double zoom) =>
        new(Limit(X + delta.X / Math.Max(1,area.Width*zoom)),
            Limit(Y + delta.Y / Math.Max(1,area.Height*zoom)));
    internal static double Wheel(int delta) => Math.Pow(1.18,Math.Clamp(delta/120d,-32,32));
    internal static bool Released(MouseEventArgs e,bool pan) =>
        (pan ? e.RightButton : e.LeftButton) != MouseButtonState.Pressed;
    internal static ViewPan At(Vector offset, Size size, double zoom) =>
        default(ViewPan).Move(offset,size,zoom);
    internal ViewPan ZoomAt(WpfPoint focus, WpfPoint origin, Size area, double before, double after) =>
        Move((focus-origin)*(1-after/before), area, after);
}

// The depth of a picked surface is in the camera's local coordinate system.
// Unproject once at the start of a drag and project the same point again
// after every turn. Repicking each frame makes the pivot slide on slopes.
internal readonly record struct OrbitPoint(double X, double Y, double Z);
internal readonly record struct OrbitProjection(WpfPoint Origin, double Scale, double Yaw, double Pitch, double Range=0)
{
    private double Perspective(double depth) => Range>0 ? 1/Math.Max(.1,1+depth/Range) : 1;
    internal OrbitPoint Pick(WpfPoint screen, Vector offset, double depth)
    {
        var v=(screen-Origin-offset)/(Scale*Perspective(depth));
        double forward=depth*Math.Cos(Pitch)-v.Y*Math.Sin(Pitch);
        return new(v.X*Math.Cos(Yaw)+forward*Math.Sin(Yaw),
            forward*Math.Cos(Yaw)-v.X*Math.Sin(Yaw), -v.Y*Math.Cos(Pitch)-depth*Math.Sin(Pitch));
    }
    internal WpfPoint Project(OrbitPoint point)
    {
        double forward=point.X*Math.Sin(Yaw)+point.Y*Math.Cos(Yaw);
        double depth=forward*Math.Cos(Pitch)-point.Z*Math.Sin(Pitch);
        return Origin+new Vector(point.X*Math.Cos(Yaw)-point.Y*Math.Sin(Yaw),
            -forward*Math.Sin(Pitch)-point.Z*Math.Cos(Pitch))*(Scale*Perspective(depth));
    }
    internal ViewPan CenterOn(OrbitPoint point, WpfPoint focus, Size area, double zoom) =>
        ViewPan.At(focus-Project(point),area,zoom);
}

// For instruments with no existing orbit controller. Only the plot responds,
// leaving the surrounding controls and telemetry labels in their normal positions.
internal sealed class MfdPlotCamera
{
    private readonly FrameworkElement plot;
    private readonly Action changed;
    private readonly bool flat;
    private System.Windows.Point? pointer;
    private bool moving;
    private WpfPoint? zoomFocus;
    private WpfPoint Origin => flat ? new(166,113) : new(plot.ActualWidth/2,plot.ActualHeight*.54);
    internal double Pitch(double tilt)
    {
        double radius=Math.Min(plot.ActualWidth*.45,plot.ActualHeight*1.08);
        double basePitch=radius>0 ? Math.Asin(Math.Min(plot.ActualHeight*.27/radius,.45)) : 0;
        return Math.Clamp(basePitch+tilt,.05,Math.PI/2);
    }
    internal double Yaw { get; private set; }
    internal double Tilt { get; private set; }
    internal double Zoom { get; private set; } = 1;
    internal ViewPan Pan { get; private set; }
    internal Vector Offset => Pan.Offset(plot.RenderSize,Zoom);

    internal MfdPlotCamera(FrameworkElement plot, Action changed, bool flat=false)
    {
        this.plot=plot;
        this.changed=changed;
        this.flat=flat;
        plot.ToolTip = "Left-drag to rotate. Right-drag to pan. Scroll to zoom. Double-click to reset.";
        plot.MouseDown += (_,e) =>
        {
            if (pointer.HasValue || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            if (e.ChangedButton==MouseButton.Left && e.ClickCount == 2) { Reset(); e.Handled=true; return; }
            if (!plot.CaptureMouse()) return;
            pointer=e.GetPosition(plot);
            moving=e.ChangedButton==MouseButton.Right;
            plot.Cursor=moving ? Cursors.SizeAll : Cursors.Hand;
            e.Handled=true;
        };
        plot.MouseMove += (_,e) =>
        {
            if (!plot.IsMouseCaptured || pointer is not { } start) return;
            if (ViewPan.Released(e,moving)) { plot.ReleaseMouseCapture(); return; }
            var end=e.GetPosition(plot);
            pointer=end;
            Drag(end-start,moving);
            e.Handled=true;
        };
        plot.MouseUp += (_,e) =>
        {
            if (!plot.IsMouseCaptured || e.ChangedButton!=(moving ? MouseButton.Right : MouseButton.Left)) return;
            plot.ReleaseMouseCapture();
            e.Handled=true;
        };
        plot.LostMouseCapture += (_,_) => { plot.Cursor=null; pointer=null; };
        plot.MouseWheel += (_,e) =>
        {
            if (e.Delta == 0) return;
            Wheel(e.Delta,e.GetPosition(plot));
            e.Handled=true;
        };
    }

    internal void Drag(Vector delta, bool pan)
    {
        if (pan)
        {
            zoomFocus=null;
            Pan=Pan.Move(delta,plot.RenderSize,Zoom);
        }
        else
        {
            double rotation = (flat && Math.Abs(delta.Y)>Math.Abs(delta.X) ? delta.Y : delta.X)*.012;
            double tilt=flat ? 0 : Math.Clamp(Tilt+delta.Y*.012,-.4,1.35);
            var center=(zoomFocus??Origin)-Origin;
            var v=center-Offset;
            double y=v.Y/(flat ? 1 : Math.Sin(Pitch(Tilt)));
            var rotated=new Vector(v.X*Math.Cos(rotation)-y*Math.Sin(rotation),
                (v.X*Math.Sin(rotation)+y*Math.Cos(rotation))*(flat ? 1 : Math.Sin(Pitch(tilt))));
            Pan=ViewPan.At(center-rotated,plot.RenderSize,Zoom);
            Yaw=Math.IEEERemainder(Yaw+rotation,Math.Tau);
            Tilt=tilt;
        }
        changed();
    }

    internal void Wheel(int delta,WpfPoint? mouse=null)
    {
        double next=Math.Clamp(Zoom*ViewPan.Wheel(delta),.25,64);
        if (next==Zoom) return;
        if (mouse is { } at) Pan=Pan.ZoomAt(at,Origin,plot.RenderSize,Zoom,next);
        zoomFocus=next>1 ? mouse : null;
        Zoom=next;
        changed();
    }

    internal void Reset()
    {
        Yaw=Tilt=0;
        Pan=default;
        zoomFocus=null;
        Zoom=1;
        changed();
    }
}
