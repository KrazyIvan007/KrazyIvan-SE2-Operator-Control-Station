using System.IO;
using Ocs.Audio;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed record FlightAlerts(string? Arrival = null, string? Interrupted = null, string? Attack = null,
    string? Hostile = null, string? Started = null, FlightSounds? Sounds = null, string? Routing = null, string? Rejoined = null, string? Docked = null)
{
    public string? ShipLayout { get; init; }
    internal string?[] Blocks()=>[Started,Arrival,Interrupted,Hostile,Attack,Routing,Rejoined,Docked];

    internal FlightAlerts Edit(int index,bool sound,string? id)
    {
        if(sound)
        {
            var files=Sounds?.Files() ?? new string?[8];
            files[index]=id;
            return this with { Sounds=FlightSounds.From(files) };
        }
        var blocks=Blocks();
        blocks[index]=id;
        return this with { Started=blocks[0],Arrival=blocks[1],Interrupted=blocks[2],Hostile=blocks[3],
            Attack=blocks[4],Routing=blocks[5],Rejoined=blocks[6],Docked=blocks[7] };
    }
}

internal sealed record FlightSounds(string? Started, string? Arrival, string? Interrupted, string? Hostile, string? Attack, string? Routing = null, string? Rejoined = null, string? Docked = null)
{
    internal string?[] Files() => [Started, Arrival, Interrupted, Hostile, Attack, Routing, Rejoined, Docked];
    internal static FlightSounds From(string?[] a)=>new(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7]);
}

internal static class FlightLink
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");

    internal static JsonElement? Read(int? process, string world, bool forCancellation = false, bool ports = false)
    {
        if (process is not > 0 || world.Length == 0) return null;
        try
        {
            var path = Path.Combine(Folder, ports ? "docking-ports.json" : "autopilot-status.json");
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

    private static readonly object CommandGate = new();
    private static (int Process, string Seat, Guid Id, long Until)? outstanding;

    internal static string Send(string action, string seat, int process, double x = 0, double y = 0, double z = 0,
        bool walk = false, FlightAlerts? alerts = null, Guid? commandId = null, bool home = false, PortAssignment? dock = null, Guid? member = null, FlightSounds? fallback = null)
    {
        lock (CommandGate)
        try
        {
            var id = commandId ?? Guid.NewGuid();
            if (action is not ("Stop" or "Cancel" or "Ports") &&
                outstanding is { } last && last.Process==process && last.Seat==seat && Environment.TickCount64<last.Until)
            {
                var report=Read(process,seat.Split('/')[0],forCancellation:true);
                if (!Guid.TryParse(MfdDisplayWindow.String(report,"Command"),out var ack) || ack!=last.Id ||
                    MfdDisplayWindow.Bool(report,"Active")==true)
                    return "Previous flight command pending · Wait for SE2 or cancel autopilot";
            }
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, action == "Ports" ? "docking-ports-request.json" : "autopilot-command.json");
            var pending = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(new
            {
                Id = id, Home = home, Action = action, SeatId = seat, ProcessId = process, IssuedUtc = DateTimeOffset.UtcNow,
                Dock = dock, Member = member, X = x, Y = y, Z = z, Walk = walk, Arrival = alerts?.Arrival,
                Interrupted = alerts?.Interrupted, Attack = alerts?.Attack, Hostile = alerts?.Hostile, Started = alerts?.Started, Sounds = alerts?.Sounds,
                Routing = alerts?.Routing, Rejoined = alerts?.Rejoined, Docked = alerts?.Docked, Fallback=fallback
            }));
            File.Move(pending, path, overwrite: true);
            if (action!="Ports") outstanding=(process,seat,id,Environment.TickCount64+3200);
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
    private sealed record FlightSpeaker(string? Id, string Name, BuiltInAudio? Cue = null);
    private ScrollViewer? flightPanel;
    private StackPanel? soundPanel, navigationPanel;
    private Button? showAlerts;
    private ComboBox? flightTargets;
    private static readonly CrewEvent[] AlertOrder = [CrewEvent.Started, CrewEvent.Arrival, CrewEvent.Interrupted, CrewEvent.Hostile, CrewEvent.Attack, CrewEvent.Routing, CrewEvent.Rejoined, CrewEvent.Docked];
    private readonly ComboBox[] alerts = new ComboBox[AlertOrder.Length];
    private readonly ComboBox[] cuePickers = new ComboBox[AlertOrder.Length];
    private TextBlock? cueHeading, cueHint;
    private CheckBox? walk;
    private TextBlock? flightStatus, flightEta, forecast, speakerHint;
    private Button? flightStart, flightEscape, flightStop, flightCancel, checkFlight, refreshSounds;
    private string? flightSeat, flightGpsKey, alertKey;
    private string alertGrid = "";
    private string? speakerLayout;
    internal Func<Dictionary<string,FlightAlerts>>? SavedCrewConfigs { get; init; }
    private bool loadingAlerts;
    private long nextFlightRead;
    internal Func<int>? AutopilotSpeedPreference { get; init; }
    internal Action<MfdDisplayWindow,int>? SaveAutopilotSpeed { get; init; }
    private TextBox? flightSpeed;
    private TextBlock? speedError;

    internal void RefreshFlightSpeed(int value)
    {
        if (flightSpeed==null) return;
        flightSpeed.Text=value.ToString();
        speedError!.Visibility=Visibility.Collapsed;
    }

    private static bool ValidFlightSpeed(string text, out int value) =>
        int.TryParse(text,out value) && value is >= 5 and <= 300;

    private void AddFlightSpeed(StackPanel parent)
    {
        var row = new WrapPanel { Margin = new Thickness(0,3,0,4) };
        var editor = new StackPanel { Orientation = Orientation.Horizontal };
        var input = flightSpeed = new TextBox
        {
            Width=52, Padding=new Thickness(3), TextAlignment=TextAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,
            ToolTip="5–300 m/s. Press Enter or Apply to change the current flight and save the limit to this profile."
        };
        row.Children.Add(new Label { Content="Maximum Autopilot Speed", Target=input, Foreground=Ink,
            Padding=new Thickness(0,3,8,3), VerticalAlignment=VerticalAlignment.Center });
        editor.Children.Add(input);
        editor.Children.Add(new TextBlock { Text="m/s", Foreground=Ink, Margin=new Thickness(5,0,7,0),
            VerticalAlignment=VerticalAlignment.Center });
        void Apply()
        {
            if (!ValidFlightSpeed(input.Text,out int value))
            {
                speedError!.Visibility=Visibility.Visible;
                input.Focus();
                input.SelectAll();
                return;
            }
            SaveAutopilotSpeed?.Invoke(this,value);
            RefreshFlightSpeed(AutopilotSpeedPreference?.Invoke() ?? value);
            nextFlightRead=0;
        }
        input.PreviewKeyDown += (_,e) =>
        {
            if (e.Key==System.Windows.Input.Key.Enter) Apply();
            else if (e.Key==System.Windows.Input.Key.Escape) RefreshFlightSpeed(AutopilotSpeedPreference?.Invoke() ?? 100);
            else return;
            e.Handled=true;
        };
        editor.Children.Add(NavigationButton("Apply",Apply));
        row.Children.Add(editor);
        parent.Children.Add(row);
        parent.Children.Add(speedError = new TextBlock { Text="Enter a whole number from 5 to 300 m/s.",
            TextWrapping=TextWrapping.Wrap, Foreground=Brushes.Gold, Visibility=Visibility.Collapsed });
        RefreshFlightSpeed(AutopilotSpeedPreference?.Invoke() ?? 100);
    }
    internal Func<int?>? FlightProcess { get; init; }
    internal Func<string, FlightAlerts>? FlightAlertsFor { get; init; }
    internal Action<string, FlightAlerts>? SaveFlightAlerts { get; init; }

    private void CreateFlightPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(5) };
        flightPanel = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var header = new DockPanel();
        showAlerts = NavigationButton("Crew alerts", ToggleCrewAlerts);
        DockPanel.SetDock(showAlerts, Dock.Right);
        header.Children.Add(showAlerts);
        dockManage = NavigationButton("Docking Manager", () => ManageDock?.Invoke());
        DockPanel.SetDock(dockManage, Dock.Right);
        header.Children.Add(dockManage);
        header.Children.Add(DisplayHeading("AUTOPILOT"));
        panel.Children.Add(header);
        var flightBody=new Grid();
        flightBody.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        flightBody.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        flightBody.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(3,GridUnitType.Star)});
        flightBody.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(2,GridUnitType.Star)});
        panel.Children.Add(flightBody);
        navigationPanel = new StackPanel();
        var flightChoices=DisplayTile(navigationPanel);
        flightBody.Children.Add(flightChoices);
        var reportBody=new StackPanel();
        var reportCard=DisplayTile(reportBody);
        flightBody.Children.Add(reportCard);
        foreach(var card in new[]{flightChoices,reportCard})
            card.SetBinding(VisibilityProperty,new System.Windows.Data.Binding(nameof(Visibility)){Source=navigationPanel});
        void ArrangeFlight(double width)
        {
            bool wide=width>=695;
            Grid.SetColumnSpan(flightChoices,wide ? 1 : 2);
            Grid.SetRow(reportCard,wide ? 0 : 1);
            Grid.SetColumn(reportCard,wide ? 1 : 0);
            Grid.SetColumnSpan(reportCard,wide ? 1 : 2);
        }
        ArrangeFlight(0);
        flightBody.SizeChanged+=(_,e)=>{if(e.WidthChanged) ArrangeFlight(e.NewSize.Width);};
        AddFlightSpeed(navigationPanel);
        var gpsPanel = gpsControls = new StackPanel();
        CreateDockPicker(navigationPanel);
        CreateMemberPicker(navigationPanel);
        navigationPanel.Children.Add(gpsPanel);
        flightTargets = new ComboBox { DisplayMemberPath = nameof(GpsDestination.Name), Margin = new Thickness(0,6,0,6) };
        flightTargets.SelectionChanged += (_, _) =>
        {
            nextFlightRead = 0;
            if (flightProblem != null) FlightProblem(null);
        };
        gpsPanel.Children.Add(DisplayHeading("GPS DESTINATION"));
        var pickerRow = new DockPanel();
        setFlightHome = NavigationButton("Set as Home", () =>
        {
            if (flightTargets.SelectedItem is GpsDestination selected) UpdateHome(flightWorld, selected.Id);
        });
        setFlightHome.Margin = new Thickness(6,4,0,4);
        DockPanel.SetDock(setFlightHome, Dock.Right);
        pickerRow.Children.Add(setFlightHome);
        pickerRow.Children.Add(flightTargets);
        gpsPanel.Children.Add(pickerRow);
        AddGpsDock(gpsPanel);
        var homeRow = new DockPanel();
        flyHome = NavigationButton("Take Me Home", FlyHome);
        ToolTipService.SetShowOnDisabled(flyHome, true);
        homeRow.Children.Add(flyHome);
        homeRow.Children.Add(homeStatus = new TextBlock { Foreground = Accent, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,0,2) });
        var actions = new WrapPanel();
        actions.Children.Add(checkFlight = NavigationButton("Check route", () => SendFlight("Check")));
        actions.Children.Add(flightStart = NavigationButton("Engage Autopilot", () => SendFlight("Start")));
        flightStart.Background=DisplayActiveTab;
        flightStart.Foreground=DisplayCyan;
        flightStart.BorderBrush=DisplayCyan;
        flightStart.MinHeight=32;
        gpsPanel.Children.Add(actions);
        gpsPanel.Children.Add(homeRow);
        navigationPanel.Children.Insert(0,flightProblem = new TextBlock { TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 91, 91)), Visibility = Visibility.Collapsed, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0,2,0,3) });
        var escape = new DockPanel();
        escape.Children.Add(flightEscape = NavigationButton("Escape Gravity", () => SendFlight("Escape")));
        escape.Children.Add(new TextBlock { Text = "Climb out of gravity without a GPS destination.",
            Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4,0,0,0) });
        gpsPanel.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0,1,0,1),
            Margin = new Thickness(0,5,0,4), Padding = new Thickness(0,4,0,4), Child = escape });
        var stop = new WrapPanel();
        stop.Children.Add(flightStop = NavigationButton("CANCEL AUTOPILOT", () => SendFlight("Stop")));
        flightStop.Foreground=ColorBrush("#FFADAC");
        flightStop.Background=ColorBrush("#321F2B");
        flightStop.BorderBrush=ColorBrush("#995058");
        flightStop.MinHeight=34;
        flightStop.FontWeight=FontWeights.SemiBold;
        flightStop.ToolTip = "Brake to a stop before handing control back.";
        stop.Children.Add(flightCancel = NavigationButton("Take Control", () => SendFlight("Cancel")));
        flightCancel.ToolTip = "Return control to the seated pilot immediately with dampeners on.";
        navigationPanel.Children.Insert(0, stop);
        gpsPanel.Children.Add(walk = new CheckBox { Content = "Continue while I walk aboard", Foreground = Ink,
            Margin = new Thickness(0,5,0,2), ToolTip = "Single Player only. Keep dampeners on and stay within the pilot separation distance set in Autopilot Settings (default 200 m)." });
        reportBody.Children.Add(DisplayHeading("FLIGHT STATUS"));
        reportBody.Children.Add(flightStatus = new TextBlock { Foreground = Ink, FontSize=14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,0) });
        reportBody.Children.Add(flightEta = new TextBlock { Foreground = DisplayCyan, FontWeight=FontWeights.SemiBold, TextWrapping=TextWrapping.Wrap, FontSize=19, Margin = new Thickness(0,5,0,9) });
        reportBody.Children.Add(forecast = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap });
        soundPanel = new StackPanel { Visibility = Visibility.Collapsed };
        var discover = new DockPanel { Margin = new Thickness(0,4,0,4) };
        discover.Children.Add(refreshSounds = NavigationButton("Find sound blocks", () => SendFlight("Sounds")));
        refreshSounds.VerticalAlignment = VerticalAlignment.Center;
        discover.Children.Add(speakerHint = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8,0,0,0) });
        soundPanel.Children.Add(discover);
        var headings = CrewRow("Event", new TextBlock { Text = "Sound block", Foreground = Accent },
            cueHeading = new TextBlock { Text = "Voice or clip", Foreground = Accent });
        soundPanel.Children.Add(headings);
        string[] captions = ["Autopilot start", "Arrival", "Interrupted", "Enemy detected", "Under attack", "Routing around obstacle", "Obstacle avoided", "Docking Complete"];
        for (int i = 0; i < alerts.Length; i++)
        {
            var picker = alerts[i] = new ComboBox { DisplayMemberPath = "Name", SelectedValuePath = "Id" };
            var sound = cuePickers[i] = new ComboBox { DisplayMemberPath = "Name", SelectedValuePath = "Id" };
            System.Windows.Automation.AutomationProperties.SetName(picker, captions[i]+" sound block");
            System.Windows.Automation.AutomationProperties.SetName(sound, captions[i]+" voice or clip");
            picker.SelectionChanged += ChooseCrewAlert;
            sound.SelectionChanged += ChooseCrewAlert;
            var row = CrewRow(captions[i],picker,sound);
            row.Children[0].SetValue(FrameworkElement.ToolTipProperty,AlertOrder[i] switch
            {
                CrewEvent.Routing => "Routing around obstacle · Plays once when a physical detour begins.",
                CrewEvent.Rejoined => "Obstacle avoided, continuing to destination · Plays after the ship is back on course.",
                CrewEvent.Docked => "Plays once the two selected connectors have locked. Leave the block unset to use Arrival.",
                CrewEvent.Hostile => "Enemy spotted · Hostile contacts use this alert instead of obstacle callouts.",
                _ => captions[i]
            });
            soundPanel.Children.Add(row);
        }
        soundPanel.Children.Add(cueHint = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0,5,0,0), Text = "Block default uses the Audio Panel assignment or SE2 playlist. Empty blocks use Crew · Male in Single Player. Choose a voice or import your own clip in Audio Panel." });
        panel.Children.Add(soundPanel);
    }

    private Grid CrewRow(string caption, FrameworkElement block, FrameworkElement cue)
    {
        var row = new Grid { Margin = new Thickness(0,2,0,2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = caption, Foreground = Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(block,1);
        Grid.SetColumn(cue,2);
        cue.Margin = new Thickness(6,0,0,0);
        row.Children.Add(block);
        row.Children.Add(cue);
        return row;
    }

    private void ChooseCrewAlert(object sender, SelectionChangedEventArgs e)
    {
        if (loadingAlerts || alertGrid.Length == 0 || sender is not ComboBox { SelectedItem: FlightSpeaker choice } combo) return;
        if(alertGrid!=String(frame,"GridId") || flightSeat!=String(frame,"SeatId") || !combo.IsEnabled) return;
        int index=Array.IndexOf(cuePickers,combo);
        bool sound=index>=0;
        if(!sound) index=Array.IndexOf(alerts,combo);
        if(index<0) return;
        try
        {
            if (choice.Cue != null)
            {
                if (navigation == null) return;
                navigation.SaveRadarProfile?.Invoke();
                choice.Cue.Prepare(AudioLibrary.DirectoryFor(navigation.RadarProfile));
            }
            // Another MFD may have edited a different row since the last redraw.
            var existing=FlightAlertsFor?.Invoke(alertGrid) ?? new();
            var settings=existing.Edit(index,sound,choice.Id) with { ShipLayout=speakerLayout??existing.ShipLayout };
            SaveFlightAlerts?.Invoke(alertGrid,settings);
            combo.ToolTip = choice.Name;
        }
        catch (Exception error)
        {
            speakerHint!.Text = "Could not save alert. " + error.Message;
            alertKey = null;
        }
        nextFlightRead = 0;
    }

    private FlightAlerts SelectedCrewAlerts()
    {
        string? Block(int i) => alerts[i].SelectedValue as string;
        string? File(int i) => cuePickers[i].SelectedValue as string;
        var sounds = cueHeading!.Visibility == Visibility.Visible
            ? new FlightSounds(File(0),File(1),File(2),File(3),File(4),File(5),File(6),File(7))
            : FlightAlertsFor?.Invoke(alertGrid)?.Sounds;
        return new(Started:Block(0), Arrival:Block(1), Interrupted:Block(2), Hostile:Block(3), Attack:Block(4), Routing:Block(5), Rejoined:Block(6), Docked:Block(7), Sounds:sounds);
    }

    private void ToggleCrewAlerts()
    {
        bool open = soundPanel!.Visibility != Visibility.Visible;
        alertKey = null;
        nextFlightRead = 0;
        soundPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        navigationPanel!.Visibility = flightStatus!.Visibility = flightEta!.Visibility = forecast!.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        showAlerts!.Content = open ? "Back to flight" : "Crew alerts";
        dockManage!.Visibility = open || !DockingSupported(frame) ? Visibility.Collapsed : Visibility.Visible;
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
            if (navigation.SavedHome(frame)?.Resolve(points.Select(Destination).OfType<GpsDestination>())?.Id != id) return false;
            return navigation.SetHome(frame,null);
        }
        else
        {
            var target = points.Where(p => String(p, "Id") == id && Bool(p, "Visible") == true)
                .Select(Destination).FirstOrDefault();
            if (target == null) return false;
            return navigation.SetHome(frame,target);
        }
    }

    private sealed record RevealRequest(string Id, string Seat, string Profile, string World, int Process,
        GpsDestination Target, long Expires);
    private RevealRequest? homeReveal;
    internal void CancelPendingHome() => homeReveal=null;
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
        var saved = navigation.SavedHome(frame);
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
        var saved = navigation.SavedHome(frame);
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
                 !reason.Contains("Stopped") && !reason.Contains("Cancelled") && !reason.StartsWith("Docked ·",StringComparison.Ordinal)) FlightProblem(reason);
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
            ResetDockPicker();
            playerList!.ItemsSource=null;
            flightSeat = seat;
            speakerLayout=null;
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
        if (occupied) alertGrid = String(snapshot, "GridId");
        var report = FlightLink.Read(pid, String(snapshot, "WorldId"));
        bool active = Bool(report, "Active") == true;
        if (active && soundPanel!.Visibility == Visibility.Visible) ToggleCrewAlerts();
        if (active && String(report,"Failure") is { Length: > 0 } failure &&
            flightProblem!.Visibility != Visibility.Visible) FlightProblem(failure);
        if (active && !occupied) flightSeat = String(report, "SeatId");
        if (String(report, "SeatId") != flightSeat && !active) report = null;
        ReadDeparture(report, now);
        ContinueHome(gps,occupied,active,pid,now);
        string state = occupied ? "Choose a flight mode." : "Take a control seat";
        if (report != null)
        {
            state = String(report, "Status");
            if (String(report, "Notice") is { Length: > 0 } note) state += " · " + note;
        }
        double? eta = OptionalNumber(report, "EtaSeconds");
        var selectedPoint = flightTargets!.SelectedItem as GpsDestination;
        var survey = Member(report, "Survey");
        if (active && String(report,"Member").Length==0 && Bool(report,"Docking") != true && survey is { ValueKind: JsonValueKind.Object })
        {
            var target = flightTargets.Items.OfType<GpsDestination>().FirstOrDefault(p =>
                p.X == OptionalNumber(survey,"X") && p.Y == OptionalNumber(survey,"Y") && p.Z == OptionalNumber(survey,"Z"));
            flightTargets.SelectedItem = target;
        }
        bool matches = survey is { ValueKind: JsonValueKind.Object } && (active || (playerList?.SelectedItem is PilotChoice member && String(report,"Member")==member.Key.ToString()) || (checkedDock != null && checkedDock == SelectedPair() &&
            String(report,"Command") == dockCheckId.ToString()) || selectedPoint != null &&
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
        bool guest=Bool(snapshot,"GuestFlight")==true;
        if (guest && report==null && occupied) flightStatus.Text="Guest flight · Experimental · Stay seated with dampeners on.";
        showAlerts!.IsEnabled = !guest && !active && homeReveal == null && departureId == null;
        var saved = navigation?.SavedHome(snapshot);
        var home = saved?.Resolve(Items(Member(gps,"Points")).Select(Destination).OfType<GpsDestination>());
        bool live = IsNavigationFrameFresh && world.Length > 0 && navigation != null && !navigation.Status(gps).Busy;
        setFlightHome!.IsEnabled = live && MfdNavigation.HomeKey(snapshot)!=null && !active && departureId == null && selectedPoint != null && home != selectedPoint;
        setFlightHome.ToolTip = HomeTooltip(saved);
        flyHome!.IsEnabled = !guest && ready && live && saved != null;
        homeStatus!.Text = guest ? "Take Me Home needs host fuel and power data. Select a GPS above." : saved == null ? HomeHint : home == null
            ? "Home unavailable · Set a new Home in GPS." : ActiveHome(gps,saved) == null
            ? $"Home · {home.Name} · Will turn GPS on" : $"Home · {home.Name}";
        flyHome.ToolTip = guest || home == null ? homeStatus.Text : $"Check the route and start GPS Flight to {home.Name}.";
        flightTargets.IsEnabled = ready;
        flightStart!.IsEnabled = checkFlight!.IsEnabled = ready && live && selectedPoint != null;
        flightEscape!.IsEnabled = ready && IsNavigationFrameFresh;
        refreshSounds!.IsEnabled = ready && !guest;
        bool awaitingHome = homeReveal != null;
        bool inFlight = active || departureId != null;
        ((WrapPanel)flightStop!.Parent).Visibility = inFlight || awaitingHome ? Visibility.Visible : Visibility.Collapsed;
        flightStop.IsEnabled = inFlight;
        flightCancel!.IsEnabled = awaitingHome || inFlight && occupied;
        bool canWalk = Bool(snapshot,"MultiplayerPlaytest") != true && Bool(report,"CanWalk") != false;
        walk!.IsEnabled = ready && canWalk;
        if (!canWalk) walk.IsChecked = false;
        RefreshDockPicker(snapshot, report, ready, active);
        RefreshMemberPicker(snapshot,report,ready,active);
        RefreshSounds(report, ready);
    }

    private static List<FlightSpeaker> ImportedCues(string root) =>
        AudioLibrary.Load(root).Clips.Where(c => File.Exists(AudioLibrary.ManagedPath(root,c.File)))
            .OrderBy(c => c.Name,StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new FlightSpeaker(c.File,"Custom · "+c.Name)).ToList();

    private static void SetCueColumn(FrameworkElement cue, bool show)
    {
        cue.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ((Grid)cue.Parent).ColumnDefinitions[2].Width = show ? new GridLength(1,GridUnitType.Star) : new GridLength(0);
    }

    private void RefreshSounds(JsonElement? report, bool ready)
    {
        var settings = FlightAlertsFor?.Invoke(alertGrid) ?? new();
        var blocks = Member(report, "Speakers");
        bool local = Bool(frame,"MultiplayerPlaytest") != true && Bool(report,"CanChooseAudio") == true &&
            soundPanel!.Visibility == Visibility.Visible;
        var key = $"{alertGrid}|{settings}|{blocks?.GetRawText()}|{ready}|{Bool(report,"CanAlert")}|{local}|{navigation?.RadarProfile}|{AudioPanel.LibraryRevision}";
        if (key == alertKey) return;
        alertKey = key;
        var options = Items(blocks).Select(v => new FlightSpeaker(String(v,"Id"), String(v,"Name"))).ToList();
        if(ready && options.Count>0 && String(report,"SeatId")==flightSeat && String(frame,"GridId")==alertGrid &&
            Bool(frame,"MultiplayerPlaytest")!=true && SavedCrewConfigs?.Invoke() is { } configs)
        {
            // A Save As can change the world key. A grid number by itself is
            // not unique. Require its name and complete named speaker layout.
            var ship=String(frame,"Ship");
            speakerLayout=ship.Length==0 ? null : JsonSerializer.Serialize(new {
                Ship=ship,Grid=alertGrid.Split('/').Last(),Speakers=options.OrderBy(o=>o.Id,StringComparer.Ordinal)
                    .Select(o=>o.Name.Split(") · ",StringSplitOptions.None)[0].TrimEnd(')')).ToArray() });
            if(speakerLayout!=null)
            {
                if(!configs.ContainsKey(alertGrid))
                {
                    var copies=configs.Values.Where(a=>a.ShipLayout==speakerLayout).Distinct().Take(2).ToArray();
                    if(copies.Length==1) settings=copies[0];
                }
                if(settings.Blocks().Any(id=>id is not (null or "silent")) &&
                    settings.Blocks().All(id=>id is null or "silent" || options.Any(o=>o.Id==id)) &&
                    (!configs.ContainsKey(alertGrid) || settings.ShipLayout!=speakerLayout))
                {
                    settings=settings with { ShipLayout=speakerLayout };
                    SaveFlightAlerts?.Invoke(alertGrid,settings);
                }
            }
        }
        speakerHint!.Text = !ready ? "Take a control seat to set up crew alerts." :
            blocks == null ? "Find speakers to set up alerts. Single Player includes built-in voices and custom clips." :
            options.Count == 0 ? "No accessible sound blocks found on this grid." :
            local ? "Use powered blocks with looping off. One speaker can announce every event." :
            "Pick powered blocks with a sound selected and looping off. Saved for this grid and profile.";
        if (Bool(report,"CanAlert") == false) speakerHint.Text += " Attack detection unavailable.";
        options.Insert(0, new(null, "None · Silent"));
        var ids=settings.Blocks();
        var files = settings.Sounds?.Files() ?? new string?[AlertOrder.Length];
        cueHint!.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        SetCueColumn(cueHeading!,local);
        var builtIns = Array.Empty<BuiltInAudio>();
        var imports = new List<FlightSpeaker>();
        if (local)
        {
            try
            {
                builtIns = BuiltInAudio.All.ToArray();
                if (navigation != null)
                {
                    var root = AudioLibrary.DirectoryFor(navigation.RadarProfile);
                    imports = ImportedCues(root);
                }
            }
            catch (Exception ex) { speakerHint.Text += " " + ex.Message; }
        }
        loadingAlerts = true;
        try
        {
            for (int i = 0; i < alerts.Length; i++)
            {
                var choices = options.ToList();
                if (AlertOrder[i]==CrewEvent.Docked)
                {
                    choices[0]=new(null,"Use Arrival");
                    choices.Add(new("silent","None · Silent"));
                }
                if (ids[i] != null && choices.All(c => c.Id != ids[i])) choices.Add(new(ids[i], $"Unavailable ({ids[i]})"));
                alerts[i].ItemsSource = choices;
                alerts[i].SelectedItem = choices.First(c => c.Id == ids[i]);
                alerts[i].ToolTip = ((FlightSpeaker)alerts[i].SelectedItem).Name;
                alerts[i].IsEnabled = ready && (AlertOrder[i] != CrewEvent.Attack || Bool(report,"CanAlert") != false);
                var picker = cuePickers[i];
                SetCueColumn(picker,local);
                if (!local) continue;
                var cues = new List<FlightSpeaker> { new(null,"Block default") };
                cues.AddRange(builtIns.Where(c => c.Event == AlertOrder[i]).Select(c => new FlightSpeaker(c.Clip.File,c.Voice,c)));
                cues.AddRange(imports);
                var selected = cues.FirstOrDefault(c => c.Id == files[i]);
                if (selected == null)
                {
                    var root = navigation == null ? null : AudioLibrary.DirectoryFor(navigation.RadarProfile);
                    var cached = root != null && File.Exists(AudioLibrary.ManagedPath(root,files[i]));
                    cues.Add(selected = new(files[i],cached ? "Saved custom clip" : "Unavailable"));
                }
                picker.ItemsSource = cues;
                picker.SelectedItem = selected;
                picker.ToolTip = selected.Name;
                picker.IsEnabled = alerts[i].IsEnabled && ids[i] is not (null or "silent");
            }
        }
        finally { loadingAlerts = false; }
    }

    private static string FormatFlightEta(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        return $"ETA: {(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    }

    // Keep local clip preferences intact when this profile is used in Play Test.
    private static FlightAlerts? MissionAlerts(FlightAlerts? saved, bool playtest) =>
        playtest && saved != null ? saved with { Sounds = null } : saved;

    private FlightSounds? EmptyBlockVoices(FlightAlerts? settings)
    {
        if(settings==null || navigation==null) return null;
        var blocks=settings.Blocks();
        var files=settings.Sounds?.Files();
        var defaults=new string?[AlertOrder.Length];
        try
        {
            string? root=null;
            for(int i=0;i<blocks.Length;i++)
            {
                if(blocks[i] is null or "silent" || files?[i]!=null) continue;
                if(root==null)
                {
                    navigation.SaveRadarProfile?.Invoke();
                    root=AudioLibrary.DirectoryFor(navigation.RadarProfile);
                }
                var cue=BuiltInAudio.All.FirstOrDefault(c=>c.Event==AlertOrder[i] && c.Voice=="Crew · Male");
                defaults[i]=cue?.Prepare(root).File;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { speakerHint!.Text="Built-in alerts unavailable. "+ex.Message; }
        return defaults.Any(f=>f!=null) ? FlightSounds.From(defaults) : null;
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
        bool dockAction = action is "Dock" or "CheckDock";
        Guid? member=null;
        if (action is "Player" or "CheckPlayer")
        {
            if (playerList?.SelectedItem is not PilotChoice chosen || !IsNavigationFrameFresh ||
                flightSeat!=String(frame,"SeatId") || departureId!=null || homeReveal!=null ||
                !Members(frame).Any(m=>m.Pilot==chosen)) return;
            member=chosen.Key;
        }
        PortAssignment? pair = dockAction ? SelectedPair() : null;
        if (!home && action is ("Start" or "Check") && gpsDock.IsChecked==true)
        {
            if (!DockFrameReady() || gpsOutlet.SelectedItem is not GpsOutlet outlet) return;
            pair=new(outlet.Key,"",NearGps:true);
        }
        if (dockAction && (!DockFrameReady() || departureId != null || homeReveal != null || pair == null)) return;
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
        bool playtest = Bool(frame,"MultiplayerPlaytest") == true;
        var launching=action is "Start" or "Escape" or "Dock" or "Player";
        var config=launching ? MissionAlerts(FlightAlertsFor?.Invoke(String(frame,"GridId")),playtest) : null;
        flightStatus!.Text = FlightLink.Send(action, flightSeat, pid, point?.X ?? 0, point?.Y ?? 0, point?.Z ?? 0,
            !playtest && !dockAction && walk?.IsChecked == true,
            config, command, home, pair, member, !playtest && launching ? EmptyBlockVoices(config) : null);
        if (action == "CheckDock")
        {
            checkedDock = pair;
            dockCheckId = command;
            portHint!.Text=flightStatus.Text;
        }
        if (action is "Start" or "Escape" or "Dock" or "Player")
        {
            if (flightStatus.Text == "Command sent to SE2")
            {
                departureId = command;
                flyMember!.IsEnabled=checkMember!.IsEnabled=false;
                if (dockAction || member!=null) flightPanel!.ScrollToTop();
                dockGo!.IsEnabled = dockCheck!.IsEnabled = dockManage!.IsEnabled = false;
                departureDeadline = Environment.TickCount64 + 5500;
                flyHome!.IsEnabled = flightStart!.IsEnabled = flightEscape!.IsEnabled = checkFlight!.IsEnabled = false;
            }
            else FlightProblem(flightStatus.Text);
        }
        nextFlightRead = 0;
    }

    private void CheckCustomCue()
    {
        var root = Directory.CreateTempSubdirectory("OCS-alert-check-").FullName;
        try
        {
            using var data = new MemoryStream("RIFF0000WAVE"u8.ToArray());
            var custom = AudioLibrary.Import(root,data,"Hangar.wav",null);
            new AudioLibrary { Clips = [custom] }.Save(root);
            var choice = ImportedCues(root).Single();
            var arrival = cuePickers[1];
            var before = SelectedCrewAlerts();
            arrival.ItemsSource = arrival.Items.Cast<FlightSpeaker>().Append(choice).ToList();
            arrival.SelectedItem = choice;
            if (SelectedCrewAlerts() != (before with { Sounds = before.Sounds! with { Arrival=custom.File } }))
                throw new InvalidDataException("Custom alert replaced another event.");
            arrival.SelectedIndex = 0;
            if (SelectedCrewAlerts().Sounds?.Arrival != null ||
                JsonSerializer.Deserialize<FlightAlerts>("""{"Arrival":"1,2,3"}""") != new FlightAlerts(Arrival:"1,2,3"))
                throw new InvalidDataException("Previous sound block defaults must be preserved.");
            BuiltInAudio.Restore(root,before.Sounds!.Files());
            if (Directory.GetFiles(root,"*.mp3").Length != AlertOrder.Length || ImportedCues(root).Count != 1)
                throw new InvalidDataException("Restoring selected built-ins changed the imported library.");
        }
        finally { Directory.Delete(root,true); }
    }

    internal void CheckAutopilotPreview(string path)
    {
        if (!ValidFlightSpeed("300",out var max) || max != 300 || !ValidFlightSpeed("5",out _) ||
            ValidFlightSpeed("4",out _) || ValidFlightSpeed("301",out _) || ValidFlightSpeed("2.5",out _) ||
            ValidFlightSpeed("",out _)) throw new InvalidOperationException("Invalid speed field limits.");
        var previous = (settings.Page, frame, connection);
        using var sample = JsonDocument.Parse("""
            {"Ship":"Sample ship","SeatOccupied":true,"SeatId":"test/1/0","GridId":"test/1","Player":{"Identity":"sample","SaveName":"Home test"},
             "Gps":{"WorldId":"test","Points":[{"Id":"1","Name":"Survey site","Visible":true,"X":1000,"Y":0,"Z":0},{"Id":"2","Name":"Hidden","Visible":false,"X":0,"Y":0,"Z":0}]},
             "CanChooseAudio":true,"Speakers":[{"Id":"1,2,3","Name":"Bridge speaker"}]}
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
            if (alerts.Length != 8 || alerts.Any(c => c.SelectedIndex != 0) || alerts.Take(7).Any(c=>c.Items.Count!=2) || alerts[7].Items.Count!=3)
                throw new InvalidDataException("Autopilot alert defaults changed.");
            flightStatus!.Text = "Route estimate · Loaded space only";
            forecast!.Text = "Planned 1.00 km · 1 leg · peak 1.00 g\nDestination 1.00 g · 9.81 m/s²\nWeakest axis 16.1 m/s² · adequate for gravity\nH₂ 131.4 L needed · 360 L stored · sufficient\nPower 1.32 / 10.60 kWh · sufficient (400 / 900 kW)";
            CapturePreview(path);
            CheckDockPicker(path);
            CheckMemberPicker(path);
            var savedAlert = new FlightAlerts(Arrival:"1,2,3", Docked:"7,45,24", Sounds:new(null,"arrival.mp3",null,null,null));
            if (MissionAlerts(savedAlert,true) is not { Arrival:"1,2,3", Docked:"7,45,24", Sounds:null } ||
                MissionAlerts(savedAlert,false)?.Sounds?.Arrival != "arrival.mp3")
                throw new InvalidDataException("Flight alerts must retain block assignments across editions.");
            if (navigation != null)
            {
                UpdateHome("test", "1");
                if (navigation.SavedHome(frame) != survey || !homeStatus.Text.Contains("Survey site") ||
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
                if (navigation.SavedHome(frame)!=null) throw new InvalidDataException("Clear Home failed.");
            }
            ToggleCrewAlerts();
            RefreshSounds(sample.RootElement,true);
            if (cuePickers.Any(c => c.Items.Count < 6 || c.SelectedIndex != 0 || c.IsEnabled))
                throw new InvalidDataException("Missing built-in voices or silent event has enabled sound.");
            loadingAlerts = true;
            try
            {
                for (int i=0;i<alerts.Length;i++)
                {
                    alerts[i].SelectedIndex = 1;
                    cuePickers[i].IsEnabled = true;
                    cuePickers[i].SelectedIndex = (i % BuiltInAudio.Voices.Length)+1;
                }
                var chosen = SelectedCrewAlerts();
                var saved = JsonSerializer.Deserialize<FlightAlerts>(JsonSerializer.Serialize(chosen));
                var files = saved?.Sounds;
                if (saved != chosen || files == null || saved.Arrival != "1,2,3" || saved.Started != saved.Arrival ||
                    !files.Files()
                        .SequenceEqual(AlertOrder.Select((type,i) => BuiltInAudio.All.Single(c => c.Event == type && c.Voice == BuiltInAudio.Voices[i % BuiltInAudio.Voices.Length]).Clip.File)))
                    throw new InvalidDataException("Per-event sound choices did not round-trip.");
                var originalHeight=Height;
                try { Height=Math.Max(590,Height); UpdateLayout(); CapturePreview(path + ".alerts.png"); }
                finally { Height=originalHeight; UpdateLayout(); }
                CheckCustomCue();
            }
            finally { loadingAlerts = false; }
            ToggleCrewAlerts();
        }
        finally
        {
            SetPage(previous.Page);
            Refresh(previous.frame, previous.connection);
        }
    }
}
