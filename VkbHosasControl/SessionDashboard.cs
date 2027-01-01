using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SharpDX.DirectInput;

namespace VkbHosasControl;

// Count unique arrivals on the existing readers. Home never requests another feed.
internal sealed class ArrivalMeter
{
    private readonly Queue<long> samples = new(128);
    private long last;
    internal void Record(long stamp)
    {
        if (stamp == last || stamp == 0) return;
        last = stamp;
        long now = Environment.TickCount64;
        Trim(now);
        samples.Enqueue(now);
    }
    private void Trim(long now)
    {
        while (samples.TryPeek(out long start) && now - start > 3000) samples.Dequeue();
    }
    internal double? Rate()
    {
        long now = Environment.TickCount64;
        Trim(now);
        if (samples.Count < 2 || now - samples.Last() > 800) return null;
        long duration = samples.Last() - samples.Peek();
        return duration < 500 ? null : 1000d * (samples.Count - 1) / duration;
    }
}

internal sealed partial class MfdCoordinator
{
    internal event Action<bool>? GamePresence;
    private readonly ArrivalMeter radarArrivals = new(), landingArrivals = new(), terrainArrivals = new();
    private JsonElement? homeFrame;
    private long lastActiveFrame;

    internal int? CommonStreamRate => RadarTrackingRate == RadarDiscoveryRate && RadarTrackingRate == TopoRadarRate &&
        RadarTrackingRate == DefaultLandingRate && RadarTrackingRate == fpsSettings.StreamRate &&
        LandingSettingsByGrid.Values.All(s => s == null || s.StreamRate == RadarTrackingRate)
        ? RadarTrackingRate : null;

    internal (string Title, string Detail, bool Connected, bool Stale, string Displays, (double? Actual, int Target)[] Rates) HomeStatus()
    {
        var pages = windows.Select(w => w?.ActiveTelemetryPage).ToArray();
        var displays = pages.Select((page, i) => page == null ? null : $"MFD {i+1}  {(page == "Ground Radar" ? "Topo Radar" : page)}")
            .OfType<string>().ToList();
        bool fps = fpsRadar?.Streaming == true;
        if (fps) displays.Add("FPS Radar");
        var frame = homeFrame;
        string grid = MfdDisplayWindow.String(frame,"Ship");
        string seat = MfdDisplayWindow.String(frame,"Seat");
        bool seated = MfdDisplayWindow.Bool(frame,"SeatOccupied") == true;
        bool walking = MfdDisplayWindow.Bool(MfdDisplayWindow.Member(frame,"Player"),"OnFoot") == true;
        bool connected = connectedTelemetryProcess != null && frame != null;
        bool stale = lastActiveFrame != 0 && Environment.TickCount64 - lastActiveFrame > 5000 && !connected;
        var title = !connected ? "Operator Control Station" : seated && grid.Length > 0 ? grid :
            walking ? "On foot" : "Space Engineers 2";
        var detail = !connected ? "Waiting for session telemetry." :
            seated ? (seat.Length == 0 ? "Seated" : seat) : walking ? "Engineer telemetry connected" : "Waiting for an active player.";
        int landingRate = activeLandingGrid != null && LandingSettingsByGrid.TryGetValue(activeLandingGrid,out var settings)
            ? settings?.StreamRate ?? DefaultLandingRate : DefaultLandingRate;
        return (title, detail, connected, stale, displays.Count == 0 ? "No active displays" : string.Join("   ·   ",displays),
            [(seated && pages.Contains("Radar") ? radarArrivals.Rate() : null, RadarTrackingRate),
             (seated && pages.Contains("Landing Assist") ? landingArrivals.Rate() : null, landingRate),
             (seated && pages.Contains("Ground Radar") ? terrainArrivals.Rate() : null, TopoRadarRate),
             (fps ? fpsRadar!.MotionRate : null, fpsSettings.StreamRate),
             (fps ? fpsRadar!.Arrivals.Rate() : null, fpsSettings.StreamRate)]);
    }
}

// The names are also the stable profile keys and artwork suffixes. Male and Female
// are the human choices saved by older builds.
internal enum EngineerModel { Male, Female, AndroidMale, AndroidFemale, AlienMale, AlienFemale }

internal sealed record HomeSettings(EngineerModel Engineer, bool Muted, int Volume, bool DisableMotion)
{
    internal static HomeSettings Read(JsonObject? data)
    {
        bool Enabled(string key) => data?[key] is JsonValue flag && flag.TryGetValue<bool>(out var on) && on;
        int volume = data?["MusicVolume"] is JsonValue value && value.TryGetValue<int>(out var v)
            ? Math.Clamp(v,0,100) : 75;
        string? key = data?["HomeEngineer"]?.ToString();
        if (!Enum.TryParse<EngineerModel>(key, out var model) || !Enum.IsDefined(model) || model.ToString() != key)
            model = EngineerModel.Male;
        return new(model,
            Enabled("MuteMusic"), volume, Enabled("DisableHomeMotion"));
    }

    internal JsonObject ToJson() => new()
    {
        ["HomeEngineer"] = Engineer.ToString(), ["MuteMusic"] = Muted,
        ["MusicVolume"] = Volume, ["DisableHomeMotion"] = DisableMotion
    };

    // Patch only the Home section. A volume change must never apply pending control edits.
    internal void Save(string activePath, string? namedPath) =>
        Profile.SaveField(activePath, namedPath, "Home", ToJson());
}

public partial class MainWindow
{
    private readonly List<(TextBlock Value, ColumnDefinition Fill, ColumnDefinition Remainder)> rateRows = [];
    private readonly DispatcherTimer volumeSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer deviceDelay = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private MediaPlayer? soundtrack;
    private bool playing, audioError, gameRunning, gameKnown, moving, closed, scanning, rescan;
    private readonly bool checking = Environment.GetCommandLineArgs().Contains("--check");
    private (Guid Id,string Name)[]? controllers;
    private bool devicesUnavailable;
    private bool restoringHome;
    private HwndSource? source;

    private void InitializeDashboard()
    {
        foreach (var model in Enum.GetValues<EngineerModel>())
            EngineerChoice.Items.Add(new ComboBoxItem { Tag = model, Content = model switch
            {
                EngineerModel.Male => "Human · Male",
                EngineerModel.Female => "Human · Female",
                EngineerModel.AndroidMale => "Android · Male",
                EngineerModel.AndroidFemale => "Android · Female",
                EngineerModel.AlienMale => "Alien · Male",
                EngineerModel.AlienFemale => "Alien · Female",
                _ => throw new ArgumentOutOfRangeException(nameof(model))
            }});
        EngineerChoice.SelectionChanged += (_,_) => { ShowEngineer(); HomeChanged(); };
        MuteMusic.Click += (_,_) => HomeChanged();
        DisableHomeMotion.Click += (_,_) => HomeChanged();
        AllRates.Minimum = MfdStreamRate.MinimumHz;
        AllRates.Maximum = MfdStreamRate.MaximumHz;
        AllRates.Value = MfdStreamRate.DefaultHz;
        AllRates.ValueChanged += (_,_) =>
        {
            if (syncingRates || mfd == null) return;
            AllRatesValue.Text = $"{AllRates.Value:0} Hz";
            if (!AllRates.IsMouseCaptureWithin)
                CommitAllRates();
        };
        AllRates.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_,e) =>
            {
                if (!e.Canceled) CommitAllRates();
                else RefreshDashboard();
            }), true);
        MusicVolume.ValueChanged += (_,_) => HomeChanged(defer:true);
        volumeSave.Tick += (_,_) => SaveAmbience();
        deviceDelay.Tick += (_,_) => { deviceDelay.Stop(); ScanHomeDevices(); };
        foreach (string name in new[]{"Radar tracking","Landing Assist","Topo Radar","FPS Radar motion","FPS Radar scans"})
        {
            var top = new DockPanel { Margin = new Thickness(0,8,0,5) };
            var number = new TextBlock { FontFamily = new FontFamily("Consolas"), Foreground = (Brush)FindResource("Accent") };
            DockPanel.SetDock(number,Dock.Right);
            top.Children.Add(number);
            top.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            StreamRows.Children.Add(top);
            var meter = new Grid { Height = 8, Background = (Brush)FindResource("Line") };
            var fill = new ColumnDefinition();
            var rest = new ColumnDefinition();
            meter.ColumnDefinitions.Add(fill);
            meter.ColumnDefinitions.Add(rest);
            meter.Children.Add(new Border { Background = (Brush)FindResource("Accent") });
            var ticks = new System.Windows.Controls.Primitives.UniformGrid { Columns=25,Rows=1, IsHitTestVisible=false };
            Grid.SetColumnSpan(ticks,2);
            for (int i=0;i<25;i++)
                ticks.Children.Add(new Border { BorderThickness=new Thickness(0,0,2,0), BorderBrush=(Brush)FindResource("Panel") });
            meter.Children.Add(ticks);
            StreamRows.Children.Add(meter);
            rateRows.Add((number,fill,rest));
        }
        Loaded += (_,_) =>
        {
            if (checking) return;
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(DeviceChanged);
            ScanHomeDevices();
        };
        StateChanged += (_,_) => UpdateAmbience();
        Closed += (_,_) =>
        {
            closed = true;
            if (volumeSave.IsEnabled) SaveAmbience();
            deviceDelay.Stop();
            source?.RemoveHook(DeviceChanged);
            soundtrack?.Close();
            StarDrift.BeginAnimation(TranslateTransform.XProperty,null);
        };
    }

    internal EngineerModel SelectedEngineer => EngineerChoice.SelectedValue is EngineerModel model ? model : EngineerModel.Male;

    private void ShowEngineer()
    {
        mfd?.SetFpsEngineer(SelectedEngineer);
        var name = $"HomeEngineer{SelectedEngineer}";
        HomeEngineer.ImageSource = new System.Windows.Media.Imaging.BitmapImage(
            new Uri($"pack://application:,,,/KrazyIvan.SE2Controls;component/Assets/{name}.png"));
    }

    private HomeSettings HomeSelection() => new(SelectedEngineer,
        MuteMusic.IsChecked == true, (int)MusicVolume.Value, DisableHomeMotion.IsChecked == true);

    private void RestoreHome(HomeSettings settings)
    {
        volumeSave.Stop();
        restoringHome = true;
        try
        {
            EngineerChoice.SelectedValue = settings.Engineer;
            MuteMusic.IsChecked = settings.Muted;
            DisableHomeMotion.IsChecked = settings.DisableMotion;
            MusicVolume.Value = settings.Volume;
        }
        finally { restoringHome = false; }
        UpdateAmbience();
    }

    private void MigrateHomePreferences()
    {
        // Only the profile active at upgrade can inherit the earlier PC-wide choices.
        string[] keys = ["HomeEngineer", "MuteMusic", "MusicVolume", "DisableHomeMotion"];
        if (checking || !keys.Any(preferences.ContainsKey)) return;
        try
        {
            if (profile.Data["Home"] == null)
            {
                var legacy = HomeSettings.Read(preferences);
                profile.Data["Home"] = legacy.ToJson();
                legacy.Save(Profile.Active, selectedProfilePath);
            }
            foreach (var key in keys) preferences.Remove(key);
            SavePreferences();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { SetStatus("Unable to migrate Home settings. " + ex.Message); }
    }

    private void HomeChanged(bool defer = false)
    {
        if (checking || restoringHome) return;
        UpdateAmbience();
        profile.Data["Home"] = HomeSelection().ToJson();
        volumeSave.Stop();
        if (defer) volumeSave.Start();
        else SaveAmbience();
    }

    private void SaveAmbience()
    {
        volumeSave.Stop();
        if (checking) return;
        try { HomeSelection().Save(Profile.Active, selectedProfilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { SetStatus("Unable to save Home settings to the profile. " + ex.Message); }
    }

    private void SetGameRunning(bool running)
    {
        if (gameKnown && gameRunning == running) return;
        gameKnown = true;
        gameRunning = running;
        RefreshUpdatePulse();
        UpdateAmbience();
    }

    // The release notification is independent of Home motion and music preferences.
    private bool updateAvailable;
    private void RefreshUpdatePulse()
    {
        if (!updateAvailable || (gameKnown ? gameRunning : Se2Bindings.GameRunning()))
        {
            if (ReleaseStatusButton.Effect is System.Windows.Media.Effects.DropShadowEffect previous)
            {
                previous.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,null);
                ReleaseStatusButton.Effect=null;
            }
            return;
        }
        if (ReleaseStatusButton.Effect!=null) return;
        var glow=new System.Windows.Media.Effects.DropShadowEffect
        {
            Color=UpdateOrange.Color, ShadowDepth=0, BlurRadius=13
        };
        var pulse=new DoubleAnimation(.10,.97,TimeSpan.FromSeconds(1.15))
        {
            AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever, AccelerationRatio=.3, DecelerationRatio=.3
        };
        Timeline.SetDesiredFrameRate(pulse,15);
        ReleaseStatusButton.Effect=glow;
        glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,pulse);
    }

    internal static bool AllowMusic(bool muted,bool game,double volume) => !muted && !game && volume > 0;

    private void UpdateAmbience()
    {
        if (closed || !gameKnown || checking) return;
        bool animate = DisableHomeMotion.IsChecked != true && WindowState != WindowState.Minimized && !gameRunning;
        if (animate != moving)
        {
            moving = animate;
            if (moving)
            {
                var drift = new DoubleAnimation(-68,68,TimeSpan.FromSeconds(60))
                    { AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever, AccelerationRatio=.1, DecelerationRatio=.1 };
                Timeline.SetDesiredFrameRate(drift, 15);
                StarDrift.BeginAnimation(TranslateTransform.XProperty, drift);
            }
            else StarDrift.BeginAnimation(TranslateTransform.XProperty,null);
        }
        bool muted = MuteMusic.IsChecked == true;
        bool play = AllowMusic(muted,gameRunning,MusicVolume.Value) && !audioError;
        MusicState.Text = muted || MusicVolume.Value == 0 ? "Muted" : gameRunning ? "Paused during SE2" :
            audioError ? "Music unavailable" : "";
        if (!play && soundtrack == null) return;
        try
        {
            if (soundtrack == null)
            {
                soundtrack = new MediaPlayer { Volume = 0 };
                soundtrack.MediaEnded += (_,_) =>
                {
                    if (!closed && playing) { soundtrack.Position = TimeSpan.Zero; soundtrack.Play(); }
                };
                soundtrack.MediaFailed += (_,_) => MusicFailed();
                soundtrack.Open(new Uri(Path.Combine(AppContext.BaseDirectory,"Assets","HomeAmbience.mp3")));
            }
            // Leave headroom for other applications, including at the top of the slider.
            soundtrack.Volume = play ? MusicVolume.Value * .0035 : 0;
            if (playing == play) return;
            playing = play;
            if (playing) soundtrack.Play(); else soundtrack.Pause();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or
            IOException or NotSupportedException or TypeInitializationException or DllNotFoundException) { MusicFailed(); }
    }

    private void MusicFailed()
    {
        audioError = true;
        playing = false;
        MusicState.Text = "Music unavailable";
    }

    private nint DeviceChanged(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        if (message == 0x0219 && w == 7) // WM_DEVICECHANGE / DBT_DEVNODES_CHANGED
        {
            deviceDelay.Stop();
            deviceDelay.Start();
        }
        return 0;
    }

    private async void ScanHomeDevices()
    {
        if (scanning) { rescan = true; return; }
        scanning = true;
        try
        {
            controllers = await Task.Run(() =>
            {
                using var di = new DirectInput();
                return di.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
                    .Select(item => (item.InstanceGuid,item.ProductName.Trim())).ToArray();
            });
            devicesUnavailable = false;
        }
        catch (Exception) { controllers = null; devicesUnavailable = true; }
        finally { scanning = false; }
        if (closed) return;
        if (rescan) { rescan = false; deviceDelay.Start(); }
        if (DashboardPage.IsVisible) RefreshDashboard();
    }

    internal void CheckHomeProfiles()
    {
        if (!checking) return;
        var previous = HomeSelection();
        var temp = Directory.CreateTempSubdirectory("OCS-Home-");
        var first = Path.Combine(temp.FullName,"A.se2controls");
        var second = Path.Combine(temp.FullName,"B.se2controls");
        var active = Path.Combine(temp.FullName,"bindings.json");
        try
        {
            var sample = Profile.Blank();
            sample.VehicleMode = "Ship";
            sample.Save(first);
            sample.Save(active);
            Profile.Blank().Save(second);
            var defaults = new HomeSettings(EngineerModel.Male,false,75,false);
            var custom = new HomeSettings(EngineerModel.Female,true,32,true);
            RestoreHome(custom);
            HomeSelection().Save(active,first);
            void Verify(Profile p, HomeSettings expected)
            {
                RestoreHome(HomeSettings.Read(p.Data["Home"] as JsonObject));
                if (HomeSelection() != expected || volumeSave.IsEnabled)
                    throw new InvalidDataException("Home settings did not restore independently.");
            }
            Verify(Profile.OpenAtStartup(active,first,null),custom);
            Verify(Profile.Open(second),defaults);
            Profile.Open(second).Save(active);
            var quiet = defaults with { Volume = 0 };
            RestoreHome(quiet);
            HomeSelection().Save(active,second);
            Verify(Profile.Open(first),custom);
            Verify(Profile.OpenAtStartup(active,second,null),quiet);
            Verify(Profile.Open(second),quiet);
            foreach (var model in Enum.GetValues<EngineerModel>())
            {
                var choice = quiet with { Engineer = model };
                RestoreHome(choice);
                if (HomeSelection() != choice || HomeEngineer.ImageSource is not System.Windows.Media.Imaging.BitmapImage image ||
                    image.PixelWidth < 200 || !image.UriSource.AbsolutePath.EndsWith($"HomeEngineer{model}.png", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Incorrect portrait for {model}.");
                HomeSelection().Save(active,second);
                Verify(Profile.Open(first),custom);
                Verify(Profile.OpenAtStartup(active,second,null),choice);
                Verify(Profile.Open(second),choice);
            }
            if (HomeSettings.Read(new JsonObject { ["HomeEngineer"] = "Unknown" }) != defaults)
                throw new InvalidDataException("Unknown engineer did not fall back to the default.");
            if (Profile.Open(first).VehicleMode != "Ship" || Profile.Open(second).VehicleMode != "Auto")
                throw new InvalidDataException("Saving Home settings changed other profile fields.");
        }
        finally
        {
            RestoreHome(previous);
            File.Delete(first);
            File.Delete(second);
            File.Delete(active);
            temp.Delete();
        }
    }

    internal void ShowDashboardSample()
    {
        if (!checking) return;
        EngineerChoice.SelectedValue = EngineerModel.Male;
        gameRunning = false;
        controllers = [];
        RefreshDashboard();
        updating = true;
        try
        {
            HomeProfiles.ItemsSource = ProfileLibraryList.ItemsSource = new[] { new FileChoice("sample", "Example HOSAS profile") };
            HomeProfiles.SelectedIndex = 0;
        }
        finally { updating = false; }
        AttentionPanel.Visibility = Visibility.Collapsed;
        ControllerCount.Text = "2 CONNECTED";
        ControllerRows.Children.Clear();
        foreach (var name in new[]{"Left stick / throttle", "Right stick"})
            ControllerRows.Children.Add(new TextBlock { Text = "✓   " + name, Foreground=CurrentGreen, Margin=new Thickness(0,3,0,3) });
        SinglePlugins.Text = MultiPlugins.Text = "SE2OCS";
        DisplaySummary.Text = "No active displays";
        ShowRate(MfdStreamRate.DefaultHz, MfdStreamRate.DefaultHz);
        foreach (var row in rateRows) row.Value.Text = $"— / {MfdStreamRate.DefaultHz} Hz";
        MusicVolume.Value = 75;
        MuteMusic.IsChecked = DisableHomeMotion.IsChecked = false;
        UpdateLayout();
    }

    private bool syncingRates;

    private void CommitAllRates()
    {
        if (syncingRates || mfd == null || !ReferenceEquals(profile,mfdProfile)) return;
        int rate = MfdStreamRate.Clamp((int)Math.Round(AllRates.Value));
        if (mfd.CommonStreamRate == rate) return;
        Try(() =>
        {
            mfd.ApplyStreamRate(rate);
            FlushMfdLayout();
            if (!mfdLayoutPending) SetStatus($"Saved all five stream targets at {rate} Hz.");
            RefreshDashboard();
        });
    }

    private void ShowRate(int? common, int tracking)
    {
        syncingRates = true;
        try
        {
            AllRates.Value = common ?? tracking;
            AllRatesValue.Text = common is int rate ? $"{rate} Hz" : "Mixed";
        }
        finally { syncingRates = false; }
    }

    private void StopFlightClick(object sender, RoutedEventArgs e)
    {
        if (mfd?.CurrentFlight() is { } live && MfdDisplayWindow.Bool(live, "Active") == true)
            SetStatus(FlightLink.Send("Stop", MfdDisplayWindow.String(live, "SeatId"),
                (int)MfdDisplayWindow.Number(live, "ProcessId")));
    }

    private void RefreshDashboard()
    {
        if (mfd != null && !AllRates.IsMouseCaptureWithin)
            ShowRate(mfd.CommonStreamRate,mfd.RadarTrackingRate);
        var session = mfd?.HomeStatus();
        bool online = gameRunning && session?.Connected == true;
        DashboardGame.Text = "SPACE ENGINEERS 2   /   " + (online ? "CONNECTED" : gameRunning ? "RUNNING" : "STANDBY");
        SignalDot.Fill = online ? CurrentGreen : (Brush)FindResource("Accent");
        StationTitle.Text = online ? session!.Value.Title : "Operator Control Station";
        StationDetail.Text = gameRunning ? session?.Detail ?? "Waiting for session telemetry." :
            "Choose a launch method to start your session.";
        DisplaySummary.Text = session?.Displays ?? "No active displays";
        var flight = mfd?.CurrentFlight();
        FlightStrip.Visibility = MfdDisplayWindow.Bool(flight, "Active") == true ? Visibility.Visible : Visibility.Collapsed;
        FlightSummary.Text = "Autopilot · " + MfdDisplayWindow.String(flight, "Status");
        for (int i=0;i<rateRows.Count;i++)
        {
            var row = rateRows[i];
            var (actual,target) = session?.Rates[i] ?? ((double?)null, MfdStreamRate.DefaultHz);
            if (!online) actual = null;
            row.Value.Text = $"{(actual?.ToString("0.0") ?? "—")} / {target} Hz";
            double ratio = Math.Clamp((actual ?? 0)/Math.Max(1,target),0,1);
            row.Fill.Width = new GridLength(ratio,GridUnitType.Star);
            row.Remainder.Width = new GridLength(1-ratio,GridUnitType.Star);
        }
        var configured = ReadPlugins();
        string Plugins(bool multiplayer) => string.Join("   ·   ",configured.Where(p=>p?.Path != null && p.Enabled(multiplayer))
            .Select(p=>Path.GetFileNameWithoutExtension(p.Path)).Prepend("SE2OCS"));
        SinglePlugins.Text = Plugins(false);
        MultiPlugins.Text = Plugins(true);
        var issues = new List<string>();
        if (gameRunning && session?.Stale == true) issues.Add("Telemetry interrupted. OCS is checking for fresh data automatically.");
        ControllerRows.Children.Clear();
        var attached = controllers?.ToList();
        void Row(string name,string state,Brush color)
        {
            var line = new DockPanel { Margin = new Thickness(0,5,0,5) };
            var status = new TextBlock { Text = state, Foreground = color, Margin = new Thickness(8,0,0,0) };
            DockPanel.SetDock(status,Dock.Right);
            line.Children.Add(status);
            line.Children.Add(new System.Windows.Shapes.Path { Data=(Geometry)FindResource("Station.pilot"),
                Width=16, Height=16, Stretch=Stretch.Uniform, Stroke=(Brush)FindResource("Accent"), StrokeThickness=1.3, Margin=new Thickness(0,0,9,0) });
            line.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name });
            ControllerRows.Children.Add(line);
        }
        ControllerCount.Text = controllers == null ? "" : $"{controllers.Length} CONNECTED";
        if (attached == null) Row(devicesUnavailable ? "Device scan unavailable" : "Checking devices…","",CurrentGreen);
        else
        {
            foreach (var slot in Catalog.SlotsFor(profile).OrderByDescending(s=>Guid.TryParse(profile.DeviceSelector(s.Id),out _)))
            {
                var selector = profile.DeviceSelector(slot.Id);
                if (string.IsNullOrWhiteSpace(selector)) continue;
                int index = attached.FindIndex(d=>Guid.TryParse(selector,out var id) ? d.Id == id :
                    d.Name.Equals(selector.Trim(),StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    Row(slot.Label, "Missing",UpdateOrange);
                    issues.Add($"Check {slot.Label.ToLowerInvariant()} in Hardware Setup.");
                    continue;
                }
                Row(attached[index].Name,slot.Label,CurrentGreen);
                attached.RemoveAt(index);
            }
            foreach (var extra in attached) Row(extra.Name,"Connected",CurrentGreen);
            if (ControllerRows.Children.Count == 0) Row("No controllers connected","",CurrentGreen);
        }
        AttentionText.Text = string.Join("  ",issues);
        AttentionPanel.Visibility = issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
