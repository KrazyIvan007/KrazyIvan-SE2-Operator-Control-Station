using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void PlayerManagementClick(object sender, RoutedEventArgs e) => mfd?.OpenPlayerManagement(this);
}

internal sealed partial class MfdCoordinator
{
    private readonly PlayerHistory playerHistory = new(Path.Combine(Path.GetDirectoryName(Profile.Active)!, "player-history.json"));
    private Window? playerWindow;
    private TabItem? gpsTab, toolbarTab;
    internal void OpenToolbarStates(Window window)
    {
        OpenPlayerManagement(Application.Current.MainWindow is MainWindow main ? main : window);
        if(playerWindow is not {} player || toolbarTab==null)return;
        if(player.WindowState==WindowState.Minimized)player.WindowState=WindowState.Normal;
        toolbarTab.IsSelected=true;
        player.Activate();
    }
    private PlayerGps? playerGps;
    private PlayerToolbarStates? toolbarStates;
    private bool gpsFresh;
    private TextBlock? playerText;
    private PlayerLiveStatus? liveStatus;
    private StackPanel? sessions, journal, deaths;
    private PersonalNotes? personalNotes;
    private JsonElement? playerFrame;
    private string? journalKey;

    internal void OpenPlayerManagement(Window owner)
    {
        if (playerWindow is { } existing)
        {
            existing.Activate();
            return;
        }
        playerWindow = new Window
        {
            Title = "SE2OCS Player Management", Owner = owner, Width = 940, Height = 640,
            MinWidth = 565, MinHeight = 335, Background = (Brush)Application.Current.FindResource("Shell"),
            Content = BuildPlayerPages()
        };
        playerWindow.Closing += (_, e) => e.Cancel = !FlushPlayerNotes();
        playerWindow.Closed += (_, _) =>
        {
            playerWindow = null;
            playerGps = null;
            toolbarStates = null;
            toolbarTab=null;
            gpsTab = null;
            playerText = null; liveStatus=null;
            journalKey = null;
            sessions = journal = deaths = null;
            personalNotes = null;
            factionPage = null;
            factionTab = null;
            fpsToggle = null;
            fpsAvailability = null;
        };
        if (owner is MainWindow main) main.TrackWorkspaceDialog(playerWindow);
        playerWindow.Show();
        Refresh();
    }

    private TabControl BuildPlayerPages(string? saveRoot = null)
    {
        var styles = new ResourceDictionary
        {
            Source = new Uri("/KrazyIvan.SE2Controls;component/GridManagementTabs.xaml", UriKind.Relative)
        };
        var tabs = new TabControl
        {
            Style=(Style)styles["GridManagementTabs"], TabStripPlacement=Dock.Left,
            Background=(Brush)Application.Current.FindResource("Shell"), Foreground=Brushes.White,
            Tag=BuildPlayerRadarSidebar()
        };
        System.Windows.Automation.AutomationProperties.SetName(tabs, "Player tools");
        playerText = new TextBlock { TextWrapping=TextWrapping.Wrap, LineHeight=21 };
        liveStatus=new PlayerLiveStatus();
        var statusPanel=new StackPanel();
        statusPanel.Children.Add(liveStatus);
        statusPanel.Children.Add(playerText);
        AddTab("Live Status", statusPanel);
        playerGps = new PlayerGps(Navigation, () => Changed?.Invoke());
        gpsTab = AddTab("GPS", playerGps.Host);
        playerGps.Host.IsVisibleChanged += (_,_) => playerGps?.Refresh(playerFrame,gpsFresh);
        toolbarTab=AddTab("Toolbar States", toolbarStates = new PlayerToolbarStates(saveRoot ?? Profile.Root,
            saveRoot ?? Path.GetDirectoryName(telemetryPath)!));
        AddTab("Session History", sessions = new StackPanel());
        AddTab("Exploration Journal", journal = new StackPanel());
        AddTab("Death Log", deaths = new StackPanel());
        AddTab("Personal Notes", personalNotes = new PersonalNotes(saveRoot));
        factionPage = new PersonalNotes(saveRoot);
        factionPage.ConfigureShared();
        factionTab = AddTab("Faction Manager", factionPage);
        SetFactionAvailability(playerFrame);
        personalNotes.IsVisibleChanged += (_,_) =>
        {
            if (personalNotes?.IsVisible == true) UpdatePlayerNotes();
            else FlushPlayerNotes();
        };
        return tabs;

        TabItem AddTab(string label, UIElement content)
        {
            var page = new DockPanel { Margin = new Thickness(16) };
            var title = new TextBlock { Text=label, Foreground=(Brush)Application.Current.FindResource("Accent"),
                FontSize=21, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12) };
            DockPanel.SetDock(title,Dock.Top);
            page.Children.Add(title);
            page.Children.Add(content is PersonalNotes ? content :
                new ScrollViewer { Content=content, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var tab = new TabItem { Header=label, Style=(Style)styles["GridManagementTab"], Content=page };
            tabs.Items.Add(tab);
            return tab;
        }
    }

    internal bool FlushPlayerNotes() => personalNotes?.Flush()!=false && factionPage?.SaveDraft()!=false;

    internal void UpdatePlayerNotes()
    {
        if (personalNotes is not { IsVisible:true } notes || playerWindow?.Owner is not MainWindow owner) return;
        notes.SetContext(owner.NotesProfile, String(playerFrame,"WorldId"), String(Member(playerFrame,"Player"),"SaveName"),
            owner.NotesProfileName, owner.NotesDirectory, playerHistory.KnownWorlds);
    }

    private void RefreshPlayerManagement(JsonElement? frame, bool fresh = false)
    {
        playerFrame = frame;
        gpsFresh = fresh;
        playerGps?.Refresh(frame, fresh);
        toolbarStates?.Refresh(fresh ? connectedTelemetryProcess : null, String(frame, "ToolbarSession"),
            Bool(frame, "MultiplayerPlaytest") == true);
        var player = Member(frame, "Player");
        var activity = playerHistory.Observe(String(frame, "WorldId"), player);
        UpdatePlayerNotes();
        // Keep linked notebooks live even when the Player Management window is closed.
        UpdateNoteBoards(frame,fresh);
        if (playerText == null) return;
        liveStatus?.Update(player,activity,String(frame,"WorldId"),fresh);
        SetFactionAvailability(frame);
        if (factionTab?.IsEnabled == true) RefreshFaction(String(frame,"WorldId"));
        RenderJournal(activity, String(frame, "WorldId"), String(player, "Identity"));
        if (activity == null)
        {
            playerText.Text = "Connect to a save with an active player to view its activity.";
            return;
        }
        var lines = new List<string>
        {
            $"{Display("WorldType")}  ·  OCS tracking since {activity.Started.ToLocalTime():d}",
            $"Time on foot  {Duration(activity.Seconds.GetValueOrDefault("On foot"))}",
            $"Time in zero gravity  {Duration(activity.Seconds.GetValueOrDefault("Zero gravity"))}",
            $"Deaths observed by OCS  {(activity.HasLifeData ? activity.Deaths.ToString() : "Unavailable")}",
            "",
            fresh ? $"Current grid  {Display("Grid")}" : "Last reported location and mission",
            $"Planet  {Display("Planet")}",
            $"Sector  {Display("Sector")}",
            $"Gravity  {ReadState("InGravity", "In gravity", "Zero gravity")}",
            $"Current mission  {Display("Mission")}"
        };
        if (Member(player, "Objectives") is { ValueKind: JsonValueKind.Array } objectives)
        {
            lines.Add("");
            lines.Add("Current mission objectives");
            if (objectives.GetArrayLength() == 0) lines.Add("No objectives reported");
            foreach (var objective in objectives.EnumerateArray())
                lines.Add($"{String(objective, "Id")}  ·  {String(objective, "State")}");
        }
        foreach (var (prefix, heading) in new[] { ("Grid/", "Time by grid"), ("Planet/", "Time by planet"), ("Sector/", "Time by sector") })
        {
            lines.Add("");
            lines.Add(heading);
            var entries = activity.Seconds.Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderByDescending(entry => entry.Value).ToArray();
            if (entries.Length == 0) lines.Add("No time recorded");
            foreach (var entry in entries) lines.Add($"{entry.Key[prefix.Length..]}  {Duration(entry.Value)}");
        }
        var text = string.Join(Environment.NewLine, lines);
        if (playerText.Text != text) playerText.Text = text;

        string ReadState(string field, string yes, string no) =>
            Bool(player, field) is bool state ? (state ? yes : no) : "Unavailable";
        string Display(string field) => String(player, field) is { Length: > 0 } value ? value : "Unavailable";
    }

    private void RenderJournal(PlayerHistory.Activity? activity, string world, string identity)
    {
        string key = activity == null ? "" : $"{world}/{identity}/{activity.Revision}";
        if (journalKey == key || journal == null || sessions == null || deaths == null) return;
        journalKey = key;
        foreach (var section in new[]{ sessions, journal, deaths })
        {
            section.Children.Clear();
            if (activity == null)
                section.Children.Add(new TextBlock { Text="Connect to a save to view its history.", TextWrapping=TextWrapping.Wrap });
        }
        if (activity == null) return;
        var panel = sessions;
        if (activity.Sessions.Count == 0) Line("No sessions recorded yet.");
        foreach (var session in activity.Sessions.AsEnumerable().Reverse())
            Line($"{session.Start.ToLocalTime():g} · {Duration(session.Seconds)} · {session.Deaths} observed deaths" +
                $"\nGrids: {string.Join(", ", session.Grids.DefaultIfEmpty("—"))}" +
                $"\nSectors: {string.Join(", ", session.Sectors.DefaultIfEmpty("—"))}");

        panel = journal;
        if (activity.Visits.Count == 0) Line("No planets or sectors recorded yet.");
        foreach (var visit in activity.Visits.Values.OrderByDescending(visit => visit.Last))
        {
            Line($"{visit.Kind} · {visit.Name}\nFirst seen {visit.First.ToLocalTime():g} · Last seen {visit.Last.ToLocalTime():g}");
            if (visit.Point is { } point)
                GpsButtons($"Visit · {visit.Name}", point);
            else
                Button("Search GPS", () => OpenGps(visit.Name));
        }

        panel = deaths;
        if (activity.DeathLog.Count == 0) Line("No death entries recorded yet.");
        foreach (var death in activity.DeathLog.AsEnumerable().Reverse())
        {
            Line($"{death.Time.ToLocalTime():g} · {(death.Point == null ? "Position unavailable" : "Last known position before death")}");
            if (death.Point is { } point)
                GpsButtons($"Recovery · {death.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}", point);
        }

        void GpsButtons(string name, PlayerHistory.Point point)
        {
            Button(name.StartsWith("Recovery", StringComparison.Ordinal) ? "Create Recovery GPS" : "Create Visit GPS", () =>
            {
                var gps = Member(playerFrame, "Gps");
                if (String(playerFrame, "WorldId") != world ||
                    String(Member(playerFrame, "Player"), "Identity") != identity ||
                    String(gps, "WorldId") != world ||
                    Bool(gps, "CanEdit") == false ||
                    !Navigation.Send(gps, "Add", name: name, x: point.X, y: point.Y, z: point.Z, visible: true))
                    MessageBox.Show(playerWindow!, "GPS editing is unavailable or busy. Try again when connected to this save.", "GPS");
            });
            Button("Find in GPS", () => OpenGps(name));
        }

        void OpenGps(string query)
        {
            if (String(playerFrame, "WorldId") != world) return;
            if (gpsTab == null || playerGps == null) return;
            gpsTab.IsSelected = true;
            playerGps.Search(world,query);
        }

        void Line(string text) => panel.Children.Add(new TextBlock
        {
            Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });

        void Button(string label, Action action)
        {
            var button = new Button
            {
                Content = new TextBlock { Text=label, TextWrapping=TextWrapping.Wrap }, Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(32, 52, 70)),
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 6)
            };
            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }
    }

    private static string Duration(double seconds)
    {
        var elapsed = TimeSpan.FromSeconds(seconds);
        return $"{(int)elapsed.TotalHours} h {elapsed.Minutes:00} m {elapsed.Seconds:00} s";
    }
}

internal sealed class PlayerHistory
{
    internal sealed class Activity
    {
        public string? SaveName { get; set; }
        public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
        public Dictionary<string, double> Seconds { get; set; } = new(StringComparer.Ordinal);
        public bool HasLifeData { get; set; }
        public int Deaths { get; set; }
        public List<Session> Sessions { get; set; } = [];
        public Dictionary<string, Visit> Visits { get; set; } = [];
        public List<Death> DeathLog { get; set; } = [];
        internal long Revision { get; set; }
    }

    internal sealed record Point(double X, double Y, double Z);
    internal sealed record Death(DateTimeOffset Time, Point? Point);
    internal sealed record Visit(string Kind, string Name, DateTimeOffset First)
    {
        public DateTimeOffset Last { get; set; } = First;
        public Point? Point { get; set; }
    }
    internal sealed record Session(DateTimeOffset Start)
    {
        public double Seconds { get; set; }
        public int Deaths { get; set; }
        public HashSet<string> Grids { get; set; } = [];
        public HashSet<string> Sectors { get; set; } = [];
    }

    private readonly string path;
    private readonly Dictionary<string, Activity> saves;
    private string? lastKey;
    private long previousTime;
    private bool? previousLife;
    private Point? previousPosition;
    private Session? session;
    private long nextDisplay;
    private long nextSave;
    private bool dirty;

    internal PlayerHistory(string path)
    {
        this.path = path;
        try { saves = JsonSerializer.Deserialize<Dictionary<string, Activity>>(File.ReadAllText(path)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { saves = []; }
    }

    internal IEnumerable<(string Id, string? Name)> KnownWorlds() =>
        saves.Select(item => (item.Key.Split('/')[0], item.Value.SaveName));

    // Legacy Home records did not include the character. Only recover one
    // when the journal identifies a single owner for that world.
    internal bool OwnsHome(string world, string identity, string save)
    {
        string key = world + "/" + identity;
        return saves.TryGetValue(key, out var entry) &&
            (save.Length == 0 || entry.SaveName == save) &&
            !saves.Keys.Any(other => other != key && other.StartsWith(world + "/", StringComparison.Ordinal));
    }

    internal Activity? Observe(string world, JsonElement? player)
    {
        string identity = String(player, "Identity");
        var sample = Member(player, "Sample");
        if (world.Length == 0 || identity.Length == 0 || sample is not { ValueKind: JsonValueKind.Number } time ||
            !time.TryGetInt64(out long current))
        {
            lastKey = null;
            previousLife = null;
            previousPosition = null;
            session = null;
            return null;
        }
        string key = $"{world}/{identity}";
        if (!saves.TryGetValue(key, out var activity))
        {
            saves[key] = activity = new Activity();
            dirty = true;
        }
        if (lastKey == key && current == previousTime) return activity;
        if (String(player, "SaveName") is { Length: > 0 } name && activity.SaveName != name)
        {
            activity.SaveName = name;
            dirty = true;
        }
        long elapsed = lastKey == key ? current - previousTime : 0;
        bool? alive = Bool(player, "Alive");
        var now = DateTimeOffset.UtcNow;
        var position = Member(player, "Position");
        var point = OptionalNumber(position, "X") is double x && OptionalNumber(position, "Y") is double y &&
            OptionalNumber(position, "Z") is double z && double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z)
            ? new Point(x, y, z) : null;
        if (session == null || elapsed is <= 0 or > 3000)
        {
            session = new Session(now);
            activity.Sessions.Add(session);
            activity.Revision++;
            dirty = true;
        }
        string grid = String(player, "Grid");
        string sector = String(player, "Sector");
        if (grid.Length > 0 && session.Grids.Add(grid)) activity.Revision++;
        if (sector.Length > 0 && session.Sectors.Add(sector)) activity.Revision++;
        if (alive != false)
        {
            VisitLocation("Planet", String(player, "Planet"));
            VisitLocation("Sector", sector);
        }

        void VisitLocation(string kind, string name)
        {
            if (name.Length == 0) return;
            string visitKey = $"{kind}/{name}";
            if (!activity.Visits.TryGetValue(visitKey, out var visit))
            {
                activity.Visits.Add(visitKey, visit = new Visit(kind, name, now));
                activity.Revision++;
            }
            visit.Last = now;
            if (visit.Point == null && point != null)
            {
                visit.Point = point;
                activity.Revision++;
            }
            dirty = true;
        }
        if (alive.HasValue)
        {
            if (!activity.HasLifeData) dirty = true;
            activity.HasLifeData = true;
            if (elapsed is > 0 and <= 3000 && previousLife == true && alive == false)
            {
                activity.Deaths++;
                session.Deaths++;
                activity.DeathLog.Add(new Death(now, previousPosition));
                activity.Revision++;
                dirty = true;
            }
        }
        previousLife = alive;
        previousPosition = point;
        previousTime = current;
        lastKey = key;
        if (elapsed is > 0 and <= 3000)
        {
            double seconds = elapsed / 1000d;
            session.Seconds += seconds;
            Add("Save");
            if (Bool(player, "OnFoot") == true) Add("On foot");
            if (Bool(player, "InGravity") == false) Add("Zero gravity");
            AddLocation("Grid");
            AddLocation("Planet");
            AddLocation("Sector");
            dirty = true;

            void Add(string category) => activity.Seconds[category] = activity.Seconds.GetValueOrDefault(category) + seconds;
            void AddLocation(string category)
            {
                string name = String(player, category);
                if (name.Length > 0) Add($"{category}/{name}");
            }
        }
        if (Environment.TickCount64 >= nextDisplay)
        {
            activity.Revision++;
            nextDisplay = Environment.TickCount64 + 60000;
        }
        if (Environment.TickCount64 >= nextSave) Save();
        return activity;
    }

    internal void Save()
    {
        if (!dirty) return;
        nextSave = Environment.TickCount64 + 15000;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(saves));
            File.Move(path + ".tmp", path, overwrite: true);
            dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
