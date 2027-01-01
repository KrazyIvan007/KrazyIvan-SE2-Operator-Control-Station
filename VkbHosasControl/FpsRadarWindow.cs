using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPoint = System.Windows.Point;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    private static readonly string FpsSettingsPath = Path.Combine(Path.GetDirectoryName(Profile.Active)!, "fps-radar-settings.json");
    private readonly FpsSettings fpsSettings = LoadFpsSettings();
    private FpsRadarWindow? fpsRadar;
    private Button? fpsToggle;
    private TextBlock? fpsAvailability;
    private bool closingFpsWorkspace;

    private static FpsSettings LoadFpsSettings()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<FpsSettings>(File.ReadAllText(FpsSettingsPath));
            if (saved != null)
            {
                saved.StreamRate = MfdStreamRate.Clamp(saved.StreamRate);
                saved.Colors ??= [];
                saved.DisabledHighlights ??= [];
                return saved;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    internal void RestoreFpsMfd(MainWindow owner, bool wasOpen)
    {
        if (fpsSettings.Enabled ?? wasOpen) OpenFpsMfd(owner);
    }

    internal event Action? FpsEnabledChanged;
    internal string FpsToggleLabel=>fpsRadar!=null && fpsSettings.Enabled==true ? "Hide FPS MFD" : "Show FPS MFD";

    private void UpdateFpsToggle()
    {
        if(fpsToggle!=null) fpsToggle.Content=FpsToggleLabel;
        FpsEnabledChanged?.Invoke();
    }

    internal void SetFpsEngineer(EngineerModel model) => fpsRadar?.SetEngineer(model);

    internal void ToggleFpsMfd(MainWindow owner)
    {
        if (fpsRadar == null || fpsSettings.Enabled != true)
        {
            OpenFpsMfd(owner);
            return;
        }
        // Keep the live orbit, including changes made since Save View. Hiding stops
        // the reader, and the enabled flag keeps the next telemetry tick from reopening it.
        fpsSettings.Enabled = false;
        SaveFpsSettings();
        UpdateFpsToggle();
        RefreshFpsRadar(null);
        WriteMotionOptions();
    }

    private void OpenFpsMfd(MainWindow owner)
    {
        if (fpsRadar != null)
        {
            if (fpsSettings.Enabled == true) return;
            fpsSettings.Enabled = true;
            SaveFpsSettings();
            UpdateFpsToggle();
            Refresh();
            return;
        }
        var window = new FpsRadarWindow(fpsSettings, Path.GetDirectoryName(telemetryPath)!,
            SaveFpsSettings, WriteMotionOptions, () => FpsRadarRangeChanged?.Invoke(), () => Changed?.Invoke());
        fpsRadar = window;
        window.SetEngineer(owner.SelectedEngineer);
        fpsSettings.Enabled = true;
        SaveFpsSettings();
        owner.TrackWorkspaceWindow("FpsMfd", window);
        window.Closed += (_, _) =>
        {
            fpsRadar = null;
            if (!closingFpsWorkspace)
            {
                fpsSettings.Enabled = false;
                SaveFpsSettings();
            }
            UpdateFpsToggle();
            if (fpsAvailability != null) fpsAvailability.Text = "Off";
            WriteMotionOptions();
        };
        UpdateFpsToggle();
        Refresh();
    }

    private void SaveFpsSettings()
    {
        try { WriteFpsSettings(FpsSettingsPath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void WriteFpsSettings(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string staging = path + ".tmp";
        File.WriteAllText(staging, JsonSerializer.Serialize(fpsSettings));
        File.Move(staging, path, overwrite: true);
    }

    internal int FpsRadarRange => fpsSettings.Range;
    internal int FpsGridTransparency => fpsSettings.EffectiveTransparency;
    internal void RestoreFpsTransparency(int? percent)
    {
        fpsSettings.ProfileTransparency=percent;
        fpsRadar?.RefreshTransparency();
    }

    internal void RestoreFpsRadarRange(int meters)
    {
        fpsSettings.Range = meters is >= 10 and <= 100 && meters % 10 == 0 ? meters : FpsSettings.DefaultRange;
        fpsRadar?.RestoreRange();
    }

    internal FpsCamera? SavedFpsCamera => fpsSettings.Camera;

    internal void RestoreFpsCamera(FpsCamera? camera)
    {
        fpsSettings.Camera = camera is { } saved && double.IsFinite(saved.Yaw) && double.IsFinite(saved.Pitch)
            ? new(saved.Yaw % Math.Tau, Math.Clamp(saved.Pitch, -1.55, 1.55), FpsCamera.Limit(saved.Zoom),saved.Pan) : null;
        fpsRadar?.RestoreView();
    }

    private UIElement BuildPlayerRadarSidebar()
    {
        var controls = new StackPanel();
        controls.Children.Add(new Separator { Margin = new Thickness(0,12,0,12) });
        controls.Children.Add(new TextBlock { Text="On-foot display", FontSize=13, FontWeight=FontWeights.SemiBold,
            Foreground=(Brush)Application.Current.FindResource("Accent"), Margin=new Thickness(3,0,0,8) });
        var show = new Button { Content = FpsToggleLabel, MinHeight=38 };
        fpsToggle = show;
        show.Click += (_, _) =>
        {
            if (playerWindow?.Owner is MainWindow owner) ToggleFpsMfd(owner);
        };
        controls.Children.Add(show);
        fpsAvailability = new TextBlock { Foreground=(Brush)Application.Current.FindResource("Muted"),
            TextWrapping=TextWrapping.Wrap, Margin=new Thickness(3,6,0,8), Text="Off" };
        controls.Children.Add(fpsAvailability);
        controls.Children.Add(FpsRadarWindow.Check("Keep on top", fpsSettings.Topmost, value =>
        {
            fpsSettings.Topmost = value;
            if (fpsRadar != null) fpsRadar.Topmost = value;
            SaveFpsSettings();
        }));
        controls.Children.Add(FpsRadarWindow.Check("Disable MFD when in seat", fpsSettings.HideSeated, value =>
        {
            fpsSettings.HideSeated = value;
            Refresh();
            SaveFpsSettings();
        }));
        foreach (var check in controls.Children.OfType<CheckBox>())
        {
            check.Margin = new Thickness(2,4,0,4);
            check.Content = new TextBlock { Text = (string)check.Content, TextWrapping=TextWrapping.Wrap };
        }
        return controls;
    }

    private void RefreshFpsRadar(JsonElement? frame)
    {
        if (fpsRadar is not { } window || fpsSettings.Enabled == false)
        {
            if (fpsRadar != null)
            {
                fpsRadar.TelemetryProcess = null;
                if (fpsRadar.IsVisible) fpsRadar.Hide();
            }
            if (fpsAvailability != null) fpsAvailability.Text = "Off";
            return;
        }
        var player = Member(frame, "Player");
        bool? onFoot = Bool(player, "OnFoot");
        bool inGame = connectedTelemetryProcess.HasValue && onFoot.HasValue &&
            Bool(player, "Alive") != false &&
            Member(player, "Position") is { ValueKind: JsonValueKind.Object };
        bool seated = Bool(frame, "SeatOccupied") == true || onFoot == false;
        if (fpsAvailability != null)
            fpsAvailability.Text = !inGame ? "Waiting for a save" : fpsSettings.HideSeated && seated ? "Hidden while seated" : "On";
        if (!inGame || (fpsSettings.HideSeated && seated))
        {
            window.TelemetryProcess = null;
            window.Hide();
            return;
        }
        window.TelemetryProcess = connectedTelemetryProcess;
        window.SetOxygen(OptionalNumber(Member(player, "Vitals"), "Oxygen"));
        if (!window.IsVisible) window.Show();
    }
}

internal sealed class FpsSettings
{
    internal const int DefaultRange = 20;
    internal int Range { get; set; } = DefaultRange;
    internal FpsCamera? Camera { get; set; }
    public bool Topmost { get; set; } = true;
    public bool HideSeated { get; set; } = true;
    public bool ShowDamagedBlocks { get; set; } = true;
    private int gridTransparency;
    public int GridTransparency
    {
        get => gridTransparency;
        set => gridTransparency = Math.Clamp(value, 0, 100);
    }
    // The old machine-wide setting stays the default for profiles without a saved value.
    internal int? ProfileTransparency { get; set; }
    internal int EffectiveTransparency => Math.Clamp(ProfileTransparency ?? GridTransparency,0,100);
    public bool ShowBezel { get; set; }
    public MfdBezelStyle BezelStyle { get; set; }
    public bool? Enabled { get; set; }
    public int StreamRate { get; set; } = MfdStreamRate.DefaultHz;
    // Fallback for machines where file notifications are unavailable.
    internal double PollMilliseconds => Math.Min(50, 500d / StreamRate);
    public HashSet<string> DisabledHighlights { get; set; } = [];
    public Dictionary<string, string> Colors { get; set; } = [];
}

internal sealed record FpsCamera(double Yaw, double Pitch, double Zoom = 1, ViewPan Pan = default)
{
    internal static double Limit(double zoom) => double.IsFinite(zoom) && zoom > 0 ? Math.Clamp(zoom,.25,64) : 1;
}

internal sealed partial class FpsRadarWindow : Window
{
    private static readonly SolidColorBrush Shell = Paint(255, 14, 25, 35);
    private static readonly Dictionary<string,string> EquipmentPalette = new()
    {
        ["Conveyors"]="#39C6E4", ["Assemblers"]="#DA864C", ["Refineries"]="#BC81CF", ["Doors"]="#54BC89",
        ["Cargo"]="#E5AB32", ["Hydrogen tanks"]="#4986FF", ["Oxygen tanks"]="#76FBE2",
        ["Water tanks"]="#A2CEFF", ["Tanks"]="#739BB9", ["Connectors"]="#FD83C4",
        ["Ejectors"]="#FA977C", ["Collectors"]="#FFCDA1", ["Gas generators"]="#B0ED4A",
        ["Oxygen farms"]="#79C15B", ["Hydrogen engines"]="#8879FF", ["Fuel thrusters"]="#B0AEFF",
        ["Reactors"]="#64F678", ["Smelters"]="#F06D34", ["Fabricators"]="#DB60BB",
        ["Gearforges"]="#FAAF94", ["Survival kits"]="#51E9AB", ["Water pumps"]="#357BC8",
        ["Drills"]="#FBCC6B", ["Welders"]="#DCE8AC", ["Grinders"]="#C3617A", ["Weapons"]="#EA508B",
        ["Rotors"]="#B1CA67", ["Hinges"]="#649FC0", ["Pistons"]="#CC94A1",
        ["Other port devices"]="#E4EAF5"
    };
    private static readonly string[] Equipment = EquipmentPalette.Keys.ToArray();
    private static readonly Dictionary<string, string> DefaultColors = new()
    {
        // Keep the saved Grid blocks key for existing custom deck colors.
        ["Grid blocks"] = "#829FC2", ["Mobile grids"] = "#49B9A4",
        ["Voxels"] = "#637A8C", ["Storage markers"] = "#49DF85",
        ["Disconnected conveyors"] = "#FF4D54",
        ["Damaged blocks"] = "#FFF591",
        ["Cargo access diamonds"] = "#FFE044", ["Facing indicator"] = "#84CEDD"
    };
    static FpsRadarWindow()
    {
        foreach(var entry in EquipmentPalette) DefaultColors.Add(entry.Key,entry.Value);
    }
    private readonly FpsSettings settings;
    private readonly MfdBezel bezel = new();
    private readonly Border screen = new();

    private void RefreshBezel()
    {
        MinWidth=350;
        MinHeight=260;
        screen.Margin=bezel.Apply(settings.ShowBezel,settings.BezelStyle);
    }
    private readonly string path;
    private readonly DispatcherTimer timer = new();
    private readonly RadarCanvas canvas;
    private readonly TextBlock status;
    private readonly ComboBox range;
    private RadarSample? sample;
    private DateTime lastRead;
    private FileSystemWatcher? watcher;
    private int readQueued;
    private bool readingFrame, readAgain;
    internal int? TelemetryProcess { get; set; }
    internal void SetEngineer(EngineerModel model)
    {
        if (canvas.Engineer == model) return;
        canvas.Engineer = model;
        canvas.InvalidateVisual();
    }

    internal void SetOxygen(double? fraction)
    {
        int level = OxygenLevel(fraction);
        if (canvas.Oxygen == level) return;
        canvas.Oxygen = level;
        if (canvas.Engineer is EngineerModel.AlienMale or EngineerModel.AlienFemale) canvas.InvalidateVisual();
    }

    // Reuse the actual suit reading. Missing telemetry is distinct from an empty tank.
    private static int OxygenLevel(double? fraction) => fraction is >= 0 and <= 1
        ? (int)Math.Ceiling(fraction.Value * 5) : -1;

    internal bool Orbiting => canvas.IsMouseCaptured;
    internal bool Streaming => (panelReader || IsVisible && WindowState != WindowState.Minimized) && !Orbiting && TelemetryProcess.HasValue;

    private readonly Action transparencyChanged;
    internal FpsRadarWindow(FpsSettings settings, string directory, Action save, Action demandChanged, Action rangeChanged, Action? transparencyChanged=null)
    {
        this.settings = settings;
        this.transparencyChanged = transparencyChanged ?? rangeChanged;
        path = Path.Combine(directory, "fps-radar.json");
        Title = "SE2OCS FPS MFD";
        MfdMouseGuard.Attach(this);
        Background = Shell;
        Topmost = settings.Topmost;
        ShowActivated = false;
        Width = 640;
        Height = 590;
        MinWidth = 350;
        MinHeight = 260;
        var layout = new DockPanel { Margin = new Thickness(12) };
        var top = new WrapPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        top.Children.Add(Label("FPS Radar    Range"));
        range = new ComboBox
        {
            ItemsSource = Enumerable.Range(1, 10).Select(value => value * 10).ToArray(),
            SelectedItem = settings.Range,
            Width = 62, Margin = new Thickness(6, 0, 6, 0)
        };
        top.Children.Add(range);
        top.Children.Add(Label("m"));
        status = Label("Waiting for FPS Radar telemetry");
        var footer = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var zoomLabel = Label("1×");
        DockPanel.SetDock(zoomLabel,Dock.Right);
        footer.Children.Add(zoomLabel);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        footer.Children.Add(status);
        canvas = new RadarCanvas(settings);
        canvas.ZoomChanged += factor => zoomLabel.Text = $"{factor:0.##}×";
        canvas.RefreshColors();
        canvas.Reset();
        layout.Children.Add(canvas);
        screen.Child = layout;
        Content = new Grid { Children = { screen, bezel } };
        RefreshBezel();
        range.SelectionChanged += (_, _) =>
        {
            if (range.SelectedItem is not int meters || settings.Range == meters) return;
            settings.Range = meters;
            // Reproject the current inner scan immediately on zoom-out. The original
            // timestamp still expires normally and this is not a telemetry arrival.
            if (sample is { } held && meters > held.Range && held.ProcessId == TelemetryProcess &&
                !(settings.HideSeated && held.Seated) && DateTimeOffset.UtcNow - held.CapturedUtc < TimeSpan.FromSeconds(1))
            {
                sample = held with { Range = meters };
                canvas.SetFrame(sample);
                canvas.InvalidateVisual();
                status.Text = "Scanning wider range…";
            }
            else Display(null);
            rangeChanged();
            demandChanged();
        };
        Button("FPS Radar Options", () => OpenOptions(save, demandChanged));
        Button("Reset View", RestoreView);
        Button("Save View", () =>
        {
            settings.Camera = canvas.Camera;
            rangeChanged();
        });
        timer.Tick += (_, _) => ReadFrame();
        canvas.IsMouseCapturedChanged += (_, _) =>
        {
            if (canvas.IsMouseCaptured && sample?.Players is { Length: >0 })
                Display(sample with { Players = [] });
            UpdateStreaming();
        };
        IsVisibleChanged += (_, _) => UpdateStreaming();
        StateChanged += (_, _) => UpdateStreaming();
        Closed += (_, _) => StopReader();

        void UpdateStreaming()
        {
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                canvas.ReleaseMouseCapture();
                Display(null);
            }
            if (Streaming && !timer.IsEnabled)
            {
                StartReader();
                CompositionTarget.Rendering += Redraw;
                Dispatcher.InvokeAsync(ReadFrame, DispatcherPriority.Background);
            }
            else if (!Streaming) StopReader();
            demandChanged();
        }

        void StopReader()
        {
            timer.Stop();
            watcher?.Dispose();
            watcher = null;
            CompositionTarget.Rendering -= Redraw;
        }

        void Redraw(object? sender, EventArgs args) => canvas.RefreshAnimation();

        void Button(string name, Action clicked)
        {
            var button = new Button { Content = name, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0) };
            button.Click += (_, _) => clicked();
            top.Children.Add(button);
        }
    }

    private void StartReader()
    {
        try
        {
            // SE2 publishes each frame by renaming a completed file.
            watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.FileName
            };
            watcher.Created += FramePublished;
            watcher.Renamed += FramePublished;
            watcher.Error += (sender, _) => Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(sender, watcher)) UsePolling();
            });
            watcher.EnableRaisingEvents = true;
            timer.Interval = TimeSpan.FromMilliseconds(250); // Recover missed notifications and expire stale data.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            System.ComponentModel.Win32Exception or NotSupportedException)
        {
            UsePolling();
        }
        timer.Start();
    }

    private void UsePolling()
    {
        watcher?.Dispose();
        watcher = null;
        timer.Interval = TimeSpan.FromMilliseconds(settings.PollMilliseconds);
    }

    internal void RefreshStreamRate()
    {
        if (watcher == null) timer.Interval = TimeSpan.FromMilliseconds(settings.PollMilliseconds);
    }

    private void FramePublished(object sender, FileSystemEventArgs args)
    {
        if (Interlocked.Exchange(ref readQueued, 1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref readQueued, 0);
            ReadFrame();
        }, DispatcherPriority.Background);
    }

    internal void RestoreRange()
    {
        range.SelectedItem = settings.Range;
        Display(null);
    }

    internal void RestoreView() => canvas.Reset();
    internal void RefreshTransparency() => canvas.InvalidateVisual();

    private async void ReadFrame()
    {
        if (!Streaming) return;
        if (readingFrame)
        {
            readAgain = true;
            return;
        }
        if (TelemetryProcess is { } process)
        {
            try
            {
                var modified = File.GetLastWriteTimeUtc(path);
                if (sample is { Players.Length: >0 } old &&
                    (DateTimeOffset.UtcNow-old.CapturedUtc).TotalMilliseconds > Math.Max(750,1250d/settings.StreamRate))
                    Display(old with { Players = [] });
                if (modified == lastRead && sample is { } previous && previous.ProcessId == process &&
                    DateTimeOffset.UtcNow - previous.CapturedUtc < TimeSpan.FromSeconds(2)) return;
                readingFrame = true;
                var current = await Task.Run(ReadSample);
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (!Streaming || TelemetryProcess != process) return;
                if (current != null && current.ProcessId == process && current.Range == settings.Range &&
                    !(settings.HideSeated && current.Seated) &&
                    DateTimeOffset.UtcNow - current.CapturedUtc < TimeSpan.FromSeconds(2))
                {
                    lastRead = modified;
                    if (sample?.CapturedUtc != current.CapturedUtc || sample?.ProcessId != process) Display(current);
                    return;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
            finally
            {
                readingFrame = false;
                if (readAgain)
                {
                    readAgain = false;
                    _ = Dispatcher.InvokeAsync(ReadFrame,DispatcherPriority.Background);
                }
            }
        }
        // A writer replacement can race this read. Keep the last fresh frame for this feed.
        if (sample is { } held && (held.ProcessId != TelemetryProcess || held.Range != settings.Range ||
            (settings.HideSeated && held.Seated) || DateTimeOffset.UtcNow - held.CapturedUtc >= TimeSpan.FromSeconds(2)))
            Display(null);
    }

    private RadarSample? ReadSample()
    {
        // Release the file before parsing so the next SE2 frame can replace it on Windows.
        byte[]? buffer = null;
        try
        {
            int length;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length is <= 0 or > 32 * 1024 * 1024) return null;
                length = (int)stream.Length;
                buffer = ArrayPool<byte>.Shared.Rent(length);
                stream.ReadExactly(buffer.AsSpan(0, length));
            }
            return JsonSerializer.Deserialize<RadarSample>(buffer.AsSpan(0, length));
        }
        finally
        {
            if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal double? MotionRate => RadarCanvas.MotionArrivals.Rate();
    internal ArrivalMeter Arrivals { get; } = new();

    private void Display(RadarSample? value)
    {
        if (value != null) Arrivals.Record(value.CapturedUtc.UtcTicks);
        sample = value;
        if (panelReader) return; // No standalone canvas to update in this reader.
        canvas.AcceptFrame(value);
        status.Text = value == null ? "Waiting for FPS Radar telemetry" :
            value.Players is { Length: >0 } ? $"Nearby faction members · {value.Players.Length}" :
            value.Blocks.Length + value.Voxels.Length + (value.DetailedFaces?.Length ?? 0) + (value.MobileFaces?.Length ?? 0) +
                (value.DamagedFaces?.Length ?? 0) + (value.DamagedMobileFaces?.Length ?? 0) == 0
                ? "No nearby geometry detected" : "Drag to orbit · Right-drag to pan · Scroll to zoom";
    }

    private void OpenOptions(Action save, Action demandChanged)
    {
        var body = new StackPanel { Margin = new Thickness(18) };
        var styles = new ComboBox { Width=160, ItemsSource=MfdBezel.Styles.Select(s=>s.Name).ToArray(),
            SelectedIndex=MfdBezel.Index(settings.ShowBezel,settings.BezelStyle), ToolTip="FPS Radar bezel style" };
        var showBezel = new Label { Content="Bezel",Target=styles,VerticalAlignment=VerticalAlignment.Center };
        styles.SelectionChanged+=(_,_) =>
        {
            if (styles.SelectedIndex<0) return;
            settings.BezelStyle=MfdBezel.Styles[styles.SelectedIndex].Style;
            settings.ShowBezel=settings.BezelStyle!=MfdBezelStyle.Borderless;
            RefreshBezel();
            save();
        };
        body.Children.Add(new WrapPanel { Children={ showBezel, styles }, Margin=new Thickness(0,0,0,8) });
        var level = Label($"{settings.EffectiveTransparency}%");
        level.Width = 44;
        level.TextAlignment = TextAlignment.Right;
        level.Foreground = Brushes.LightCyan;
        var fade = new Slider { Minimum=0, Maximum=100, Value=settings.EffectiveTransparency,
            SmallChange=5, LargeChange=10, TickFrequency=5, IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true, Width=180, Margin=new Thickness(12,0,0,0),
            ToolTip="0% shows solid grids. 100% hides decks and walls." };
        System.Windows.Automation.AutomationProperties.SetName(fade, "Grid transparency, percent");
        fade.ValueChanged += (_,_) =>
        {
            settings.ProfileTransparency = (int)Math.Round(fade.Value);
            level.Text = $"{settings.EffectiveTransparency}%";
            canvas.InvalidateVisual();
            transparencyChanged();
        };
        body.Children.Add(new StackPanel { Orientation=Orientation.Horizontal,
            Children={ Label("Grid transparency"), fade, level } });
        body.Children.Add(new TextBlock { Text="Fade decks and walls to see embedded conveyors. Saves automatically to this profile.",
            Foreground=Brushes.LightSteelBlue, Margin=new Thickness(0,2,0,8), TextWrapping=TextWrapping.Wrap });
        body.Children.Add(Check("Show damaged blocks",settings.ShowDamagedBlocks,enabled=>
        {
            settings.ShowDamagedBlocks=enabled;
            canvas.InvalidateVisual();
            save();
        }));
        body.Children.Add(new TextBlock { Text="Damaged or unfinished blocks blink. Choose the color below.",
            Foreground=Brushes.LightSteelBlue, Margin=new Thickness(0,0,0,12), TextWrapping=TextWrapping.Wrap });
        body.Children.Add(Label($"Stream rate ({MfdStreamRate.MinimumHz}–{MfdStreamRate.MaximumHz} Hz, default {MfdStreamRate.DefaultHz} Hz)"));
        var rate = new TextBox
        {
            Text = settings.StreamRate.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Width = 72, MaxLength = 2, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4)
        };
        body.Children.Add(rate);
        body.Children.Add(new TextBlock { Text="The target controls player motion. Large grid scans refresh separately at 10 or 15 Hz to protect game performance.", TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSteelBlue });
        var rateFeedback = Label("");
        rateFeedback.Foreground = Brushes.Salmon;
        body.Children.Add(rateFeedback);
        rate.TextChanged += (_, _) =>
        {
            if (!int.TryParse(rate.Text, out int hertz) || hertz is < MfdStreamRate.MinimumHz or > MfdStreamRate.MaximumHz)
            {
                rateFeedback.Text = $"Enter a whole number from {MfdStreamRate.MinimumHz} to {MfdStreamRate.MaximumHz}.";
                return;
            }
            rateFeedback.Text = "";
            if (settings.StreamRate == hertz) return;
            settings.StreamRate = hertz;
            RefreshStreamRate();
            save();
            demandChanged();
        };
        body.Children.Add(Label("Colors · choose a preset or enter #RRGGBB"));
        foreach (var (name, fallback) in DefaultColors.OrderBy(pair=>EquipmentPalette.ContainsKey(pair.Key)))
        {
            if(name=="Conveyors")body.Children.Add(Label("Equipment · check a type to keep it visible through the grid"));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            FrameworkElement label = EquipmentPalette.ContainsKey(name)
                ? Check(name,!settings.DisabledHighlights.Contains(name),enabled=>{
                    if(enabled)settings.DisabledHighlights.Remove(name);
                    else settings.DisabledHighlights.Add(name);
                    canvas.InvalidateVisual();
                    save();
                }) : Label(name == "Grid blocks" ? "Static grids" : name);
            label.Width = 178;
            label.Margin = new Thickness(0,0,4,0);
            row.Children.Add(label);
            var swatch = new Border { Width = 24, Height = 18, Margin = new Thickness(0, 0, 8, 0) };
            row.Children.Add(swatch);
            var value = new TextBox
            {
                Width = 78, MaxLength = 7,
                Text = settings.Colors.GetValueOrDefault(name, fallback)
            };
            row.Children.Add(value);
            var presets = new ComboBox { Width = 98, Margin = new Thickness(8, 0, 0, 0) };
            presets.ItemsSource=new[] { fallback }.Concat(DefaultColors.Values).Append("#FFFFFF").Distinct().ToArray();
            presets.SelectionChanged += (_, _) =>
            {
                if (presets.SelectedItem is string selected) value.Text = selected;
            };
            row.Children.Add(presets);
            swatch.Background = RadarColor(settings, name, 255);
            value.TextChanged += (_, _) =>
            {
                bool valid = IsHexColor(value.Text);
                value.Foreground = valid ? Brushes.White : Brushes.LightSalmon;
                if (!valid) return;
                settings.Colors[name] = value.Text.ToUpperInvariant();
                swatch.Background = RadarColor(settings, name, 255);
                canvas.RefreshColors();
                save();
            };
            body.Children.Add(row);
        }
        body.Children.Add(Label("Turning off a highlight keeps that equipment visible in the base color."));
        new Window
        {
            Title = "FPS Radar Options", Owner = this, Background = Shell, Foreground = Brushes.White,
            Content = new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto },
            MaxHeight = SystemParameters.WorkArea.Height*.92,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        }.ShowDialog();
    }

    internal static CheckBox Check(string name, bool state, Action<bool> change)
    {
        var check = new CheckBox { Content = name, IsChecked = state, Foreground = Brushes.White, Margin = new Thickness(0, 4, 12, 4) };
        check.Click += (_, _) => change(check.IsChecked == true);
        return check;
    }

    private static TextBlock Label(string name) => new() { Text = name, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private static SolidColorBrush RadarColor(FpsSettings settings, string name, byte alpha, double brightness = 1)
    {
        string value = settings.Colors.GetValueOrDefault(name, DefaultColors[name]);
        if (!IsHexColor(value)) value = DefaultColors[name];
        var color = (Color)ColorConverter.ConvertFromString(value);
        return Paint(alpha, (byte)(color.R * brightness), (byte)(color.G * brightness), (byte)(color.B * brightness));
    }

    private static SolidColorBrush Paint(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed record RadarPoint(double X, double Y, double Elevation);
    private sealed record RadarBlock(string Category, RadarPoint[] Corners, bool Mobile = false, bool Damaged = false,
        RadarPoint[][]? Shape=null);
    private sealed record RadarConveyor(RadarPoint Start, RadarPoint End, double Radius, bool Isolated, string? Device=null);
    private sealed record RadarSample(int ProcessId, DateTimeOffset CapturedUtc, int Range, bool Seated,
        RadarPoint[][] Voxels, RadarBlock[] Blocks, RadarPoint[]? AccessPoints = null, RadarConveyor[]? Conveyors = null,
        RadarPoint[][]? DetailedFaces = null, RadarPoint? IncomingFire = null, RadarStorage[]? StoragePoints = null,
        RadarPose? Pose = null, RadarPoint[][]? MobileFaces = null, double WalkingSpeed = 0,
        bool Jetpack = false, RadarPoint? JetInput = null, RadarPoint[][]? DamagedFaces = null, RadarPoint[][]? DamagedMobileFaces = null,
        RadarPlayer[]? Players = null);
    private sealed record RadarStorage(RadarPoint Position, string Label);
    private sealed record RadarPose(double X, double Y, double Z, float Qx, float Qy, float Qz, float Qw)
    {
        public System.Numerics.Quaternion Rotation => new(Qx, Qy, Qz, Qw);
    }

    private const int StrideFrames = 24;
    private enum JetMode { Off, Hover, Forward, Reverse, Left, Right, Rise, Descend }

    private sealed partial class RadarCanvas(FpsSettings settings,Func<long>? clock=null) : FrameworkElement
    {
        private static readonly int[][] Faces = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];
        private static readonly Pen AccessRim = new(Shell, 1.1);
        private static readonly Brush FireFlash = Paint(240, 255, 22, 38);
        private static readonly Brush FireGlow = Paint(82, 255, 22, 38);
        private readonly ScanSurface engineer = new();
        internal EngineerModel Engineer { get; set; }
        internal int Oxygen { get; set; } = -1;
        private double yaw, pitch, zoom = 1;
        internal event Action<double>? ZoomChanged;
        private ScreenPoint mouse;
        private ViewPan pan;
        private ScreenPoint? zoomFocus;
        private OrbitPoint? pivot;
        private ScreenPoint Midpoint => new(ActualWidth/2,ActualHeight/2);
        private bool panning;
        private Dictionary<string, int[]> highlights = [];
        private readonly ScanSurface stillSurface = new(), motionSurface = new();
        private bool reduced;
        private long heavyUntil, motionUntil;
        private ScanSurface surface => reduced ? motionSurface : stillSurface;
        private Brush facingLight = null!, accessBright = null!, accessDim = null!,
            storageBright = null!, storageDim = null!;
        private Pen facingRim = null!;
        private RadarPose? blendFrom;
        private double blendMilliseconds;
        private double gaitStart, gaitDistance, gaitMilliseconds;
        private readonly List<(ScreenPoint Position, string Label)> storageTargets = [];
        private long frameStart, lastRender;
        private JetMode lastJet;
        private double renderMilliseconds;
        internal RadarSample? Frame { get; set; }
        private bool hasDamage, lastPulse, hasIsolated, lastMarkerPulse;
        private bool MarkerPulse => (clock?.Invoke() ?? Environment.TickCount64) % 800 < 480;
        private bool DamagePhase => settings.ShowDamagedBlocks && hasDamage && (clock?.Invoke() ?? Environment.TickCount64) % 1200 < 600;
        internal FpsCamera Camera => new(yaw, pitch, zoom, pan);

        // New timestamps alone don't change a stationary scene. Still accept
        // every sample for freshness. Animation and manual camera changes keep
        // their own redraw triggers, including damage and conveyor warnings.
        private (int Transparency,bool Damage,ulong Highlights) drawnOptions;
        internal void AcceptFrame(RadarSample? next)
        {
            ulong hidden=0;
            for (int i=0;i<Equipment.Length;i++)
                if (settings.DisabledHighlights.Contains(Equipment[i])) hidden |= 1UL<<i;
            var options=(settings.EffectiveTransparency,settings.ShowDamagedBlocks,hidden);
            bool redraw=options!=drawnOptions || blendFrom!=null || gaitDistance!=0 ||
                Frame==null || next==null || !SameStationaryFrame(Frame,next);
            drawnOptions=options;
            SetFrame(next);
            if (redraw) RequestFrame();
        }

        internal static bool SameStationaryFrame(RadarSample a,RadarSample b)
        {
            if (a.ProcessId!=b.ProcessId || a.Range!=b.Range || a.Seated!=b.Seated || a.Pose!=b.Pose ||
                a.Jetpack || b.Jetpack || a.WalkingSpeed!=0 || b.WalkingSpeed!=0 ||
                a.IncomingFire!=null || b.IncomingFire!=null || a.Players is {Length:>0} || b.Players is {Length:>0} ||
                a.Blocks.Length!=b.Blocks.Length || !a.AccessPoints.AsSpan().SequenceEqual(b.AccessPoints) ||
                !a.StoragePoints.AsSpan().SequenceEqual(b.StoragePoints) || !a.Conveyors.AsSpan().SequenceEqual(b.Conveyors)) return false;
            for (int i=0;i<a.Blocks.Length;i++)
            {
                var x=a.Blocks[i]; var y=b.Blocks[i];
                if (ReferenceEquals(x,y)) continue;
                if (x.Category!=y.Category || x.Mobile!=y.Mobile || x.Damaged!=y.Damaged ||
                    !x.Corners.AsSpan().SequenceEqual(y.Corners) || !SameFaces(x.Shape,y.Shape)) return false;
            }
            return SameFaces(a.Voxels,b.Voxels) && SameFaces(a.DetailedFaces,b.DetailedFaces) &&
                SameFaces(a.MobileFaces,b.MobileFaces) && SameFaces(a.DamagedFaces,b.DamagedFaces) &&
                SameFaces(a.DamagedMobileFaces,b.DamagedMobileFaces);

            static bool SameFaces(RadarPoint[][]? first, RadarPoint[][]? second)
            {
                if (ReferenceEquals(first,second)) return true;
                if (first==null || second==null || first.Length!=second.Length) return false;
                for (int i=0;i<first.Length;i++)
                    if (!first[i].AsSpan().SequenceEqual(second[i])) return false;
                return true;
            }
        }

        internal void SetFrame(RadarSample? next)
        {
            // Re-reading a held scan after an orbit or a range change must not reignite the jets.
            if (next?.JetInput != null && (DateTimeOffset.UtcNow-next.CapturedUtc).TotalMilliseconds >= 350)
                next = next with { JetInput = null };
            SetFrame(next, Stopwatch.GetTimestamp());
        }

        internal void SetFrame(RadarSample? next, long now)
        {
            // Start at the pose already on screen, even when a new packet arrives
            // halfway through the last interpolation. Never extrapolate lost scans.
            if(next==null || next.ProcessId!=Frame?.ProcessId || next.Range!=Frame.Range || next.Seated!=Frame.Seated)
                livePose=null;
            var start = DisplayPose(now);
            blendFrom = null;
            if (next?.Pose is { } target && Frame is { } old && start != null && start != target &&
                old.ProcessId == next.ProcessId && old.Range == next.Range && old.Seated == next.Seated &&
                (next.CapturedUtc - old.CapturedUtc).TotalMilliseconds is > 0 and <= 350 &&
                Delta(target, start).LengthSquared() <= next.Range * next.Range * .04 &&
                target.Rotation.LengthSquared() is > .8f and < 1.2f &&
                start.Rotation.LengthSquared() is > .8f and < 1.2f)
            {
                blendFrom = start;
                // Large scans arrive at 10 or 15 Hz even when the requested rate is 60 Hz.
                // Use capture time so camera motion and gait span the full scan interval.
                blendMilliseconds = Math.Clamp((next.CapturedUtc - old.CapturedUtc).TotalMilliseconds, 12, 200);
            }
            UpdatePlayers(next, now);
            UpdateGait(next, now);
            Frame = next;
            hasDamage = next!=null && (next.DamagedFaces is { Length:>0 } || next.DamagedMobileFaces is { Length:>0 } ||
                next.Blocks.Any(block=>block.Damaged));
            hasIsolated = next!=null && (next.Conveyors?.Any(c=>c.Isolated)==true ||
                next.Blocks.Any(block=>block.Category=="Disconnected conveyors"));
            frameStart = now;
        }

        // Only the game's ground-relative walking signal can start a stride.
        // Older telemetry, idle players and passengers all default to rest.
        private void UpdateGait(RadarSample? next, long now)
        {
            double previous = gaitDistance;
            gaitDistance = 0;
            if (blendFrom == null || next is not { Seated: false, Jetpack: false, Pose: { } target } ||
                !double.IsFinite(next.WalkingSpeed) || Math.Abs(next.WalkingSpeed) < .12 ||
                Frame is not { Pose: { } origin } old || Delta(target, origin).LengthSquared() <= 1e-10f) return;
            double seconds = (next.CapturedUtc - old.CapturedUtc).TotalSeconds;

            // A stride is two steps. Cap cadence at a sprint and interpolate
            // alongside the scan rather than running an independent animation timer.
            double cycles = seconds * Math.Clamp(next.WalkingSpeed / 1.55, -2.15, 2.15);
            double elapsed = Stopwatch.GetElapsedTime(frameStart, now).TotalMilliseconds;
            double done = previous == 0 ? 1 : Math.Min(1, elapsed / gaitMilliseconds);
            gaitStart = (gaitStart + previous * done) % 1;
            gaitDistance = cycles + previous * (1 - done);
            gaitMilliseconds = blendMilliseconds;
        }

        // Only fresh translational commands light the jets. The pack can be
        // on while stopped or drifting, including with dampeners disabled.
        internal JetMode Flight(long now)
        {
            if (Frame is not { Seated: false, Jetpack: true } current) return JetMode.Off;
            if (current.JetInput is not { } input || Stopwatch.GetElapsedTime(frameStart,now).TotalMilliseconds >= 350)
                return JetMode.Hover;
            double x = Math.Abs(input.X), y = Math.Abs(input.Y), z = Math.Abs(input.Elevation);
            if (!double.IsFinite(x+y+z) || x*x+y*y+z*z <= .0025) return JetMode.Hover;
            if (z >= x && z >= y) return input.Elevation > 0 ? JetMode.Rise : JetMode.Descend;
            if (x > y) return input.X > 0 ? JetMode.Right : JetMode.Left;
            return input.Y > 0 ? JetMode.Forward : JetMode.Reverse;
        }

        internal int WalkFrame(long now)
        {
            if (gaitDistance == 0) return -1;
            double elapsed = Stopwatch.GetElapsedTime(frameStart, now).TotalMilliseconds;
            if (elapsed >= 350)
            {
                gaitDistance = 0;
                return -1;
            }
            double cycle = gaitStart + gaitDistance * Math.Min(1, elapsed / gaitMilliseconds);
            return (int)Math.Floor((cycle - Math.Floor(cycle)) * StrideFrames) % StrideFrames;
        }

        private static System.Numerics.Vector3 Delta(RadarPose a, RadarPose b) =>
            new((float)(a.X - b.X), (float)(a.Y - b.Y), (float)(a.Z - b.Z));

        internal RadarPose? DisplayPose(long now)
        {
            if (Frame?.Pose is not { } target || blendFrom is not { } start) return Frame?.Pose;
            double amount = Stopwatch.GetElapsedTime(frameStart, now).TotalMilliseconds / blendMilliseconds;
            if (amount >= 1)
            {
                blendFrom = null;
                return target;
            }
            var q = System.Numerics.Quaternion.Slerp(start.Rotation, target.Rotation, (float)amount);
            return new(start.X + (target.X - start.X) * amount, start.Y + (target.Y - start.Y) * amount,
                start.Z + (target.Z - start.Z) * amount, q.X, q.Y, q.Z, q.W);
        }

        private RadarPose? livePose;
        private static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor? poseView;
        private static int poseProcess;
        private static long retryPose;
        internal static ArrivalMeter MotionArrivals {get;}=new();
        internal static RadarPose? ReadMotion(RadarSample frame)
        {
            if(frame.ProcessId<=0 || frame.Pose is not {} origin ||
                (DateTimeOffset.UtcNow-frame.CapturedUtc).TotalMilliseconds>350)return null;
            long now=Environment.TickCount64;
            if(poseProcess!=frame.ProcessId)
            {
                poseProcess=frame.ProcessId;
                poseView?.Dispose();poseView=null;retryPose=0;
            }
            if(now<retryPose)return null;
            try
            {
                if(poseView==null)
                {
                    using var file=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(
                        "SE2OCS.FpsPose.v1."+poseProcess,System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
                    poseView=file.CreateViewAccessor(0,64,System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
                }
                var v=poseView;
                long seq=v.ReadInt64(0);
                if(seq==0 || (seq&1)!=0)return null;
                Thread.MemoryBarrier();
                if(now-v.ReadInt64(8) is < -5 or > 150 || v.ReadInt32(56)!=(frame.Seated?-frame.Range:frame.Range))return null;
                var p=new RadarPose(v.ReadDouble(16),v.ReadDouble(24),v.ReadDouble(32),
                    v.ReadSingle(40),v.ReadSingle(44),v.ReadSingle(48),v.ReadSingle(52));
                Thread.MemoryBarrier();
                if(seq!=v.ReadInt64(0) || !(p.Rotation.LengthSquared() is >.99f and <1.01f) ||
                    !(Delta(p,origin).LengthSquared()<=frame.Range*frame.Range*.04))return null;
                MotionArrivals.Record(seq);
                return p;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
            {retryPose=now+1500;return null;}
        }

        internal void RefreshAnimation()
        {
            if (Frame is not { } current || IsMouseCaptured) return;
            var latest=ReadMotion(current);
            bool changed=latest!=livePose;
            livePose=latest;
            if(changed)motionUntil=Stopwatch.GetTimestamp()+Stopwatch.Frequency/4;
            if(latest!=null)blendFrom=null;
            bool moving = changed || blendFrom!=null || playerMoving || gaitDistance!=0 ||
                (motionUntil>Stopwatch.GetTimestamp() && latest!=null);
            bool settle = reduced && !moving && Stopwatch.GetTimestamp() >= motionUntil ||
                gaitDistance != 0 && Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds >= 350;
            bool markers = playerMarkersVisible || current.IncomingFire != null ||
                lastMarkerPulse!=MarkerPulse && (hasIsolated || current.StoragePoints is { Length:>0 } || current.AccessPoints is { Length:>0 });
            // Follow fresh motion without dropping to a fixed 30 Hz at 11 ms.
            // Leave time for input and other instruments on the dispatcher.
            double interval = moving ? Math.Max(800d/settings.StreamRate,renderMilliseconds*1.22) : 85;
            if(changed && latest!=null && renderMilliseconds<750d/settings.StreamRate)
                interval=0;
            bool flying = current.Jetpack && !current.Seated && Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds < 500;
            if (flying) interval = Math.Min(interval, 48);
            if (lastJet > JetMode.Hover && Flight(Stopwatch.GetTimestamp()) != lastJet) settle = true;
            if ((lastPulse!=DamagePhase || moving || markers || settle || flying) && Stopwatch.GetElapsedTime(lastRender).TotalMilliseconds >= interval)
                RequestFrame();
        }

        private readonly RadarRepaint repaint = new();
        internal void RequestFrame() => repaint.Request(this);

        internal void RefreshColors()
        {
            highlights = Equipment.Append("Disconnected conveyors").ToDictionary(name => name,
                name => ScanSurface.EquipmentColors(RadarColor(settings,name,255).Color));
            foreach (var layer in new[] { stillSurface, motionSurface })
                layer.SetColors(RadarColor(settings, "Voxels", 255).Color, RadarColor(settings, "Grid blocks", 255).Color,
                RadarColor(settings, "Mobile grids", 255).Color, RadarColor(settings, "Damaged blocks", 255).Color);
            facingLight = RadarColor(settings, "Facing indicator", 65);
            accessBright = RadarColor(settings, "Cargo access diamonds", 255);
            accessDim = RadarColor(settings, "Cargo access diamonds", 98);
            storageBright = RadarColor(settings, "Storage markers", 255);
            storageDim = RadarColor(settings, "Storage markers", 110);
            facingRim = new(RadarColor(settings, "Facing indicator", 210), 1.35);
            InvalidateVisual();
        }

        internal void Reset()
        {
            yaw = settings.Camera?.Yaw ?? 0;
            pitch = settings.Camera?.Pitch ?? .32;
            zoom = FpsCamera.Limit(settings.Camera?.Zoom ?? 1);
            pan = settings.Camera?.Pan ?? default;
            zoomFocus=null;
            pivot=null;
            ZoomChanged?.Invoke(zoom);
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;
            ZoomCamera(e.Delta,e.GetPosition(this));
            e.Handled = true;
        }

        internal void ZoomCamera(int delta, ScreenPoint? mousePosition=null)
        {
            // Match Topo wheel sensitivity without changing the requested scan radius.
            double factor = ViewPan.Wheel(delta);
            double next=FpsCamera.Limit(zoom * factor);
            if (next==zoom) return;
            if (mousePosition is { } at) pan=pan.ZoomAt(at,Midpoint,RenderSize,zoom,next);
            zoomFocus=next>1 ? mousePosition : null;
            pivot=null;
            zoom=next;
            ZoomChanged?.Invoke(zoom);
            InvalidateVisual();
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (IsMouseCaptured || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            panning=e.ChangedButton==MouseButton.Right;
            if (!panning && e.ClickCount == 2) { Reset(); e.Handled = true; return; }
            mouse = e.GetPosition(this);
            pivot=null;
            e.Handled = CaptureMouse();
            if (e.Handled) Cursor = panning ? Cursors.SizeAll : Cursors.Hand;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured)
            {
                var pointer = e.GetPosition(this);
                string? label = storageTargets.Where(target => (target.Position - pointer).LengthSquared <= 81)
                    .OrderBy(target => (target.Position - pointer).LengthSquared).FirstOrDefault().Label;
                if (!Equals(ToolTip, label)) ToolTip = label;
                return;
            }
            ToolTip = null;
            if (ViewPan.Released(e,panning))
            {
                ReleaseMouseCapture();
                return;
            }
            var current = e.GetPosition(this);
            Drag(current-mouse,panning);
            mouse = current;
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            pivot=null;
            Cursor = null;
        }

        internal void Drag(Vector delta, bool panOnly)
        {
            if (panOnly)
            {
                zoomFocus=null;
                pivot=null;
                pan=pan.Move(delta,RenderSize,zoom);
            }
            else
            {
                double range=Frame?.Range ?? settings.Range;
                double scale=Math.Min(ActualWidth,ActualHeight)*.46*zoom/Math.Max(1,range);
                OrbitProjection Projection() => new(Midpoint,scale,yaw,pitch,range);
                var focus=zoomFocus??Midpoint;
                if (scale>0 && (pan!=default || zoomFocus.HasValue))
                    pivot ??= Projection().Pick(focus,pan.Offset(RenderSize,zoom),surface.DepthAt(focus));
                yaw = (yaw + delta.X * .012) % Math.Tau;
                pitch = Math.Clamp(pitch + delta.Y * .012, -1.55, 1.55);
                if (pivot is { } point) pan=Projection().CenterOn(point,focus,RenderSize,zoom);
            }
            InvalidateVisual();
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (IsMouseCaptured && e.ChangedButton==(panning ? MouseButton.Right : MouseButton.Left))
            {
                ReleaseMouseCapture();
                e.Handled=true;
            }
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var bounds = new Rect(RenderSize);
            storageTargets.Clear();
            drawing.DrawRectangle(ScanSurface.Background, null, bounds);
            if (Frame is not { } frame) return;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            lastRender = started;
            var midpoint = new ScreenPoint(ActualWidth / 2, ActualHeight / 2);
            var center = midpoint + pan.Offset(RenderSize,zoom);
            double span = Math.Min(ActualWidth, ActualHeight);
            double scale = span * .46 * zoom / frame.Range;
            double sy = Math.Sin(yaw), cy = Math.Cos(yaw), sp = Math.Sin(pitch), cp = Math.Cos(pitch);
            var positionOffset = System.Numerics.Vector3.Zero;
            var poseRotation = System.Numerics.Quaternion.Identity;
            if (frame.Pose is { } current && (livePose ?? DisplayPose(started)) is { } displayed &&
                (livePose!=null || blendFrom!=null))
            {
                var inverse = System.Numerics.Quaternion.Inverse(displayed.Rotation);
                positionOffset = System.Numerics.Vector3.Transform(Delta(current, displayed), inverse);
                poseRotation = System.Numerics.Quaternion.Concatenate(current.Rotation, inverse);
            }
            if (bounds.Width < 1 || bounds.Height < 1) return;
            // Reuse separate buffers so stopping never causes a large resize allocation.
            // Keep markers and the engineer at full resolution even during expensive pans.
            double budget=600d/settings.StreamRate;
            if (renderMilliseconds > budget || reduced && renderMilliseconds > budget*.6)
                heavyUntil = started + 2 * Stopwatch.Frequency;
            if (livePose==null && blendFrom != null) motionUntil = started + Stopwatch.Frequency / 4;
            reduced = started < motionUntil && started < heavyUntil;
            surface.Begin(bounds, frame.Range, reduced ? (settings.StreamRate>=45 ? 96000 : 160000) : 540000);
            surface.Terrain(frame.Voxels, Scene, new System.Numerics.Vector3(
                (float)(-sy * cp), (float)(-cy * cp), (float)sp));
            surface.SetGridTransparency(settings.EffectiveTransparency);
            DrawFaces(frame.DetailedFaces, false);
            DrawFaces(frame.MobileFaces, true);
            lastPulse=DamagePhase;
            DrawFaces(frame.DamagedFaces, false, lastPulse);
            DrawFaces(frame.DamagedMobileFaces, true, lastPulse);
            void DrawFaces(RadarPoint[][]? faces, bool mobile, bool warning=false)
            {
                foreach (var face in faces ?? [])
                {
                    if (face.Length != 3) continue;
                    DrawGridFace(Scene(face[0]), Scene(face[1]), Scene(face[2]),
                        Difference(face[1], face[0]), Difference(face[2], face[0]), mobile, false, warning);
                }
            }
            bool pulse = lastMarkerPulse = MarkerPulse;
            bool showPipes = !settings.DisabledHighlights.Contains("Conveyors");
            var corners = new (ScreenPoint Screen, double Depth)[8];
            int faceBudget=reduced ? 6500 : 18000;
            foreach (var block in frame.Blocks)
            {
                if (block.Corners.Length != 8) continue;
                bool warning=block.Damaged && lastPulse;
                bool isolated=block.Category=="Disconnected conveyors";
                if (!warning && block.Category=="Conveyor housing" && showPipes) continue;
                int[]? tint = warning || (isolated && !showPipes) || settings.DisabledHighlights.Contains(block.Category)
                    ? null : highlights.GetValueOrDefault(block.Category);
                byte opacity=(byte)(tint==null ? 0 : isolated ? (pulse ? 222 : 85) : 164);
                if (block.Shape is { Length:>0 and <=192 } shape && shape.All(f=>f is {Length:3}))
                {
                    foreach (var face in shape)
                        DrawGridFace(Scene(face[0]),Scene(face[1]),Scene(face[2]),Difference(face[1],face[0]),
                            Difference(face[2],face[0]),block.Mobile,false,warning,tint,opacity);
                    continue;
                }
                for (int i = 0; i < 8; i++) corners[i] = Scene(block.Corners[i]);
                string shapeKey=block.Category switch {
                    "Hydrogen tanks" or "Oxygen tanks" or "Water tanks"=>"Tanks",
                    "Fabricators" or "Gearforges"=>"Assemblers","Smelters"=>"Refineries",
                    "Fuel thrusters"=>"Thrusters",_=>block.Category
                };
                if (faceBudget>0 && EquipmentMesh.Models.TryGetValue(shapeKey,out var model) &&
                    model.Faces.Length<=faceBudget && DrawMachine(model,block,warning,tint,opacity))
                {
                    faceBudget-=model.Faces.Length;
                    continue;
                }
                foreach (var face in Faces)
                {
                    var first = corners[face[0]];
                    // A box face is planar. Reject its back side once before shading both triangles.
                    // Near-plane crossings still need the per-triangle clipper.
                    double near = -.9 * frame.Range;
                    if (first.Depth >= near && corners[face[1]].Depth >= near &&
                        corners[face[2]].Depth >= near && corners[face[3]].Depth >= near &&
                        Vector.CrossProduct(corners[face[1]].Screen-first.Screen,corners[face[2]].Screen-first.Screen) < 0)
                        continue;
                    var u = Difference(block.Corners[face[1]], block.Corners[face[0]]);
                    var v = Difference(block.Corners[face[2]], block.Corners[face[0]]);
                    DrawGridFace(first, corners[face[1]], corners[face[2]], u, v, block.Mobile, true, warning, tint, opacity);
                    DrawGridFace(first, corners[face[2]], corners[face[3]], u, v, block.Mobile, true, warning, tint, opacity);
                }
            }
            if (showPipes)
                foreach (var conveyor in frame.Conveyors ?? []) DrawConveyor(conveyor);
            drawing.PushClip(new RectangleGeometry(bounds));
            surface.Draw(drawing, bounds);
            // Preserve a readable silhouette on long scans and leave room above the head.
            double suitScale = Math.Clamp(Math.Max(scale, 22*Math.Sqrt(zoom)), 10, Math.Max(10,Math.Min(154,span*.2)));
            var heading = new StreamGeometry();
            using (var marker = heading.Open())
            {
                // Project the bearing, then size the indicator in display units so
                // perspective cannot shrink it behind the suit at low angles.
                var forward = new Vector(-sy, -cy * sp);
                if (forward.LengthSquared < 1e-10) forward = new Vector(0, cy >= 0 ? -1 : 1);
                forward.Normalize();
                double length = Math.Min(span * .38, Math.Max(suitScale * 3.25, span * .15));
                var side = new Vector(-forward.Y, forward.X) * (length * .44);
                var edge = center + forward * (length * .88);
                marker.BeginFigure(center, true, true);
                marker.LineTo(edge - side, true, false);
                marker.QuadraticBezierTo(center + forward * (length * 1.12), edge + side, true, true);
            }
            drawing.DrawGeometry(facingLight, facingRim, heading);
            lastJet = Flight(started);
            engineer.DrawEngineer(drawing, center, yaw, pitch, suitScale, Engineer, WalkFrame(started), Oxygen,
                lastJet, (double)started/Stopwatch.Frequency);
            var accessColor = pulse ? accessBright : accessDim;
            foreach (var access in frame.AccessPoints ?? [])
            {
                var point = Scene(access).Screen;
                var diamond = new StreamGeometry();
                using (var shape = diamond.Open())
                {
                    shape.BeginFigure(new(point.X, point.Y - 6), true, true);
                    shape.LineTo(new(point.X + 5, point.Y), true, false);
                    shape.LineTo(new(point.X, point.Y + 6), true, false);
                    shape.LineTo(new(point.X - 5, point.Y), true, false);
                }
                drawing.DrawGeometry(accessColor, AccessRim, diamond);
            }
            foreach (var storage in frame.StoragePoints ?? [])
            {
                var point = Scene(storage.Position).Screen + new Vector(9, -8);
                if (!bounds.Contains(point)) continue;
                var position = storage.Position;
                double distance = Math.Sqrt(position.X * position.X + position.Y * position.Y + position.Elevation * position.Elevation);
                storageTargets.Add((point, $"{storage.Label} · {distance:0} m"));
                drawing.DrawEllipse(pulse ? storageBright : storageDim, AccessRim, point, 4, 4);
            }
            DrawPlayers(drawing, frame, Scene, bounds, center, suitScale, started);
            if (frame.IncomingFire is { } source && Environment.TickCount64 % 340 < 200)
                DrawIncomingFire(source);
            drawing.Pop();
            renderMilliseconds = .8 * renderMilliseconds + .2 * System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            void DrawIncomingFire(RadarPoint source)
            {
                var projected = Project(new(source.X * frame.Range * .2,
                    source.Y * frame.Range * .2, source.Elevation * frame.Range * .2));
                var direction = projected.Screen - center;
                // On the camera axis, use the far or near edge to convey depth.
                if (direction.LengthSquared < 1)
                    direction = new Vector(0, projected.Depth >= 0 ? -1 : 1);
                direction.Normalize();
                double edge = Math.Min(midpoint.X / Math.Max(.001, Math.Abs(direction.X)),
                    midpoint.Y / Math.Max(.001, Math.Abs(direction.Y)));
                var tangent = new Vector(-direction.Y, direction.X);
                var tip = midpoint + direction * Math.Max(0, edge - 23);
                var rim = tip + direction * 12;
                var wedge = new StreamGeometry();
                using (var shape = wedge.Open())
                {
                    shape.BeginFigure(tip, true, true);
                    shape.LineTo(rim + tangent * 16, true, false);
                    shape.LineTo(rim - tangent * 16, true, false);
                }
                drawing.DrawEllipse(FireGlow, null, rim, 22, 16);
                drawing.DrawGeometry(FireFlash, null, wedge);
            }

            bool DrawMachine(EquipmentMesh model,RadarBlock block,bool warning,int[]? tint,byte opacity)
            {
                double left=double.MaxValue,top=double.MaxValue,right=double.MinValue,bottom=double.MinValue;
                foreach(var corner in corners)
                {
                    left=Math.Min(left,corner.Screen.X); top=Math.Min(top,corner.Screen.Y);
                    right=Math.Max(right,corner.Screen.X); bottom=Math.Max(bottom,corner.Screen.Y);
                }
                // Spend detail only on visible, readable machinery. Zooming in
                // restores detail without asking SE2 for a higher scan rate.
                if (right<0 || bottom<0 || left>bounds.Width || top>bounds.Height ||
                    Math.Max(right-left,bottom-top)<13) return false;
                var p=block.Corners;
                var x=Difference(p[1],p[0]); var y=Difference(p[2],p[0]); var z=Difference(p[4],p[0]);
                Span<System.Numerics.Vector3> local=stackalloc System.Numerics.Vector3[model.Vertices.Length];
                Span<(ScreenPoint,double)> projected=stackalloc (ScreenPoint,double)[model.Vertices.Length];
                for(int i=0;i<local.Length;i++)
                {
                    var point=model.Vertices[i];
                    var delta=local[i]=x*point.X+y*point.Y+z*point.Z;
                    projected[i]=SceneAt(p[0].X+delta.X,p[0].Y+delta.Y,p[0].Elevation+delta.Z);
                }
                foreach(var (a,b,c,shade) in model.Faces)
                    DrawGridFace(projected[a],projected[b],projected[c],local[b]-local[a],local[c]-local[a],
                        block.Mobile,false,warning,tint,opacity,shade);
                return true;
            }

            void DrawConveyor(RadarConveyor route)
            {
                if(route.Device!=null && settings.DisabledHighlights.Contains(route.Device)) return;
                var from=Scene(route.Start);
                var to=Scene(route.End);
                if (Math.Max(from.Depth,to.Depth)+route.Radius < -.9*frame.Range) return;
                // Keep thin branches readable at 100 m. Use fewer facets for
                // subpixel tubes without changing the position of either port.
                double metersPerPixel=Math.Max(.1,1+Math.Max(from.Depth,to.Depth)/frame.Range)/scale;
                double radius=Math.Max(route.Radius,metersPerPixel*1.15);
                int segments=reduced && radius<metersPerPixel*4 ? 4 : radius<metersPerPixel*2.5 ? 6 : 12;
                var origin = ToVector(route.Start);
                var target = ToVector(route.End);
                var direction = target - origin;
                if (direction.LengthSquared() < .0001f) return;
                direction = System.Numerics.Vector3.Normalize(direction);
                var reference = Math.Abs(direction.Z) < .9 ? System.Numerics.Vector3.UnitZ : System.Numerics.Vector3.UnitX;
                var crossA = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(direction, reference)) * (float)radius;
                var crossB = System.Numerics.Vector3.Cross(direction, crossA);
                var color=route.Device!=null && highlights.TryGetValue(route.Device,out var deviceColor)
                    ? deviceColor : highlights[route.Isolated ? "Disconnected conveyors" : "Conveyors"];
                byte opacity=(byte)(route.Isolated ? (pulse ? 222 : 85) : 184);
                var previousOffset=crossA;
                var first=ProjectRing(origin+crossA);
                var last=ProjectRing(target+crossA);
                // Closed sides and two end caps, shaded and clipped just like machinery.
                for (int i=1;i<=segments;i++)
                {
                    double angle=i*Math.Tau/segments;
                    var offset=crossA*(float)Math.Cos(angle)+crossB*(float)Math.Sin(angle);
                    var next=ProjectRing(origin+offset);
                    var tail=ProjectRing(target+offset);
                    var tangent=offset-previousOffset;
                    DrawGridFace(first,next,last,tangent,direction,false,false,false,color,opacity);
                    DrawGridFace(last,next,tail,tangent,direction,false,false,false,color,opacity);
                    DrawGridFace(from,first,next,crossA,crossB,false,false,false,color,opacity);
                    DrawGridFace(to,last,tail,crossA,crossB,false,false,false,color,opacity);
                    first=next;
                    last=tail;
                    previousOffset=offset;
                }

                static System.Numerics.Vector3 ToVector(RadarPoint point) =>
                    new((float)point.X, (float)point.Y, (float)point.Elevation);
                (ScreenPoint Screen, double Depth) ProjectRing(System.Numerics.Vector3 point) => SceneAt(point.X, point.Y, point.Z);
            }

            // Long merged decks can extend behind the camera. Clip at the same near plane
            // as ProjectLocal, before back-face culling. Clamping each end independently
            // bends a shared straight edge when two adjoining sections differ in length.
            void DrawGridFace((ScreenPoint Screen, double Depth) a, (ScreenPoint Screen, double Depth) b,
                (ScreenPoint Screen, double Depth) c, System.Numerics.Vector3 u, System.Numerics.Vector3 v,
                bool mobile, bool cull, bool warning,int[]? tint=null,byte opacity=0,float shade=1)
            {
                double near = -.9 * frame.Range;
                if (a.Depth >= near && b.Depth >= near && c.Depth >= near)
                {
                    Emit(a,b,c);
                    return;
                }
                if (a.Depth < near && b.Depth < near && c.Depth < near) return;
                Span<(ScreenPoint Screen, double Depth)> input = stackalloc (ScreenPoint,double)[] {a,b,c};
                Span<(ScreenPoint Screen, double Depth)> clipped = stackalloc (ScreenPoint,double)[4];
                int count = 0;
                var prev = c;
                foreach (var next in input)
                {
                    if ((prev.Depth < near) != (next.Depth < near))
                    {
                        var inside = prev.Depth >= near ? prev : next;
                        var outside = prev.Depth < near ? prev : next;
                        double t = (near - outside.Depth) / (inside.Depth - outside.Depth);
                        // Outside coordinates already use the clamped near-plane divisor.
                        var projected = center + (inside.Screen-center)*((frame.Range+inside.Depth)/(.1*frame.Range));
                        clipped[count++] = (outside.Screen + (projected-outside.Screen)*t, near);
                    }
                    if (next.Depth >= near) clipped[count++] = next;
                    prev = next;
                }
                for (int i = 2; i < count; i++) Emit(clipped[0],clipped[i-1],clipped[i]);

                void Emit((ScreenPoint Screen, double Depth) p, (ScreenPoint Screen, double Depth) q,
                    (ScreenPoint Screen, double Depth) r)
                {
                    if (!cull || Vector.CrossProduct(q.Screen-p.Screen,r.Screen-p.Screen)>0)
                        surface.GridTriangle(p,q,r,u,v,mobile,warning,tint,opacity,shade);
                }
            }

            (ScreenPoint Screen, double Depth) Project(RadarPoint point) => ProjectLocal(point.X, point.Y, point.Elevation);

            (ScreenPoint Screen, double Depth) ProjectLocal(double x, double y, double elevation)
            {
                double lateral = x * cy - y * sy;
                double forward = x * sy + y * cy;
                double depth = forward * cp - elevation * sp;
                double distance = frame.Range;
                double perspective = distance / Math.Max(distance * .1, distance + depth);
                return (new(center.X + lateral * scale * perspective,
                    center.Y - (elevation * cp + forward * sp) * scale * perspective), depth);
            }

            (ScreenPoint Screen, double Depth) Scene(RadarPoint point)=>SceneAt(point.X,point.Y,point.Elevation);

            (ScreenPoint Screen, double Depth) SceneAt(double x,double y,double elevation)
            {
                var local = new System.Numerics.Vector3((float)x,(float)elevation,(float)-y);
                var adjusted = System.Numerics.Vector3.Transform(local, poseRotation) + positionOffset;
                return ProjectLocal(adjusted.X, -adjusted.Z, adjusted.Y);
            }

            static System.Numerics.Vector3 Difference(RadarPoint a, RadarPoint b) =>
                new((float)(a.X - b.X), (float)(a.Y - b.Y), (float)(a.Elevation - b.Elevation));
        }
    }
}
