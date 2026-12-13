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
    private Window? mfdSetup;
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
            mfd = new MfdCoordinator();
            mfd.Changed += CaptureMfdSettings;
            mfd.BoostPreferencesChanged += () =>
            {
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            if (!Environment.GetCommandLineArgs().Contains("--check")) mfd.SeatDetected += SwitchMfdSeat;
            Closed += (_, _) => mfd.Dispose();
        }
        mfdProfile = profile;
        mfdLayoutPending = false;
        GridManagementView? gridView = null;
        try { gridView = profile.Data["GridManagementView"]?.Deserialize<GridManagementView>(); }
        catch (JsonException) { }
        mfd.RestoreGridView(gridView);
        Dictionary<string,string>? colors = null;
        try { colors = profile.Data["MfdRadarPalette"]?.Deserialize<Dictionary<string,string>>(); }
        catch (JsonException) { }
        mfd.SetPalette(colors, save: false);
        mfd.RadarDiscoveryRate = ReadRate("MfdRadarDiscoveryRate", 3, 1, 5);
        mfd.RadarTrackingRate = ReadRate("MfdRadarTrackingRate", 15, 4, 20);
        Dictionary<string, HashSet<string>>? frequencies = null;
        try { frequencies = profile.Data["MfdRadioFrequencies"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.Frequencies = frequencies ?? new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>>? gpsSectors = null;
        try { gpsSectors = profile.Data["MfdGpsSectors"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.GpsSectors = gpsSectors ?? new(StringComparer.Ordinal);
        try { mfd.LandingSettingsByGrid = profile.Data["MfdLandingByGrid"]?.Deserialize<Dictionary<string, LandingSettings>>() ?? new(StringComparer.Ordinal); }
        catch (JsonException) { mfd.LandingSettingsByGrid = new(StringComparer.Ordinal); }
        mfd.LandingGrid = null;
        mfd.BoostPreferences.Enabled = ReadProfileFlag("EnableBoostThrusters");
        currentMfdSeat = ReadLayoutString("MfdLastSeat");
        currentMfdSeatName = ReadLayoutString("MfdLastSeatName") ?? "";
        RestoreMfds();
        mfdSetup?.Close();
    }

    private bool ReadProfileFlag(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private int ReadRate(string key, int fallback, int min, int max) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<int>(out int rate) ? Math.Clamp(rate, min, max) : fallback;

    private string? ReadLayoutString(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private void SwitchMfdSeat(string seat, string name)
    {
        if (currentMfdSeat == seat || mfd == null) return;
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
            if (currentMfdSeat?.LastIndexOf('/') is > 0 and var separator)
                mfd.LandingGrid = currentMfdSeat[..separator];
            mfd.Restore(settings);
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
        profile.Data["MfdRadioFrequencies"] = JsonSerializer.SerializeToNode(mfd.Navigation.Frequencies);
        profile.Data["MfdGpsSectors"] = JsonSerializer.SerializeToNode(mfd.Navigation.GpsSectors);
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
        try { return (seatLayout ?? source.Data["MfdDisplays"])?.Deserialize<MfdDisplaySettings[]>(); }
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
        seats[seat] = layout;
        target.Data["MfdLastSeat"] = seat;
        target.Data["MfdLastSeatName"] = seatName;
    }

    private static void CheckMfdSeatLayouts()
    {
        var source = Profile.Blank();
        WriteMfdLayout(source, null, "", [new() { Page = "Damage" }]);
        WriteMfdLayout(source, "world/7/0,0,0", "Pilot", [new() { Page = "Systems", Enabled = true }]);
        WriteMfdLayout(source, "world/7/0,0,1", "Gunner", [new() { Page = "Combat",
            RadarDetails = RadarContactKinds.Hostile, ExpandedRows = ["combat-row"] }]);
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
                !gunner.ExpandedRows.Contains("combat-row") || empty?.Page != "Damage" ||
                (string?)reopened.Data["MfdLastSeat"] != "world/7/0,0,1")
                throw new InvalidDataException("Independent MFD layouts did not restore for each seat.");
        }
        finally { File.Delete(path); }
    }

    private void FlushMfdLayout()
    {
        mfdSaveTimer?.Stop();
        if (!mfdLayoutPending || !ReferenceEquals(profile, mfdProfile)) return;
        string[] fields = ["MfdDisplays", "MfdSeatDisplays", "MfdLastSeat", "MfdLastSeatName", "MfdRadarPalette", "MfdRadarDiscoveryRate", "MfdRadarTrackingRate", "MfdRadioFrequencies", "MfdGpsSectors", "MfdLandingByGrid", "GridManagementView", "EnableBoostThrusters"];
        try
        {
            string? savedPath = selectedProfilePath;
            if (savedPath != null && !SamePath(savedPath, Profile.Active) && File.Exists(savedPath))
                SaveLayout(savedPath);
            SaveLayout(Profile.Active);
            mfdLayoutPending = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetStatus("Could not save the MFD layout. " + ex.Message);
        }

        void SaveLayout(string path)
        {
            var saved = File.Exists(path) ? Profile.Open(path) : Profile.Empty();
            foreach (string field in fields) saved.Data[field] = profile.Data[field]?.DeepClone();
            saved.Save(path);
        }
    }

    private void MfdCommand(int index, string action) => mfd?.Command(index, action);

    private void MfdClick(object sender, RoutedEventArgs e)
    {
        SynchronizeMfdProfile();
        if (mfdSetup != null)
        {
            mfdSetup.Activate();
            return;
        }
        var coordinator = mfd!;
        var setup = new Window
        {
            Title = string.IsNullOrEmpty(currentMfdSeatName) ? "Flight MFD Setup" : $"Flight MFD Setup · {currentMfdSeatName}", Owner = this, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, FontSize = FontSize, Background = Background, Foreground = Foreground
        };
        mfdSetup = setup;
        var layout = new StackPanel { Margin = new Thickness(22) };
        setup.Content = layout;
        layout.Children.Add(new TextBlock { Text = "Flight MFDs", FontSize = 23, Margin = new Thickness(0, 0, 0, 12) });
        var toggleAll = new Button
        {
            MinWidth = 145, Margin = new Thickness(0, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Hide every open MFD, or show all four when none are open."
        };
        toggleAll.Click += (_, _) => coordinator.ToggleAll();
        layout.Children.Add(toggleAll);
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
            toggleAll.Content = coordinator.AnyVisible ? "Hide All MFDs" : "Show All MFDs";
            for (int i = 0; i < checks.Length; i++)
            {
                checks[i].Show.IsChecked = coordinator.Settings[i].Enabled;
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
        var optionsRow = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        var bindings = new Button { Content = "MFD Bindings", Margin = new Thickness(0, 0, 8, 0) };
        bindings.Click += (_, _) => OpenMfdBindings(setup);
        optionsRow.Children.Add(bindings);
        var colors = new Button { Content = "Radar Options", Margin = new Thickness(0, 0, 8, 0) };
        colors.Click += (_, _) => EditRadarColors(setup, coordinator);
        optionsRow.Children.Add(colors);
        var landingColors = new Button { Content = "Landing Assist MFD Options" };
        landingColors.Click += (_, _) => EditLandingColors(setup, coordinator);
        optionsRow.Children.Add(landingColors);
        layout.Children.Add(optionsRow);
        TrackWorkspaceWindow(MfdSetupPlacement, setup);
        setup.Show();
    }
}
