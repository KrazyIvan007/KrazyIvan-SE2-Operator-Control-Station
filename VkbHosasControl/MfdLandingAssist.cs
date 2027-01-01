using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed class LandingSettings
{
    public int Range { get; set; } = 50;
    public bool NamedOnly { get; set; }
    public string? ConnectorId { get; set; }
    public int StreamRate { get; set; } = MfdStreamRate.DefaultHz;
    public bool ThrustLimitEnabled { get; set; }
    internal const int DefaultThrustPercent = 5;
    public int ThrustLimitPercent { get; set; } = DefaultThrustPercent;
    internal static bool TryPercent(string text, out int percent) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out percent) && percent is >= 1 and <= 100;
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
    private ComboBox? landingConnector;
    private sealed record ConnectorOption(string Id, string Label);
    private ConnectorOption[] connectorOptions = [];
    private string? connectorCatalog;
    private string? connectorMenuKey;
    private CheckBox? landingNamedOnly;
    private CheckBox? landingThrustLimit;
    private TextBox? landingPercent;
    private LandingSettings? percentOwner;
    private int displayedLimit;
    private readonly LandingDrawing landingDrawing = new();
    private ContentControl? landingScope;
    private string? landingKey;
    private bool refreshingLanding;
    private JsonElement? fastLanding;
    private string? fastLandingGrid;
    private string? fastLandingSeat;
    private long fastLandingStamp;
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

    internal void RefreshLanding(string? grid, string? seat, JsonElement? sample, long measuredAt)
    {
        // A Topo file notification can deliver the same landing packet again.
        // Still let an aging measurement expire and any new lock state through.
        if (sample!=null && grid==fastLandingGrid && seat==fastLandingSeat && measuredAt==fastLandingStamp &&
            Environment.TickCount64-measuredAt is >=0 and <350 && Nullable.Equals(sample,fastLanding)) return;
        // Bridge only a short, inconclusive read. A completed scan with no
        // target or a changed lock state always takes effect immediately.
        if ((grid == null || grid == fastLandingGrid && seat == fastLandingSeat) &&
            (sample == null || Bool(sample,"Complete") == false &&
                Member(sample,"Nearest") is not { ValueKind:JsonValueKind.Object } &&
                Member(sample,"Selected") is not { ValueKind:JsonValueKind.Object }) &&
            fastLanding != null && Environment.TickCount64 - fastLandingStamp is >= 0 and < 100)
            return;
        fastLandingGrid = grid;
        fastLandingSeat = seat;
        fastLandingStamp = measuredAt;
        fastLanding = sample;
        DrawLanding();
    }

    private void DrawLanding()
    {
        if (landingPanel == null) CreateLanding();
        if (!ReferenceEquals(pageContent.Content, landingPanel)) pageContent.Content = landingPanel;
        lastPageKey = null;

        string grid = String(frame, "GridId");
        // Missing grid IDs never mean the operator disabled either switch.
        bool identified = grid.Length>0;
        if (identified && grid != previousLandingGrid)
        {
            previousLandingGrid = grid;
            previousLandingPair = null;
            connectorOptions = [];
            connectorCatalog = connectorMenuKey = null;
        }
        if (identified) landingSettings = LandingPreferences?.Invoke(grid);
        // File publication time can advance on radar-only frames. Age the
        // connector measurement itself and never carry it across seats.
        bool current = grid.Length > 0 && grid == fastLandingGrid &&
            fastLandingSeat == String(frame,"SeatId") && Bool(frame,"SeatOccupied") != false &&
            Environment.TickCount64 - fastLandingStamp is >= 0 and < 350 &&
            fastLanding is { ValueKind:JsonValueKind.Object };
        var telemetry = current ? fastLanding : null;
        telemetry ??= Member(frame, "Landing");
        int range = landingSettings?.DetectionRange ?? 50;
        refreshingLanding = true;
        string selectedId = landingSettings?.ConnectorId ?? "";
        UpdateLandingConnectors(telemetry, selectedId);
        landingConnector!.IsEnabled &= identified;
        landingRange!.IsEnabled = identified && landingSettings != null;
        landingNamedOnly!.IsEnabled = identified && landingSettings != null && selectedId.Length == 0;
        landingRange.SelectedIndex = range / 10 - 1;
        landingNamedOnly.IsChecked = landingSettings?.NamedOnly == true;
        landingThrustLimit!.IsEnabled = identified && landingSettings != null && connection == "Connected";
        landingThrustLimit.IsChecked = landingSettings?.ThrustLimitEnabled == true;
        SyncLandingPercent();
        refreshingLanding = false;

        bool selectionConfirmed = selectedId == String(telemetry, "SelectedConnectorId");
        var pair = selectionConfirmed
            ? Member(telemetry, selectedId.Length > 0 ? "Selected" : landingSettings?.NamedOnly == true ? "Parking" : "Nearest")
            : null;
        bool withinRange = OptionalNumber(pair, "Distance") is { } distance && distance <= range;
        bool fresh = connection == "Connected" || current && connection == "Connected · Holding last data";
        var colors = LandingSettings.Defaults.Keys.Select(ColorFor).ToArray();
        bool highlightLockable = landingSettings?.HighlightLockable ?? true;
        string key = $"{grid}|{selectedId}|{selectionConfirmed}|{connectorCatalog}|{range}|{fresh}|{(fresh ? "" : connection)}|{Bool(telemetry, "Complete")}|{withinRange}|{LandingVisualKey(pair)}|{string.Join('|', colors)}|{highlightLockable}";
        if (landingKey == key) return;
        landingKey = key;
        if (!fresh || telemetry?.ValueKind != JsonValueKind.Object || !withinRange)
        {
            previousLandingPair = null;
            string message = !fresh ? connection :
                selectedId.Length > 0 && connectorCatalog != null && !connectorOptions.Any(port => port.Id == selectedId)
                    ? "Selected connector unavailable" :
                !selectionConfirmed ? "Waiting for connector selection" :
                telemetry?.ValueKind == JsonValueKind.Object && Bool(telemetry, "Complete") == true
                    ? "[NO PARKING CONNECTORS DETECTED]" : "Landing telemetry unavailable";
            var label = Label(message, ColorBrush("#FF444D"), 23);
            label.FontWeight = FontWeights.Bold;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            landingScope!.Content = label;
            return;
        }

        RenderLandingPair(pair, ColorBrush(colors[0]), ColorBrush(colors[1]), ColorBrush(colors[2]),
            previousLandingPair, MfdStreamRate.Clamp(landingSettings?.StreamRate ?? MfdStreamRate.DefaultHz), highlightLockable);
        if (!ReferenceEquals(landingScope!.Content, landingDrawing.View)) landingScope.Content = landingDrawing.View;
        previousLandingPair = pair?.Clone();

        string ColorFor(string key) => landingSettings?.Colors?.GetValueOrDefault(key) is { Length: 7 } hex &&
            hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit) ? hex : LandingSettings.Defaults[key];
    }

    private static bool PreciselyAligned(JsonElement? sample) =>
        Ocs.Lcd.LcdLandingView.Aligned(Bool(sample,"PrecisionReady"),Number(sample,"Right"),Number(sample,"Up"),
            Number(sample,"Pitch"),Number(sample,"Yaw"),Number(sample,"Roll"));

    internal static void CheckLandingContinuity(string screenshot)
    {
        var profile = new Dictionary<string, LandingSettings> { ["grid"] = new(), ["second"] = new() };
        string saved = "";
        var display = new MfdDisplayWindow(4,new() { Page = "Landing Assist",
            PageButtonPosition = MfdPageButtonPosition.Left, ShowBezel = true, BezelStyle = MfdBezelStyle.RetroTerminal },
            () => saved = JsonSerializer.Serialize(profile)) { LandingPreferences = grid => profile[grid], Width = 616, Height = 604 };
        var frame = JsonSerializer.SerializeToElement(new { SeatOccupied = true, SeatId = "seat", GridId = "grid", Status = "", Ship = "Test ship" });
        static JsonElement Pair(double distance,bool ready) => JsonSerializer.SerializeToElement(new
        {
            Complete = true, Nearest = new { Name = "Parking Connector", Distance = distance, Ahead = distance,
                Right = -.009, Up = -.004, Pitch = -.201, Roll = .124, Ready = ready, PrecisionReady = true }
        });
        try
        {
            display.Left = -3000;
            display.Show();
            display.Refresh(frame,"Connected");
            display.RefreshLanding("grid","seat",Pair(.0487137,true),Environment.TickCount64);
            var scope = display.landingScope!;
            var first = scope.Content;
            var originalDrawing = display.landingDrawing.Picture.Children[0];
            display.UpdateLayout();
            var camera = display.landingDrawing.Camera;
            camera.Drag(new(42,-21),true);
            camera.Drag(new(45,0),false);
            camera.Wheel(120);
            var inverse=display.landingDrawing.PlotTransform.Matrix;
            inverse.Invert();
            var anchor=new System.Windows.Point(205,97);
            var beneath=inverse.Transform(anchor);
            camera.Wheel(480,anchor);
            camera.Drag(new(82,8),false);
            var transform=display.landingDrawing.PlotTransform.Matrix;
            if ((transform.Transform(beneath)-anchor).Length>.01)
                throw new System.IO.InvalidDataException("Landing sight lost the wheel focus during rotation.");
            if (transform.IsIdentity || camera.Zoom<=1 || camera.Yaw==0 || camera.Pan==default)
                throw new System.IO.InvalidDataException("Landing camera did not respond.");
            display.RefreshLanding("grid","seat",Pair(.0487145,true),Environment.TickCount64);
            display.RefreshLanding("grid","seat",JsonSerializer.SerializeToElement(new { Complete = false }),Environment.TickCount64);
            display.Refresh(frame,"Connected · Holding last data");
            if (first is not Viewbox || !ReferenceEquals(first,scope.Content) ||
                !ReferenceEquals(originalDrawing,display.landingDrawing.Picture.Children[0]))
                throw new System.IO.InvalidDataException("Landing Assist redrew a stable, current connector.");
            display.RefreshLanding("grid","seat",Pair(.0487145,false),Environment.TickCount64);
            if (!ReferenceEquals(first,scope.Content) || ReferenceEquals(originalDrawing,display.landingDrawing.Picture.Children[0]))
                throw new System.IO.InvalidDataException("Landing Assist missed a change in lock state.");
            if (display.landingDrawing.PlotTransform.Matrix != transform)
                throw new System.IO.InvalidDataException("Landing update reset its camera.");
            camera.Reset();
            if (!display.landingDrawing.PlotTransform.Matrix.IsIdentity)
                throw new System.IO.InvalidDataException("Landing view failed to recenter.");
            display.Refresh(frame,"Connected");
            var percent = display.landingPercent!;
            if (percent.IsEnabled || percent.Text != "5") throw new System.IO.InvalidDataException("New thrust limit default.");
            display.CapturePreview(screenshot+".landing-off.png");
            var assist = display.landingThrustLimit!;
            void Enable(bool enabled)
            {
                assist.IsChecked = enabled;
                assist.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                if (percent.IsEnabled != enabled) throw new System.IO.InvalidDataException("Thrust limit toggle.");
            }
            Enable(true);
            percent.Text = "12";
            for (int i=1;i<=120;i++)
            {
                display.RefreshLanding("grid","seat",Pair(i*.01,true),Environment.TickCount64);
                if (!ReferenceEquals(first,scope.Content) || percent.Text != "12" || profile["grid"].ThrustLimitPercent != 5)
                    throw new System.IO.InvalidDataException("Motion interrupted Landing Assist or applied an unfinished edit.");
            }
            display.CommitLandingPercent();
            display.RefreshLanding("grid","seat",JsonSerializer.SerializeToElement(new
            {
                Complete = true, Nearest = new { Name = "Parking Connector", Distance = .62, Ahead = .62,
                    Right = .012, Up = .094, Pitch = 0, Yaw = .02, Roll = -.3, Ready = true, PrecisionReady = false,
                    Face = new { RightX = 1, RightY = 0, RightDepth = 0, UpX = 0, UpY = 1, UpDepth = 0 } }
            }),Environment.TickCount64);
            display.CapturePreview(screenshot+".landing-on.png");
            Enable(false);
            Enable(true);
            profile = JsonSerializer.Deserialize<Dictionary<string, LandingSettings>>(saved)!;
            display.DrawLanding();
            if (percent.Text != "12" || !percent.IsEnabled || profile["second"].ThrustLimitPercent != 5)
                throw new System.IO.InvalidDataException("Thrust limit profile restore.");
            foreach (string invalid in new[] { "", "0", "101", "2.5", "-4", "12x" })
            {
                percent.Text = invalid;
                display.CommitLandingPercent();
                if (percent.Text != "12") throw new System.IO.InvalidDataException("Invalid thrust limit accepted.");
            }
            percent.Text = "90";
            display.Refresh(JsonSerializer.SerializeToElement(new { SeatOccupied=true, SeatId="next", GridId="second" }),"Connected");
            display.CommitLandingPercent();
            if (percent.Text != "5" || percent.IsEnabled || profile["grid"].ThrustLimitPercent != 12)
                throw new System.IO.InvalidDataException("Thrust limit draft leaked across grids.");
            display.Refresh(frame,"Connected");
            if (percent.Text != "12" || !percent.IsEnabled) throw new System.IO.InvalidDataException("Lost grid limit.");
            foreach (int boundary in new[] { 1, 100 })
            {
                percent.Text = boundary.ToString();
                display.CommitLandingPercent();
                if (profile["grid"].ThrustLimitPercent != boundary) throw new System.IO.InvalidDataException("Thrust limit boundary.");
            }
            var originalProfile = profile;
            profile = new() { ["grid"] = new() };
            display.DrawLanding();
            if (percent.Text != "5" || percent.IsEnabled) throw new System.IO.InvalidDataException("Thrust limit leaked across profiles.");
            profile = originalProfile;
            display.DrawLanding();
            if (percent.Text != "100" || !percent.IsEnabled) throw new System.IO.InvalidDataException("Profile switch lost thrust limit.");
            display.RefreshLanding("grid","seat",Pair(.0487145,true),Environment.TickCount64-500);
            if (scope.Content is Viewbox) throw new System.IO.InvalidDataException("Stale landing cue.");
            display.Refresh(frame,"Connected");
            display.RefreshLanding("grid","other",Pair(.0487145,true),Environment.TickCount64);
            if (scope.Content is Viewbox) throw new System.IO.InvalidDataException("Landing cue from another seat.");
        }
        finally { display.Close(); }
    }

    // Ignore sensor noise smaller than the displayed units. Use the unrounded
    // values for all transitions, including alignment and the rear warning.
    private static string LandingVisualKey(JsonElement? pair)
    {
        if (pair is not { ValueKind:JsonValueKind.Object }) return "";
        bool ready = Bool(pair,"Ready") == true, locked = Bool(pair,"Locked") == true;
        bool merged = locked || ready && PreciselyAligned(pair);
        double ahead = Number(pair,"Ahead");
        static double Angle(double value) => Math.Abs(value) < .05 ? 0 : value;
        var angles = $"{Angle(Number(pair,"Pitch")):0.0}|{Angle(Number(pair,"Yaw")):0.0}|{Angle(Number(pair,"Roll")):0.0}";
        var key = $"{String(pair,"Name")}|{Number(pair,"Distance"):0.00}|{angles}|{ready}|{locked}|{merged}";
        if (merged) return key;
        var face = Member(pair,"Face");
        double scale = 126 / Math.Max(.25, Math.Abs(ahead) * .6);
        return key + $"|{ahead < -.05}|{Number(pair,"Right")*scale:0.0}|{Number(pair,"Up")*scale:0.0}" +
            $"|{face?.ValueKind}|{Number(face,"RightX"):0.000}|{Number(face,"RightY"):0.000}|{Number(face,"RightDepth"):0.000}" +
            $"|{Number(face,"UpX"):0.000}|{Number(face,"UpY"):0.000}|{Number(face,"UpDepth"):0.000}";
    }

    private void UpdateLandingConnectors(JsonElement? telemetry, string selectedId)
    {
        if (Member(telemetry, "Connectors") is { ValueKind: JsonValueKind.Array } catalog &&
            catalog.GetRawText() is var raw && connectorCatalog != raw)
        {
            connectorCatalog = raw;
            connectorOptions = Items(catalog)
                .Select(port => new ConnectorOption(String(port, "Id"), String(port, "Name")))
                .Where(port => port.Id.Length > 0)
                .GroupBy(port => port.Label, StringComparer.CurrentCultureIgnoreCase)
                .SelectMany(group => group.Count() == 1 ? group :
                    group.Select(port => port with { Label = $"{port.Label} ({port.Id})" }))
                .OrderBy(port => port.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        string menuKey = $"{connectorCatalog}|{selectedId}";
        if (connectorMenuKey != menuKey)
        {
            var options = new List<ConnectorOption> { new("", "Automatic") };
            options.AddRange(connectorOptions);
            if (selectedId.Length > 0 && !options.Any(port => port.Id == selectedId))
                options.Add(new(selectedId, $"Saved connector ({selectedId})"));
            landingConnector!.ItemsSource = options;
            landingConnector.SelectedValue = selectedId;
            connectorMenuKey = menuKey;
        }
        landingConnector!.IsEnabled = landingSettings != null &&
            (connectorOptions.Length > 0 || selectedId.Length > 0);
    }

    private void SyncLandingPercent(bool reset = false)
    {
        var field = landingPercent!;
        bool enabled = landingThrustLimit!.IsEnabled && landingSettings?.ThrustLimitEnabled == true;
        int limit = Math.Clamp(landingSettings?.ThrustLimitPercent ?? LandingSettings.DefaultThrustPercent, 1, 100);
        // Telemetry runs while typing. Only an external change or an explicit
        // commit/cancel should replace the draft, never a normal connector update.
        if (!reset && enabled == field.IsEnabled && ReferenceEquals(percentOwner, landingSettings) &&
            limit == displayedLimit) return;
        percentOwner = landingSettings;
        displayedLimit = limit;
        field.Text = limit.ToString(CultureInfo.InvariantCulture);
        field.IsEnabled = enabled;
        field.Background = ColorBrush(enabled ? "#214B68" : "#2B333A");
        field.Foreground = ColorBrush(enabled ? "#FFFFFF" : "#B9C2CA");
        field.BorderBrush = enabled ? Accent : ColorBrush("#58636C");
        field.ToolTip = enabled ? "Enter 1–100%. Press Enter or click away to save. Esc cancels."
            : "Enable Landing Thrust Limit Assist to change this grid’s limit.";
    }

    private void CommitLandingPercent()
    {
        var field = landingPercent!;
        if (field.IsEnabled && landingSettings is { ThrustLimitEnabled: true } current &&
            ReferenceEquals(percentOwner, current) && LandingSettings.TryPercent(field.Text, out var value) &&
            current.ThrustLimitPercent != value)
        {
            current.ThrustLimitPercent = value;
            changed();
        }
        SyncLandingPercent(reset: true);
    }

    private void CreateLanding()
    {
        landingPanel = new DockPanel { LastChildFill = true, Margin = new Thickness(10) };
        var header = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(header, Dock.Top);
        var title = Label("Landing Assist", Ink, 16);
        title.Margin = new Thickness(0, 0, 14, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        if (panelHost == null) header.Children.Add(title);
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
        var connectorRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(connectorRow, Dock.Top);
        var connectorLabel = Label("Ship connector", Ink, 12);
        connectorLabel.VerticalAlignment = VerticalAlignment.Center;
        connectorLabel.Margin = new Thickness(0, 0, 6, 0);
        connectorRow.Children.Add(connectorLabel);
        landingConnector = new ComboBox
        {
            DisplayMemberPath = nameof(ConnectorOption.Label), SelectedValuePath = nameof(ConnectorOption.Id)
        };
        System.Windows.Automation.AutomationProperties.SetName(landingConnector, "Ship connector");
        WindowChrome.SetIsHitTestVisibleInChrome(landingConnector, true);
        landingConnector.SelectionChanged += (_, _) =>
        {
            if (refreshingLanding || landingSettings == null || landingConnector.SelectedValue is not string id) return;
            landingSettings.ConnectorId = id.Length == 0 ? null : id;
            previousLandingPair = null;
            changed();
            DrawLanding();
        };
        connectorRow.Children.Add(landingConnector);
        landingPanel.Children.Add(connectorRow);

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
            Content = new TextBlock { Text = "Enable Landing Thrust Limit Assist", TextWrapping = TextWrapping.Wrap },
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
        };
        WindowChrome.SetIsHitTestVisibleInChrome(landingThrustLimit, true);
        landingThrustLimit.Click += (_, _) =>
        {
            if (landingSettings == null) return;
            landingSettings.ThrustLimitEnabled = landingThrustLimit.IsChecked == true;
            SyncLandingPercent();
            changed();
        };
        landingPercent = new TextBox
        {
            Template = (ControlTemplate)Resources["MfdPercentField"], FontSize = 13, FontWeight = FontWeights.SemiBold,
            Width = 46, Height = 24, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 4, 0), CaretBrush = Brushes.White, IsUndoEnabled = false
        };
        System.Windows.Automation.AutomationProperties.SetName(landingPercent, "Landing thrust limit percent");
        WindowChrome.SetIsHitTestVisibleInChrome(landingPercent, true);
        ToolTipService.SetShowOnDisabled(landingPercent, true);
        landingPercent.GotKeyboardFocus += (_, _) => landingPercent.SelectAll();
        landingPercent.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (e.Key == Key.Enter) CommitLandingPercent();
            else SyncLandingPercent(reset: true);
            landingThrustLimit.Focus();
        };
        landingPercent.LostKeyboardFocus += (_, _) => CommitLandingPercent();
        landingPanel.PreviewMouseDown += (_, _) =>
        {
            if (landingPercent.IsKeyboardFocusWithin && !landingPercent.IsMouseOver) landingThrustLimit.Focus();
        };
        landingPercent.TextChanged += (_, _) =>
        {
            if (landingPercent.IsEnabled)
                landingPercent.BorderBrush = LandingSettings.TryPercent(landingPercent.Text, out _) ? Accent : Amber;
        };
        var limitRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        limitRow.Children.Add(landingThrustLimit);
        var amount = new StackPanel { Orientation = Orientation.Horizontal };
        amount.Children.Add(landingPercent);
        amount.Children.Add(new TextBlock { Text = "%", Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
        limitRow.Children.Add(amount);
        var footer = new StackPanel();
        footer.Children.Add(limitRow);
        footer.Children.Add(landingNamedOnly);
        DockPanel.SetDock(footer, Dock.Bottom);
        landingPanel.Children.Add(footer);
        landingScope = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        landingPanel.Children.Add(landingScope);
    }

    // Keep the same WPF visual mounted throughout an approach. DrawingGroup.Open
    // replaces its retained drawing on Close, without tearing down or relaying out
    // the Viewbox, text and crosshairs between connector measurements.
    private sealed class LandingDrawing : FrameworkElement
    {
        internal readonly Viewbox View;
        internal readonly DrawingGroup Picture = new();
        internal readonly MatrixTransform PlotTransform = new();
        internal readonly MfdPlotCamera Camera;
        internal LandingDrawing()
        {
            Width = 520;
            Height = 281;
            ClipToBounds = true;
            View = new Viewbox { Child = this, Stretch = Stretch.Uniform };
            Camera = new(this,UpdateCamera,flat:true);
        }
        private void UpdateCamera()
        {
            var m=Matrix.Identity;
            m.RotateAt(Camera.Yaw*180/Math.PI,166,113);
            m.ScaleAt(Camera.Zoom,Camera.Zoom,166,113);
            m.Translate(Camera.Offset.X,Camera.Offset.Y);
            PlotTransform.Matrix=m;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext context)
        {
            context.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            context.DrawDrawing(Picture);
        }
    }

    private void RenderLandingPair(JsonElement? pair, Brush ship, Brush target, Brush aligned,
        JsonElement? previous, int rate, bool highlightLockable)
    {
        const double centerX = 166, centerY = 113;
        const double crosshairScale = .85;
        const double shipRadius = 56 * crosshairScale, targetRadius = 48 * crosshairScale;
        const double crosshairOverhang = 9 * crosshairScale;
        const double shipLabel = centerY + shipRadius + 10;
        using var drawing = landingDrawing.Picture.Open();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool locked = Bool(pair, "Locked") == true;
        bool ready = Bool(pair, "Ready") == true;
        bool merged = locked || (ready && PreciselyAligned(pair));
        bool lockable = ready && !merged && highlightLockable;
        if (lockable)
            ship = target = ColorBrush("#FFE04D");
        double range = Number(pair, "Distance");
        double ahead = Number(pair, "Ahead");
        var (x, y) = TargetPoint(pair);
        // Both sights move as one instrument. Never rotate numeric guidance,
        // status text or the separate pitch/yaw/roll indicators.
        drawing.PushClip(new RectangleGeometry(new Rect(0,lockable ? 25 : 0,332,
            merged ? shipLabel : lockable ? 181 : 206)));
        drawing.PushTransform(landingDrawing.PlotTransform);
        if (merged) Crosshair(centerX, centerY, shipRadius, aligned);
        else
        {
            Crosshair(centerX, centerY, shipRadius, ship);
            bool animate = previous != null && !(Bool(previous,"Ready") == true && PreciselyAligned(previous)) &&
                Bool(previous,"Locked") != true && String(previous,"Name") == String(pair,"Name");
            if (animate)
            {
                var (oldX, oldY) = TargetPoint(previous);
                drawing.PushTransform(Slide(oldX - x, oldY - y));
            }
            DrawTarget(x, y, Member(pair, "Face"));
            if (animate) drawing.Pop();
        }
        drawing.Pop();
        drawing.Pop();
        if (merged) Caption(locked ? "Locked" : "Ready to Lock", centerX, shipLabel, aligned, 20);
        else
        {
            if (lockable) Caption("[LOCKABLE]", centerX, 0, target, 23, bold: true);
            // Reserve a stable legend below the full travel of both crosshairs.
            Caption(String(pair, "Name"), centerX - 84, 210, ship, 15);
            Segment(centerX, 213, centerX, 226, Muted);
            Caption("Grid Connector", centerX + 84, 210, target, 15);
        }
        Caption($"{range:0.00} m", centerX, 232, Ink, 23);
        if (ahead < -.05 && !merged) Caption("Target behind connector", centerX, 257, Amber, 14);
        Bubble("Pitch", 21, vertical: true);
        Bubble("Yaw", 102, vertical: false);
        Bubble("Roll", 183, vertical: false, circular: true);

        static (double X, double Y) TargetPoint(JsonElement? sample)
        {
            double scale = 126 / Math.Max(.25, Math.Abs(Number(sample, "Ahead")) * .6);
            return (centerX + Math.Clamp(Number(sample, "Right") * scale, -87, 87),
                centerY - Math.Clamp(Number(sample, "Up") * scale, -43, 43));
        }

        Transform Slide(double dx, double dy)
        {
            if (Math.Abs(dx) < .01 && Math.Abs(dy) < .01) return Transform.Identity;
            var motion = new TranslateTransform();
            var duration = TimeSpan.FromSeconds(1.0 / rate);
            motion.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, duration));
            motion.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, duration));
            return motion;
        }

        void Segment(double x1, double y1, double x2, double y2, Brush brush, bool dotted = false)
        {
            var pen = new Pen(brush, 2);
            if (dotted) { pen.DashStyle = new DashStyle([1,3],0); pen.DashCap = PenLineCap.Round; }
            drawing.DrawLine(pen, new(x1,y1), new(x2,y2));
        }

        void Crosshair(double cx, double cy, double radius, Brush color)
        {
            drawing.DrawEllipse(null, new Pen(color, 2.5), new(cx,cy), radius, radius);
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
                drawing.PushOpacity(opacity);
                drawing.DrawGeometry(null, new Pen(target, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, rim);
                drawing.Pop();
            }
        }

        void Caption(string text, double cx, double y, Brush brush, double size, bool bold = false, bool centered = true)
        {
            double width = centered ? bold ? 270 : 164 : 101;
            var face = new Typeface(FontFamily, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush, dpi)
            {
                TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left, MaxTextWidth = width,
                MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
            };
            drawing.DrawText(label, new(centered ? cx - width/2 : cx, y));
        }

        void Bubble(string name, double top, bool vertical, bool circular = false)
        {
            const double cx = 375, radius = 28;
            double cy = top + radius;
            drawing.DrawEllipse(Surface, new Pen(Line, 2), new(cx,cy), radius, radius);
            Segment(cx - 20, cy, cx + 20, cy, Muted, dotted: true);
            Segment(cx, cy - 20, cx, cy + 20, Muted, dotted: true);
            double degrees = Number(pair, name);
            var (dx, dy) = Point(degrees);
            bool animate = previous != null && String(previous,"Name") == String(pair,"Name");
            if (animate)
            {
                var (oldX, oldY) = Point(Number(previous, name));
                drawing.PushTransform(Slide(oldX - dx, oldY - dy));
            }
            drawing.DrawEllipse(merged ? aligned : Accent, null, new(cx + dx,cy + dy), 4, 4);
            if (animate) drawing.Pop();
            Caption(name.ToUpperInvariant(), 419, top+3, Muted, 13, centered: false);
            Caption(Math.Abs(degrees) < .05 ? "0°" : $"{degrees:+0.0;-0.0}°", 419, top+22, Ink, 21, centered: false);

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
