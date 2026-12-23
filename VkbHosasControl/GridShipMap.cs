using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly GridOrbitView map = new() { Background = Shell, Height = 200 };
    private readonly Button fitMap = new()
    {
        Content = "Fit map", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(6, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, ToolTip = "Return to the top view and fit the whole grid."
    };
    private HullBox[] lastBoxes = [];
    private OrbitHull? mapHull;
    private HullPin[] lastPins = [];
    private string? mapGrid;

    private void AddShipMap(StackPanel inspector)
    {
        var header = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
        DockPanel.SetDock(fitMap, Dock.Right);
        fitMap.Click += (_, _) => FitShipMap();
        fitMap.IsEnabled = false;
        map.ViewChanged = () => fitMap.IsEnabled = map.HasData && map.Changed;
        header.Children.Add(fitMap);
        header.Children.Add(new TextBlock { Text = "Ship map", Foreground = Text, VerticalAlignment = VerticalAlignment.Center });
        inspector.Children.Add(header);
        inspector.Children.Add(new TextBlock
        {
            Text = "Left drag to orbit · Right drag to pan · Scroll to zoom", Foreground = Muted,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,6), ToolTip = GridOrbitView.Help
        });
        inspector.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = map });
    }

    private void FitShipMap() => map.Fit();

    private void DrawMap()
    {
        var points = report?.Items.Where(item => item.X.HasValue && item.Z.HasValue).ToArray() ?? [];
        var selected = InspectedEquipment().Select(item => item.Id).ToHashSet();
        var footprint = report?.Footprint ?? [];
        var boxes = footprint.Length > 0
            ? footprint.Select(b => new HullBox(b.MinX,b.MinY,b.MinZ,b.MaxX,b.MaxY,b.MaxZ)).ToArray()
            : points.Select(p => new HullBox(p.X!.Value,p.Y,p.Z!.Value,p.X.Value,p.Y,p.Z.Value)).ToArray();
        var pins = points.OrderBy(p => selected.Contains(p.Id)).Select(p =>
        {
            bool on = selected.Contains(p.Id);
            return new HullPin(new Point3D(p.X!.Value,p.Y,p.Z!.Value),on ? Brushes.Gold : Muted,on ? 5 : 3,p.Name);
        }).ToArray();
        bool rebuild = !boxes.AsSpan().SequenceEqual(lastBoxes);
        if (!rebuild && mapGrid == report?.GridId && pins.AsSpan().SequenceEqual(lastPins)) return;
        if (rebuild)
        {
            lastBoxes = boxes;
            mapHull = boxes.Length == 0 ? null : new OrbitHull(boxes, MfdDisplayWindow.ColorBrush("#55788E"));
        }
        lastPins = pins;
        mapGrid = report?.GridId;
        map.SetHull(mapGrid ?? "",mapHull,pins);
    }

    private void CheckShipMap()
    {
        var frame = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            GridId = "grid", SeatId = "seat", SeatOccupied = true,
            ControlPanel = new Report("grid", "seat", [new("id", "Light", "Light", null, X: 2, Y: 4, Z: 2)],
                [], null, null, [new(-10, -10, 10, 10),new(2,2,4,4,1,4)])
        });
        Refresh(frame, "Connected", 92);
        UpdateLayout();
        var cell = new Point3D(2,4,2);
        var pointer = map.Project(cell);
        map.ZoomAt(pointer,240);
        if (map.Zoom <= 1 || (map.Project(cell)-pointer).Length > .001)
            throw new System.IO.InvalidDataException("Ship map zoom lost its anchor.");
        var drag = new Vector(16,-12);
        map.Drag(drag,MouseButton.Right);
        var focus = map.FocusPoint;
        var panned = map.Project(cell);
        if ((panned-pointer-drag).Length > .001) throw new System.IO.InvalidDataException("Ship map pan failed.");
        map.Drag(new Vector(40,55),MouseButton.Left);
        var rotated = map.Project(cell);
        if ((rotated-panned).Length < .1 || map.FocusPoint != focus ||
            (map.Project(new Point3D(2,0,2))-rotated).Length < 1)
            throw new System.IO.InvalidDataException("Orbit lost focus or height.");
        equipment.SelectedIndex = 0;
        Refresh(frame, "Connected", 92);
        if ((map.Project(cell)-rotated).Length > .001 || !fitMap.IsEnabled ||
            !map.Markers.Any(dot => dot.Brush == Brushes.Gold))
            throw new System.IO.InvalidDataException("Ship map lost the selection or camera on refresh.");
        fitMap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (map.Changed || map.Zoom != 1 || (map.Project(cell)-pointer).Length > .001)
            throw new System.IO.InvalidDataException("Ship map did not fit to the viewport.");
    }
}
