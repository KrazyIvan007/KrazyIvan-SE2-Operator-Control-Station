using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed class LandingSettings
{
    public int Range { get; set; } = 50;
    public bool NamedOnly { get; set; }
    public int StreamRate { get; set; } = 10;
    public bool ThrustLimitEnabled { get; set; }
    public int ThrustLimitPercent { get; set; } = 5;
    public bool HighlightLockable { get; set; } = true;
    public Dictionary<string, string>? Colors { get; set; }

    internal static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        ["Ship connector"] = "#64B5FF", ["Grid connector"] = "#FF555D", ["Ready / locked"] = "#5AF58D"
    };

    internal int DetectionRange => Math.Clamp((int)Math.Round(Range / 10.0), 1, 10) * 10;
}

internal sealed partial class MfdDisplayWindow
{
    internal Func<string, LandingSettings>? LandingPreferences { get; init; }
    private LandingSettings? landingSettings;
    private DockPanel? landingPanel;
    private ComboBox? landingRange;
    private CheckBox? landingNamedOnly;
    private CheckBox? landingThrustLimit;
    private ContentControl? landingScope;
    private string? landingKey;
    private bool refreshingLanding;
    private JsonElement? fastLanding;
    private string? fastLandingGrid;
    private JsonElement? previousLandingPair;
    private string? previousLandingGrid;

    internal bool ShowingLanding => settings.Page == "Landing Assist";
    internal bool ShowingRadar => settings.Page == "Radar";
    private (string Grid, JsonElement Value, DateTimeOffset Captured)? radarMotion;

    private JsonElement? RadarMotionForFrame() => radarMotion is { } motion &&
        motion.Grid == String(frame, "GridId") && DateTimeOffset.UtcNow - motion.Captured < TimeSpan.FromMilliseconds(650)
        ? motion.Value : null;

    internal void RefreshRadarMotion(string? grid, JsonElement? value, DateTimeOffset captured)
    {
        if (grid == null || value == null || radarMotion?.Captured == captured) return;
        radarMotion = (grid, value.Value, captured);
        if (grid == String(frame, "GridId") && connection == "Connected")
            radar.Update(frame, navigation?.Selected(NavigationWorld(frame)), value);
    }

    internal void RefreshLanding(string? grid, JsonElement? sample)
    {
        fastLandingGrid = grid;
        fastLanding = sample;
        DrawLanding();
    }

    private void DrawLanding()
    {
        if (landingPanel == null) CreateLanding();
        if (!ReferenceEquals(pageContent.Content, landingPanel)) pageContent.Content = landingPanel;
        lastPageKey = null;

        string grid = String(frame, "GridId");
        if (grid != previousLandingGrid)
        {
            previousLandingGrid = grid;
            previousLandingPair = null;
        }
        landingSettings = grid.Length > 0 ? LandingPreferences?.Invoke(grid) : null;
        int range = landingSettings?.DetectionRange ?? 50;
        refreshingLanding = true;
        landingRange!.IsEnabled = landingNamedOnly!.IsEnabled = landingSettings != null;
        landingRange.SelectedIndex = range / 10 - 1;
        landingNamedOnly.IsChecked = landingSettings?.NamedOnly == true;
        landingThrustLimit!.IsEnabled = landingSettings != null && connection == "Connected";
        landingThrustLimit.IsChecked = landingSettings?.ThrustLimitEnabled == true;
        refreshingLanding = false;

        var telemetry = grid == fastLandingGrid ? fastLanding : null;
        telemetry ??= Member(frame, "Landing");
        var pair = Member(telemetry, landingSettings?.NamedOnly == true ? "Parking" : "Nearest");
        bool withinRange = OptionalNumber(pair, "Distance") is { } distance && distance <= range;
        bool fresh = connection == "Connected";
        var colors = LandingSettings.Defaults.Keys.Select(ColorFor).ToArray();
        bool highlightLockable = landingSettings?.HighlightLockable ?? true;
        string key = $"{grid}|{range}|{fresh}|{connection}|{Bool(telemetry, "Complete")}|{pair?.GetRawText()}|{string.Join('|', colors)}|{highlightLockable}";
        if (landingKey == key) return;
        landingKey = key;
        if (!fresh || telemetry?.ValueKind != JsonValueKind.Object || !withinRange)
        {
            previousLandingPair = null;
            string message = fresh && telemetry?.ValueKind == JsonValueKind.Object && Bool(telemetry, "Complete") == true
                ? "[NO PARKING CONNECTORS DETECTED]"
                : fresh ? "Landing telemetry unavailable" : connection;
            var label = Label(message, ColorBrush("#FF444D"), 23);
            label.FontWeight = FontWeights.Bold;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            landingScope!.Content = label;
            return;
        }

        landingScope!.Content = RenderLandingPair(pair, ColorBrush(colors[0]), ColorBrush(colors[1]), ColorBrush(colors[2]),
            previousLandingPair, Math.Clamp(landingSettings?.StreamRate ?? 10, 5, 20), highlightLockable);
        previousLandingPair = pair?.Clone();

        string ColorFor(string key) => landingSettings?.Colors?.GetValueOrDefault(key) is { Length: 7 } hex &&
            hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit) ? hex : LandingSettings.Defaults[key];
    }

    private void CreateLanding()
    {
        landingPanel = new DockPanel { LastChildFill = true, Margin = new Thickness(10) };
        var header = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(header, Dock.Top);
        var title = Label("Landing Assist", Ink, 16);
        title.Margin = new Thickness(0, 0, 14, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        var rangeLabel = Label("Detection range", Ink, 12);
        rangeLabel.Margin = new Thickness(0, 0, 6, 0);
        rangeLabel.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(rangeLabel);
        landingRange = new ComboBox { ItemsSource = Enumerable.Range(1, 10).Select(step => $"{step * 10} m"), MinWidth = 70 };
        WindowChrome.SetIsHitTestVisibleInChrome(landingRange, true);
        landingRange.SelectionChanged += (_, _) =>
        {
            if (refreshingLanding || landingSettings == null || landingRange.SelectedIndex < 0) return;
            landingSettings.Range = (landingRange.SelectedIndex + 1) * 10;
            changed();
            DrawLanding();
        };
        header.Children.Add(landingRange);
        landingPanel.Children.Add(header);

        landingNamedOnly = new CheckBox
        {
            Content = new TextBlock { Text = "Use \"Parking Connector\" labeled connector as parking connector only.", TextWrapping = TextWrapping.Wrap },
            Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(landingNamedOnly, true);
        landingNamedOnly.Click += (_, _) =>
        {
            if (landingSettings == null) return;
            landingSettings.NamedOnly = landingNamedOnly.IsChecked == true;
            changed();
            DrawLanding();
        };
        landingThrustLimit = new CheckBox
        {
            Content = "Enable Landing Thrust Limit Assist", Foreground = Brushes.White,
            Margin = new Thickness(0, 6, 0, 0)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(landingThrustLimit, true);
        landingThrustLimit.Click += (_, _) =>
        {
            if (landingSettings == null) return;
            landingSettings.ThrustLimitEnabled = landingThrustLimit.IsChecked == true;
            changed();
        };
        var footer = new StackPanel();
        footer.Children.Add(landingThrustLimit);
        footer.Children.Add(landingNamedOnly);
        DockPanel.SetDock(footer, Dock.Bottom);
        landingPanel.Children.Add(footer);
        landingScope = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        landingPanel.Children.Add(landingScope);
    }

    private static Viewbox RenderLandingPair(JsonElement? pair, Brush ship, Brush target, Brush aligned,
        JsonElement? previous, int rate, bool highlightLockable)
    {
        const double centerX = 166, centerY = 113;
        const double crosshairScale = .85;
        const double shipRadius = 56 * crosshairScale, targetRadius = 48 * crosshairScale;
        const double crosshairOverhang = 9 * crosshairScale;
        const double shipLabel = centerY + shipRadius + 10;
        var canvas = new Canvas { Width = 520, Height = 281, ClipToBounds = true };
        bool locked = Bool(pair, "Locked") == true;
        bool ready = Bool(pair, "Ready") == true;
        bool merged = locked || (ready && PreciselyAligned(pair));
        bool lockable = ready && !merged && highlightLockable;
        if (lockable)
            ship = target = ColorBrush("#FFE04D");
        double range = Number(pair, "Distance");
        double ahead = Number(pair, "Ahead");
        var (x, y) = TargetPoint(pair);
        if (merged)
        {
            Crosshair(centerX, centerY, shipRadius, aligned);
            Caption(locked ? "Locked" : "Ready to Lock", centerX, shipLabel, aligned, 20);
        }
        else
        {
            if (lockable)
            {
                var banner = Label("[LOCKABLE]", target, 23);
                banner.FontWeight = FontWeights.Bold;
                banner.Width = 270;
                banner.TextAlignment = TextAlignment.Center;
                Put(banner, centerX - banner.Width / 2, 0);
            }
            Crosshair(centerX, centerY, shipRadius, ship);
            var firstMark = canvas.Children.Count;
            DrawTarget(x, y, Member(pair, "Face"));
            double targetLabel = y + targetRadius + 10;
            if (Math.Abs(x - centerX) < 126 && Math.Abs(targetLabel - shipLabel) < 21)
                targetLabel = shipLabel + 22;
            Caption("Grid Connector", x, targetLabel, target, 15);
            if (previous != null && !(Bool(previous,"Ready") == true && PreciselyAligned(previous)) && Bool(previous,"Locked") != true &&
                String(previous,"Name") == String(pair,"Name"))
            {
                var (oldX, oldY) = TargetPoint(previous);
                var motion = Slide(oldX - x, oldY - y);
                for (int i = firstMark; i < canvas.Children.Count; i++) canvas.Children[i].RenderTransform = motion;
            }
            Caption(String(pair, "Name"), centerX, shipLabel, ship, 15);
        }
        Caption($"{range:0.00} m", centerX, 232, Ink, 23);
        if (ahead < -.05 && !merged) Caption("Target behind connector", centerX, 257, Amber, 14);
        Bubble("Pitch", 21, vertical: true);
        Bubble("Yaw", 102, vertical: false);
        Bubble("Roll", 183, vertical: false, circular: true);
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform };

        static bool PreciselyAligned(JsonElement? sample)
        {
            if (Bool(sample, "PrecisionReady") == false) return false;
            double right = Number(sample, "Right"), up = Number(sample, "Up");
            double pitch = Number(sample, "Pitch"), yaw = Number(sample, "Yaw"), roll = Number(sample, "Roll");
            // The green cue uses a tighter display threshold than the game's lock check.
            return right * right + up * up <= .025 * .025 && pitch * pitch + yaw * yaw + roll * roll <= 1;
        }

        static (double X, double Y) TargetPoint(JsonElement? sample)
        {
            double scale = 126 / Math.Max(.25, Math.Abs(Number(sample, "Ahead")) * .6);
            return (centerX + Math.Clamp(Number(sample, "Right") * scale, -87, 87),
                centerY - Math.Clamp(Number(sample, "Up") * scale, -43, 43));
        }

        TranslateTransform Slide(double dx, double dy)
        {
            var motion = new TranslateTransform();
            var duration = TimeSpan.FromSeconds(1.0 / rate);
            motion.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, duration));
            motion.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, duration));
            return motion;
        }

        void Put(FrameworkElement element, double left, double top)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            canvas.Children.Add(element);
        }

        void Segment(double x1, double y1, double x2, double y2, Brush brush, bool dotted = false)
        {
            var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = 2 };
            if (dotted) { line.StrokeDashArray = [1, 3]; line.StrokeDashCap = PenLineCap.Round; }
            canvas.Children.Add(line);
        }

        void Crosshair(double cx, double cy, double radius, Brush color)
        {
            Put(new Ellipse { Width = radius * 2, Height = radius * 2, Stroke = color, StrokeThickness = 2.5 }, cx - radius, cy - radius);
            Segment(cx - radius - crosshairOverhang, cy, cx + radius + crosshairOverhang, cy, color, dotted: true);
            Segment(cx, cy - radius - crosshairOverhang, cx, cy + radius + crosshairOverhang, color, dotted: true);
        }

        void DrawTarget(double cx, double cy, JsonElement? face)
        {
            if (face?.ValueKind != JsonValueKind.Object)
            {
                Crosshair(cx, cy, targetRadius, target);
                return;
            }

            var right = ReadAxis("Right");
            var up = ReadAxis("Up");
            const int rimSegments = 36;
            var nearRim = new StreamGeometry();
            var farRim = new StreamGeometry();
            using (var near = nearRim.Open())
            using (var far = farRim.Open())
            {
                WpfPoint start = Project(1, 0);
                for (int i = 1; i <= rimSegments; i++)
                {
                    double angle = i * Math.Tau / rimSegments;
                    double midpoint = (i - .5) * Math.Tau / rimSegments;
                    WpfPoint end = Project(Math.Cos(angle), Math.Sin(angle));
                    var rim = Depth(Math.Cos(midpoint), Math.Sin(midpoint)) <= .025 ? near : far;
                    rim.BeginFigure(start, isFilled: false, isClosed: false);
                    rim.LineTo(end, isStroked: true, isSmoothJoin: true);
                    start = end;
                }
            }
            AddRim(farRim, .48, 1.5);
            AddRim(nearRim, 1, 2.5);
            double arm = 1 + crosshairOverhang / targetRadius;
            DrawArm(Project(-arm, 0), Project(arm, 0));
            DrawArm(Project(0, -arm), Project(0, arm));
            WpfPoint tickLeft = Project(-.1, 1.08);
            WpfPoint tickRight = Project(.1, 1.08);
            Segment(tickLeft.X, tickLeft.Y, tickRight.X, tickRight.Y, target);

            (double X, double Y, double Depth) ReadAxis(string axis) =>
                (Number(face, axis + "X"), Number(face, axis + "Y"), Number(face, axis + "Depth"));

            double Depth(double horizontal, double vertical) => horizontal * right.Depth + vertical * up.Depth;

            WpfPoint Project(double horizontal, double vertical)
            {
                double scale = targetRadius / (1 + .24 * Depth(horizontal, vertical));
                return new(cx + scale * (horizontal * right.X + vertical * up.X),
                    cy - scale * (horizontal * right.Y + vertical * up.Y));
            }

            void DrawArm(WpfPoint from, WpfPoint to) => Segment(from.X, from.Y, to.X, to.Y, target, dotted: true);

            void AddRim(StreamGeometry rim, double opacity, double thickness)
            {
                rim.Freeze();
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = rim, Stroke = target, Opacity = opacity,
                    StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
        }

        void Caption(string text, double cx, double y, Brush brush, double size)
        {
            var label = Label(text, brush, size);
            label.TextAlignment = TextAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            label.Width = 164;
            Put(label, cx - 82, y);
        }

        void Bubble(string name, double top, bool vertical, bool circular = false)
        {
            const double cx = 375, radius = 28;
            double cy = top + radius;
            Put(new Ellipse { Width = radius * 2, Height = radius * 2, Fill = Surface, Stroke = Line, StrokeThickness = 2 }, cx - radius, top);
            Segment(cx - 20, cy, cx + 20, cy, Muted, dotted: true);
            Segment(cx, cy - 20, cx, cy + 20, Muted, dotted: true);
            double degrees = Number(pair, name);
            var (dx, dy) = Point(degrees);
            var dot = new Ellipse { Width = 8, Height = 8, Fill = merged ? aligned : Accent };
            if (previous != null && String(previous,"Name") == String(pair,"Name"))
            {
                var (oldX, oldY) = Point(Number(previous, name));
                dot.RenderTransform = Slide(oldX - dx, oldY - dy);
            }
            Put(dot, cx + dx - 4, cy + dy - 4);
            var label = Label(name.ToUpperInvariant(), Muted, 13);
            Put(label, 419, top + 3);
            var value = Label(Math.Abs(degrees) < .05 ? "0°" : $"{degrees:+0.0;-0.0}°", Ink, 21);
            Put(value, 419, top + 22);

            (double X, double Y) Point(double angle)
            {
                double amount = Math.Clamp(angle / 45, -1, 1) * 19;
                double radians = angle * Math.PI / 180;
                return (circular ? 18 * Math.Sin(radians) : vertical ? 0 : amount,
                    circular ? -18 * Math.Cos(radians) : vertical ? -amount : 0);
            }
        }
    }
}
