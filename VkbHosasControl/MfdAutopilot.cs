using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed record FlightAlerts(string? Arrival = null, string? Interrupted = null, string? Attack = null,
    string? Hostile = null);

internal static class FlightLink
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");

    internal static JsonElement? Read(int? process, string world, bool forCancellation = false)
    {
        if (process is not > 0 || world.Length == 0) return null;
        try
        {
            var path = Path.Combine(Folder, "autopilot-status.json");
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            if (age < TimeSpan.Zero || age.TotalMinutes > 5) return null;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var data = document.RootElement;
            if (MfdDisplayWindow.Number(data, "ProcessId") != process ||
                !MfdDisplayWindow.String(data,"SeatId").StartsWith(world + "/", StringComparison.Ordinal) ||
                (!forCancellation && MfdDisplayWindow.Bool(data,"Active") == true && age.TotalSeconds > 4)) return null;
            return data.Clone();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static string Send(string action, string seat, int process, double x = 0, double y = 0, double z = 0,
        bool walk = false, FlightAlerts? alerts = null, Guid? commandId = null, bool home = false)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, "autopilot-command.json");
            var pending = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(new
            {
                Id = commandId ?? Guid.NewGuid(), Home = home, Action = action, SeatId = seat, ProcessId = process, IssuedUtc = DateTimeOffset.UtcNow,
                X = x, Y = y, Z = z, Walk = walk, Arrival = alerts?.Arrival,
                Interrupted = alerts?.Interrupted, Attack = alerts?.Attack, Hostile = alerts?.Hostile
            }));
            File.Move(pending, path, overwrite: true);
            return "Command sent to SE2";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return "Could not send command to SE2"; }
    }
}

internal sealed partial class MfdDisplayWindow
{
    private Button? setFlightHome, flyHome;
    private TextBlock? homeStatus;
    private string flightWorld = "";
    private sealed record FlightSpeaker(string? Id, string Name);
    private ScrollViewer? flightPanel;
    private StackPanel? soundPanel, navigationPanel;
    private Button? showAlerts;
    private ComboBox? flightTargets;
    private readonly ComboBox[] alerts = new ComboBox[4];
    private CheckBox? walk;
    private TextBlock? flightStatus, flightEta, forecast, speakerHint;
    private Button? flightStart, flightEscape, flightStop, flightCancel, checkFlight, refreshSounds;
    private string? flightSeat, flightGpsKey, alertKey;
    private string alertGrid = "";
    private bool loadingAlerts;
    private long nextFlightRead;
    internal Func<int>? AutopilotSpeedPreference { get; init; }
    internal Func<int?>? FlightProcess { get; init; }
    internal Func<string, FlightAlerts>? FlightAlertsFor { get; init; }
    internal Action<string, FlightAlerts>? SaveFlightAlerts { get; init; }

    private void CreateFlightPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(10) };
        flightPanel = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var header = new DockPanel();
        showAlerts = NavigationButton("Crew alerts", ToggleCrewAlerts);
        DockPanel.SetDock(showAlerts, Dock.Right);
        header.Children.Add(showAlerts);
        header.Children.Add(new TextBlock { Text = "Autopilot", Foreground = Accent, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(header);
        panel.Children.Add(navigationPanel = new StackPanel());
        flightTargets = new ComboBox { DisplayMemberPath = nameof(GpsDestination.Name), Margin = new Thickness(0,6,0,6) };
        flightTargets.SelectionChanged += (_, _) =>
        {
            nextFlightRead = 0;
            if (flightProblem != null) FlightProblem(null);
        };
        navigationPanel.Children.Add(new TextBlock { Text = "GPS destination", Foreground = Muted });
        var pickerRow = new DockPanel();
        setFlightHome = NavigationButton("Set as Home", () =>
        {
            if (flightTargets.SelectedItem is GpsDestination selected) UpdateHome(flightWorld, selected.Id);
        });
        setFlightHome.Margin = new Thickness(6,4,0,4);
        DockPanel.SetDock(setFlightHome, Dock.Right);
        pickerRow.Children.Add(setFlightHome);
        pickerRow.Children.Add(flightTargets);
        navigationPanel.Children.Add(pickerRow);
        var homeRow = new DockPanel();
        flyHome = NavigationButton("Take Me Home", FlyHome);
        ToolTipService.SetShowOnDisabled(flyHome, true);
        homeRow.Children.Add(flyHome);
        homeRow.Children.Add(homeStatus = new TextBlock { Foreground = Accent, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,0,2) });
        var actions = new WrapPanel();
        actions.Children.Add(checkFlight = NavigationButton("Check route", () => SendFlight("Check")));
        actions.Children.Add(flightStart = NavigationButton("Start GPS Flight", () => SendFlight("Start")));
        navigationPanel.Children.Add(actions);
        navigationPanel.Children.Add(homeRow);
        navigationPanel.Children.Add(flightProblem = new TextBlock { TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 91, 91)), Visibility = Visibility.Collapsed, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0,2,0,3) });
        var escape = new DockPanel();
        escape.Children.Add(flightEscape = NavigationButton("Escape Gravity", () => SendFlight("Escape")));
        escape.Children.Add(new TextBlock { Text = "Climb out of gravity without a GPS destination.",
            Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4,0,0,0) });
        navigationPanel.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0,1,0,1),
            Margin = new Thickness(0,5,0,4), Padding = new Thickness(0,4,0,4), Child = escape });
        var stop = new WrapPanel();
        stop.Children.Add(flightStop = NavigationButton("STOP FLIGHT", () => SendFlight("Stop")));
        stop.Children.Add(flightCancel = NavigationButton("Cancel Autopilot", () => SendFlight("Cancel")));
        navigationPanel.Children.Insert(0, stop);
        navigationPanel.Children.Add(walk = new CheckBox { Content = "Continue while I walk aboard", Foreground = Ink,
            Margin = new Thickness(0,5,0,2), ToolTip = "Single Player only. Keep dampeners on and stay within 2.5 m of a ship block." });
        panel.Children.Add(flightStatus = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,0) });
        panel.Children.Add(flightEta = new TextBlock { Foreground = Accent, Margin = new Thickness(0,2,0,2) });
        panel.Children.Add(forecast = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap });
        soundPanel = new StackPanel { Visibility = Visibility.Collapsed };
        soundPanel.Children.Add(refreshSounds = NavigationButton("Find sound blocks", () => SendFlight("Sounds")));
        soundPanel.Children.Add(speakerHint = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0,4,0,4) });
        string[] captions = ["Arrival", "Flight interrupted", "Under attack", "Enemy detected"];
        for (int i = 0; i < alerts.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0,2,0,2) };
            row.Children.Add(new TextBlock { Text = captions[i], Foreground = Ink, Width = 118, VerticalAlignment = VerticalAlignment.Center });
            var picker = alerts[i] = new ComboBox { DisplayMemberPath = "Name", SelectedValuePath = "Id" };
            picker.SelectionChanged += (_, _) =>
            {
                if (loadingAlerts || alertGrid.Length == 0) return;
                SaveFlightAlerts?.Invoke(alertGrid, new(alerts[0].SelectedValue as string, alerts[1].SelectedValue as string,
                    alerts[2].SelectedValue as string, alerts[3].SelectedValue as string));
                nextFlightRead = 0;
            };
            row.Children.Add(picker);
            soundPanel.Children.Add(row);
        }
        panel.Children.Add(soundPanel);
    }

    private void ToggleCrewAlerts()
    {
        bool open = soundPanel!.Visibility != Visibility.Visible;
        soundPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        navigationPanel!.Visibility = flightEta!.Visibility = forecast!.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        showAlerts!.Content = open ? "Back to flight" : "Crew alerts";
        flightPanel!.ScrollToTop();
    }

    private const string HomeHint = "Designate a GPS location as your Home to use this feature.";
    internal static string HomeTooltip(GpsDestination? home) => home == null
        ? "Use this GPS location for Take Me Home." : "Applying this will remove your previous Home location.";

    internal static GpsDestination? Destination(JsonElement point) =>
        String(point, "Id") is { Length: > 0 } id &&
        OptionalNumber(point, "X") is double x && OptionalNumber(point, "Y") is double y &&
        OptionalNumber(point, "Z") is double z && double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z)
            ? new(id, String(point, "Name"), x, y, z) : null;

    private static GpsDestination? ActiveHome(JsonElement? gps, GpsDestination? saved)
    {
        if (saved == null) return null;
        var points = Items(Member(gps, "Points")).ToArray();
        var target = saved.Resolve(points.Select(Destination).OfType<GpsDestination>());
        return target != null && points.Any(p => String(p,"Id") == target.Id && Bool(p,"Visible") == true)
            ? target : null;
    }

    private void UpdateHome(string world, string id, bool clear = false)
    {
        if (!ApplyHome(navigation,frame,IsNavigationFrameFresh,world,id,clear)) return;
        changed();
        nextFlightRead = 0;
        DrawPage();
    }

    internal static bool ApplyHome(MfdNavigation? navigation, JsonElement? frame, bool fresh,
        string world, string id, bool clear)
    {
        var gps = Member(frame, "Gps");
        if (navigation == null || !fresh || world.Length == 0 ||
            String(gps, "WorldId") != world || navigation.Status(gps).Busy) return false;
        var points = Items(Member(gps, "Points")).ToArray();
        if (clear)
        {
            if (navigation.GpsHomes.GetValueOrDefault(world)?.Resolve(points.Select(Destination).OfType<GpsDestination>())?.Id != id) return false;
            navigation.GpsHomes.Remove(world);
        }
        else
        {
            var target = points.Where(p => String(p, "Id") == id && Bool(p, "Visible") == true)
                .Select(Destination).FirstOrDefault();
            if (target == null) return false;
            navigation.GpsHomes[world] = target;
        }
        return true;
    }

    private sealed record RevealRequest(string Id, string Seat, string Profile, string World, int Process,
        GpsDestination Target, long Expires);
    private RevealRequest? homeReveal;
    private Guid? departureId;
    private long departureDeadline;
    private TextBlock? flightProblem;

    private void FlightProblem(string? reason)
    {
        flightProblem!.Text = reason == null ? "" : "FLIGHT NOT POSSIBLE\n" + reason;
        flightProblem.Visibility = reason == null ? Visibility.Collapsed : Visibility.Visible;
        if (reason != null) flightPanel!.ScrollToTop();
    }

    private void FlyHome()
    {
        var gps = Member(frame, "Gps");
        if (navigation == null || homeReveal != null || departureId != null) return;
        if (!IsNavigationFrameFresh || String(gps, "WorldId") != flightWorld ||
            navigation.Status(gps).Busy || FlightProcess?.Invoke() is not int pid ||
            Bool(frame, "SeatOccupied") != true || String(frame,"SeatId") != flightSeat || string.IsNullOrEmpty(flightSeat))
        {
            FlightProblem("Wait for live GPS and cockpit data.");
            return;
        }
        FlightProblem(null);
        var saved = navigation.GpsHomes.GetValueOrDefault(flightWorld);
        var home = saved?.Resolve(Items(Member(gps, "Points")).Select(Destination).OfType<GpsDestination>());
        if (home == null) { FlightProblem("Home is missing or has moved. Set Home again in GPS."); return; }
        if (ActiveHome(gps,saved) != null) { StartHome(home); return; }
        string action = Bool(frame,"MultiplayerPlaytest") == true ? "ShowHome" : "SetVisible";
        if (!navigation.Send(gps, action, home.Id, visible:true) || navigation.PendingGpsId is not { } id)
        {
            FlightProblem("Could not ask SE2 to show the Home marker.");
            return;
        }
        homeReveal = new(id,flightSeat,navigation.RadarProfile,flightWorld,pid,home,Environment.TickCount64 + 7000);
        nextFlightRead = 0;
        DrawPage();
    }

    private void StartHome(GpsDestination target)
    {
        if (!flightTargets!.Items.Contains(target)) { FlightProblem("Home is not visible in SE2."); return; }
        flightTargets.SelectedItem = target;
        SendFlight("Start", home:true);
    }

    private void ContinueHome(JsonElement? gps, bool occupied, bool active, int? pid, long now)
    {
        if (homeReveal is not { } request || navigation == null) return;
        var saved = navigation.GpsHomes.GetValueOrDefault(flightWorld);
        var status = navigation.Status(gps);
        if (!IsNavigationFrameFresh || !occupied || active || request.Seat != flightSeat ||
            request.Process != pid || request.Profile != navigation.RadarProfile ||
            request.World != flightWorld || now >= request.Expires ||
            saved?.Resolve(Items(Member(gps,"Points")).Select(Destination).OfType<GpsDestination>()) != request.Target)
        {
            homeReveal = null;
            FlightProblem("The cockpit or Home changed, or SE2 did not confirm in time. Check GPS and try again.");
            return;
        }
        if (status.Busy && request.Id == navigation.PendingGpsId) return;
        homeReveal = null;
        if (String(gps,"LastCommandId") != request.Id || String(gps,"LastCommandError").Length > 0 ||
            ActiveHome(gps,saved) != request.Target)
        {
            FlightProblem(String(gps,"LastCommandError") is { Length: > 0 } error ? error : "SE2 could not show Home.");
            return;
        }
        StartHome(request.Target);
    }

    private void ReadDeparture(JsonElement? report, long now)
    {
        if (departureId is not { } expected) return;
        if (Guid.TryParse(String(report, "Command"), out var id) && id == expected)
        {
            departureId = null;
            if (String(report, "Failure") is { Length: > 0 } error) FlightProblem(error);
            else if (Bool(report,"Active") == false && String(report,"Status") is { Length: > 0 } reason &&
                !reason.Contains("Stopped") && !reason.Contains("Cancelled")) FlightProblem(reason);
        }
        else if (now >= departureDeadline)
        {
            departureId = null;
            FlightProblem("SE2 did not confirm departure. Check flight status before trying again.");
        }
    }

    private void DrawAutopilot(JsonElement snapshot)
    {
        lastPageKey = "Autopilot";
        string seat = Bool(snapshot, "SeatOccupied") == false ? "" : String(snapshot, "SeatId");
        if (flightPanel == null) CreateFlightPanel();
        if (!ReferenceEquals(pageContent.Content, flightPanel)) pageContent.Content = flightPanel;
        if (seat.Length > 0 && flightSeat != seat)
        {
            flightSeat = seat;
            departureId = null;
            FlightProblem(null);
            flightGpsKey = alertKey = null;
            walk!.IsChecked = false;
            nextFlightRead = 0;
        }
        var gps = Member(snapshot, "Gps");
        string world = String(gps, "WorldId");
        var targets = Items(Member(gps, "Points")).Where(p => Bool(p, "Visible") == true)
            .Select(Destination).OfType<GpsDestination>().OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        // Ignore moving ship-relative offsets while the pilot is using the list.
        if (world != flightWorld || flightGpsKey == null || !flightTargets!.Items.Cast<GpsDestination>().SequenceEqual(targets))
        {
            var selected = world == flightWorld ? flightTargets!.SelectedItem as GpsDestination : null;
            flightTargets!.ItemsSource = targets;
            flightTargets.SelectedItem = selected == null ? targets.FirstOrDefault() : selected.Resolve(targets);
            flightWorld = world;
            flightGpsKey = world;
            nextFlightRead = 0;
        }
        long now = Environment.TickCount64;
        if (now < nextFlightRead) return;
        nextFlightRead = now + 300;
        var pid = FlightProcess?.Invoke();
        bool occupied = seat.Length > 0 && pid > 0;
        var report = FlightLink.Read(pid, String(snapshot, "WorldId"));
        bool active = Bool(report, "Active") == true;
        if (active && soundPanel!.Visibility == Visibility.Visible) ToggleCrewAlerts();
        if (active && String(report,"Failure") is { Length: > 0 } failure &&
            flightProblem!.Visibility != Visibility.Visible) FlightProblem(failure);
        if (active && !occupied) flightSeat = String(report, "SeatId");
        if (String(report, "SeatId") != flightSeat && !active) report = null;
        ReadDeparture(report, now);
        ContinueHome(gps,occupied,active,pid,now);
        string state = occupied ? "Choose GPS flight or Escape Gravity." : "Take a control seat";
        if (report != null)
        {
            state = String(report, "Status");
            if (String(report, "Notice") is { Length: > 0 } note) state += " · " + note;
        }
        double? eta = OptionalNumber(report, "EtaSeconds");
        var selectedPoint = flightTargets!.SelectedItem as GpsDestination;
        var survey = Member(report, "Survey");
        if (active && survey is { ValueKind: JsonValueKind.Object })
        {
            var target = flightTargets.Items.OfType<GpsDestination>().FirstOrDefault(p =>
                p.X == OptionalNumber(survey,"X") && p.Y == OptionalNumber(survey,"Y") && p.Z == OptionalNumber(survey,"Z"));
            flightTargets.SelectedItem = target;
        }
        bool matches = survey is { ValueKind: JsonValueKind.Object } && (active || selectedPoint != null &&
            OptionalNumber(survey,"X") == selectedPoint.X && OptionalNumber(survey,"Y") == selectedPoint.Y &&
            OptionalNumber(survey,"Z") == selectedPoint.Z);
        if (!active && matches) eta = OptionalNumber(survey,"Seconds");
        forecast!.Foreground = matches && Bool(survey,"Warning") == true ? Brushes.Gold : Ink;
        forecast.Text = matches ? string.Join("\n", new[] { "Route", "Gravity", "Thrust", "Fuel", "Power" }
            .Select(k => String(survey, k)).Where(t => t.Length != 0)) :
            active ? "" : "Check route for gravity, thrust, hydrogen and power estimates.";
        if (!active && !matches && selectedPoint != null && Member(gps, "CurrentPosition") is { } position &&
            OptionalNumber(position, "X") is { } x && OptionalNumber(position, "Y") is { } y &&
            OptionalNumber(position, "Z") is { } z)
        {
            double dx = selectedPoint.X - x, dy = selectedPoint.Y - y, dz = selectedPoint.Z - z;
            eta = Math.Sqrt(dx * dx + dy * dy + dz * dz) / Math.Clamp(AutopilotSpeedPreference?.Invoke() ?? 100, 5, 300);
        }
        flightStatus!.Text = homeReveal != null ? "Showing Home in SE2…" :
            departureId != null ? "Checking flight corridor…" : state;
        flightEta!.Text = eta is { } seconds && double.IsFinite(seconds) && seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds
            ? FormatFlightEta(seconds) : "ETA: --:--:--";
        bool ready = occupied && !active && homeReveal == null && departureId == null;
        showAlerts!.IsEnabled = !active && homeReveal == null && departureId == null;
        var saved = navigation?.GpsHomes.GetValueOrDefault(world);
        var home = saved?.Resolve(Items(Member(gps,"Points")).Select(Destination).OfType<GpsDestination>());
        bool live = IsNavigationFrameFresh && world.Length > 0 && navigation != null && !navigation.Status(gps).Busy;
        setFlightHome!.IsEnabled = live && !active && departureId == null && selectedPoint != null && home != selectedPoint;
        setFlightHome.ToolTip = HomeTooltip(saved);
        flyHome!.IsEnabled = ready && live && saved != null;
        homeStatus!.Text = saved == null ? HomeHint : home == null
            ? "Home unavailable · Set a new Home in GPS." : ActiveHome(gps,saved) == null
            ? $"Home · {home.Name} · Will turn GPS on" : $"Home · {home.Name}";
        flyHome.ToolTip = home == null ? homeStatus.Text : $"Check the route and start GPS Flight to {home.Name}.";
        flightTargets.IsEnabled = ready;
        flightStart!.IsEnabled = checkFlight!.IsEnabled = ready && live && selectedPoint != null;
        flightEscape!.IsEnabled = ready && IsNavigationFrameFresh;
        refreshSounds!.IsEnabled = ready;
        bool awaitingHome = homeReveal != null;
        bool inFlight = active || departureId != null;
        ((WrapPanel)flightStop!.Parent).Visibility = inFlight || awaitingHome ? Visibility.Visible : Visibility.Collapsed;
        flightStop.IsEnabled = inFlight;
        flightCancel!.IsEnabled = awaitingHome || inFlight && occupied;
        walk!.IsEnabled = ready && Bool(report,"CanWalk") != false;
        if (!active && Bool(report,"CanWalk") == false) walk.IsChecked = false;
        if (occupied) alertGrid = String(snapshot, "GridId");
        RefreshSounds(report, ready);
    }

    private void RefreshSounds(JsonElement? report, bool ready)
    {
        var settings = FlightAlertsFor?.Invoke(alertGrid) ?? new();
        var blocks = Member(report, "Speakers");
        var key = $"{alertGrid}|{settings}|{blocks?.GetRawText()}|{ready}|{Bool(report,"CanAlert")}";
        if (key == alertKey) return;
        alertKey = key;
        var options = Items(blocks).Select(v => new FlightSpeaker(String(v,"Id"), String(v,"Name"))).ToList();
        speakerHint!.Text = blocks == null ? "Find blocks on this grid or check a route first." :
            options.Count == 0 ? "No accessible sound blocks found on this grid." :
            "Pick powered blocks with a sound selected and looping off. Saved for this grid and profile.";
        if (Bool(report,"CanAlert") == false) speakerHint.Text += " Attack detection unavailable.";
        options.Insert(0, new(null, "None · Silent"));
        string?[] ids = [settings.Arrival, settings.Interrupted, settings.Attack, settings.Hostile];
        loadingAlerts = true;
        try
        {
            for (int i = 0; i < alerts.Length; i++)
            {
                var choices = options.ToList();
                if (ids[i] != null && choices.All(c => c.Id != ids[i])) choices.Add(new(ids[i], $"Unavailable ({ids[i]})"));
                alerts[i].ItemsSource = choices;
                alerts[i].SelectedItem = choices.First(c => c.Id == ids[i]);
                alerts[i].IsEnabled = ready && (i != 2 || Bool(report,"CanAlert") != false);
            }
        }
        finally { loadingAlerts = false; }
    }

    private static string FormatFlightEta(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        return $"ETA: {(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }

    private void SendFlight(string action, bool home = false)
    {
        if (action is "Stop" or "Cancel")
        {
            departureId = null;
            if (homeReveal != null)
            {
                homeReveal = null;
                nextFlightRead = 0;
                DrawPage();
                return;
            }
        }
        if (string.IsNullOrEmpty(flightSeat) || FlightProcess?.Invoke() is not int pid) return;
        var point = action is "Start" or "Check" ? flightTargets?.SelectedItem as GpsDestination : null;
        if (action == "Escape" && (!IsNavigationFrameFresh || String(frame,"SeatId") != flightSeat ||
            Bool(frame, "SeatOccupied") != true)) return;
        if (action is "Start" or "Check")
        {
            var gps = Member(frame, "Gps");
            if (point == null || !IsNavigationFrameFresh || String(frame,"SeatId") != flightSeat ||
                Bool(frame, "SeatOccupied") != true || flightWorld.Length == 0 || String(gps, "WorldId") != flightWorld ||
                navigation?.Status(gps).Busy != false ||
                !Items(Member(gps, "Points")).Any(p => Bool(p, "Visible") == true && Destination(p) == point)) return;
        }
        FlightProblem(null);
        var command = Guid.NewGuid();
        flightStatus!.Text = FlightLink.Send(action, flightSeat, pid, point?.X ?? 0, point?.Y ?? 0, point?.Z ?? 0,
            walk?.IsChecked == true, FlightAlertsFor?.Invoke(alertGrid), command, home);
        if (action is "Start" or "Escape")
        {
            if (flightStatus.Text == "Command sent to SE2")
            {
                departureId = command;
                departureDeadline = Environment.TickCount64 + 5500;
                flyHome!.IsEnabled = flightStart!.IsEnabled = flightEscape!.IsEnabled = checkFlight!.IsEnabled = false;
            }
            else FlightProblem(flightStatus.Text);
        }
        nextFlightRead = 0;
    }

    internal void CheckAutopilotPreview(string path)
    {
        var previous = (settings.Page, frame, connection);
        using var sample = JsonDocument.Parse("""
            {"Ship":"Sample ship","SeatOccupied":true,"SeatId":"test/1/0","GridId":"test/1",
             "Gps":{"WorldId":"test","Points":[{"Id":"1","Name":"Survey site","Visible":true,"X":1000,"Y":0,"Z":0},{"Id":"2","Name":"Hidden","Visible":false,"X":0,"Y":0,"Z":0}]},
             "Speakers":[{"Id":"1,2,3","Name":"Bridge speaker"}]}
            """);
        try
        {
            SetPage("Autopilot");
            Refresh(sample.RootElement, "Connected");
            if (flightTargets!.Items.Count != 1 || flyHome!.IsEnabled || homeStatus!.Text != HomeHint ||
                flightTargets.SelectedItem is not GpsDestination survey ||
                ActiveHome(Member(sample.RootElement,"Gps"), survey with { Id = "previous-session" }) != survey ||
                ActiveHome(Member(sample.RootElement,"Gps"), new("2","Hidden",0,0,0)) != null ||
                survey.Resolve([survey with { Id = "a" },survey with { Id = "b" }]) != null)
                throw new InvalidDataException("GPS Home must resolve only a unique active marker in this world.");
            RefreshSounds(sample.RootElement, true);
            if (alerts.Length != 4 || alerts.Any(c => c.SelectedIndex != 0 || c.Items.Count != 2))
                throw new InvalidDataException("Autopilot must default to four independent silent alerts.");
            flightStatus!.Text = "Route estimate · Loaded space only";
            forecast!.Text = "Planned 1.00 km · 1 leg · peak 1.00 g\nDestination 1.00 g · 9.81 m/s²\nWeakest axis 16.1 m/s² · adequate for gravity\nH₂ 131.4 L needed · 360 L stored · sufficient\nPower 1.32 / 10.60 kWh · sufficient (400 / 900 kW)";
            CapturePreview(path);
            if (navigation != null)
            {
                UpdateHome("test", "1");
                if (navigation.GpsHomes.GetValueOrDefault("test") != survey || !homeStatus.Text.Contains("Survey site") ||
                    HomeTooltip(survey) != "Applying this will remove your previous Home location.")
                    throw new InvalidDataException("Could not set Home from Autopilot.");
                CapturePreview(path + ".home.png");
                departureId = Guid.NewGuid();
                departureDeadline = 5500;
                ReadDeparture(JsonSerializer.SerializeToElement(new { Command = Guid.Empty, Failure = "stale" }),0);
                if (departureId == null) throw new InvalidDataException("Accepted a stale command result.");
                ReadDeparture(JsonSerializer.SerializeToElement(new { Command = departureId, Failure = "Insufficient arrival thrust" }),0);
                if (!flightProblem!.Text.Contains("FLIGHT NOT POSSIBLE")) throw new InvalidDataException("Missing flight error.");
                CapturePreview(path + ".refused.png");
                FlightProblem(null);
                UpdateHome("test", "1", clear: true);
                if (navigation.GpsHomes.ContainsKey("test")) throw new InvalidDataException("Clear Home failed.");
            }
            ToggleCrewAlerts();
            CapturePreview(path + ".alerts.png");
            ToggleCrewAlerts();
        }
        finally
        {
            SetPage(previous.Page);
            Refresh(previous.frame, previous.connection);
        }
    }
}
