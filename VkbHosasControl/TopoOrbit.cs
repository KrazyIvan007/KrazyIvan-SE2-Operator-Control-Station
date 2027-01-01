using System.Windows;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

// Offsets keep the factory planet and space projections unchanged in existing profiles.
internal sealed record TopoOrbit(double Yaw = 0, double Tilt = 0, double Zoom = 1, ViewPan Pan = default)
{
    internal static TopoOrbit Normalize(TopoOrbit? angle) =>
        angle != null && double.IsFinite(angle.Yaw) && double.IsFinite(angle.Tilt)
            ? new(Math.IEEERemainder(angle.Yaw, Math.Tau), Math.Clamp(angle.Tilt, -2.4, .87),
                double.IsFinite(angle.Zoom) && angle.Zoom > 0 ? Math.Clamp(angle.Zoom, .25, 64) : 1, angle.Pan) : new();
}

internal sealed record ScanPlacement(double Left, double Top, double Width, double Height,
    bool Maximized, WindowDisplayLocation? Monitor);

internal sealed class TopoViewSettings
{
    // The inspection workspace follows the profile across grids and MFDs.
    public ScanPlacement? InspectorPlacement { get; set; }
    public int? InspectorStyle { get; set; }
    public int? SpaceRangeMeters { get; set; }
    public int? GravityRangeMeters { get; set; }

    // Legacy profiles have one distance per display plus a space-only close-up.
    // Leave them untouched until the pilot sets a profile preference.
    internal int RangeFor(MfdDisplaySettings display, bool space)
    {
        int? meters = space ? SpaceRangeMeters : GravityRangeMeters;
        if (meters == 500 || (space && meters == 100) ||
            (meters is >= 1000 and <= 10000 && meters.Value % 1000 == 0)) return meters.Value;
        return display.TopoRange(space);
    }

    internal void SetRange(bool space, int meters)
    {
        if (space) SpaceRangeMeters = meters;
        else GravityRangeMeters = meters;
    }

    // Command Panel tiles are recreated on tab changes and have no persistent MFD slot.
    public Dictionary<string,DockingCameraView> PanelDockingBySeat { get; set; } = new(StringComparer.Ordinal);
    public TopoOrbit Default { get; set; } = new();
    public Dictionary<string,TopoOrbit> Grids { get; set; } = new(StringComparer.Ordinal);

    internal TopoOrbit ForGrid(string id) => TopoOrbit.Normalize(Grids?.GetValueOrDefault(id) ?? Default);

    internal void Save(string grid, TopoOrbit angle, bool makeDefault)
    {
        Grids ??= new(StringComparer.Ordinal);
        Grids[grid] = TopoOrbit.Normalize(angle);
        if (makeDefault) Default = Grids[grid];
    }
}

internal sealed partial class MfdDisplayWindow
{
    internal TopoViewSettings TopoViews { get; init; } = new();
    internal Action<string, TopoOrbit, bool>? SaveTopoView { get; init; }
    internal Action? InspectorChanged { get; init; }
    internal Action? TopoRangeChanged { get; init; }
    internal void RefreshTopoRange() => refreshRange?.Invoke();
    private Action? updateViewButtons;

    internal void SyncTopoOrbit(string grid, TopoOrbit angle)
    {
        if (groundRadarGrid == grid && !groundRadar.IsMouseCaptured)
            groundRadar.SetTopoOrbit(angle);
    }

    private void SelectTopoGrid(string? grid)
    {
        if (groundRadarGrid == grid) return;
        if (groundRadar.IsMouseCaptured) groundRadar.ReleaseMouseCapture();
        groundRadarGrid = grid;
        groundRadar.ClearDocking();
        groundRadar.ResetDockingCamera();
        var angle = grid == null ? TopoViews.Default : TopoViews.ForGrid(grid);
        groundRadar.SetTopoOrbit(angle);
        updateViewButtons?.Invoke();
        // Copy once so a later change of the profile default cannot move an existing grid.
        if (grid != null && TopoViews.Grids?.ContainsKey(grid) != true)
            SaveTopoView?.Invoke(grid,angle,false);
    }
}

internal sealed partial class GroundRadarView
{
    private static readonly double PlanetTilt = Math.Asin(.8), SpaceTilt = Math.Asin(.65);
    private TopoOrbit orbit = new();
    internal TopoOrbit Orbit => orbit;
    internal event Action<bool>? TopoOrbitEnded;
    private bool draggingMap;
    private TopoOrbit? dragOrigin;

    internal void SetTopoOrbit(TopoOrbit? angle)
    {
        if (angle==null || !IsMouseCaptured) { orbitPivot=null; mapFocus=null; }
        orbit = TopoOrbit.Normalize(angle);
        InvalidateVisual();
    }

    internal void MoveTopoOrbit(double yaw, double tilt)
    {
        if (DockingActive) return;
        bool space = latest is { Altitude: null };
        double min = space ? -Math.PI/2-SpaceTilt : .34-PlanetTilt;
        double max = Math.PI/2-(space ? SpaceTilt : PlanetTilt);
        double current = Math.Clamp(orbit.Tilt,min,max);
        var next=orbit with { Yaw = orbit.Yaw+yaw, Tilt = Math.Clamp(current+tilt,min,max) };
        if (orbit.Pan!=default || mapFocus.HasValue || orbitPivot.HasValue)
            next=KeepFocus(next);
        if (!IsMouseCaptured) orbitPivot=null;
        SetTopoOrbit(next);
    }

    private readonly Ocs.Lcd.TopoShip.View shipView = new();
    private DrawingGroup? marker;
    private static readonly Pen BowPen=Line("#FFFFFF",2);
    private static readonly Pen PlayerHullEdge=Line("#05122A",3.5);

    private void DrawShipMarker(DrawingContext drawing, WpfPoint ship, double tilt, FlightReadout? flight)
    {
        const double radians=Math.PI/180;
        if (shipView.Update(latest?.ShipModel,orbit.Yaw,tilt,
            (flight?.PitchDegrees??0)*radians,(flight?.BankDegrees??0)*radians) || marker==null)
        {
            var icon=new DrawingGroup();
            using (var dc=icon.Open())
            {
                static WpfPoint P(System.Numerics.Vector2 point)=>new(point.X*36,point.Y*36);
                var colors=new Dictionary<int,Pen>();
                var panels=new List<(Pen Ink, StreamGeometry Shape)>(shipView.Faces.Count);
                foreach (var face in shipView.Faces)
                {
                    if (!colors.TryGetValue(face.Color,out var ink))
                        colors.Add(face.Color,ink=Line($"#{face.Color:X6}",.65));
                    var shape=new StreamGeometry();
                    using (var path=shape.Open())
                    {
                        path.BeginFigure(P(face.A),true,true);
                        path.LineTo(P(face.B),true,false);
                        path.LineTo(P(face.C),true,false);
                        path.LineTo(P(face.D),true,false);
                    }
                    shape.Freeze();
                    dc.DrawGeometry(null,PlayerHullEdge,shape);
                    panels.Add((ink,shape));
                }
                foreach (var (ink,shape) in panels) dc.DrawGeometry(ink.Brush,ink,shape);
                var bow=new Vector(shipView.Bow.X,shipView.Bow.Y);
                if (bow.Length>.12)
                {
                    bow.Normalize();
                    var side=new Vector(-bow.Y,bow.X);
                    var tip=new WpfPoint(bow.X*25,bow.Y*25);
                    foreach (var pen in new[]{PlayerHullEdge,BowPen})
                    {
                        dc.DrawLine(pen,tip-bow*5-side*4,tip);
                        dc.DrawLine(pen,tip-bow*5+side*4,tip);
                    }
                }
            }
            icon.Freeze();
            marker=icon;
        }
        drawing.PushTransform(new TranslateTransform(ship.X,ship.Y));
        double size=Ocs.Lcd.TopoShip.MarkerScale(orbit.Zoom);
        drawing.PushTransform(new ScaleTransform(size,size));
        drawing.DrawDrawing(marker);
        drawing.Pop();
        drawing.Pop();
    }
}
