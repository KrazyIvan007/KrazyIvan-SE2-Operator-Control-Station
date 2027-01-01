using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Ocs.Telemetry;

namespace VkbHosasControl;

internal sealed record MfdPageOption(string Title, Action Open, Func<Action, FrameworkElement> Build);

internal sealed partial class MfdCoordinator : IDisposable
{
    internal IReadOnlyDictionary<string, MfdPageOption> PageOptions { get; set; } = new Dictionary<string, MfdPageOption>();
    private readonly MfdDisplayWindow?[] windows = new MfdDisplayWindow?[4];
    // Keep the stream request from being starved by back-to-back frame callbacks.
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer landingTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly string telemetryPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "telemetry.json");
    private readonly string landingPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "landing.json");
    private readonly string groundRadarPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "ground-radar.json");
    internal static readonly bool IsSelfCheck = App.DeveloperSession || Environment.GetCommandLineArgs().Contains("--check");
    private readonly string motionOptionsPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "motion-options.json");
    internal int RadarDiscoveryRate { get; set; } = MfdStreamRate.DefaultHz;
    internal int RadarTrackingRate { get; set; } = MfdStreamRate.DefaultHz;
    internal int TopoRadarRate { get; set; } = MfdStreamRate.DefaultHz;
    internal TopoViewSettings TopoViews { get; set; } = new();

    private void SaveTopoView(string grid, TopoOrbit angle, bool makeDefault)
    {
        TopoViews.Save(grid, angle, makeDefault);
        foreach (var display in Instruments) display?.SyncTopoOrbit(grid, angle);
        Changed?.Invoke();
    }
    internal int DefaultLandingRate { get; set; } = MfdStreamRate.DefaultHz;
    internal int DockingShipTransparency { get; private set; } = GroundRadarView.DefaultShipTransparency;
    internal int DockingViewRange { get; private set; } = MfdDisplayWindow.DefaultDockingViewRange;

    internal void SetDockingViewRange(int meters, bool save = true)
    {
        if (DockingViewRange == meters) return;
        DockingViewRange = meters;
        foreach (var window in Instruments) window?.SetDockingViewRange(meters);
        if (save) MotionSettingsChanged();
    }

    internal void SetDockingShipTransparency(int percent)
    {
        DockingShipTransparency = percent;
        PreviewDockingShipTransparency(percent);
    }

    internal void PreviewDockingShipTransparency(int percent)
    {
        foreach (var window in Instruments) window?.SetDockingShipTransparency(percent);
    }
    internal int AutopilotSpaceClearance { get; set; } = 500;
    internal double AutopilotPilotDistance { get; set; } = 200;
    internal int AutopilotSurfaceClearance { get; set; } = 75;
    internal int AutopilotEscapeSeconds { get; set; } = 30;
    private int autopilotMaxSpeed = 100;
    internal event Action<int>? AutopilotSpeedChanged;
    internal int AutopilotMaxSpeed
    {
        get => autopilotMaxSpeed;
        set
        {
            if (value is < 5 or > 300 || value == autopilotMaxSpeed) return;
            autopilotMaxSpeed = value;
            foreach (var window in Instruments) window?.RefreshFlightSpeed(value);
            AutopilotSpeedChanged?.Invoke(value);
        }
    }
    internal bool AutopilotFaceTravel { get; set; } = true;
    internal Dictionary<string, FlightAlerts> AlertsByGrid { get; set; } = new();
    internal JsonElement? CurrentFlight() => FlightLink.Read(connectedTelemetryProcess, MfdDisplayWindow.String(homeFrame, "WorldId"));

    internal string InterruptFlight(bool stop)
    {
        foreach (var display in Instruments) display?.CancelPendingHome();
        // A delayed status packet must not block takeover, including the
        // interval between pressing Start and receiving the first flight report.
        int? process = connectedTelemetryProcess ?? lastLive?.ProcessId;
        var frame = homeFrame ?? lastLive?.Frame;
        var world = MfdDisplayWindow.String(frame, "WorldId");
        if (process is not > 0 || world.Length == 0) return "Waiting for an SE2 session";
        var report = FlightLink.Read(process, world, forCancellation: true);
        var seat = MfdDisplayWindow.Bool(report, "Active") == true
            ? MfdDisplayWindow.String(report, "SeatId") : MfdDisplayWindow.String(frame, "SeatId");
        return seat.StartsWith(world + "/", StringComparison.Ordinal)
            ? FlightLink.Send(stop ? "Stop" : "Cancel", seat, process.Value) : "No autopilot seat found";
    }
    internal MfdDisplaySettings[] Settings { get; private set; } = CreateDefaults();
    internal IReadOnlyDictionary<string,string>? Palette { get; private set; }
    internal MfdNavigation Navigation { get; }
    internal MfdBoostPreferences BoostPreferences { get; } = new();
    internal Dictionary<string, LandingSettings> LandingSettingsByGrid { get; set; } = new(StringComparer.Ordinal);
    internal string? LandingGrid { get; set; }
    internal event Action? BoostPreferencesChanged;
    internal event Action? Changed;
    internal event Action? FpsRadarRangeChanged;
    internal event Action<string, string, bool>? SeatDetected;
    private bool seatOccupied;
    private string? checkedRadarProfile;
    internal bool DisableWhenUnseated { get; private set; }
    // A grid's visibility is independent of the enabled slots in each of its seat layouts.
    internal HashSet<string> HiddenFlightGrids { get; set; } = new(StringComparer.Ordinal);
    private string? flightGrid;
    internal Dictionary<string, double> SideTabWidths { get; set; } = new();
    internal bool FlightSetHidden => flightGrid != null && HiddenFlightGrids.Contains(flightGrid);
    private bool DisplaysAllowed => !FlightSetHidden && (!DisableWhenUnseated || seatOccupied);

    internal MfdCoordinator()
    {
        Navigation = new MfdNavigation(telemetryPath) { OwnsLegacyHome = playerHistory.OwnsHome };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        landingTimer.Tick += (_, _) => RefreshLanding();
    }

    private static MfdDisplaySettings[] CreateDefaults() =>
        Enumerable.Range(0, 4).Select(_ => new MfdDisplaySettings()).ToArray();

    internal void Restore(MfdDisplaySettings[]? saved, string? grid = null)
    {
        CloseWindows();
        flightGrid = grid;
        Settings = CreateDefaults();
        if (saved != null)
            for (int i = 0; i < Math.Min(saved.Length, Settings.Length); i++)
                Settings[i] = saved[i] ?? Settings[i];
        for (int i = 0; i < Settings.Length; i++)
            if (Settings[i].Enabled)
                Open(i);
    }

    internal void Show(int index, bool show)
    {
        Settings[index].Enabled = show;
        if (show) Open(index);
        else Close(index);
        Changed?.Invoke();
    }

    internal void ConfigureSeatVisibility(bool enabled, bool apply = true)
    {
        if (DisableWhenUnseated == enabled) return;
        DisableWhenUnseated = enabled;
        if (!apply) return;
        ApplySeatVisibility();
        Changed?.Invoke();
    }

    private void ApplySeatVisibility()
    {
        if (!DisplaysAllowed)
        {
            CaptureGeometry();
            foreach (var window in windows) window?.Hide();
            return;
        }
        for (int index = 0; index < Settings.Length; index++)
            if (Settings[index].Enabled) Open(index);
    }

    internal void SetPalette(IReadOnlyDictionary<string,string>? palette, bool save = true)
    {
        Palette = palette;
        if (save) Changed?.Invoke();
    }

    internal bool AnyVisible => !FlightSetHidden && Settings.Any(display => display.Enabled);

    internal void ToggleFlightSet()
    {
        // Ignore shortcuts during loading or a seat transition. A previous grid may still
        // have a layout on screen while the game has no current seat.
        if (!seatOccupied || flightGrid == null || activeLandingGrid != flightGrid) return;
        if (!FlightSetHidden && !AnyVisible) return;
        SetFlightHidden(!FlightSetHidden);
    }

    private void SetFlightHidden(bool hidden)
    {
        if (flightGrid == null) return;
        if (hidden) HiddenFlightGrids.Add(flightGrid);
        else HiddenFlightGrids.Remove(flightGrid);
        ApplySeatVisibility();
        MotionSettingsChanged();
    }

    internal void ToggleAll()
    {
        if (!FlightSetHidden && AnyVisible && seatOccupied && flightGrid != null && flightGrid == activeLandingGrid)
        {
            SetFlightHidden(true);
            return;
        }
        if (FlightSetHidden)
        {
            SetFlightHidden(false);
            return;
        }
        bool show = !AnyVisible;
        for (int i = 0; i < Settings.Length; i++)
        {
            Settings[i].Enabled = show;
            if (show) Open(i);
            else Close(i);
        }
        Changed?.Invoke();
    }

    internal void Topmost(int index, bool enabled)
    {
        Settings[index].AlwaysOnTop = enabled;
        windows[index]?.SetAlwaysOnTop(enabled);
        Changed?.Invoke();
    }

    internal void Opacity(int index, double opacity)
    {
        Settings[index].Opacity = opacity;
        windows[index]?.SetOpacity(opacity);
        Changed?.Invoke();
    }

    internal void SetBezel(int index, bool enabled, MfdBezelStyle style)
    {
        var display = Settings[index];
        if (display.ShowBezel == enabled && display.BezelStyle == style) return;
        display.ShowBezel = enabled;
        display.BezelStyle = style;
        windows[index]?.RefreshBezel();
        Changed?.Invoke();
    }

    internal void SetPageButtonPosition(int index, MfdPageButtonPosition position)
    {
        if (Settings[index].PageButtonPosition == position) return;
        Settings[index].PageButtonPosition = position;
        windows[index]?.RefreshPageButtons();
        Changed?.Invoke();
    }

    internal void Command(int index, string action)
    {
        if ((uint)index >= windows.Length) return;
        var window = windows[index];
        switch (action)
        {
            case "ShowHide":
                if (!FlightSetHidden) Show(index, !Settings[index].Enabled);
                break;
            case "AlwaysOnTop": Topmost(index, !Settings[index].AlwaysOnTop); break;
            case "NextPage": window?.NextPage(1); break;
            case "PreviousPage": window?.NextPage(-1); break;
            case "NextCockpitPage": CycleCockpitPage(index + 1, 1); break;
            case "PreviousCockpitPage": CycleCockpitPage(index + 1, -1); break;
            case "ZoomIn": window?.ChangeRadarZoom(-1); break;
            case "ZoomOut": window?.ChangeRadarZoom(1); break;
            case "CycleTargetReadout": window?.CycleTargetReadout(); break;
            case "NarrowTargetScan": window?.ChangeTargetAngle(-5); break;
            case "WidenTargetScan": window?.ChangeTargetAngle(5); break;
            case "ToggleTopoDocking": window?.ToggleManualDockingView(); break;
            case "OrbitDockingUp": OrbitDockingHat(index, 0); break;
            case "OrbitDockingUpRight": OrbitDockingHat(index, 4500); break;
            case "OrbitDockingRight": OrbitDockingHat(index, 9000); break;
            case "OrbitDockingDownRight": OrbitDockingHat(index, 13500); break;
            case "OrbitDockingDown": OrbitDockingHat(index, 18000); break;
            case "OrbitDockingDownLeft": OrbitDockingHat(index, 22500); break;
            case "OrbitDockingLeft": OrbitDockingHat(index, 27000); break;
            case "OrbitDockingUpLeft": OrbitDockingHat(index, 31500); break;
            case "ResetDockingCamera": window?.ResetDockingCamera(); break;
            case "ToggleLandingThrustLimit":
                if (activeLandingGrid != null)
                {
                    var landing = LandingForGrid(activeLandingGrid);
                    landing.ThrustLimitEnabled = !landing.ThrustLimitEnabled;
                    MotionSettingsChanged();
                }
                break;
        }
    }

    internal void OrbitDockingHat(int index, int angle)
    {
        if ((uint)index >= windows.Length || angle is < 0 or >= 36000) return;
        double direction = angle * Math.PI / 18000;
        const double step = Math.PI / 45;
        windows[index]?.MoveDockingCamera(Math.Sin(direction) * step, Math.Cos(direction) * step);
    }

    private void CycleCockpitPage(int slot, int direction)
    {
        var (frame, status) = ReadTelemetry();
        if (status != "Connected") return;
        string context = MfdDisplayWindow.String(MfdDisplayWindow.Member(frame, "CockpitStreams"), "Context");
        if (context.Length == 0) return;
        try { Navigation.SendCockpitStream(context, null, null, slot, direction); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void Open(int index)
    {
        if (!DisplaysAllowed) return;
        if (windows[index] is { } existing)
        {
            if (!existing.IsVisible) existing.Show();
            return;
        }
        var window = CreateInstrument(Settings[index], index);
        ConfigureDisplay(index, window);
    }

    // Follow the first enabled Topo MFD, then its saved page if closed.
    // Read the current profile on every demand/refresh, never copy it into panel settings.
    private MfdDisplaySettings PanelTopoSource() =>
        Settings.FirstOrDefault(s=>s.Enabled && s.Page=="Ground Radar") ??
        Settings.FirstOrDefault(s=>s.Page=="Ground Radar") ??
        Settings.FirstOrDefault(s=>s.Enabled) ?? Settings[0];

    internal MfdDisplayWindow CreateInstrument(MfdDisplaySettings settings, int index, FlightPanelWindow? host=null)
    {
        var window = new MfdDisplayWindow(index + 1, settings, () =>
        {
            if (host != null ? host.Live : windows[index] != null) MotionSettingsChanged();
        }, () => Palette, Navigation, BoostPreferences, () => BoostPreferencesChanged?.Invoke(), PageOptions, host)
        {
            TopoViews = TopoViews,
            SaveTopoView = SaveTopoView,
            InspectorChanged = () => Changed?.Invoke(),
            TopoRangeChanged = () =>
            {
                foreach (var other in Instruments) other?.RefreshTopoRange();
                MotionSettingsChanged();
            },
            LandingPreferences = LandingForGrid,
            AutopilotSpeedPreference = () => AutopilotMaxSpeed,
            SaveAutopilotSpeed = (sender,value) =>
            {
                if (host != null ? !host.Live : windows[index] != sender) return;
                AutopilotMaxSpeed = value;
                MotionSettingsChanged();
            },
            FlightProcess = () => connectedTelemetryProcess,
            DockSettings = () => GridView.Docking,
            ManageDock = OpenDockingManager,
            FlightAlertsFor = grid => AlertsByGrid.GetValueOrDefault(grid) ?? new(),
            SavedCrewConfigs = () => AlertsByGrid,
            SaveFlightAlerts = (grid, alerts) => { AlertsByGrid[grid] = alerts; MotionSettingsChanged(); }
        };
        // Dedicated Docking and Landing tiles keep their own fixed cameras.
        if (host!=null && settings.Page=="Ground Radar" && !settings.TopoManualDocking)
            window.PanelTopoSource=PanelTopoSource;
        // The window builds the initial page before its profile is attached.
        // Apply the profile even when the first report is already in gravity.
        window.RefreshTopoRange();
        window.RefreshFlightSpeed(AutopilotMaxSpeed);
        window.SetDockingShipTransparency(DockingShipTransparency);
        window.SetDockingViewRange(DockingViewRange);
        window.DockingViewRangeChanged = meters => SetDockingViewRange(meters);
        return window;
    }

    private void ConfigureDisplay(int index, MfdDisplayWindow window)
    {
        string widthKey = $"{flightGrid ?? "default"}/{index + 1}";
        window.ConfigureSideWidth(SideTabWidths.GetValueOrDefault(widthKey), width =>
        {
            if (windows[index] != window) return;
            if (width > 0) SideTabWidths[widthKey] = width;
            else SideTabWidths.Remove(widthKey);
            Changed?.Invoke();
        });
        windows[index] = window;
        window.MotionDemandChanged += WriteMotionOptions;
        window.Closed += (_, _) =>
        {
            window.MotionDemandChanged -= WriteMotionOptions;
            if (windows[index] != window) return;
            windows[index] = null;
            Settings[index].Enabled = false;
            WriteMotionOptions();
            Changed?.Invoke();
        };
        window.Show();
    }

    private void Close(int index)
    {
        var window = windows[index];
        windows[index] = null;
        window?.Close();
    }

    private void CloseWindows()
    {
        for (int i = 0; i < windows.Length; i++) Close(i);
    }

    private void Refresh()
    {
        var (frame, status) = ReadTelemetry();
        homeFrame = connectedTelemetryProcess.HasValue ? frame : null;
        if (homeFrame.HasValue) lastActiveFrame = Environment.TickCount64;
        RefreshPlayerManagement(homeFrame, status.StartsWith("Connected",StringComparison.Ordinal) &&
            status != "Connected · Holding last data" && homeFrame.HasValue);
        if (connectedTelemetryProcess.HasValue && frame is { } current &&
            current.TryGetProperty("Gps", out var gps) && gps.ValueKind == JsonValueKind.Object)
            Navigation.History.Observe(gps);
        activeLandingGrid = null;
        if (frame is { } active && active.TryGetProperty("GridId", out var gridId) &&
            gridId.ValueKind == JsonValueKind.String && gridId.GetString() is { Length: > 0 } grid)
        {
            LandingGrid = grid;
            if (status == "Connected") activeLandingGrid = grid;
        }
        UpdateSeat(frame);
        var report = MfdDisplayWindow.Member(homeFrame,"CockpitStreams");
        if (checkedRadarProfile != Navigation.RadarProfile &&
            MfdDisplayWindow.String(report,"RadarProfile") == Navigation.RadarProfile &&
            MfdDisplayWindow.GraphicScreens(report) is { ValueKind: JsonValueKind.Array } screens &&
            screens.EnumerateArray().Any(screen => Ocs.Lcd.LcdRadarView.IsGraphic(MfdDisplayWindow.String(screen,"Page"))))
        {
            // Also covers migration of an earlier local test assignment.
            checkedRadarProfile = Navigation.RadarProfile;
            try { Navigation.SaveRadarProfile?.Invoke(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                System.Windows.MessageBox.Show("Could not save this profile’s Radar link. Reopen the profile and retry. " + ex.Message,
                    "Cockpit Radar",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
            }
        }
        RefreshFpsRadar(frame);
        panelConnection=status;
        flightPanelWindow?.Receive(homeFrame, status);
        foreach (var window in Instruments)
            if (window?.ActiveTelemetryPage != null) window.Refresh(frame, status);
        WriteMotionOptions();
        controlPanel?.Refresh(frame, status, connectedTelemetryProcess);
    }

    private void UpdateSeat(JsonElement? frame)
    {
        string seatId = MfdDisplayWindow.String(frame, "SeatId");
        bool occupied = MfdDisplayWindow.Bool(frame, "SeatOccupied") ??
            (seatId.Length > 0 && MfdDisplayWindow.Bool(MfdDisplayWindow.Member(frame, "Player"), "OnFoot") != true);
        bool changed = occupied != seatOccupied;
        seatOccupied = occupied;
        if (occupied && seatId.Length > 0)
            SeatDetected?.Invoke(seatId, MfdDisplayWindow.String(frame, "Seat"), changed);
        if (changed && DisableWhenUnseated) ApplySeatVisibility();
    }

    private string? activeLandingGrid;

    private void WriteMotionOptions()
    {
        SyncFlightRadar();
        // The screenshot runner also creates real coordinator windows. Its sample
        // pages, seat settings and shutdown must never reach a live game.
        if (IsSelfCheck) return;
        if ((connectedTelemetryProcess ?? lastLive?.ProcessId) is not int processId)
        {
            SetShipReader(false, false);
            return;
        }
        try
        {
            var options = MotionOptionsJson(processId,out bool motion,out bool terrain);
            SetShipReader(motion,terrain);
            string staging = motionOptionsPath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(staging,options);
            File.Move(staging, motionOptionsPath, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // The control heartbeat and receiver list are independent of page demand.
    // Only renderers request display feeds. Flight scans run on the ship.
    private string MotionOptionsJson(int processId, out bool motion, out bool terrain)
    {
        var displays = Instruments.ToArray();
        var pages = displays.Select(window => window?.ActiveTelemetryPage).OfType<string>()
            .Concat(flightPanelWindow?.ReadoutDemand ?? [])
            .Concat(controlPanel?.LcdPreviewPages ?? [])
            .Concat(liveStatus?.IsVisible==true && playerWindow is {WindowState:not WindowState.Minimized} ? new[]{"Player vitals"} : Array.Empty<string>())
            .Distinct().ToArray();
        var landing = pages.Contains("Landing Assist");
        var radar = pages.Contains("Radar");
        var streamReport = MfdDisplayWindow.Member(homeFrame, "CockpitStreams");
        bool cockpitRadar = MfdDisplayWindow.String(streamReport,"RadarProfile") == Navigation.RadarProfile &&
            MfdDisplayWindow.GraphicScreens(streamReport) is { ValueKind: JsonValueKind.Array } lcds &&
            lcds.EnumerateArray().Any(lcd => Ocs.Lcd.LcdRadarView.IsGraphic(MfdDisplayWindow.String(lcd,"Page")));
        int groundRadarMeters = displays.Where(w => w?.ActiveTelemetryPage == "Ground Radar")
            .Select(w => w!.GroundRadarRangeMeters).DefaultIfEmpty(0).Max();
        motion = landing || radar;
        terrain = groundRadarMeters > 0;
        bool fpsActive = fpsRadar is { Streaming: true } && fpsRadar.TelemetryProcess == processId ||
            flightPanelWindow?.WantsFpsRadar==true && (IsSelfCheck || connectedTelemetryProcess==processId);
        var grid = activeLandingGrid;
        // A slow inventory scan can time out while the independent connector
        // feed is current. Keep passive preferences, never authorize thrust from held data.
        string displayGrid = grid ?? MfdDisplayWindow.String(homeFrame,"GridId");
        var settings = string.IsNullOrEmpty(displayGrid) ? null :
            LandingSettingsByGrid.GetValueOrDefault(displayGrid) ?? new LandingSettings { StreamRate = DefaultLandingRate };
        int dockingRange = displays.Any(window => window?.ActiveTelemetryPage == "Ground Radar" && window.TopoDockingRequested)
            ? DockingViewRange : 0;
        return JsonSerializer.Serialize(new
        {
            ProcessId = processId,
            FpsRadarMeters = fpsActive ? fpsSettings.Range : 0,
            FpsRadarHz = fpsActive ? fpsSettings.StreamRate : 0,
            FpsRadarHideSeated = fpsSettings.HideSeated,
            Landing = landing || grid != null && settings?.ThrustLimitEnabled == true
                ? MfdStreamRate.Clamp(settings?.StreamRate ?? DefaultLandingRate) : 0,
            GridId = grid,
            LandingThrustLimitEnabled = grid != null && settings?.ThrustLimitEnabled == true,
            LandingThrustLimitPercent = Math.Clamp(settings?.ThrustLimitPercent ?? LandingSettings.DefaultThrustPercent, 1, 100),
            LandingRange = settings?.DetectionRange ?? 50,
            LandingNamedOnly = settings?.NamedOnly == true,
            LandingConnectorId = settings?.ConnectorId,
            Discovery = radar || groundRadarMeters > 0 ? MfdStreamRate.Clamp(RadarDiscoveryRate) :
                cockpitRadar ? Math.Min(24,MfdStreamRate.Clamp(RadarDiscoveryRate)) : 0,
            Radar = radar ? MfdStreamRate.Clamp(RadarTrackingRate) : 0,
            RadarProfile = Navigation.RadarProfile,
            RadarContext = cockpitRadar ? MfdDisplayWindow.String(streamReport,"Context") : null,
            LcdRadars = cockpitRadar ? Settings.Select((display,i) =>
                MfdDisplayWindow.RadarViewForLcd(display,Palette,Navigation,homeFrame) with
                {
                    Topo = MfdDisplayWindow.TopoForLcd(display, windows[i], TopoViews.ForGrid(displayGrid),
                        DockingViewRange, DockingShipTransparency, TopoViews),
                    Landing = settings == null ? null : MfdDisplayWindow.LandingForLcd(settings)
                }).ToArray() : null,
            GroundRadar = groundRadarMeters > 0,
            GroundRadarHz = groundRadarMeters > 0 ? MfdStreamRate.Clamp(TopoRadarRate) : 0,
            GroundRadarKm = Math.Max(1, groundRadarMeters / 1000),
            GroundRadarMeters = groundRadarMeters,
            GroundRadarDockingMeters = dockingRange,
            GroundRadarManualDocking = displays.Any(window => window?.ActiveTelemetryPage == "Ground Radar" &&
                window.TopoManualDockingActive),
            AutopilotSpaceClearance,
            AutopilotSurfaceClearance, AutopilotPilotDistance,
            AutopilotEscapeSeconds,
            AutopilotMaxSpeed,
            AutopilotFaceTravel,
            DockingReceivers = GridView.Docking.Receivers.Where(p=>!string.IsNullOrWhiteSpace(p.Value))
                .Select(p=>p.Key).Except(GridView.Docking.Disabled).ToArray(),
            DisabledPorts = GridView.Docking.Disabled.ToArray(),
            SavedDockPairs = GridView.Docking.Routes.SelectMany(s=>s.Value.Where(r=>GridView.Docking.Enabled(s.Key,r))
                .Select(r=>s.Key.Split('/')[0]+"/"+r.Pair.Ship+"→"+r.Pair.Station)).Distinct().ToArray(),
            DockAngles = GridView.Docking.Routes.SelectMany(s=>s.Value.Where(r=>r.Pair.Twist.HasValue &&
                GridView.Docking.Enabled(s.Key,r)).Select(r=>(Key:s.Key.Split('/')[0]+"/"+r.Pair.Ship+"→"+r.Pair.Station,
                Angle:r.Pair.Twist!.Value))).DistinctBy(r=>r.Key).ToDictionary(r=>r.Key,r=>r.Angle),
            Pages = pages,
            RemotePanelVisible = controlPanel?.RemotePanelVisible == true,
            RemoteGridId = controlPanel?.RemoteGridId,
            RemoteSeatId = controlPanel?.RemoteSeatId,
            GridManagement = controlPanel is { IsVisible: true, WindowState: not WindowState.Minimized }
        });
    }

    internal LandingSettings LandingForGrid(string grid)
    {
        if (!LandingSettingsByGrid.TryGetValue(grid, out var settings) || settings == null)
            LandingSettingsByGrid[grid] = settings = new() { StreamRate = DefaultLandingRate };
        return settings;
    }

    internal void ApplyStreamRate(int hz, string? settingsPath = null)
    {
        int previous = fpsSettings.StreamRate;
        fpsSettings.StreamRate = MfdStreamRate.Clamp(hz);
        try { WriteFpsSettings(settingsPath ?? FpsSettingsPath); }
        catch { fpsSettings.StreamRate = previous; throw; }
        fpsRadar?.RefreshStreamRate();
        RadarDiscoveryRate = RadarTrackingRate = TopoRadarRate = DefaultLandingRate = fpsSettings.StreamRate;
        foreach (var landing in LandingSettingsByGrid.Values)
            if (landing != null) landing.StreamRate = DefaultLandingRate;
        MotionSettingsChanged();
    }

    internal void MotionSettingsChanged()
    {
        WriteMotionOptions();
        Changed?.Invoke();
    }

    private FileSystemWatcher? shipWatcher;
    private long nextWatcherAttempt;
    private int shipReadQueued;
    private volatile bool readMotion, readTerrain;
    private bool readingShip, readShipAgain;
    private TopoSnapshotCache? topoCache;

    private void SetShipReader(bool motion, bool terrain)
    {
        readMotion = motion;
        readTerrain = terrain;
        if (!motion) lastMotion=null;
        if (terrain) topoCache ??= new();
        else { lastTerrain=null; topoCache=null; }
        if (!motion && !terrain)
        {
            landingTimer.Stop();
            shipWatcher?.Dispose();
            shipWatcher = null;
            nextWatcherAttempt = 0;
            return;
        }
        if (landingTimer.IsEnabled && (shipWatcher != null || Environment.TickCount64 < nextWatcherAttempt)) return;
        try
        {
            var watcher = shipWatcher = new FileSystemWatcher(Path.GetDirectoryName(landingPath)!)
                { NotifyFilter = NotifyFilters.FileName };
            watcher.Filters.Add(Path.GetFileName(landingPath));
            watcher.Filters.Add(Path.GetFileName(groundRadarPath));
            watcher.Filters.Add(Path.GetFileName(TopoFrameFiles.Alternate(groundRadarPath)));
            watcher.Created += ShipFramePublished;
            watcher.Renamed += ShipFramePublished;
            watcher.Error += (_, _) => landingTimer.Dispatcher.InvokeAsync(() =>
            {
                if (watcher == shipWatcher) PollShipFrames();
            });
            watcher.EnableRaisingEvents = true;
            landingTimer.Interval = TimeSpan.FromMilliseconds(150);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            PollShipFrames();
        }
        landingTimer.Start();
    }

    private void PollShipFrames()
    {
        shipWatcher?.Dispose();
        shipWatcher = null;
        // Poll while Windows notifications are unavailable. Re-arm the watcher
        // on the existing session heartbeat, without reopening MFD windows.
        nextWatcherAttempt = Environment.TickCount64 + 5000;
        landingTimer.Interval = TimeSpan.FromMilliseconds(12.5);
    }

    private void ShipFramePublished(object sender, FileSystemEventArgs args)
    {
        // The same watcher sees both feeds, including landing assist used
        // only by the flight controller. Ignore notifications we don't need.
        if (string.Equals(args.FullPath,landingPath,StringComparison.OrdinalIgnoreCase) ? !readMotion : !readTerrain) return;
        if (Interlocked.Exchange(ref shipReadQueued, 1) != 0) return;
        landingTimer.Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref shipReadQueued, 0);
            RefreshLanding();
        }, DispatcherPriority.Background);
    }

    private sealed record ShipSample(string? Grid, DateTimeOffset Captured, JsonElement? Landing, JsonElement? Radar, DateTime Modified, int Process, long LandingStamp, GroundRadarView.Snapshot? Terrain, string? Seat);

    // One worker owns this cache for the lifetime of a Topo subscription.
    // Compare the complete JSON value, excluding the transport timestamp.
    // Never retain a span into the rented file buffer.
    private sealed class TopoSnapshotCache
    {
        private byte[] bytes=[];
        private int length;
        private GroundRadarView.Snapshot? model;
        internal GroundRadarView.Snapshot? Decode(JsonElement scan)
        {
            var raw=System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(scan);
            if (length>0 && raw.SequenceEqual(bytes.AsSpan(0,length))) return model;
            var next=scan.Deserialize<GroundRadarView.Snapshot>();
            if (raw.Length>8*1024*1024) { length=0; model=null; return next; }
            if (bytes.Length<raw.Length) bytes=new byte[Math.Max(raw.Length,Math.Min(8*1024*1024,bytes.Length*2))];
            raw.CopyTo(bytes);
            length=raw.Length;
            return model=next;
        }
    }

    private static ShipSample? ReadShipSample(string path, int process, ShipSample? prior, TopoSnapshotCache? cache=null)
    {
        bool terrain=cache!=null;
        byte[]? buffer = null;
        try
        {
            DateTime modified;
            int length;
            // Release the published file before parsing. A large terrain scan
            // can otherwise block the next atomic replacement on Windows.
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                if (prior?.Process == process && (modified == prior.Modified || terrain && modified < prior.Modified))
                    return Fresh(prior.Captured) ? prior : null;
                if (stream.Length is <= 0 or > 64 * 1024 * 1024) throw new IOException("Invalid motion sample length.");
                length = (int)stream.Length;
                buffer = ArrayPool<byte>.Shared.Rent(length);
                stream.ReadExactly(buffer,0,length);
            }
            using var document = JsonDocument.Parse(buffer.AsMemory(0,length));
            var root = document.RootElement;
            var captured = root.GetProperty("CapturedUtc").GetDateTimeOffset();
            if (root.GetProperty("ProcessId").GetInt32() != process || !Fresh(captured)) return null;
            if (terrain && prior?.Process == process && captured < prior.Captured && Fresh(prior.Captured)) return prior;
            JsonElement? Value(string key) => root.TryGetProperty(key, out var element) &&
                element.ValueKind == JsonValueKind.Object ? element.Clone() : null;
            return new(root.GetProperty("GridId").GetString(), captured, terrain ? null : Value("Landing"),
                terrain ? null : Value("Radar"), modified, process,
                root.TryGetProperty("LandingMeasuredAt",out var time) && time.TryGetInt64(out long measured) ? measured :
                    Environment.TickCount64 - (long)(DateTimeOffset.UtcNow - captured).TotalMilliseconds,
                cache!=null && root.TryGetProperty("GroundRadar",out var scan) ? cache.Decode(scan) : null,
                root.TryGetProperty("SeatId",out var seat) ? seat.GetString() : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // A file replacement race should not erase a still-current sample.
            return prior?.Process == process && Fresh(prior.Captured) ? prior : null;
        }
        finally
        {
            if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
        }

        bool Fresh(DateTimeOffset stamp) => (DateTimeOffset.UtcNow - stamp).TotalMilliseconds is >= 0 and var age &&
            age < (terrain ? 450 : 350);
    }

    private static ShipSample? ReadTopoSample(string path, int process, ShipSample? prior, TopoSnapshotCache cache)
    {
        var primary = ReadShipSample(path, process, prior, cache);
        string alternate = TopoFrameFiles.Alternate(path);
        try
        {
            // A missing alternate is normal. Avoid opening or parsing a stale
            // large scan on every frame after the primary becomes available.
            var modified = File.GetLastWriteTimeUtc(alternate);
            if (modified <= (primary?.Modified ?? DateTime.FromFileTimeUtc(0))) return primary;
            return ReadShipSample(alternate, process, primary ?? prior, cache) ?? primary;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return primary; }
    }

    private ShipSample? lastMotion, lastTerrain;

    private async void RefreshLanding()
    {
        if (!landingTimer.IsEnabled) return;
        if (readingShip) { readShipAgain = true; return; }
        readingShip = true;
        try
        {
            int? process = lastLive?.ProcessId;
            var motion = lastMotion?.Process == process ? lastMotion : null;
            var terrain = lastTerrain?.Process == process ? lastTerrain : null;
            bool motionActive = readMotion, terrainActive = readTerrain;
            var cache=topoCache;
            if (process is int pid)
            {
                (motion, terrain) = await Task.Run(() => (
                    motionActive ? ReadShipSample(landingPath, pid, motion) : null,
                    cache!=null ? ReadTopoSample(groundRadarPath, pid, terrain,cache) : null));
                // The default await continuation runs above input. Let clicks
                // through before fanning a large scan out to every visible view.
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            if (!landingTimer.IsEnabled || lastLive?.ProcessId != process) return;
            lastMotion = readMotion ? motion : null;
            if (cache!=topoCache) terrainActive=false;
            lastTerrain = terrainActive ? terrain : null;
            if (lastTerrain?.Terrain != null) terrainArrivals.Record(lastTerrain.Captured.UtcTicks);
            if (lastMotion?.Landing != null) landingArrivals.Record(lastMotion.LandingStamp);
            if (lastMotion?.Radar != null) radarArrivals.Record(lastMotion.Captured.UtcTicks);
            foreach (var window in Instruments)
            {
                switch (window?.ActiveTelemetryPage)
                {
                    case "Ground Radar" when terrainActive:
                        window.RefreshGroundRadar(terrain?.Grid, terrain?.Terrain, terrain?.Captured ?? default);
                        break;
                    case "Landing Assist" when motionActive:
                        window.RefreshLanding(motion?.Grid, motion?.Seat, motion?.Landing, motion?.LandingStamp ?? 0);
                        break;
                    case "Radar" when motionActive:
                        window.RefreshRadarMotion(motion?.Grid, motion?.Radar, motion?.Captured ?? default);
                        break;
                }
            }
        }
        finally
        {
            readingShip = false;
            if (readShipAgain)
            {
                readShipAgain = false;
                if (landingTimer.IsEnabled) _ = landingTimer.Dispatcher.InvokeAsync(RefreshLanding,DispatcherPriority.Background);
            }
        }
    }

    private (int ProcessId, DateTimeOffset Captured, JsonElement Frame, string Status)? lastLive;
    private int? connectedTelemetryProcess;
    private static readonly TimeSpan TelemetryHold = TimeSpan.FromSeconds(5);

    private (JsonElement?, string) ReadTelemetry()
    {
        connectedTelemetryProcess = null;
        if (IsSelfCheck) return (null, "Waiting for Space Engineers 2");
        Process[] processes = Process.GetProcessesByName("SpaceEngineers2");
        try
        {
            GamePresence?.Invoke(processes.Length > 0);
            if (processes.Length == 0) lastActiveFrame = 0;
            if (processes.Length == 0)
            {
                lastLive = null;
                return (null, "Waiting for Space Engineers 2");
            }
            if (lastLive is { } previous && !processes.Any(p => p.Id == previous.ProcessId))
                lastLive = null;
            using var stream = File.Open(telemetryPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            int pid = root.GetProperty("ProcessId").GetInt32();
            var captured = root.GetProperty("CapturedUtc").GetDateTimeOffset();
            var age = DateTimeOffset.UtcNow - captured;
            if (age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(5) && processes.Any(p => p.Id == pid))
            {
                var frame = root.GetProperty("Frame").Clone();
                var status = frame.GetProperty("Status").GetString();
                connectedTelemetryProcess = pid;
                if (string.IsNullOrWhiteSpace(status))
                {
                    if (lastLive is not { } old || old.ProcessId != pid || captured >= old.Captured)
                        lastLive = (pid, captured, frame, "Connected");
                    return (lastLive.Value.Frame, lastLive.Value.Status);
                }
                if (status is "Waiting for grid" or "Grid exceeds scan budget" &&
                    MfdDisplayWindow.Bool(frame, "SeatOccupied") != false &&
                    lastLive is { } held && held.ProcessId == pid &&
                    (MfdDisplayWindow.String(frame,"SeatId") is not { Length: > 0 } seatId ||
                        seatId == MfdDisplayWindow.String(held.Frame,"SeatId")) &&
                    DateTimeOffset.UtcNow - held.Captured < TelemetryHold)
                    return (held.Frame, "Connected · Holding last data");
                lastLive = null;
                return (frame, "Connected · " + status);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException) { }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
        if (lastLive is { } cached && DateTimeOffset.UtcNow - cached.Captured < TelemetryHold)
            return (cached.Frame, "Connected · Holding last data");
        lastLive = null;
        return (null, "Space Engineers 2 running · Waiting for telemetry");
    }

    internal void CaptureGeometry()
    {
        foreach (var window in windows) window?.FlushLayout();
    }

    internal static void CheckWindowIsolation(string screenshot)
    {
        MfdDisplayWindow.CheckDetailPanels();
        MfdDisplayWindow.CheckLandingContinuity(screenshot);
        CheckMotionReader(screenshot);
        using var original = new MfdCoordinator();
        var start = CreateDefaults();
        start[0].Enabled = true;
        original.Restore(start);
        if (original.windows.Count(window => window?.IsVisible == true) != 1)
            throw new InvalidDataException("The initial MFD failed to open.");
        for (int i = 1; i < 4; i++) original.Show(i, true);
        if (original.windows.Count(window => window?.IsVisible == true) != 4)
            throw new InvalidDataException("The four MFDs did not open together.");

        var binding = new MfdBinding(1, "NextPage", [0x11, 0x4D], []);
        var edge = new MfdBindingEdge();
        foreach (var pressed in new[] { false, true, true })
            if (edge.Update(pressed, true)) original.Command(binding.Display, binding.Action);
        if (original.Settings[0].Page != "Damage" || original.Settings[1].Page != "Cargo" ||
            original.Settings[2].Page != "Damage" || original.Settings[3].Page != "Damage")
            throw new InvalidDataException("An MFD shortcut affected the wrong window or fired twice.");

        original.Command(2, "NextPage");
        original.Command(2, "NextPage");
        original.Command(3, "NextPage");
        original.Command(3, "NextPage");
        original.Command(3, "NextPage");
        original.Command(3, "ZoomIn");
        original.Command(1, "AlwaysOnTop");
        original.Opacity(1, .75);
        original.SetBezel(1, true, MfdBezelStyle.Industrial);
        original.SetBezel(2, true, MfdBezelStyle.Avionics);
        original.SetBezel(3, true, MfdBezelStyle.Explorer);
        original.SetPageButtonPosition(1, MfdPageButtonPosition.Left);
        original.SetPageButtonPosition(2, MfdPageButtonPosition.BothSides);
        original.SetPageButtonPosition(3, MfdPageButtonPosition.Bottom);
        original.Settings[1].RadarContacts &= ~(RadarContactKinds.Ore | RadarContactKinds.Neutral);
        original.windows[1]!.Left = SystemParameters.WorkArea.Left + 72;
        original.windows[1]!.Width = 660;
        original.CaptureGeometry();
        var savedWidth = original.Settings[1].Width;
        var savedLeft = original.Settings[1].Left;
        var saved = JsonSerializer.Serialize(original.Settings);
        original.Dispose();

        using var reopened = new MfdCoordinator();
        reopened.Restore(JsonSerializer.Deserialize<MfdDisplaySettings[]>(saved));
        if (reopened.Settings[0].ShowBezel || !reopened.Settings.Skip(1).All(display => display.ShowBezel) ||
            !reopened.Settings.Select(display => display.BezelStyle).SequenceEqual(new[] {
                MfdBezelStyle.FlightDeck, MfdBezelStyle.Industrial, MfdBezelStyle.Avionics, MfdBezelStyle.Explorer }))
            throw new InvalidDataException("MFD bezels did not restore independently.");
        reopened.windows[0]!.CapturePreview(screenshot + ".no-boundary.png");
        reopened.SetBezel(0, true, MfdBezelStyle.FlightDeck);
        for (int i = 0; i < 4; i++)
            reopened.windows[i]!.CapturePreview(screenshot + $".bezel-{reopened.Settings[i].BezelStyle}.png");
        reopened.windows[0]!.CheckCompactHeader(screenshot + ".long-grid-name.png");
        reopened.windows[0]!.CheckBoostPreview(screenshot + ".boost-mfd.png");
        reopened.windows[0]!.CheckAutopilotPreview(screenshot + ".autopilot.png");
        var positions = new[] { MfdPageButtonPosition.Top, MfdPageButtonPosition.Left,
            MfdPageButtonPosition.BothSides, MfdPageButtonPosition.Bottom };
        for (int i = 0; i < positions.Length; i++)
        {
            if (reopened.Settings[i].PageButtonPosition != positions[i] || !reopened.windows[i]!.HasPageButtonsAt(positions[i]))
                throw new InvalidDataException("Page button placement did not restore for its own MFD.");
            reopened.windows[i]!.CapturePreview(screenshot + $".page-buttons-{positions[i]}.png");
            if (positions[i] is MfdPageButtonPosition.Left or MfdPageButtonPosition.BothSides)
                reopened.windows[i]!.CheckSideButtons(screenshot + $".side-{positions[i]}");
        }
        reopened.SetPageButtonPosition(0, MfdPageButtonPosition.Right);
        if (!reopened.windows[0]!.HasPageButtonsAt(MfdPageButtonPosition.Right) ||
            !reopened.windows[1]!.HasPageButtonsAt(MfdPageButtonPosition.Left))
            throw new InvalidDataException("Moving page buttons did not take effect independently.");
        reopened.windows[0]!.Width = reopened.windows[0]!.MinWidth;
        reopened.windows[0]!.Height = reopened.windows[0]!.MinHeight;
        reopened.windows[0]!.CapturePreview(screenshot + ".page-buttons-Right-minimum.png");
        reopened.windows[0]!.CheckSideButtons(screenshot + ".side-Right");
        reopened.windows[0]!.CheckCompactTabs(screenshot);
        reopened.SetBezel(0, true, MfdBezelStyle.RetroTerminal);
        reopened.Show(0, false);
        reopened.Show(0, true);
        if (MfdBezel.Resolve(true,reopened.Settings[0].BezelStyle)!=MfdBezelStyle.Vector ||
            reopened.windows[0] is not { MinWidth: 340, MinHeight: 250 } migrated ||
            MfdBezel.Resolve(false,MfdBezelStyle.Industrial)!=MfdBezelStyle.Borderless ||
            MfdBezel.Resolve(true,MfdBezelStyle.FlightDeck)!=MfdBezelStyle.Bridge ||
            MfdBezel.Resolve(true,MfdBezelStyle.Explorer)!=MfdBezelStyle.Bridge ||
            MfdBezel.Resolve(true,MfdBezelStyle.Industrial)!=MfdBezelStyle.Vector ||
            MfdBezel.Resolve(true,MfdBezelStyle.Avionics)!=MfdBezelStyle.Edge)
            throw new InvalidDataException("Saved bezel styles were not mapped to the new frames.");
        migrated.CapturePreview(screenshot + ".bezel-Vector.png");
        if (!reopened.Settings.Select(window => window.Page).SequenceEqual(new[] { "Damage", "Cargo", "Systems", "Radar" }) ||
            reopened.windows[1] is not { IsVisible: true, Topmost: true, Opacity: .75 } second ||
            Math.Abs(second.Width - savedWidth) > 1 || Math.Abs(second.Left - savedLeft!.Value) > 1 ||
            reopened.windows.Where((_, index) => index != 1).Any(window => window is not { IsVisible: true, Topmost: false }) ||
            reopened.Settings[1].RadarContacts != (RadarContactKinds.Friendly | RadarContactKinds.Hostile) ||
            reopened.Settings[0].RadarContacts != RadarContactKinds.All || reopened.Settings[3].RadarZoom != 2000 || reopened.Settings[0].RadarZoom != 5000)
            throw new InvalidDataException($"Independent MFD layouts did not restore. {saved} State: {string.Join(", ", reopened.windows.Select(window => $"{window?.IsVisible}/{window?.Topmost}/{window?.Opacity}/{window?.Width}"))}");
        reopened.Command(2, "NextPage");
        if (reopened.Settings[2].Page != "Radar" || reopened.Settings[3].Page != "Radar")
            throw new InvalidDataException("Multiple MFD windows could not share a page.");
        reopened.Show(1, false);
        reopened.Show(1, true);
        if (reopened.windows[1]?.Topmost != true || reopened.windows[0]?.Topmost != false)
            throw new InvalidDataException("Reopening an MFD lost its own Always on top setting.");

        reopened.Show(0, false);
        reopened.ToggleAll();
        if (reopened.AnyVisible || reopened.windows.Any(window => window != null))
            throw new InvalidDataException("Hide All did not close every MFD from a mixed selection.");
        reopened.ToggleAll();
        if (!reopened.windows.All(window => window is { IsVisible: true }) ||
            reopened.Settings[2].Page != "Radar" || reopened.windows[1]?.Topmost != true ||
            reopened.Settings[1].RadarContacts.HasFlag(RadarContactKinds.Ore))
            throw new InvalidDataException("Show All did not restore each MFD with its own layout.");
        using var seated = JsonDocument.Parse("""{"SeatOccupied":true,"SeatId":"test-seat"}""");
        using var onFoot = JsonDocument.Parse("""{"SeatOccupied":false,"SeatId":"test-seat"}""");
        reopened.Show(1, false);
        reopened.UpdateSeat(seated.RootElement);
        reopened.ConfigureSeatVisibility(true);
        reopened.UpdateSeat(onFoot.RootElement);
        if (reopened.windows.Any(window => window?.IsVisible == true) || !reopened.Settings[0].Enabled || reopened.Settings[1].Enabled)
            throw new InvalidDataException("Leaving a seat changed the saved MFD selections.");
        reopened.UpdateSeat(seated.RootElement);
        if (reopened.windows[0]?.IsVisible != true || reopened.windows[1] != null || reopened.Settings[2].Page != "Radar")
            throw new InvalidDataException("Re-entering a seat did not restore the saved MFD layout.");
        var subset = reopened.Settings;
        reopened.Restore(subset, "world/7");
        reopened.activeLandingGrid = "world/7";
        const string receiver = "world/9/1,2,3";
        reopened.GridView.Docking.Receivers[receiver] = "Test station";
        reopened.AutopilotMaxSpeed = 30;
        reopened.RadarTrackingRate = 20;
        reopened.SetDockingViewRange(20,save:false);
        var displayOptions = JsonSerializer.Serialize(reopened.Settings);
        void CheckFlightOptions(bool radarVisible)
        {
            using var options = JsonDocument.Parse(reopened.MotionOptionsJson(123,out var motion,out var terrain));
            var config = options.RootElement;
            if (config.GetProperty("ProcessId").GetInt32() != 123 ||
                config.GetProperty("AutopilotMaxSpeed").GetInt32() != 30 ||
                !config.GetProperty("DockingReceivers").EnumerateArray().Any(p => p.GetString() == receiver) ||
                config.GetProperty("Radar").GetInt32() != (radarVisible ? 20 : 0) ||
                config.GetProperty("Landing").GetInt32() != 0 || config.GetProperty("GroundRadar").GetBoolean() ||
                motion != radarVisible || terrain || reopened.DockingViewRange != 20 ||
                reopened.RadarTrackingRate != 20 || JsonSerializer.Serialize(reopened.Settings) != displayOptions)
                throw new InvalidDataException("Flight settings and MFD demand must be independent.");
        }
        CheckFlightOptions(true);
        reopened.ToggleFlightSet();
        CheckFlightOptions(false);
        if (!reopened.FlightSetHidden || reopened.AnyVisible || reopened.windows.Any(w => w?.IsVisible == true ||
            w?.ActiveTelemetryPage != null) || !subset[0].Enabled || subset[1].Enabled)
            throw new InvalidDataException("The grid shortcut must hide flight pages without changing enabled slots.");
        reopened.UpdateSeat(onFoot.RootElement);
        reopened.ToggleFlightSet();
        reopened.UpdateSeat(seated.RootElement);
        if (!reopened.FlightSetHidden || reopened.windows.Any(w => w?.IsVisible == true))
            throw new InvalidDataException("The shortcut changed a hidden grid while on foot.");
        reopened.Restore([new() { Enabled = true }], "other/7");
        if (reopened.windows[0]?.IsVisible != true)
            throw new InvalidDataException("Hiding one grid hid another world's displays.");
        reopened.Restore(subset, "world/7");
        if (reopened.windows.Any(w => w != null)) throw new InvalidDataException("A hidden grid flashed on entry.");
        reopened.ToggleFlightSet();
        if (reopened.windows.Count(w => w?.IsVisible == true) != 3 || reopened.windows[1] != null ||
            reopened.Settings[2].Page != "Radar" || reopened.HiddenFlightGrids.Count != 0)
            throw new InvalidDataException("The grid shortcut did not restore the selected flight pages.");
    }

    private static void CheckMotionReader(string screenshot)
    {
        // Use a private fixture next to the screenshots, never the active game feed.
        var path = screenshot + "." + Guid.NewGuid().ToString("N") + ".json";
        int pid = Environment.ProcessId;
        var stamp = Environment.TickCount64;
        var frame = new
        {
            ProcessId = pid, CapturedUtc = DateTimeOffset.UtcNow, GridId = "grid", SeatId = "seat",
            LandingMeasuredAt = stamp, Landing = new { Complete = true, Selected = new { Distance = 3.78 } }
        };
        try
        {
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(frame));
            var sample = ReadShipSample(path, pid, null);
            if (sample?.LandingStamp != stamp || sample.Seat != "seat" ||
                sample.Landing?.GetProperty("Selected").GetProperty("Distance").GetDouble() != 3.78)
                throw new InvalidDataException("Landing sample failed to round-trip.");
            if (ReadShipSample(path, pid + 1, sample) != null)
                throw new InvalidDataException("Landing sample carried into a different game.");
            using var busy = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (ReadShipSample(path,pid,sample) != sample ||
                ReadShipSample(path,pid,sample with { Captured = frame.CapturedUtc.AddSeconds(-1) }) != null)
                throw new InvalidDataException("A file conflict lost a current sample or retained an expired one.");
            var cache=new TopoSnapshotCache();
            JsonElement Scan(int x)=>JsonSerializer.SerializeToElement(
                new GroundRadarView.Snapshot(null,0,100,[],[],x,0));
            var stationary=cache.Decode(Scan(1));
            if (stationary==null || !ReferenceEquals(stationary,cache.Decode(Scan(1))) ||
                cache.Decode(Scan(2))?.ShipX!=2 || stationary.ShipX!=1)
                throw new InvalidDataException("Topo snapshots must reuse identical data and refresh on movement.");
        }
        finally { File.Delete(path); }
    }

    public void Dispose()
    {
        CloseFlightPanel();
        CloseNoteFeed();
        Navigation.History.Save();
        playerHistory.Save();
        playerWindow?.Close();
        closingFpsWorkspace = true;
        fpsRadar?.Close();
        timer.Stop();
        CloseWindows();
        WriteMotionOptions();
        SetShipReader(false, false);
    }
}
