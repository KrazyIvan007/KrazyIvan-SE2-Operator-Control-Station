using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static VkbHosasControl.MfdDisplayWindow;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

[Flags]
public enum RadarContactKinds
{
    Friendly = 1, Neutral = 2, Hostile = 4, Ore = 8,
    All = Friendly | Neutral | Hostile | Ore
}

internal sealed class MfdDisplayRadar : DockPanel
{
    private readonly TextBlock range = Label("",Accent,13);
    private readonly TextBlock counts = Label("",Muted,11);
    private readonly TextBlock coordinates = Label("",Ink,12);
    private readonly Button zoomIn;
    private readonly Button zoomOut;
    private readonly RadarSurface surface = new();
    private readonly DispatcherTimer sweepTimer = new() { Interval=TimeSpan.FromMilliseconds(60) };
    private JsonElement? lastFrame;
    private Contact[] contacts = [];
    private RadarContactKinds visibleKinds;

    public MfdDisplayRadar(Action<int> zoom,int initialRange, RadarContactKinds visible = RadarContactKinds.All, Action<RadarContactKinds>? saveFilters = null)
    {
        visibleKinds = visible;
        Background=Surface;
        var rail=new DockPanel { LastChildFill=true,Margin=new Thickness(7,3,7,3) };
        var controls=new StackPanel { Orientation=Orientation.Horizontal };
        zoomOut=Button("−","Zoom out to a longer radar range",(_,_)=>zoom(1));
        zoomIn=Button("+","Zoom in to a shorter radar range",(_,_)=>zoom(-1));
        range.Margin=new Thickness(5,0,5,0);
        range.VerticalAlignment=VerticalAlignment.Center;
        controls.Children.Add(zoomOut);
        controls.Children.Add(range);
        controls.Children.Add(zoomIn);
        DockPanel.SetDock(controls,Dock.Left);
        rail.Children.Add(controls);
        counts.Margin=new Thickness(8,0,0,0);
        counts.VerticalAlignment=VerticalAlignment.Center;
        counts.TextTrimming=TextTrimming.CharacterEllipsis;
        rail.Children.Add(counts);
        DockPanel.SetDock(rail,Dock.Top);
        Children.Add(rail);

        var filters = new WrapPanel { Margin = new Thickness(7, 0, 7, 3) };
        foreach (var kind in new[] { RadarContactKinds.Friendly, RadarContactKinds.Neutral, RadarContactKinds.Hostile, RadarContactKinds.Ore })
        {
            var check = new CheckBox
            {
                Content = kind.ToString(), IsChecked = visibleKinds.HasFlag(kind), Foreground = Ink,
                Margin = new Thickness(0, 0, 10, 3), ToolTip = $"Show or hide {kind.ToString().ToLowerInvariant()} contacts on this MFD"
            };
            check.Click += (_, _) =>
            {
                SetVisibility(check.IsChecked == true ? visibleKinds | kind : visibleKinds & ~kind);
                saveFilters?.Invoke(visibleKinds);
            };
            filters.Children.Add(check);
        }
        DockPanel.SetDock(filters, Dock.Top);
        Children.Add(filters);

        coordinates.Margin=new Thickness(8,4,8,5);
        coordinates.TextWrapping=TextWrapping.Wrap;
        DockPanel.SetDock(coordinates,Dock.Bottom);
        Children.Add(coordinates);
        Children.Add(surface);
        sweepTimer.Tick+=(_,_)=>surface.InvalidateVisual();
        SetRange(initialRange);
    }

    public void Start() => sweepTimer.Start();
    public void Stop() => sweepTimer.Stop();

    public void SetRange(int meters)
    {
        surface.Range=meters;
        range.Text=meters>=1000 ? $"{meters/1000d:0.#} km" : $"{meters} m";
        zoomIn.IsEnabled=meters>RadarRanges[0];
        zoomOut.IsEnabled=meters<RadarRanges[^1];
        FilterContacts();
    }

    public void Update(JsonElement? frame)
    {
        if (Nullable.Equals(lastFrame,frame)) return;
        lastFrame=frame;
        var radar=Member(frame,"Radar");
        double sourceRange=OptionalNumber(radar,"Range") is >0 and var reportedRange ? reportedRange : RadarRanges[^1];
        var found=new List<Contact>();
        foreach (var item in Items(Member(radar,"Contacts")))
        {
            if (OptionalNumber(item,"X") is not { } x || OptionalNumber(item,"Y") is not { } y) continue;
            found.Add(new Contact(x*sourceRange,y*sourceRange,OptionalNumber(item,"Z")*sourceRange,String(item,"Relation"), String(item,"Kind") == "Ore"));
        }
        contacts=found.ToArray();
        var position=Member(radar,"WorldPosition");
        coordinates.Text=$"WORLD   X {Coordinate(position,"X")}    Y {Coordinate(position,"Y")}    Z {Coordinate(position,"Z")}";
        FilterContacts();
    }

    internal static void CheckContactTypes()
    {
        using var frame = JsonDocument.Parse("""
            {"Radar":{"Range":5000,"Contacts":[
              {"X":0.04,"Y":0.02,"Z":-0.01,"Relation":"Friendly"},
              {"X":0.08,"Y":0.02,"Z":0.01,"Kind":"Ore"},
              {"X":0.5,"Y":0.05,"Z":0.01,"Kind":"Grid","Relation":"Hostile"}
            ]}}
            """);
        var radar = new MfdDisplayRadar(_ => { }, 5000);
        radar.Update(frame.RootElement);
        if (radar.counts.Text != "2 grids · 1 ore" ||
            !radar.surface.Contacts.Any(contact => contact.IsOre && contact.Z > 0))
            throw new System.IO.InvalidDataException("The radar did not distinguish ore from grid contacts.");
        radar.SetVisibility(RadarContactKinds.All & ~RadarContactKinds.Ore);
        if (radar.counts.Text != "2 grids · 0 ore") throw new System.IO.InvalidDataException("Ore should be hidden.");
        radar.SetVisibility(RadarContactKinds.All);
        radar.SetRange(500);
        if (radar.counts.Text != "1 grid · 1 ore")
            throw new System.IO.InvalidDataException("Radar range did not filter both contact types.");
    }

    private void SetVisibility(RadarContactKinds kinds)
    {
        visibleKinds = kinds;
        FilterContacts();
    }

    private void FilterContacts()
    {
        var limit=(double)surface.Range*surface.Range;
        surface.Contacts=contacts.Where(contact=>visibleKinds.HasFlag(contact.Kind) && contact.X*contact.X+contact.Y*contact.Y<=limit).ToArray();
        int ore = surface.Contacts.Count(contact => contact.IsOre);
        int grids = surface.Contacts.Length - ore;
        counts.Text = $"{grids} {(grids == 1 ? "grid" : "grids")} · {ore} ore";
        if (surface.Contacts.Any(contact=>contact.Z is null)) counts.Text+=" · Some elevations unavailable";
        surface.InvalidateVisual();
    }

    private static string Coordinate(JsonElement? position,string axis) =>
        OptionalNumber(position,axis) is { } component ? $"{component:N1} m" : "—";

    private sealed record Contact(double X,double Y,double? Z,string Relation,bool IsOre)
    {
        internal RadarContactKinds Kind => IsOre ? RadarContactKinds.Ore : Relation.ToUpperInvariant() switch
        {
            "FRIENDLY" or "FRIEND" or "ALLIED" or "ALLY" or "OWNER" or "FACTIONSHARE" => RadarContactKinds.Friendly,
            "HOSTILE" or "ENEMY" or "ENEMIES" => RadarContactKinds.Hostile,
            _ => RadarContactKinds.Neutral
        };
    }

    private sealed class RadarSurface : FrameworkElement
    {
        private static readonly Brush Plane=ColorBrush("#102A3A");
        private static readonly Brush Friendly=ColorBrush("#76F5A6");
        private static readonly Brush Neutral=ColorBrush("#EDF7FC");
        private static readonly Pen Ring=Stroke(ColorBrush("#409CAE"),1);
        private static readonly Pen FarRing=Stroke(Accent,1.2);
        private static readonly Pen Grid=Stroke(Line,1);
        private static readonly Pen Sweep=Stroke(ColorBrush("#7857CBDE"),1.6);
        private static readonly Pen Ownship=Stroke(Accent,1.4);
        private static readonly Pen FriendlyStalk=Stroke(Friendly,1.1);
        private static readonly Pen NeutralStalk=Stroke(Neutral,1.1);
        private static readonly Pen HostileStalk=Stroke(Red,1.1);
        private static readonly Pen OreRing=Stroke(ColorBrush("#DE8249"),2.5);
        private static readonly Pen OreStalk=Stroke(OreRing.Brush,1.1);
        private readonly Stopwatch elapsed=Stopwatch.StartNew();

        internal int Range { get; set; }=5000;
        internal Contact[] Contacts { get; set; }=[];

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            double width=ActualWidth,height=ActualHeight;
            if (width<30 || height<30) return;

            var bounds=new Rect(0,0,width,height);
            drawing.PushClip(new RectangleGeometry(bounds));
            drawing.DrawRectangle(Surface,null,bounds);
            var center=new WpfPoint(width/2,height*.54);
            double rx=Math.Min(width*.45,height*1.08);
            double ry=Math.Min(height*.27,rx*.45);
            drawing.DrawEllipse(Plane,FarRing,center,rx,ry);
            for (int ring=1;ring<4;ring++)
                drawing.DrawEllipse(null,Ring,center,rx*ring/4,ry*ring/4);
            drawing.DrawLine(Grid,new WpfPoint(center.X-rx,center.Y),new WpfPoint(center.X+rx,center.Y));
            drawing.DrawLine(Grid,new WpfPoint(center.X,center.Y-ry),new WpfPoint(center.X,center.Y+ry));

            double sweepAngle=elapsed.Elapsed.TotalSeconds*Math.Tau/6;
            drawing.DrawLine(Sweep,center,new WpfPoint(center.X+Math.Cos(sweepAngle)*rx,center.Y+Math.Sin(sweepAngle)*ry));
            DrawTriangle(drawing,center,6,null,Ownship);

            foreach (var contact in Contacts.OrderBy(contact=>contact.Y))
            {
                var point=new WpfPoint(center.X+contact.X/Range*rx,center.Y+contact.Y/Range*ry);
                var stalk = contact.Kind switch
                {
                    RadarContactKinds.Friendly => FriendlyStalk,
                    RadarContactKinds.Hostile => HostileStalk,
                    RadarContactKinds.Ore => OreStalk,
                    _ => NeutralStalk
                };
                double lift=(contact.Z ?? 0)/Range*ry*1.7;
                if (Math.Abs(lift)>0.000001) lift=Math.CopySign(Math.Max(12,Math.Abs(lift)),lift);
                var marker=new WpfPoint(point.X,Math.Clamp(point.Y-lift,9,height-9));
                if (lift!=0)
                {
                    drawing.DrawEllipse(stalk.Brush,null,point,2,2);
                    drawing.DrawLine(stalk,point,marker);
                }
                if (contact.IsOre) drawing.DrawEllipse(Surface,OreRing,marker,5.5,5.5);
                else DrawTriangle(drawing,marker,6,stalk.Brush,null);
            }

            drawing.Pop();
        }

        private static Pen Stroke(Brush color,double thickness)
        {
            var pen=new Pen(color,thickness);
            pen.Freeze();
            return pen;
        }

        private static void DrawTriangle(DrawingContext drawing,WpfPoint center,double size,Brush? fill,Pen? edge)
        {
            var shape=new StreamGeometry();
            using (var path=shape.Open())
            {
                path.BeginFigure(new WpfPoint(center.X,center.Y-size),fill is not null,true);
                path.LineTo(new WpfPoint(center.X-size*.85,center.Y+size*.58),true,false);
                path.LineTo(new WpfPoint(center.X+size*.85,center.Y+size*.58),true,false);
            }
            drawing.DrawGeometry(fill,edge,shape);
        }
    }
}
