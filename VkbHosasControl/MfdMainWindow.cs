using System.Text.Json.Nodes;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

public partial class MainWindow
{
    private MfdCoordinator? mfd;
    private Profile? mfdProfile;
    private MfdSetupWindow? mfdSetup;
    private DispatcherTimer? mfdSaveTimer;
    private bool mfdLayoutPending;
    private string? currentMfdSeat;
    private string currentMfdSeatName = "";
    private bool restoringMfds;

    private void SynchronizeMfdProfile()
    {
        if (ReferenceEquals(profile, mfdProfile)) return;
        mfdSaveTimer?.Stop();
        if (mfd == null)
        {
            var coordinator = new MfdCoordinator();
            var pages = new Dictionary<string, MfdPageOption>(StringComparer.Ordinal);
            void Register(string key, string title, Func<Action, FrameworkElement> build) =>
                pages.Add(key, new(title, () => ShowMfdSetup(key), build));
            Register("Radar", "Radar Options", finish => RadarOptions(coordinator, finish));
            Register("Ground Radar", "Topo Radar Options", finish => TopoRadarOptions(coordinator, finish));
            Register("Landing Assist", "Landing Assist MFD Options", finish => LandingOptions(coordinator, finish));
            Register("Autopilot", "Autopilot Settings", finish => AutopilotOptions(coordinator, finish));
            coordinator.PageOptions = pages;
            mfd = coordinator;
            mfd.GamePresence += SetGameRunning;
            mfd.Changed += CaptureMfdSettings;
            mfd.FpsRadarRangeChanged += () =>
            {
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            mfd.BoostPreferencesChanged += () =>
            {
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            if (!Environment.GetCommandLineArgs().Contains("--check")) mfd.SeatDetected += SwitchMfdSeat;
            Closed += (_, _) => mfd.Dispose();
        }
        mfdProfile = profile;
        mfd.Navigation.RadarProfile = Guid.TryParseExact(ReadLayoutString("MfdRadarProfileId"), "N", out var radarId)
            ? radarId.ToString("N") : Guid.NewGuid().ToString("N");
        mfd.Navigation.SaveRadarProfile = SaveRadarProfile;
        if (profile.Data["TobiiSetup"] != null && !Environment.GetCommandLineArgs().Contains("--check"))
        {
            try { SaveRadarProfile(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { SetStatus("Could not save the profile ID for tracking shortcuts. " + error.Message); }
        }
        mfdLayoutPending = false;
        GridManagementView? gridView = null;
        try { gridView = profile.Data["GridManagementView"]?.Deserialize<GridManagementView>(); }
        catch (JsonException) { }
        mfd.RestoreGridView(gridView);
        Dictionary<string,string>? colors = null;
        try { colors = profile.Data["MfdRadarPalette"]?.Deserialize<Dictionary<string,string>>(); }
        catch (JsonException) { }
        mfd.SetPalette(colors, save: false);
        mfd.RadarDiscoveryRate = StreamRate(profile, "MfdRadarDiscoveryRate");
        mfd.RadarTrackingRate = StreamRate(profile, "MfdRadarTrackingRate");
        mfd.TopoRadarRate = StreamRate(profile, "MfdTopoRadarRate");
        try { mfd.TopoViews = profile.Data["MfdTopoViews"]?.Deserialize<TopoViewSettings>() ?? new(); }
        catch (JsonException) { mfd.TopoViews = new(); }
        try { mfd.SideTabWidths = profile.Data["MfdSideTabWidths"]?.Deserialize<Dictionary<string, double>>() ?? new(); }
        catch (JsonException) { mfd.SideTabWidths = new(); }
        mfd.DefaultLandingRate = StreamRate(profile, "MfdDefaultLandingRate");
        mfd.SetDockingShipTransparency(ReadRate("MfdDockingShipTransparency", GroundRadarView.DefaultShipTransparency, 0, 100));
        mfd.SetDockingViewRange(ReadRate("MfdDockingViewRange", MfdDisplayWindow.DefaultDockingViewRange, 20, 5000), save: false);
        mfd.RestoreFpsRadarRange(ReadRate("FpsRadarRange", FpsSettings.DefaultRange, 10, 100));
        try { mfd.RestoreFpsCamera(profile.Data["FpsRadarCamera"]?.Deserialize<FpsCamera>()); }
        catch (JsonException) { mfd.RestoreFpsCamera(null); }
        mfd.AutopilotSpaceClearance = ReadRate("MfdAutopilotSpaceClearance", 500, 50, 2000);
        mfd.AutopilotSurfaceClearance = ReadRate("MfdAutopilotSurfaceClearance", 75, 25, 500);
        mfd.AutopilotEscapeSeconds = ReadRate("MfdAutopilotEscapeSeconds", 30, 5, 180);
        mfd.AutopilotMaxSpeed = ReadRate("MfdAutopilotMaxSpeed", 100, 5, 300);
        mfd.AutopilotFaceTravel = profile.Data["MfdAutopilotFaceTravel"] is not JsonValue face ||
            !face.TryGetValue<bool>(out var follow) || follow;
        try { mfd.AlertsByGrid = profile.Data["MfdFlightAlerts"]?.Deserialize<Dictionary<string, FlightAlerts>>() ?? new(); }
        catch (JsonException) { mfd.AlertsByGrid = new(); }
        Dictionary<string, HashSet<string>>? frequencies = null;
        try { frequencies = profile.Data["MfdRadioFrequencies"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.Frequencies = frequencies ?? new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>>? gpsSectors = null;
        try { gpsSectors = profile.Data["MfdGpsSectors"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.GpsSectors = gpsSectors ?? new(StringComparer.Ordinal);
        try { mfd.Navigation.GpsHomes = profile.Data["MfdGpsHomes"]?.Deserialize<Dictionary<string, GpsDestination>>() ?? new(); }
        catch (JsonException) { mfd.Navigation.GpsHomes = new(); }
        try { mfd.LandingSettingsByGrid = profile.Data["MfdLandingByGrid"]?.Deserialize<Dictionary<string, LandingSettings>>() ?? new(StringComparer.Ordinal); }
        catch (JsonException) { mfd.LandingSettingsByGrid = new(StringComparer.Ordinal); }
        mfd.LandingGrid = null;
        try { mfd.HiddenFlightGrids = profile.Data["MfdHiddenFlightGrids"]?.Deserialize<HashSet<string>>() ?? new(); }
        catch (JsonException) { mfd.HiddenFlightGrids = new(); }
        mfd.BoostPreferences.Enabled = ReadProfileFlag("EnableBoostThrusters");
        mfd.ConfigureSeatVisibility(ReadProfileFlag("MfdDisableWhenUnseated"), apply: false);
        currentMfdSeat = ReadLayoutString("MfdLastSeat");
        currentMfdSeatName = ReadLayoutString("MfdLastSeatName") ?? "";
        RestoreMfds();
        mfdSetup?.Close();
    }

    // Tracking shortcuts and LCD assignments use the same stable local profile ID.
    // SE2 keeps each screen's recovery state out of the portable profile.
    private void SaveRadarProfile()
    {
        if (mfd == null || !ReferenceEquals(profile,mfdProfile)) throw new IOException("Profile changed.");
        string id = mfd.Navigation.RadarProfile;
        if (ReadLayoutString("MfdRadarProfileId") == id) return;
        Profile.SaveField(Profile.Active,selectedProfilePath,"MfdRadarProfileId",JsonValue.Create(id)!);
        profile.Data["MfdRadarProfileId"] = id;
    }

    private bool ReadProfileFlag(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private static int StreamRate(Profile source, string key) =>
        source.Data[key] is JsonValue value && value.TryGetValue<int>(out int rate)
            ? MfdStreamRate.Clamp(rate) : MfdStreamRate.DefaultHz;

    private int ReadRate(string key, int fallback, int min, int max) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<int>(out int rate) ? Math.Clamp(rate, min, max) : fallback;

    private string? ReadLayoutString(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private void SwitchMfdSeat(string seat, string name, bool newlyOccupied)
    {
        if (mfd == null) return;
        if (currentMfdSeat == seat)
        {
            if (newlyOccupied && IsMfdSeatLocked(profile, seat)) RestoreMfds();
            return;
        }
        mfd.CaptureGeometry();
        CaptureMfdSettings();
        currentMfdSeat = seat;
        currentMfdSeatName = name;
        RestoreMfds();
        CaptureMfdSettings();
        mfdSetup?.Close();
    }

    private void RestoreMfds()
    {
        var settings = ReadMfdLayout(profile, currentMfdSeat);
        restoringMfds = true;
        try
        {
            if (mfd == null) return;
            string? grid = currentMfdSeat?.LastIndexOf('/') is > 0 and var separator ? currentMfdSeat[..separator] : null;
            if (grid != null) mfd.LandingGrid = grid;
            mfd.Restore(settings, grid);
        }
        finally { restoringMfds = false; }
    }

    private void CaptureMfdSettings()
    {
        if (mfd == null || restoringMfds) return;
        WriteMfdLayout(profile, currentMfdSeat, currentMfdSeatName, mfd.Settings);
        profile.Data["MfdRadarPalette"] = JsonSerializer.SerializeToNode(mfd.Palette);
        profile.Data["MfdRadarDiscoveryRate"] = mfd.RadarDiscoveryRate;
        profile.Data["MfdRadarTrackingRate"] = mfd.RadarTrackingRate;
        profile.Data["MfdTopoRadarRate"] = mfd.TopoRadarRate;
        profile.Data["MfdTopoViews"] = JsonSerializer.SerializeToNode(mfd.TopoViews);
        profile.Data["MfdSideTabWidths"] = JsonSerializer.SerializeToNode(mfd.SideTabWidths);
        profile.Data["MfdDefaultLandingRate"] = mfd.DefaultLandingRate;
        profile.Data["MfdDockingShipTransparency"] = mfd.DockingShipTransparency;
        profile.Data["MfdDockingViewRange"] = mfd.DockingViewRange;
        profile.Data["FpsRadarRange"] = mfd.FpsRadarRange;
        profile.Data["FpsRadarCamera"] = JsonSerializer.SerializeToNode(mfd.SavedFpsCamera);
        profile.Data["MfdDisableWhenUnseated"] = mfd.DisableWhenUnseated;
        profile.Data["MfdHiddenFlightGrids"] = JsonSerializer.SerializeToNode(mfd.HiddenFlightGrids);
        profile.Data["MfdAutopilotSpaceClearance"] = mfd.AutopilotSpaceClearance;
        profile.Data["MfdAutopilotSurfaceClearance"] = mfd.AutopilotSurfaceClearance;
        profile.Data["MfdAutopilotEscapeSeconds"] = mfd.AutopilotEscapeSeconds;
        profile.Data["MfdAutopilotMaxSpeed"] = mfd.AutopilotMaxSpeed;
        profile.Data["MfdAutopilotFaceTravel"] = mfd.AutopilotFaceTravel;
        profile.Data["MfdFlightAlerts"] = JsonSerializer.SerializeToNode(mfd.AlertsByGrid);
        profile.Data["MfdRadioFrequencies"] = JsonSerializer.SerializeToNode(mfd.Navigation.Frequencies);
        profile.Data["MfdGpsSectors"] = JsonSerializer.SerializeToNode(mfd.Navigation.GpsSectors);
        profile.Data["MfdGpsHomes"] = JsonSerializer.SerializeToNode(mfd.Navigation.GpsHomes);
        profile.Data["MfdLandingByGrid"] = JsonSerializer.SerializeToNode(mfd.LandingSettingsByGrid);
        profile.Data["GridManagementView"] = JsonSerializer.SerializeToNode(mfd.GridView);
        profile.Data["EnableBoostThrusters"] = mfd.BoostPreferences.Enabled;
        profile.Data.Remove("BoostSpaceBrake");
        mfdLayoutPending = true;
        if (mfdSaveTimer == null)
        {
            mfdSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            mfdSaveTimer.Tick += (_, _) => FlushMfdLayout();
        }
        mfdSaveTimer.Stop();
        mfdSaveTimer.Start();
    }

    private static MfdDisplaySettings[]? ReadMfdLayout(Profile source, string? seat)
    {
        var seatLayout = seat != null && source.Data["MfdSeatDisplays"] is JsonObject seats ? seats[seat] : null;
        try { return (seatLayout ?? source.Data["MfdDefaultDisplays"] ?? source.Data["MfdDisplays"])?.Deserialize<MfdDisplaySettings[]>(); }
        catch (JsonException) { return null; }
    }

    private static void WriteMfdLayout(Profile target, string? seat, string seatName, MfdDisplaySettings[] settings)
    {
        var layout = JsonSerializer.SerializeToNode(settings);
        if (seat == null)
        {
            target.Data["MfdDisplays"] = layout;
            return;
        }
        if (target.Data["MfdSeatDisplays"] is not JsonObject seats)
        {
            seats = new JsonObject();
            target.Data["MfdSeatDisplays"] = seats;
        }
        if (!IsMfdSeatLocked(target, seat)) seats[seat] = layout;
        target.Data["MfdLastSeat"] = seat;
        target.Data["MfdLastSeatName"] = seatName;
    }

    private static bool IsMfdSeatLocked(Profile target, string seat) =>
        target.Data["MfdLockedSeats"] is JsonObject locks &&
        locks[seat] is JsonValue value && value.TryGetValue<bool>(out bool locked) && locked;

    private static void CheckMfdSeatLayouts()
    {
        var source = Profile.Blank();
        WriteMfdLayout(source, null, "", [new() { Page = "Damage" }]);
        WriteMfdLayout(source, "world/7/0,0,0", "Pilot", [new() { Page = "Systems", Enabled = true }]);
        WriteMfdLayout(source, "world/7/0,0,1", "Gunner", [new() { Page = "Combat",
            RadarDetails = RadarContactKinds.Hostile, ExpandedRows = ["combat-row"] }]);
        source.Data["MfdLockedSeats"] = new JsonObject { ["world/7/0,0,1"] = true };
        WriteMfdLayout(source, "world/7/0,0,1", "Gunner", [new() { Page = "Radar", Enabled = true }]);
        if (ReadMfdLayout(source, "new")?.Single().Page != "Damage")
            throw new InvalidDataException("The legacy MFD layout did not restore.");
        source.Data["MfdDefaultDisplays"] = JsonSerializer.SerializeToNode(new MfdDisplaySettings[]
        {
            new() { Page = "Radar", Enabled = true, DockingCamera = new(.5, -.3, 2),
                Monitor = new("Second display", 80, 25), Maximized = true, Left = 2000, Top = 25 }
        });
        var path = Path.GetTempFileName();
        try
        {
            source.Save(path);
            var reopened = Profile.Open(path);
            var pilot = ReadMfdLayout(reopened, "world/7/0,0,0")?.Single();
            var gunner = ReadMfdLayout(reopened, "world/7/0,0,1")?.Single();
            var empty = ReadMfdLayout(reopened, "world/7/0,0,2")?.Single();
            if (pilot is not { Page: "Systems", Enabled: true } ||
                gunner is not { Page: "Combat", Enabled: false, RadarDetails: RadarContactKinds.Hostile } ||
                !gunner.ExpandedRows.Contains("combat-row") || empty is not { Page: "Radar", Enabled: true } ||
                empty.DockingCamera != new DockingCameraView(.5, -.3, 2) || pilot.DockingCamera != null ||
                empty.Monitor != new WindowDisplayLocation("Second display", 80, 25) || !empty.Maximized ||
                empty.Left != 2000 || empty.Top != 25 || pilot.Maximized ||
                (string?)reopened.Data["MfdLastSeat"] != "world/7/0,0,1")
                throw new InvalidDataException("Independent MFD layouts did not restore for each seat.");
            if (StreamRate(reopened, "MfdTopoRadarRate") != MfdStreamRate.DefaultHz)
                throw new InvalidDataException("Existing profile missing the Topo Radar default.");
            var placement = new ScanPlacement(125, 45, 720, 540, true, new("Second display", 125, 45));
            var views = new TopoViewSettings { InspectorPlacement = placement, InspectorStyle = 2 };
            var legacy = new MfdDisplaySettings { GroundRadarRangeMeters=3000, TopoSpaceCloseUp=true };
            if (views.RangeFor(legacy,true)!=100 || views.RangeFor(legacy,false)!=3000)
                throw new InvalidDataException("Could not read the previous Topo ranges.");
            views.SetRange(true,5000);
            views.SetRange(false,500);
            var first = new TopoOrbit(.6,-.24);
            var second = new TopoOrbit(-1.2,.3);
            views.Save("world/7", first, true);
            views.Save("world/8", views.ForGrid("world/8"), false);
            views.Save("world/7", second, true);
            source.Data["MfdTopoViews"] = JsonSerializer.SerializeToNode(views);
            source.Data["MfdSideTabWidths"] = JsonSerializer.SerializeToNode(new Dictionary<string, double>
                { ["world/7/1"] = 80, ["world/7/2"] = 85, ["world/8/1"] = 96 });
            source.Data["MfdHiddenFlightGrids"] = JsonSerializer.SerializeToNode(new[] { "world/7" });
            SaveLayout(source, path);
            var widths = Profile.Open(path).Data["MfdSideTabWidths"]?.Deserialize<Dictionary<string, double>>();
            if (widths == null || widths["world/7/1"] != 80 || widths["world/7/2"] != 85 ||
                widths["world/8/1"] != 96 || Profile.Blank().Data["MfdSideTabWidths"] != null)
                throw new InvalidDataException("Side button width did not stay with its profile, grid and display.");
            var hidden = Profile.Open(path).Data["MfdHiddenFlightGrids"]?.Deserialize<HashSet<string>>();
            if (hidden == null || !hidden.SetEquals(["world/7"]) || Profile.Blank().Data["MfdHiddenFlightGrids"] != null)
                throw new InvalidDataException("Flight display visibility did not stay with the profile and grid.");
            var angles = Profile.Open(path).Data["MfdTopoViews"]?.Deserialize<TopoViewSettings>();
            if (angles?.InspectorPlacement != placement || angles.InspectorStyle != 2 ||
                new TopoViewSettings() is not { InspectorPlacement:null, InspectorStyle:null })
                throw new InvalidDataException("Inspect Scan lost its profile-wide placement or style.");
            if (angles?.RangeFor(new MfdDisplaySettings(),true)!=5000 || angles.RangeFor(legacy,false)!=500 ||
                new TopoViewSettings().RangeFor(legacy,true)!=100)
                throw new InvalidDataException("The profile lost its independent space or gravity detection range.");
            if (angles?.ForGrid("world/7") != second || angles.ForGrid("world/8") != first ||
                angles.ForGrid("other/7") != second || new TopoViewSettings().ForGrid("world/7") != new TopoOrbit())
                throw new InvalidDataException("Topo Radar lost a grid orbit or leaked its default across profiles.");
            foreach (int rate in new[] { 5, 20, 27, 40, 59, MfdStreamRate.MaximumHz })
            {
                source.Data["MfdTopoRadarRate"] = rate;
                SaveLayout(source, path);
                if (StreamRate(Profile.Open(path), "MfdTopoRadarRate") != rate)
                    throw new InvalidDataException($"Topo Radar did not restore {rate} Hz.");
            }
        }
        finally { File.Delete(path); }
    }

    private void FlushMfdLayout()
    {
        mfdSaveTimer?.Stop();
        if (!mfdLayoutPending || !ReferenceEquals(profile, mfdProfile)) return;
        try
        {
            string? savedPath = selectedProfilePath;
            if (savedPath != null && !SamePath(savedPath, Profile.Active) && File.Exists(savedPath))
                SaveLayout(profile, savedPath);
            SaveLayout(profile, Profile.Active);
            mfdLayoutPending = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetStatus("Could not save the MFD layout. " + ex.Message);
        }

    }

    private static void SaveLayout(Profile source, string path)
    {
        string[] fields = [
            "MfdDisplays", "MfdDefaultDisplays", "MfdSeatDisplays", "MfdLastSeat", "MfdLastSeatName",
            "MfdRadarPalette", "MfdRadarDiscoveryRate", "MfdRadarTrackingRate", "MfdTopoRadarRate", "MfdTopoViews", "MfdSideTabWidths",
            "MfdDefaultLandingRate", "MfdDisableWhenUnseated", "MfdLockedSeats", "MfdHiddenFlightGrids",
            "MfdAutopilotSpaceClearance", "MfdAutopilotSurfaceClearance", "MfdAutopilotEscapeSeconds", "MfdAutopilotMaxSpeed",
            "MfdAutopilotFaceTravel",
            "MfdRadioFrequencies", "MfdGpsSectors", "MfdGpsHomes", "MfdLandingByGrid", "MfdFlightAlerts", "GridManagementView", "EnableBoostThrusters",
            "MfdDockingShipTransparency", "MfdDockingViewRange", "FpsRadarRange", "FpsRadarCamera"
        ];
        var saved = File.Exists(path) ? Profile.Open(path) : Profile.Empty();
        foreach (string field in fields) saved.Data[field] = source.Data[field]?.DeepClone();
        saved.Save(path);
    }

    private void MfdCommand(int index, string action)
    {
        if (action is MfdBinding.CancelFlight or MfdBinding.StopFlight)
        {
            if (mfd != null) SetStatus(mfd.InterruptFlight(action == MfdBinding.StopFlight));
        }
        else if (action == MfdBinding.ToggleFps) mfd?.ToggleFpsMfd(this);
        else if (action == MfdBinding.ToggleFlight) mfd?.ToggleFlightSet();
        else mfd?.Command(index, action);
    }

    private void MfdClick(object sender, RoutedEventArgs e) => ShowMfdSetup(MfdSetupWindow.Home);

    internal void CheckMfdSetupLayout(Action<Window, string> render)
    {
        ShowMfdSetup(MfdSetupWindow.Home);
        var setup = mfdSetup ?? throw new InvalidOperationException("Missing MFD setup.");
        try
        {
            setup.CheckNavigation(render);
            mfd!.PageOptions["Ground Radar"].Open();
            if (mfdSetup != setup) throw new InvalidOperationException("Duplicate setup window.");
        }
        finally { setup.Close(); }
    }

    private void ShowMfdSetup(string page)
    {
        SynchronizeMfdProfile();
        if (mfdSetup != null)
        {
            if (mfdSetup.WindowState == WindowState.Minimized) mfdSetup.WindowState = WindowState.Normal;
            mfdSetup.Navigate(page);
            mfdSetup.Activate();
            return;
        }
        var coordinator = mfd!;
        var setup = new MfdSetupWindow(this, currentMfdSeatName);
        mfdSetup = setup;
        var layout = new StackPanel { Margin = new Thickness(22, 6, 22, 16) };
        void ShortcutsChanged()
        {
            Change("MFD shortcuts updated.");
            setup.MarkBindingsChanged();
        }
        FrameworkElement WithShortcuts(string pageKey, FrameworkElement page)
        {
            if (page is not ScrollViewer { Content: StackPanel panel }) return page;
            int selected = Array.FindIndex(coordinator.Settings, item => item.Page == pageKey);
            var shortcuts = new MfdBindingsPage(profile, ReadMfdControllerButtons, ShortcutsChanged,
                context: pageKey, initialDisplay: Math.Max(0, selected));
            if (pageKey == MfdSetupWindow.Home) panel.Children.Add(shortcuts);
            else panel.Children.Insert(1, shortcuts);
            return page;
        }
        setup.AddPage(MfdSetupWindow.Home, MfdSetupWindow.Home,
            _ => WithShortcuts(MfdSetupWindow.Home, MfdSetupWindow.Scroll(layout)));
        setup.AddPage(MfdSetupWindow.Bindings, MfdSetupWindow.Bindings, done =>
            new MfdBindingsPage(profile, ReadMfdControllerButtons, ShortcutsChanged, done));
        foreach (var (key, option) in coordinator.PageOptions)
            setup.AddPage(key, option.Title, done => WithShortcuts(key, option.Build(done)));
        void Section(string title) => layout.Children.Add(new TextBlock
        {
            Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6)
        });
        Section("Displays");
        var toggleAll = new Button
        {
            MinWidth = 145, Margin = new Thickness(0, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Hide every open MFD, or show all four when none are open."
        };
        toggleAll.Click += (_, _) => coordinator.ToggleAll();
        layout.Children.Add(toggleAll);
        var disableWhenUnseated = new CheckBox
        {
            Content = "Disable MFDs when not in a seat",
            Foreground = Brushes.White,
            IsChecked = coordinator.DisableWhenUnseated,
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Hide desktop MFDs while you are out of a seat and restore the saved layout when you sit down."
        };
        disableWhenUnseated.Click += (_, _) => coordinator.ConfigureSeatVisibility(disableWhenUnseated.IsChecked == true);
        var seatControls = new StackPanel();
        if (currentMfdSeat is { } seat)
        {
            var seatLock = new CheckBox
            {
                Content = "Lock Saved Layout for This Seat", Foreground = Brushes.White,
                IsChecked = IsMfdSeatLocked(profile, seat), Margin = new Thickness(0, 3, 0, 8),
                ToolTip = "Keep this saved MFD layout. Temporary display changes are discarded when you return to this seat."
            };
            seatLock.Click += (_, _) =>
            {
                if (profile.Data["MfdLockedSeats"] is not JsonObject locks)
                    profile.Data["MfdLockedSeats"] = locks = new JsonObject();
                if (seatLock.IsChecked == true)
                {
                    coordinator.CaptureGeometry();
                    CaptureMfdSettings();
                    locks[seat] = true;
                }
                else
                {
                    locks.Remove(seat);
                    RestoreMfds();
                }
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            seatControls.Children.Add(seatLock);
        }
        seatControls.Children.Add(disableWhenUnseated);
        var bezelStyles = new (MfdBezelStyle Style, string Name)[]
        {
            (MfdBezelStyle.FlightDeck, "Flight Deck"),
            (MfdBezelStyle.Industrial, "Industrial"),
            (MfdBezelStyle.Avionics, "Avionics"),
            (MfdBezelStyle.Explorer, "Explorer"),
            (MfdBezelStyle.RetroTerminal, "Retro Terminal")
        };
        var positions = new (MfdPageButtonPosition Position, string Name)[]
        {
            (MfdPageButtonPosition.Top, "Top"),
            (MfdPageButtonPosition.Bottom, "Bottom"),
            (MfdPageButtonPosition.Left, "Left"),
            (MfdPageButtonPosition.Right, "Right"),
            (MfdPageButtonPosition.BothSides, "Both sides")
        };
        var checks = new (CheckBox Show, CheckBox Top, CheckBox Bezel, ComboBox Style, ComboBox PageButtons)[4];
        bool refreshing = false;
        for (int i = 0; i < checks.Length; i++)
        {
            int index = i;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5) };
            var show = new CheckBox { Content = $"Show MFD {i + 1}", Foreground = Brushes.White, MinWidth = 133, VerticalAlignment = VerticalAlignment.Center };
            var top = new CheckBox { Content = "Always on top", Foreground = Brushes.White, MinWidth = 130, VerticalAlignment = VerticalAlignment.Center };
            var opacity = new Slider { Minimum = 0.35, Maximum = 1, Width = 115, Value = coordinator.Settings[i].Opacity,
                ToolTip = "Window opacity", VerticalAlignment = VerticalAlignment.Center };
            show.Click += (_, _) => coordinator.Show(index, show.IsChecked == true);
            top.Click += (_, _) => coordinator.Topmost(index, top.IsChecked == true);
            opacity.ValueChanged += (_, _) => coordinator.Opacity(index, opacity.Value);
            var bezel = new CheckBox { Content = "Cockpit bezel", Foreground = Brushes.White,
                Margin = new Thickness(16, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Uncheck for No Boundary, the original Flight MFD outline." };
            var style = new ComboBox { Width = 116, ToolTip = $"MFD {i + 1} bezel style" };
            foreach (var option in bezelStyles) style.Items.Add(option.Name);
            void ApplyBezel()
            {
                if (refreshing || style.SelectedIndex < 0) return;
                coordinator.SetBezel(index, bezel.IsChecked == true, bezelStyles[style.SelectedIndex].Style);
            }
            bezel.Click += (_, _) => ApplyBezel();
            style.SelectionChanged += (_, _) => ApplyBezel();
            var pageButtons = new ComboBox { Width = 97, ToolTip = $"MFD {i + 1} page button placement" };
            foreach (var option in positions) pageButtons.Items.Add(option.Name);
            pageButtons.SelectionChanged += (_, _) =>
            {
                if (!refreshing && pageButtons.SelectedIndex >= 0)
                    coordinator.SetPageButtonPosition(index, positions[pageButtons.SelectedIndex].Position);
            };
            checks[i] = (show, top, bezel, style, pageButtons);
            row.Children.Add(show);
            row.Children.Add(top);
            row.Children.Add(new TextBlock { Text = "Opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(opacity);
            row.Children.Add(bezel);
            row.Children.Add(style);
            row.Children.Add(new TextBlock { Text = "Page buttons", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
            row.Children.Add(pageButtons);
            layout.Children.Add(row);
        }
        void RefreshChecks()
        {
            refreshing = true;
            toggleAll.Content = coordinator.FlightSetHidden ? "Restore Flight MFDs" :
                coordinator.AnyVisible ? "Hide All MFDs" : "Show All MFDs";
            toggleAll.ToolTip = coordinator.FlightSetHidden ? "Restore the displays selected for this seat." :
                "Hide every open MFD, or show all four when none are open.";
            for (int i = 0; i < checks.Length; i++)
            {
                checks[i].Show.IsChecked = coordinator.Settings[i].Enabled;
                checks[i].Show.IsEnabled = !coordinator.FlightSetHidden;
                checks[i].Top.IsChecked = coordinator.Settings[i].AlwaysOnTop;
                var bezel = coordinator.Settings[i];
                checks[i].Bezel.IsChecked = bezel.ShowBezel;
                checks[i].Style.SelectedIndex = Math.Max(0, Array.FindIndex(bezelStyles, option => option.Style == bezel.BezelStyle));
                checks[i].Style.IsEnabled = bezel.ShowBezel;
                checks[i].PageButtons.SelectedIndex = Math.Max(0, Array.FindIndex(positions, option => option.Position == bezel.PageButtonPosition));
            }
            refreshing = false;
        }
        RefreshChecks();
        coordinator.Changed += RefreshChecks;
        setup.Closed += (_, _) =>
        {
            coordinator.Changed -= RefreshChecks;
            mfdSetup = null;
        };
        Section("On-Foot Display");
        var fps = new Button { Content = "Open FPS MFD", HorizontalAlignment = HorizontalAlignment.Left };
        fps.Click += (_, _) => coordinator.ShowFpsMfd(this);
        layout.Children.Add(fps);
        Section("Seat Layouts");
        layout.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(currentMfdSeatName)
                ? "No named seat selected. New seats inherit the profile default."
                : $"Layout for {currentMfdSeatName}. New seats inherit the profile default.",
            TextWrapping = TextWrapping.Wrap
        });
        layout.Children.Add(seatControls);
        var saveDefault = new Button
        {
            Content = "Save Current Layout as New Seat Default",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            ToolTip = "New seats in this profile start with the current display layout. Saved seat layouts take priority."
        };
        var defaultStatus = new TextBlock { Foreground = Brushes.White, Margin = new Thickness(0, 5, 0, 0) };
        saveDefault.Click += (_, _) =>
        {
            coordinator.CaptureGeometry();
            profile.Data["MfdDefaultDisplays"] = JsonSerializer.SerializeToNode(coordinator.Settings);
            CaptureMfdSettings();
            FlushMfdLayout();
            defaultStatus.Text = mfdLayoutPending ? "Could not save the default layout." : "Default layout saved for new seats.";
        };
        layout.Children.Add(saveDefault);
        layout.Children.Add(defaultStatus);
        if (Environment.GetCommandLineArgs().Contains("--check"))
        {
            setup.ShowActivated = false;
            setup.WindowStartupLocation = WindowStartupLocation.Manual;
            setup.Left = -3000;
            setup.Top = 30;
        }
        else TrackWorkspaceWindow(MfdSetupPlacement, setup);
        setup.Navigate(page);
        setup.Show();
    }

    private FrameworkElement TopoRadarOptions(MfdCoordinator coordinator, Action finish)
    {
        var panel = MfdSetupWindow.Options("Topo Radar Options");
        var rateRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var rate = new ComboBox
        {
            Width = 78, ItemsSource = Enumerable.Range(MfdStreamRate.MinimumHz,
                MfdStreamRate.MaximumHz - MfdStreamRate.MinimumHz + 1),
            SelectedItem = MfdStreamRate.Clamp(coordinator.TopoRadarRate)
        };
        DockPanel.SetDock(rate, Dock.Right);
        rateRow.Children.Add(rate);
        rateRow.Children.Add(new Label
        {
            Content = "Stream rate (Hz)", Target = rate, Foreground = Brushes.White,
            Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(rateRow);
        panel.Children.Add(new TextBlock
        {
            Text = $"Topo Radar and Docking View share this rate for the active profile. Choose {MfdStreamRate.MinimumHz}–{MfdStreamRate.MaximumHz} Hz (default {MfdStreamRate.DefaultHz} Hz).",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16)
        });
        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, Value = coordinator.DockingShipTransparency, IsSnapToTickEnabled = true, TickFrequency = 1,
            Margin = new Thickness(0, 6, 0, 8)
        };
        var label = new Label { Target = slider, Foreground = Brushes.White, Padding = new Thickness(0) };
        void Preview()
        {
            int percent = (int)slider.Value;
            label.Content = $"Docking View ship transparency · {percent}%";
            if (panel.IsVisible) coordinator.PreviewDockingShipTransparency(percent);
        }
        slider.ValueChanged += (_, _) => Preview();
        panel.IsVisibleChanged += (_, _) =>
        {
            if (panel.IsVisible) Preview();
            else coordinator.PreviewDockingShipTransparency(coordinator.DockingShipTransparency);
        };
        Preview();
        panel.Children.Add(label);
        panel.Children.Add(slider);
        panel.Children.Add(new TextBlock
        {
            Text = "Increase transparency to see terrain and station geometry through your ship. Docking connector markers stay visible.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
        });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var reset = new Button { Content = "Reset to Default", Margin = new Thickness(0, 0, 8, 0) };
        reset.Click += (_, _) =>
        {
            rate.SelectedItem = MfdStreamRate.DefaultHz;
            slider.Value = GroundRadarView.DefaultShipTransparency;
        };
        var apply = new Button { Content = "Apply", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        bool ApplyOptions()
        {
            coordinator.TopoRadarRate = (int)rate.SelectedItem;
            coordinator.SetDockingShipTransparency((int)slider.Value);
            coordinator.MotionSettingsChanged();
            FlushMfdLayout();
            RefreshDashboard();
            return true;
        }
        apply.Click += (_, _) => { if (ApplyOptions()) finish(); };
        actions.Children.Add(reset);
        actions.Children.Add(apply);
        actions.Children.Add(MfdSetupWindow.Cancel(finish));
        panel.Children.Add(actions);
        return MfdSetupWindow.Scroll(panel, ApplyOptions);
    }
}
