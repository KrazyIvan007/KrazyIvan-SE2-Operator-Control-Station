using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator : IDisposable
{
    private readonly MfdDisplayWindow?[] windows = new MfdDisplayWindow?[4];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer landingTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly string telemetryPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "telemetry.json");
    private readonly string landingPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "landing.json");
    private readonly string groundRadarPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "ground-radar.json");
    private readonly string motionOptionsPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "motion-options.json");
    internal int RadarDiscoveryRate { get; set; } = 3;
    internal int RadarTrackingRate { get; set; } = 15;
    internal MfdDisplaySettings[] Settings { get; private set; } = CreateDefaults();
    internal IReadOnlyDictionary<string,string>? Palette { get; private set; }
    internal MfdNavigation Navigation { get; }
    internal MfdBoostPreferences BoostPreferences { get; } = new();
    internal Dictionary<string, LandingSettings> LandingSettingsByGrid { get; set; } = new(StringComparer.Ordinal);
    internal string? LandingGrid { get; set; }
    internal event Action? BoostPreferencesChanged;
    internal event Action? Changed;
    internal event Action<string, string>? SeatDetected;

    internal MfdCoordinator()
    {
        Navigation = new MfdNavigation(telemetryPath);
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        landingTimer.Tick += (_, _) => RefreshLanding();
        landingTimer.Start();
    }

    private static MfdDisplaySettings[] CreateDefaults() =>
        Enumerable.Range(0, 4).Select(_ => new MfdDisplaySettings()).ToArray();

    internal void Restore(MfdDisplaySettings[]? saved)
    {
        CloseWindows();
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

    internal void SetPalette(IReadOnlyDictionary<string,string>? palette, bool save = true)
    {
        Palette = palette;
        if (save) Changed?.Invoke();
    }

    internal bool AnyVisible => Settings.Any(display => display.Enabled);

    internal void ToggleAll()
    {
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
            case "ShowHide": Show(index, window == null); break;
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
            case "ToggleLandingThrustLimit":
                if (activeLandingGrid != null)
                {
                    var landing = LandingForGrid(activeLandingGrid);
                    landing.ThrustLimitEnabled = !landing.ThrustLimitEnabled;
                    LandingColorsChanged();
                }
                break;
        }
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
        if (windows[index] != null) return;
        var window = new MfdDisplayWindow(index + 1, Settings[index], () =>
        {
            if (windows[index] != null) LandingColorsChanged();
        }, () => Palette, Navigation, BoostPreferences, () => BoostPreferencesChanged?.Invoke())
        {
            LandingPreferences = LandingForGrid
        };
        windows[index] = window;
        window.Closed += (_, _) =>
        {
            if (windows[index] != window) return;
            windows[index] = null;
            Settings[index].Enabled = false;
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
        RefreshPlayerManagement(status == "Connected" ? frame : null);
        if (status == "Connected" && frame is { } current &&
            current.TryGetProperty("Gps", out var gps) && gps.ValueKind == JsonValueKind.Object)
            Navigation.History.Observe(gps);
        activeLandingGrid = null;
        if (frame is { } active && active.TryGetProperty("GridId", out var gridId) &&
            gridId.ValueKind == JsonValueKind.String && gridId.GetString() is { Length: > 0 } grid)
        {
            LandingGrid = grid;
            if (status == "Connected") activeLandingGrid = grid;
        }
        if (frame is { } snapshot && snapshot.TryGetProperty("SeatId", out var id) &&
            id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } seatId)
        {
            string name = snapshot.TryGetProperty("Seat", out var seat) && seat.ValueKind == JsonValueKind.String
                ? seat.GetString() ?? "" : "";
            SeatDetected?.Invoke(seatId, name);
        }
        foreach (var window in windows)
            if (window?.ActiveTelemetryPage != null) window.Refresh(frame, status);
        WriteMotionOptions();
        controlPanel?.Refresh(frame, status);
    }

    private string? activeLandingGrid;

    private void WriteMotionOptions()
    {
        if (lastLive is not { } live) return;
        var pages = windows.Select(window => window?.ActiveTelemetryPage).OfType<string>().Distinct().ToArray();
        var landing = pages.Contains("Landing Assist");
        var radar = pages.Contains("Radar");
        int groundRadarMeters = windows.Where(w => w?.ActiveTelemetryPage == "Ground Radar")
            .Select(w => w!.GroundRadarRangeMeters).DefaultIfEmpty(0).Max();
        var grid = activeLandingGrid;
        var settings = grid == null ? null : LandingForGrid(grid);
        try
        {
            string staging = motionOptionsPath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(staging, JsonSerializer.Serialize(new
            {
                ProcessId = live.ProcessId,
                Landing = settings != null && (landing || settings.ThrustLimitEnabled) ? Math.Clamp(settings.StreamRate, 5, 20) : 0,
                GridId = grid,
                LandingThrustLimitEnabled = settings?.ThrustLimitEnabled == true,
                LandingThrustLimitPercent = Math.Clamp(settings?.ThrustLimitPercent ?? 5, 1, 100),
                LandingRange = settings?.DetectionRange ?? 50,
                LandingNamedOnly = settings?.NamedOnly == true,
                Discovery = radar || groundRadarMeters > 0 ? Math.Clamp(RadarDiscoveryRate, 1, 5) : 0,
                Radar = radar ? Math.Clamp(RadarTrackingRate, 4, 20) : 0,
                GroundRadar = groundRadarMeters > 0,
                GroundRadarKm = Math.Max(1, groundRadarMeters / 1000),
                GroundRadarMeters = groundRadarMeters,
                Pages = pages,
                GridManagement = controlPanel is { IsVisible: true, WindowState: not WindowState.Minimized }
            }));
            File.Move(staging, motionOptionsPath, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal LandingSettings LandingForGrid(string grid)
    {
        if (!LandingSettingsByGrid.TryGetValue(grid, out var settings) || settings == null)
            LandingSettingsByGrid[grid] = settings = new();
        return settings;
    }

    internal void LandingColorsChanged()
    {
        WriteMotionOptions();
        Changed?.Invoke();
    }

    private void RefreshLanding()
    {
        if (windows.Any(window => window?.ActiveTelemetryPage == "Ground Radar")) RefreshGroundRadar();
        if (!windows.Any(window => window?.ActiveTelemetryPage is "Landing Assist" or "Radar")) return;
        JsonElement? sample = null;
        JsonElement? radar = null;
        string? grid = null;
        DateTimeOffset captured = default;
        if (lastLive is { } live)
        {
            try
            {
                using var stream = File.Open(landingPath,
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                captured = root.GetProperty("CapturedUtc").GetDateTimeOffset();
                var age = DateTimeOffset.UtcNow - captured;
                if (root.GetProperty("ProcessId").GetInt32() == live.ProcessId && age >= TimeSpan.Zero && age < TimeSpan.FromMilliseconds(350))
                {
                    grid = root.GetProperty("GridId").GetString();
                    if (root.GetProperty("Landing") is { ValueKind: JsonValueKind.Object } landing)
                        sample = landing.Clone();
                    if (root.GetProperty("Radar") is { ValueKind: JsonValueKind.Object } radarFrame)
                        radar = radarFrame.Clone();
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or KeyNotFoundException or FormatException) { }
        }
        foreach (var window in windows)
        {
            if (window?.ActiveTelemetryPage == "Landing Assist") window.RefreshLanding(grid, sample);
            if (window?.ActiveTelemetryPage == "Radar") window.RefreshRadarMotion(grid, radar, captured);
        }
    }

    private void RefreshGroundRadar()
    {
        JsonElement? sample = null;
        string? grid = null;
        DateTimeOffset captured = default;
        if (lastLive is { } live)
        {
            try
            {
                using var stream = File.Open(groundRadarPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                captured = root.GetProperty("CapturedUtc").GetDateTimeOffset();
                var age = DateTimeOffset.UtcNow - captured;
                if (root.GetProperty("ProcessId").GetInt32() == live.ProcessId && age >= TimeSpan.Zero &&
                    age < TimeSpan.FromMilliseconds(450))
                {
                    grid = root.GetProperty("GridId").GetString();
                    sample = root.GetProperty("GroundRadar").Clone();
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or KeyNotFoundException or FormatException) { }
        }
        foreach (var window in windows)
            if (window?.ActiveTelemetryPage == "Ground Radar") window.RefreshGroundRadar(grid, sample, captured);
    }

    private (int ProcessId, DateTimeOffset Captured, JsonElement Frame, string Status)? lastLive;
    private static readonly TimeSpan TelemetryHold = TimeSpan.FromSeconds(5);

    private (JsonElement?, string) ReadTelemetry()
    {
        Process[] processes = Process.GetProcessesByName("SpaceEngineers2");
        try
        {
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
                if (string.IsNullOrWhiteSpace(status))
                {
                    if (lastLive is not { } old || old.ProcessId != pid || captured >= old.Captured)
                        lastLive = (pid, captured, frame, "Connected");
                    return (lastLive.Value.Frame, lastLive.Value.Status);
                }
                if (status is "Waiting for grid" or "Grid exceeds scan budget" &&
                    lastLive is { } held && held.ProcessId == pid && DateTimeOffset.UtcNow - held.Captured < TelemetryHold)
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
        var positions = new[] { MfdPageButtonPosition.Top, MfdPageButtonPosition.Left,
            MfdPageButtonPosition.BothSides, MfdPageButtonPosition.Bottom };
        for (int i = 0; i < positions.Length; i++)
        {
            if (reopened.Settings[i].PageButtonPosition != positions[i] || !reopened.windows[i]!.HasPageButtonsAt(positions[i]))
                throw new InvalidDataException("Page button placement did not restore for its own MFD.");
            reopened.windows[i]!.CapturePreview(screenshot + $".page-buttons-{positions[i]}.png");
        }
        reopened.SetPageButtonPosition(0, MfdPageButtonPosition.Right);
        if (!reopened.windows[0]!.HasPageButtonsAt(MfdPageButtonPosition.Right) ||
            !reopened.windows[1]!.HasPageButtonsAt(MfdPageButtonPosition.Left))
            throw new InvalidDataException("Moving page buttons did not take effect independently.");
        reopened.windows[0]!.Width = reopened.windows[0]!.MinWidth;
        reopened.windows[0]!.Height = reopened.windows[0]!.MinHeight;
        reopened.windows[0]!.CapturePreview(screenshot + ".page-buttons-Right-minimum.png");
        reopened.windows[0]!.CheckCompactTabs(screenshot);
        reopened.SetBezel(0, true, MfdBezelStyle.RetroTerminal);
        reopened.Show(0, false);
        reopened.Show(0, true);
        if (reopened.Settings[0].BezelStyle != MfdBezelStyle.RetroTerminal ||
            reopened.windows[0] is not { MinWidth: 400, MinHeight: 300 } retro)
            throw new InvalidDataException("The deep Retro Terminal layout did not reopen correctly.");
        retro.CapturePreview(screenshot + ".bezel-RetroTerminal.png");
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
    }

    public void Dispose()
    {
        Navigation.History.Save();
        playerHistory.Save();
        playerWindow?.Close();
        timer.Stop();
        landingTimer.Stop();
        CloseWindows();
    }
}
