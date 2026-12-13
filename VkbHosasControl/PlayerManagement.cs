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
    private TextBlock? playerText;

    internal void OpenPlayerManagement(Window owner)
    {
        if (playerWindow is { } existing)
        {
            existing.Activate();
            return;
        }
        playerText = new TextBlock { Foreground = Brushes.White, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap };
        playerWindow = new Window
        {
            Title = "SE2OCS Player Management", Owner = owner, Width = 640, Height = 580,
            MinWidth = 360, MinHeight = 240, Background = new SolidColorBrush(Color.FromRgb(17, 24, 34)),
            Content = new ScrollViewer { Content = playerText, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        playerWindow.Closed += (_, _) => { playerWindow = null; playerText = null; };
        playerWindow.Show();
        Refresh();
    }

    private void RefreshPlayerManagement(JsonElement? frame)
    {
        var player = Member(frame, "Player");
        var activity = playerHistory.Observe(String(frame, "WorldId"), player);
        if (playerText == null) return;
        if (activity == null)
        {
            playerText.Text = "Connect to a save with an active player to view its activity.";
            return;
        }
        var lines = new List<string>
        {
            $"{Display("SaveName")}  ·  {Display("WorldType")}",
            $"OCS tracking since {activity.Started.ToLocalTime():d}",
            "",
            $"Time in save  {Duration(activity.Seconds.GetValueOrDefault("Save"))}",
            $"Time on foot  {Duration(activity.Seconds.GetValueOrDefault("On foot"))}",
            $"Time in zero gravity  {Duration(activity.Seconds.GetValueOrDefault("Zero gravity"))}",
            $"Deaths observed by OCS  {(activity.HasLifeData ? activity.Deaths.ToString() : "Unavailable")}",
            "",
            $"Current mission  {Display("Mission")}",
            "Almagest progression  Unavailable"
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

        string Display(string field) => String(player, field) is { Length: > 0 } value ? value : "Unavailable";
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
        public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
        public Dictionary<string, double> Seconds { get; set; } = new(StringComparer.Ordinal);
        public bool HasLifeData { get; set; }
        public int Deaths { get; set; }
    }

    private readonly string path;
    private readonly Dictionary<string, Activity> saves;
    private string? lastKey;
    private long previousTime;
    private bool? previousLife;
    private long nextSave;
    private bool dirty;

    internal PlayerHistory(string path)
    {
        this.path = path;
        try { saves = JsonSerializer.Deserialize<Dictionary<string, Activity>>(File.ReadAllText(path)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { saves = []; }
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
            return null;
        }
        string key = $"{world}/{identity}";
        if (!saves.TryGetValue(key, out var activity))
        {
            saves[key] = activity = new Activity();
            dirty = true;
        }
        if (lastKey == key && current == previousTime) return activity;
        long elapsed = lastKey == key ? current - previousTime : 0;
        bool? alive = Bool(player, "Alive");
        if (alive.HasValue)
        {
            if (!activity.HasLifeData) dirty = true;
            activity.HasLifeData = true;
            if (elapsed is > 0 and <= 3000 && previousLife == true && alive == false)
            {
                activity.Deaths++;
                dirty = true;
            }
        }
        previousLife = alive;
        previousTime = current;
        lastKey = key;
        if (elapsed is > 0 and <= 3000)
        {
            double seconds = elapsed / 1000d;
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
