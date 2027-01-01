using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VkbHosasControl;

internal readonly record struct HullBox(int X, int Y, int Z, int MaxX, int MaxY, int MaxZ, int State = 1)
{
    internal JsonElement? Pane { get; init; }
    internal Point3D Center => new((X + (double)MaxX) / 2, (Y + (double)MaxY) / 2, (Z + (double)MaxZ) / 2);
}

internal readonly record struct HullPin(Point3D Position, Brush Brush, double Radius, string Label);

// Both MFD cameras share frozen geometry. Only the camera and projected markers
// change while dragging. Reported bounds are inclusive half-metre grid cells.
internal sealed class OrbitHull
{
    // Index once per scan. Searching the JSON object for every block scales poorly on large ships.
    internal static Dictionary<int,JsonElement?>? ReadPanes(JsonElement? panes)
    {
        if (panes is not { ValueKind:JsonValueKind.Object } map) return null;
        var result=new Dictionary<int,JsonElement?>();
        foreach (var entry in map.EnumerateObject())
        {
            var face=entry.Value;
            if (!int.TryParse(entry.Name,out int index) || index<0 ||
                face.ValueKind!=JsonValueKind.Array || face.GetArrayLength() is 0 or >1728 ||
                face.GetArrayLength()%9!=0) continue;
            if (face.EnumerateArray().All(point=>point.ValueKind==JsonValueKind.Number &&
                point.TryGetInt32(out int v) && v is >=0 and <=1000)) result[index]=face;
        }
        return result;
    }
    internal readonly Model3DGroup Model = new();
    internal readonly Rect3D Bounds;

    internal OrbitHull(HullBox[] boxes, Brush normal, Brush? damaged = null, Brush? missing = null, bool panel=false)
    {
        var bounds = Rect3D.Empty;
        foreach (var group in boxes.GroupBy(b => b.State))
        {
            var color = group.Key == 3 ? missing ?? normal : group.Key == 2 ? damaged ?? normal : normal;
            if(panel)
            {
                var plate=new GeometryDrawing(color,new Pen(new SolidColorBrush(Color.FromArgb(105,162,238,255)),.032),
                    new RectangleGeometry(new Rect(0,0,1,1)));
                color=new DrawingBrush(plate);
            }
            var material = new DiffuseMaterial(color);
            foreach (var batch in group.Chunk(1000))
            {
                var mesh = new MeshGeometry3D();
                void Face(Point3D p, Vector3D u, Vector3D v)
                {
                    int start = mesh.Positions.Count;
                    mesh.Positions.Add(p - u - v); mesh.Positions.Add(p + u - v);
                    mesh.Positions.Add(p + u + v); mesh.Positions.Add(p - u + v);
                    if(panel)
                    {
                        mesh.TextureCoordinates.Add(new(0,0)); mesh.TextureCoordinates.Add(new(1,0));
                        mesh.TextureCoordinates.Add(new(1,1)); mesh.TextureCoordinates.Add(new(0,1));
                    }
                    mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start+1); mesh.TriangleIndices.Add(start+2);
                    mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start+2); mesh.TriangleIndices.Add(start+3);
                }
                foreach (var b in batch)
                {
                    var p = b.Center;
                    var x = new Vector3D((b.MaxX - (double)b.X + 1) * .5,0,0);
                    var y = new Vector3D(0,(b.MaxY - (double)b.Y + 1) * .5,0);
                    var z = new Vector3D(0,0,(b.MaxZ - (double)b.Z + 1) * .5);
                    bounds.Union(p - x - y - z);
                    bounds.Union(p + x + y + z);
                    if (b.Pane is {} pane)
                    {
                        var origin=p-x-y-z;
                        int start=mesh.Positions.Count;
                        var values=pane.EnumerateArray();
                        double Next() { values.MoveNext(); return values.Current.GetInt32()*.002; }
                        Point3D Vertex() => origin+x*Next()+y*Next()+z*Next();
                        for(int i=0;i<pane.GetArrayLength();i+=9)
                        {
                            var a=Vertex(); var c=Vertex(); var e=Vertex();
                            if (Vector3D.CrossProduct(c-a,e-a).LengthSquared < 1e-12) continue;
                            int k=mesh.Positions.Count;
                            mesh.Positions.Add(a); mesh.Positions.Add(c); mesh.Positions.Add(e);
                            if(panel)
                            {
                                mesh.TextureCoordinates.Add(new(0,0)); mesh.TextureCoordinates.Add(new(1,0));
                                mesh.TextureCoordinates.Add(new(1,1));
                            }
                            mesh.TriangleIndices.Add(k);mesh.TriangleIndices.Add(k+1);mesh.TriangleIndices.Add(k+2);
                        }
                        if (mesh.Positions.Count>start) continue;
                    }
                    Face(p + x,y,z); Face(p - x,z,y);
                    Face(p + y,z,x); Face(p - y,x,z);
                    Face(p + z,x,y); Face(p - z,y,x);
                }
                mesh.Freeze();
                Model.Children.Add(new GeometryModel3D(mesh,material) { BackMaterial = batch.Any(b=>b.Pane!=null) ? material : null });
            }
        }
        Bounds = bounds;
        Model.Freeze();
    }
}

internal sealed class GridOrbitView : Grid
{
    internal const string Help = "Left drag to orbit · Right drag to pan · Scroll to zoom · Double-click to fit";
    private readonly OrthographicCamera camera = new();
    private readonly ModelVisual3D model = new();
    private bool side, perspective;
    private readonly Pins pins;
    private readonly DirectionalLight light = new(Color.FromRgb(205,229,245),new Vector3D(-1,-2,1));
    private OrbitHull? hull;
    private string? owner;
    private Vector3D right, up;
    private Point3D focus;
    private System.Windows.Point? last;
    private MouseButton drag;
    private double zoom = 1;
    private double scale = 1;
    internal bool Changed { get; private set; }
    internal bool ShowFaultLabels { get; init; }
    internal Action? ViewChanged;
    internal HullPin[] Markers { get; private set; } = [];
    internal bool HasData => hull != null && !hull.Bounds.IsEmpty;
    internal double Zoom => zoom;
    internal Point3D FocusPoint => focus;

    internal GridOrbitView(bool sideView = false,bool angled=false)
    {
        side = sideView;
        perspective=angled;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        var view = new Viewport3D { Camera = camera, IsHitTestVisible = false, ClipToBounds = false };
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(116,126,146)));
        lights.Children.Add(light);
        view.Children.Add(new ModelVisual3D { Content = lights });
        view.Children.Add(model);
        Children.Add(view);
        Children.Add(pins = new Pins(this) { IsHitTestVisible = false });
        SizeChanged += (_,_) => UpdateCamera();
        PreviewMouseWheel += (_,e) =>
        {
            if (!HasData) return;
            ZoomAt(e.GetPosition(this), e.Delta);
            e.Handled = true;
        };
        PreviewMouseDown += (_,e) =>
        {
            if (!HasData || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) Fit();
            else if (CaptureMouse())
            {
                last = e.GetPosition(this);
                drag = e.ChangedButton;
                Cursor = drag == MouseButton.Right ? Cursors.SizeAll : Cursors.Hand;
                ToolTip = null;
            }
            e.Handled = true;
        };
        MouseMove += (_,e) =>
        {
            var point = e.GetPosition(this);
            if (last is not { } previous || !IsMouseCaptured)
            {
                ToolTip = Hit(point);
                return;
            }
            if ((drag == MouseButton.Left ? e.LeftButton : e.RightButton) != MouseButtonState.Pressed) { EndDrag(); return; }
            last = point;
            Drag(point - previous, drag);
            e.Handled = true;
        };
        PreviewMouseUp += (_,e) =>
        {
            if (last == null || e.ChangedButton != drag) return;
            EndDrag();
            e.Handled = true;
        };
        LostMouseCapture += (_,_) => EndDrag();
        IsVisibleChanged += (_,_) => { if (!IsVisible) EndDrag(); };
        ContextMenuOpening += (_,e) => e.Handled = true;
        Fit();
    }

    internal void SetHull(string grid, OrbitHull? next, HullPin[] markers)
    {
        bool reset = owner != grid || !HasData || (!Changed && hull != next && last == null);
        owner = grid;
        hull = next;
        if (model.Content != next?.Model) model.Content = next?.Model;
        Markers = markers;
        ToolTip = null;
        if (reset || !HasData) Fit();
        else UpdateCamera();
    }

    private void EndDrag()
    {
        last = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = HasData ? Cursors.Hand : Cursors.Arrow;
    }

    internal void Preset(bool angled,bool sideView)
    {
        perspective=angled;
        side=sideView;
        Fit();
    }

    internal void Fit()
    {
        EndDrag();
        right = side ? new(0,0,1) : new(1,0,0);
        up = side ? new(0,1,0) : new(0,0,-1);
        if(perspective)
        {
            const double yaw=.57, pitch=.58;
            right=new(-Math.Cos(yaw),0,Math.Sin(yaw));
            up=new(Math.Sin(yaw)*Math.Sin(pitch),Math.Cos(pitch),Math.Cos(yaw)*Math.Sin(pitch));
        }
        zoom = 1;
        Changed = false;
        if (HasData)
        {
            var b = hull!.Bounds;
            focus = new(b.X + b.SizeX/2,b.Y + b.SizeY/2,b.Z + b.SizeZ/2);
        }
        UpdateCamera();
    }

    internal System.Windows.Point Project(Point3D cell)
    {
        var v = cell - focus;
        return new(ActualWidth/2 + scale * Vector3D.DotProduct(v,right),
            ActualHeight/2 - scale * Vector3D.DotProduct(v,up));
    }

    internal void ZoomAt(System.Windows.Point pointer, double delta)
    {
        if (!HasData || scale <= 0) return;
        double next = Math.Clamp(zoom * Math.Pow(1.2,delta/120),.2,32);
        if (next == zoom) return;
        var offset = pointer - new System.Windows.Point(ActualWidth/2, ActualHeight/2);
        focus += (right * offset.X - up * offset.Y) * ((1 - zoom / next) / scale);
        zoom = next;
        Changed = true;
        UpdateCamera();
    }

    internal void Drag(Vector movement, MouseButton button)
    {
        if (!HasData || movement.LengthSquared < .001 || scale <= 0) return;
        if (button == MouseButton.Right)
            focus -= (right * movement.X - up * movement.Y) / scale;
        else
        {
            // Rotate about the current view centre, including after zoom and pan.
            var rotation = Matrix3D.Identity;
            rotation.Rotate(new Quaternion(up, -movement.X * .48));
            rotation.Rotate(new Quaternion(right, -movement.Y * .48));
            right = rotation.Transform(right); right.Normalize();
            up = rotation.Transform(up); up.Normalize();
        }
        Changed = true;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        pins.InvalidateVisual();
        ViewChanged?.Invoke();
        if (!HasData || ActualWidth < 4 || ActualHeight < 4) return;
        var box = hull!.Bounds;
        var back = Vector3D.CrossProduct(right,up);
        double extent = Math.Max(1,box.SizeX + box.SizeY + box.SizeZ);
        var center = new Point3D(box.X+box.SizeX/2,box.Y+box.SizeY/2,box.Z+box.SizeZ/2);
        double distance = extent * 2 + Math.Abs(Vector3D.DotProduct(center-focus,back));
        scale = zoom * .88 * Math.Min(ActualWidth / (side ? box.SizeZ : box.SizeX),
            ActualHeight / (side ? box.SizeY : box.SizeZ));
        if(perspective)
        {
            double Extent(Vector3D v)=>Math.Abs(v.X)*box.SizeX+Math.Abs(v.Y)*box.SizeY+Math.Abs(v.Z)*box.SizeZ;
            // Keep the fitted scale stable while orbiting around the selected point.
            scale=zoom*.96*Math.Min(ActualWidth/Extent(new(.842,0,.54)),
                ActualHeight/Extent(new(.296,.836,.462)));
        }
        light.Direction = right * .4 - up * .8 - back;
        camera.Position = focus + distance * back;
        camera.LookDirection = -back;
        camera.UpDirection = up;
        camera.Width = ActualWidth / scale;
        camera.NearPlaneDistance = .01;
        camera.FarPlaneDistance = distance * 2;
    }

    private string? Hit(System.Windows.Point p)
    {
        for (int i = Markers.Length - 1; i >= 0; i--)
            if ((Project(Markers[i].Position)-p).Length <= Markers[i].Radius+2) return Markers[i].Label;
        return null;
    }

    // Screen-space markers stay legible through the hull, including internal damage.
    private sealed class Pins(GridOrbitView map) : FrameworkElement
    {
        private static readonly Pen Outline = new(Brushes.Black, .7);
        private static readonly Brush PinFill=new SolidColorBrush(Color.FromRgb(35,27,20));
        protected override void OnRender(DrawingContext dc)
        {
            if (!map.HasData) return;
            foreach (var pin in map.Markers)
            {
                var p = map.Project(pin.Position);
                if (p.X < -6 || p.Y < -6 || p.X > ActualWidth+6 || p.Y > ActualHeight+6) continue;
                if(!map.ShowFaultLabels || map.Markers.Length>12)
                {
                    dc.DrawEllipse(pin.Brush,Outline,p,pin.Radius,pin.Radius);
                    continue;
                }
                var edge=new Pen(pin.Brush,1.5);
                dc.DrawEllipse(PinFill,edge,p,9,9);
                dc.DrawLine(edge,p+new Vector(0,-5),p+new Vector(0,1));
                dc.DrawEllipse(pin.Brush,null,p+new Vector(0,4),1.2,1.2);
                int split=pin.Label.LastIndexOf('·');
                if(map.Markers.Length>3 || split<0 || ActualWidth<130 || ActualHeight<95) continue;
                string name=pin.Label[(split+1)..].Trim().Split(' ')[0];
                var label=new FormattedText(name,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Semibold"),13,pin.Brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                double x=p.X+(p.X<ActualWidth-label.Width-45?29:-29-label.Width);
                double y=p.Y+(p.Y>55?-41:41);
                dc.DrawLine(edge,p+new Vector(x>p.X?6:-6,y>p.Y?6:-6),new(x+label.Width/2,y));
                dc.DrawRoundedRectangle(PinFill,edge,new Rect(x-5,y-label.Height/2-2,label.Width+10,label.Height+4),3,3);
                dc.DrawText(label,new(x,y-label.Height/2));
            }
        }
    }
}
