using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MapPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly Canvas map = new() { Background = Shell, Height = 200, ClipToBounds = true };
    private readonly Canvas mapLayer = new();
    private readonly MatrixTransform mapTransform = new();
    private readonly ScaleTransform mapMarkerScale = new();
    private readonly Button fitMap = new()
    {
        Content = "Fit map", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(6, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, ToolTip = "Center the whole grid. You can also double-click the map."
    };
    private Size mapExtent;
    private double mapZoom = 1;
    private Vector mapPan;
    private MapPoint? lastDragPoint;

    private void AddShipMap(StackPanel inspector)
    {
        var header = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
        DockPanel.SetDock(fitMap, Dock.Right);
        fitMap.Click += (_, _) => FitShipMap();
        header.Children.Add(fitMap);
        var labels = new StackPanel();
        labels.Children.Add(new TextBlock { Text = "Ship map (top view)", Foreground = Text, TextWrapping = TextWrapping.Wrap });
        labels.Children.Add(new TextBlock
        {
            Text = "Scroll & Mouse to change view", Foreground = Muted, TextWrapping = TextWrapping.Wrap,
            ToolTip = "Scroll to zoom at the pointer. Hold the left mouse button and drag to pan."
        });
        header.Children.Add(labels);
        inspector.Children.Add(header);
        inspector.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = map });
        mapLayer.RenderTransform = mapTransform;
        map.Children.Add(mapLayer);
        map.SizeChanged += (_, _) => DrawMap();
        map.PreviewMouseWheel += (_, e) =>
        {
            if (mapLayer.Children.Count == 0) return;
            ZoomShipMap(e.GetPosition(map), e.Delta);
            e.Handled = true;
        };
        map.MouseLeftButtonDown += (_, e) =>
        {
            if (mapLayer.Children.Count == 0) return;
            if (e.ClickCount == 2) FitShipMap();
            else if (map.CaptureMouse())
            {
                lastDragPoint = e.GetPosition(map);
                map.Cursor = Cursors.SizeAll;
            }
            e.Handled = true;
        };
        map.MouseMove += (_, e) =>
        {
            if (!map.IsMouseCaptured) return;
            if (e.LeftButton == MouseButtonState.Pressed) DragShipMap(e.GetPosition(map));
            else EndMapDrag();
            e.Handled = true;
        };
        map.MouseLeftButtonUp += (_, e) =>
        {
            if (!map.IsMouseCaptured) return;
            EndMapDrag();
            e.Handled = true;
        };
        map.LostMouseCapture += (_, _) => EndMapDrag();
        map.IsVisibleChanged += (_, _) => { if (!map.IsVisible) EndMapDrag(); };
    }

    private void EndMapDrag()
    {
        lastDragPoint = null;
        map.Cursor = mapLayer.Children.Count == 0 ? Cursors.Arrow : Cursors.Hand;
        if (map.IsMouseCaptured) map.ReleaseMouseCapture();
    }

    private void FitShipMap()
    {
        EndMapDrag();
        mapZoom = 1;
        mapPan = default;
        ApplyMapView();
    }

    private void ZoomShipMap(MapPoint pointer, int delta)
    {
        double zoom = Math.Clamp(mapZoom * Math.Pow(1.2, delta / 120d), 1, 32);
        if (zoom <= 1.000001) { FitShipMap(); return; }
        // Keep the same grid location under the cursor as the magnification changes.
        var anchor = pointer - new MapPoint(map.ActualWidth / 2, map.ActualHeight / 2);
        mapPan = anchor + (mapPan - anchor) * (zoom / mapZoom);
        mapZoom = zoom;
        ApplyMapView();
    }

    private void DragShipMap(MapPoint position)
    {
        if (lastDragPoint is not { } previous) return;
        lastDragPoint = position;
        mapPan += position - previous;
        ApplyMapView();
    }

    private void ApplyMapView()
    {
        // Move one layer instead of rebuilding every block per mouse event.
        double x = map.ActualWidth / 2, y = map.ActualHeight / 2;
        double limitX = Math.Max(0, x + mapExtent.Width * mapZoom / 2 - 16);
        double limitY = Math.Max(0, y + mapExtent.Height * mapZoom / 2 - 16);
        mapPan.X = Math.Clamp(mapPan.X, -limitX, limitX);
        mapPan.Y = Math.Clamp(mapPan.Y, -limitY, limitY);
        mapTransform.Matrix = new Matrix(mapZoom, 0, 0, mapZoom,
            x * (1 - mapZoom) + mapPan.X, y * (1 - mapZoom) + mapPan.Y);
        // Keep dots at their original size so close neighbors separate as the view zooms.
        mapMarkerScale.ScaleX = mapMarkerScale.ScaleY = 1 / mapZoom;
        fitMap.IsEnabled = mapLayer.Children.Count > 0 && (mapZoom != 1 || mapPan != default);
    }

    private void CheckShipMap()
    {
        var frame = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            GridId = "grid", SeatId = "seat", SeatOccupied = true,
            ControlPanel = new Report("grid", "seat", [new("id", "Light", "Light", null, X: 2, Z: 2)],
                [], null, null, [new(-10, -10, 10, 10)])
        });
        Refresh(frame, "Connected", 92);
        UpdateLayout();
        var pointer = new MapPoint(map.ActualWidth * .55, map.ActualHeight * .55);
        ZoomShipMap(pointer, 240);
        if (mapZoom <= 1 || (mapTransform.Transform(pointer) - pointer).Length > .001)
            throw new System.IO.InvalidDataException("Ship map zoom lost its anchor.");
        lastDragPoint = pointer;
        var drag = new Vector(16, -12);
        DragShipMap(pointer + drag);
        EndMapDrag();
        equipment.SelectedIndex = 0;
        Refresh(frame, "Connected", 92);
        if ((mapTransform.Transform(pointer) - pointer - drag).Length > .001 || !fitMap.IsEnabled ||
            !mapLayer.Children.OfType<System.Windows.Shapes.Ellipse>().Any(dot => dot.Fill == Brushes.Gold))
            throw new System.IO.InvalidDataException("Ship map lost the selection or pan on refresh.");
        fitMap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!mapTransform.Matrix.IsIdentity || mapMarkerScale.ScaleX != 1)
            throw new System.IO.InvalidDataException("Ship map did not fit to the viewport.");
    }
}
