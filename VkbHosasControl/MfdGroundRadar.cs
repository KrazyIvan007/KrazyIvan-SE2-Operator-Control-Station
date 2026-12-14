using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly GroundRadarView groundRadar = new();
    private DockPanel? groundRadarContent;
    internal bool ShowingGroundRadar => settings.Page == "Ground Radar" && IsVisible;
    internal int GroundRadarRangeMeters => settings.GroundRadarRangeMeters == 500 ? 500
        : Math.Clamp(settings.GroundRadarRangeMeters / 1000 ?? settings.GroundRadarRangeKm, 1, 10) * 1000;

    private UIElement GroundRadarContent()
    {
        if (groundRadarContent != null) return groundRadarContent;
        var range = new ComboBox
        {
            ItemsSource = new[] { "500 m" }.Concat(Enumerable.Range(1, 10).Select(value => $"{value} km")),
            SelectedIndex = GroundRadarRangeMeters / 1000, MinWidth = 65,
            Foreground = Brushes.Black, Background = Brushes.White
        };
        range.SelectionChanged += (_, _) =>
        {
            if (range.SelectedIndex < 0) return;
            settings.GroundRadarRangeKm = Math.Max(1, range.SelectedIndex);
            settings.GroundRadarRangeMeters = range.SelectedIndex == 0 ? 500 : range.SelectedIndex * 1000;
            groundRadar.AltitudeLimit = GroundRadarRangeMeters;
            changed();
        };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        toolbar.Children.Add(new TextBlock { Text = "Detection range", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0), Foreground = Ink });
        toolbar.Children.Add(range);
        groundRadar.AltitudeLimit = GroundRadarRangeMeters;
        DockPanel.SetDock(toolbar, Dock.Top);
        groundRadarContent = new DockPanel();
        groundRadarContent.Children.Add(toolbar);
        groundRadarContent.Children.Add(groundRadar);
        return groundRadarContent;
    }

    internal void RefreshGroundRadar(string? grid, JsonElement? sample, DateTimeOffset captured)
    {
        if (grid == null || grid != String(frame, "GridId"))
            groundRadar.Update(null, default);
        else
            groundRadar.Update(sample, captured, settings.RadarContacts, settings.RadarShowGps,
                settings.RadarShowRadio ? navigation?.Selected(NavigationWorld(frame)) : null);
    }
}

internal sealed class GroundRadarView : FrameworkElement
{
    internal sealed record Target(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id);
    internal sealed record StaticShape(Vertex[] Corners, Vertex[] Connectors);
    internal sealed record Snapshot(double? Altitude, int Size, double Range, double?[] Heights,
        Target[] Contacts, double ShipX, double ShipY, double Heading = 0, double Pitch = 0,
        double Roll = 0, double GroundElevation = 0, long PatchId = 0, StaticShape[]? StaticGrids = null);

    private static readonly Brush[] Palette =
    [
        Paint("#14243B"), Paint("#16354E"), Paint("#184556"), Paint("#205B60"),
        Paint("#42674E"), Paint("#776746"), Paint("#986A49"), Paint("#BB8257")
    ];
    private static readonly Pen Contour = Line("#70A9B7", .7);
    private static readonly Pen MajorContour = Line("#AFE8EB", 1.15);
    private static readonly Pen ShipOutline = Line("#09131F", 2);
    private static readonly Pen OpeningLeader = Line("#FF7D87", 1.1);
    private static readonly Pen MarkerOutline = new(Brushes.Black, 1.5);
    private static readonly Brush StaticFill = Paint("#BBDDC7");
    private static readonly Pen StaticEdge = Line("#E3FFEC", 1);
    private static readonly Pen ConnectorRing = Line("#62FF93", 1.6);
    internal readonly record struct Vertex(double X, double Y, double Elevation);
    private readonly record struct Pose(double X, double Y, double Altitude, double Heading, double Pitch, double Roll);
    private Snapshot? snapshot;
    private Snapshot? latest;
    private Pose pose, targetPose;
    private double terrainOpacity;
    private bool terrainExpected, animating;
    private long lastRender;
    private long lastPulseRender;
    private DateTimeOffset timestamp;
    private RadarContactKinds kinds;
    private bool gps;
    private HashSet<string>? frequencies;
    private double altitudeLimit = 1000;
    internal double AltitudeLimit
    {
        set
        {
            altitudeLimit = value;
            RefreshTarget();
        }
    }

    internal GroundRadarView()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Animate();
            else StopAnimation();
        };
    }

    internal void Update(JsonElement? sample, DateTimeOffset captured, RadarContactKinds filters = RadarContactKinds.All,
        bool showGps = true, HashSet<string>? selectedFrequencies = null)
    {
        bool displayChanged = kinds != filters || gps != showGps || !ReferenceEquals(frequencies, selectedFrequencies);
        (kinds, gps, frequencies) = (filters, showGps, selectedFrequencies);
        if (sample == null)
        {
            if (latest == null || DateTimeOffset.UtcNow - timestamp < TimeSpan.FromMilliseconds(450)) return;
            latest = null;
            timestamp = default;
        }
        else
        {
            if (captured == timestamp && !displayChanged) return;
            if (captured != timestamp) latest = sample.Value.Deserialize<Snapshot>();
            timestamp = captured;
        }
        RefreshTarget();
    }

    private void RefreshTarget()
    {
        terrainExpected = latest is { Altitude: { } altitude, Size: >= 2 and <= 33, Range: > 0 } &&
            altitude <= altitudeLimit && latest.Heights?.Length == latest.Size * latest.Size;
        if (terrainExpected && latest is { } incoming)
        {
            targetPose = new(incoming.ShipX, incoming.ShipY, incoming.Altitude!.Value,
                incoming.Heading, incoming.Pitch, incoming.Roll);
            if (snapshot == null || terrainOpacity == 0) pose = targetPose;
            else if (snapshot.PatchId != incoming.PatchId)
                pose = pose with { X = targetPose.X, Y = targetPose.Y };
            snapshot = incoming;
        }
        Animate();
        InvalidateVisual();
    }

    private void Animate()
    {
        if (animating || !IsVisible) return;
        animating = true;
        lastRender = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += RenderFrame;
    }

    private void StopAnimation()
    {
        if (!animating) return;
        CompositionTarget.Rendering -= RenderFrame;
        animating = false;
    }

    private void RenderFrame(object? sender, EventArgs args)
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = Math.Clamp(Stopwatch.GetElapsedTime(lastRender, now).TotalSeconds, 0, .1);
        lastRender = now;
        double fade = terrainExpected ? 1 : 0;
        double previousOpacity = terrainOpacity;
        terrainOpacity += Math.Clamp(fade - terrainOpacity, -seconds / .85, seconds / .35);
        if (!terrainExpected && terrainOpacity <= 0) snapshot = null;
        double step = 1 - Math.Exp(-seconds / .12);
        double headingError = Math.IEEERemainder(targetPose.Heading - pose.Heading, 2 * Math.PI);
        var next = new Pose(
            pose.X + (targetPose.X - pose.X) * step, pose.Y + (targetPose.Y - pose.Y) * step,
            pose.Altitude + (targetPose.Altitude - pose.Altitude) * step, pose.Heading + headingError * step,
            pose.Pitch + (targetPose.Pitch - pose.Pitch) * step, pose.Roll + (targetPose.Roll - pose.Roll) * step);
        bool settling = Math.Abs(next.X - targetPose.X) + Math.Abs(next.Y - targetPose.Y) > .0005 ||
            Math.Abs(next.Altitude - targetPose.Altitude) > .25 || Math.Abs(headingError) > .001 ||
            Math.Abs(next.Pitch - targetPose.Pitch) + Math.Abs(next.Roll - targetPose.Roll) > .001;
        pose = settling ? next : targetPose;
        bool pulsing = terrainExpected && snapshot?.StaticGrids?.Any(grid => grid.Connectors.Length > 0) == true;
        bool pulseDue = pulsing && Stopwatch.GetElapsedTime(lastPulseRender, now).TotalMilliseconds >= 50;
        if (pulseDue) lastPulseRender = now;
        if (settling || previousOpacity != terrainOpacity || pulseDue) InvalidateVisual();
        if (!pulsing && (!settling || snapshot == null) && Math.Abs(terrainOpacity - fade) < .001) StopAnimation();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawRectangle(MfdDisplayWindow.Surface, null, new Rect(RenderSize));
        DrawText(drawing, "Topo Radar", new WpfPoint(10, 8), MfdDisplayWindow.Accent);
        if (snapshot is not { } data || terrainOpacity <= 0)
        {
            DrawStatus(drawing, 1);
            return;
        }
        double transition = terrainOpacity * terrainOpacity * (3 - 2 * terrainOpacity);
        drawing.PushOpacity(transition);
        DrawText(drawing, $"{pose.Altitude:N0} m AGL", new WpfPoint(10, 28), MfdDisplayWindow.Ink);
        double zoom = 1 / (1 + Math.Clamp(pose.Altitude / data.Range, 0, 8) * .06);
        double horizontal = Math.Max(10, ActualWidth * .35 * zoom);
        double vertical = Math.Max(7, ActualHeight * (.27 + Math.Clamp(pose.Pitch, -.8, .8) * .07) * zoom);
        var known = data.Heights.OfType<double>().Where(double.IsFinite).ToArray();
        double minimum = known.Length > 0 ? known.Min() : 0;
        double maximum = known.Length > 0 ? known.Max() : 0;
        double center = (maximum + minimum) / 2;
        double relief = Math.Max(140, maximum - minimum);
        double interval = Math.Max(20, Math.Ceiling(relief / 500) * 20);
        double headingSin = Math.Sin(pose.Heading), headingCos = Math.Cos(pose.Heading);
        double bank = Math.Clamp(pose.Roll, -.8, .8) * .14;
        WpfPoint Project(Vertex point)
        {
            double dx = point.X - pose.X, dy = point.Y - pose.Y;
            double across = dx * headingCos - dy * headingSin;
            double ahead = dx * headingSin + dy * headingCos;
            double screenX = across * horizontal * (1 - .09 * ahead);
            double screenY = -ahead * vertical - (point.Elevation - center) * vertical / relief;
            return new(ActualWidth / 2 + screenX - screenY * bank, ActualHeight * .53 + screenY + screenX * bank);
        }
        int size = data.Size;
        double Step(int i) => 2d * i / (size - 1) - 1;
        for (int row = 0; row < size - 1; row++)
        for (int column = 0; column < size - 1; column++)
        {
            int i = row * size + column;
            double x0 = Step(column), x1 = Step(column + 1), y0 = -Step(row), y1 = -Step(row + 1);
            double? a = data.Heights[i], b = data.Heights[i + 1],
                c = data.Heights[i + size], d = data.Heights[i + size + 1];
            if (a is { } topLeft && b is { } topRight && d is { } bottomRight)
                DrawTriangle(new(x0, y0, topLeft), new(x1, y0, topRight), new(x1, y1, bottomRight));
            if (a is { } left && d is { } diagonal && c is { } bottomLeft)
                DrawTriangle(new(x0, y0, left), new(x1, y1, diagonal), new(x0, y1, bottomLeft));
        }
        foreach (var target in data.Contacts ?? [])
        {
            if (!Visible(target)) continue;
            var point = Project(new(target.X, target.Y, target.Elevation));
            if (target.Kind == "TerrainOpening")
            {
                DrawOpening(drawing, point, target.Name ?? "Possible cave / tunnel");
                continue;
            }
            var brush = target.Kind switch
            {
                "Ore" => Brushes.Gold,
                "Radio" => MfdDisplayWindow.Accent,
                "GPS" => MfdDisplayWindow.Ink,
                _ => target.Relation == "Hostile" ? MfdDisplayWindow.Red : Brushes.White
            };
            drawing.DrawEllipse(brush, MarkerOutline, point, 4, 4);
        }
        double pulse = Environment.TickCount64 % 1600 / 1600d;
        foreach (var grid in data.StaticGrids ?? [])
        {
            foreach (int[] face in BoxFaces)
            {
                var p = face.Select(i => Project(grid.Corners[i])).ToArray();
                drawing.DrawGeometry(StaticFill, StaticEdge, Triangle(p[0], p[1], p[2]));
                drawing.DrawGeometry(StaticFill, StaticEdge, Triangle(p[0], p[2], p[3]));
            }
            foreach (var connector in grid.Connectors)
            {
                var point = Project(connector);
                drawing.DrawEllipse(ConnectorRing.Brush, MarkerOutline, point, 2.5, 2.5);
                drawing.PushOpacity(1 - pulse * .85);
                drawing.DrawEllipse(null, ConnectorRing, point, 5 + pulse * 9, 5 + pulse * 9);
                drawing.Pop();
            }
        }
        var ship = Project(new(pose.X, pose.Y, data.GroundElevation));
        drawing.DrawGeometry(Brushes.Gold, ShipOutline, Triangle(ship + new Vector(0, -10),
            ship + new Vector(7, 6), ship + new Vector(-7, 6)));
        double legendY = Math.Max(48, ActualHeight - 27);
        for (int i = 0; i < Palette.Length; i++)
            drawing.DrawRectangle(Palette[i], null, new Rect(10 + i * 12, legendY, 12, 8));
        DrawText(drawing, $"{center - relief / 2:+0;-0;0} to {center + relief / 2:+0;-0;0} m · {interval:N0} m contours", new WpfPoint(112, legendY - 3),
            MfdDisplayWindow.Ink, ActualWidth - 122);
        drawing.Pop();
        DrawStatus(drawing, 1 - transition);

        void DrawTriangle(Vertex a, Vertex b, Vertex c)
        {
            if (!double.IsFinite(a.Elevation) || !double.IsFinite(b.Elevation) || !double.IsFinite(c.Elevation)) return;
            double mean = (a.Elevation + b.Elevation + c.Elevation) / 3;
            int band = (int)Math.Clamp(((mean - center) / relief + .5) * Palette.Length, 0, Palette.Length - 1);
            drawing.DrawGeometry(Palette[band], null, Triangle(Project(a), Project(b), Project(c)));
            int start = (int)Math.Ceiling(Math.Min(a.Elevation, Math.Min(b.Elevation, c.Elevation)) / interval);
            int end = (int)Math.Floor(Math.Max(a.Elevation, Math.Max(b.Elevation, c.Elevation)) / interval);
            for (int level = start; level <= end; level++)
            {
                double elevation = level * interval;
                var first = Cross(a, b, elevation);
                var second = Cross(b, c, elevation);
                var third = Cross(c, a, elevation);
                if ((first ?? second) is { } from && (third ?? second) is { } to && from != to)
                    drawing.DrawLine(level % 5 == 0 ? MajorContour : Contour, Project(from), Project(to));
            }
        }
    }

    private void DrawStatus(DrawingContext drawing, double opacity)
    {
        if (opacity <= 0) return;
        var status = new FormattedText("[No Topography Detected]", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            22, Brushes.Yellow, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, ActualWidth - 20), TextAlignment = TextAlignment.Center
        };
        double top = Math.Max(35, (ActualHeight - status.Height) / 2);
        drawing.PushOpacity(opacity);
        drawing.DrawRoundedRectangle(MfdDisplayWindow.Surface, null,
            new Rect(Math.Max(3, (ActualWidth - status.Width) / 2 - 8), top - 3, status.Width + 16, status.Height + 6), 4, 4);
        drawing.DrawText(status, new WpfPoint(10, top));
        drawing.Pop();
    }

    private static Vertex? Cross(Vertex a, Vertex b, double elevation)
    {
        if ((a.Elevation < elevation) == (b.Elevation < elevation)) return null;
        double fraction = (elevation - a.Elevation) / (b.Elevation - a.Elevation);
        return new(a.X + (b.X - a.X) * fraction, a.Y + (b.Y - a.Y) * fraction, elevation);
    }

    private static StreamGeometry Triangle(WpfPoint a, WpfPoint b, WpfPoint c)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(a, true, true);
            path.LineTo(b, true, false);
            path.LineTo(c, true, false);
        }
        return shape;
    }

    private static readonly int[][] BoxFaces =
        [[0, 1, 3, 2], [4, 5, 7, 6], [0, 1, 5, 4], [2, 3, 7, 6], [0, 2, 6, 4], [1, 3, 7, 5]];

    private bool Visible(Target target)
    {
        if (target.Kind == "TerrainOpening") return true;
        if (target.Kind == "GPS") return gps;
        if (target.Kind == "Radio") return target.Id != null && frequencies?.Contains(target.Id) == true;
        if (target.Kind == "Ore") return kinds.HasFlag(RadarContactKinds.Ore);
        return target.Relation.ToUpperInvariant() switch
        {
            "HOSTILE" or "ENEMY" or "ENEMIES" => true,
            "FRIENDLY" or "FRIEND" or "ALLIED" or "ALLY" or "OWNER" or "FACTIONSHARE" => kinds.HasFlag(RadarContactKinds.Friendly),
            _ => kinds.HasFlag(RadarContactKinds.Neutral)
        };
    }

    private void DrawOpening(DrawingContext drawing, WpfPoint point, string caption)
    {
        if (point.X < 0 || point.X > ActualWidth || point.Y < 0 || point.Y > ActualHeight) return;
        var label = new FormattedText(caption, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, MfdDisplayWindow.Red, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double x = Math.Clamp(point.X + 17, 5, Math.Max(5, ActualWidth - label.Width - 10));
        double y = Math.Clamp(point.Y - 26, 49, Math.Max(49, ActualHeight - 42));
        var anchor = new WpfPoint(x > point.X ? x : x + label.Width, y + label.Height);
        drawing.DrawLine(OpeningLeader, point, anchor);
        drawing.DrawEllipse(MfdDisplayWindow.Surface, OpeningLeader, point, 4, 4);
        drawing.DrawRoundedRectangle(MfdDisplayWindow.Surface, null, new Rect(x - 3, y - 2, label.Width + 6, label.Height + 4), 3, 3);
        drawing.DrawText(label, new WpfPoint(x, y));
    }

    private void DrawText(DrawingContext drawing, string text, WpfPoint point, Brush brush, double? width = null)
    {
        var label = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (width is > 0) label.MaxTextWidth = width.Value;
        drawing.DrawText(label, point);
    }

    private static Brush Paint(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(string color, double width)
    {
        var pen = new Pen(Paint(color), width);
        pen.Freeze();
        return pen;
    }
}
