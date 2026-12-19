using System.Windows;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

// Offsets keep the factory planet and space projections unchanged in existing profiles.
internal sealed record TopoOrbit(double Yaw = 0, double Tilt = 0)
{
    internal static TopoOrbit Normalize(TopoOrbit? angle) =>
        angle != null && double.IsFinite(angle.Yaw) && double.IsFinite(angle.Tilt)
            ? new(Math.IEEERemainder(angle.Yaw, Math.Tau), Math.Clamp(angle.Tilt, -2.4, .87)) : new();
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
        SetTopoOrbit(new(orbit.Yaw+yaw, Math.Clamp(current+tilt,min,max)));
    }

    private void DrawShipMarker(DrawingContext drawing, WpfPoint ship, double depth, double bank)
    {
        // Point along the ship nose even when the camera has orbited off heading.
        double x = -Math.Sin(orbit.Yaw), y = -Math.Cos(orbit.Yaw)*Math.CopySign(Math.Max(.16,Math.Abs(depth)),depth);
        var nose = new Vector(x - y*bank, y + x*bank);
        nose.Normalize();
        var side = new Vector(-nose.Y,nose.X);
        drawing.DrawGeometry(Brushes.Gold, ShipOutline, Triangle(ship+nose*10,
            ship-side*7-nose*6,ship+side*7-nose*6));
    }
}
