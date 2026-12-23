using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private sealed record RemoteChoice(string Id, string Name);
    private sealed record RemoteSnapshot(int ProcessId, long Sample, string? SeatId, RemoteChoice[] Choices, Report? Panel, string? Status = null);
    private readonly TabControl managementTabs;
    private const int RemotePageId = 3;
    private bool OnRemotePage => gridPagesById[RemotePageId].IsSelected;
    private readonly StackPanel remoteHeader = new() { Visibility = Visibility.Collapsed };
    private readonly ComboBox remotePicker = new() { MaxDropDownHeight = 320, MinHeight = 32 };
    private readonly TextBlock remoteHint = new() { TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 6, 0, 8) };
    private bool updatingPicker;
    private string? remoteStatus;
    private JsonElement? latestLocalFrame;
    private readonly DispatcherTimer remoteTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private string remoteBase => commandPath[..^".control-panel-command.json".Length];
    private string? remoteSeat;
    private int? remoteProcess;
    private long remoteSample;
    private int remoteGeneration;
    private DateTime lastRemoteWrite;
    private bool readingRemote;
    private RemoteChoice[] remoteChoices = [];
    private RemoteChoice? remoteGrid;
    private bool RemoteFresh => remoteSample > 0 && Environment.TickCount64 - remoteSample is >= 0 and < 500;
    internal bool RemotePanelVisible => RemoteGridFeature.Available && IsVisible && WindowState != WindowState.Minimized && OnRemotePage &&
        remoteSeat != null && remoteProcess != null;
    internal string? RemoteGridId => RemotePanelVisible ? remoteGrid?.Id : null;
    internal string? RemoteSeatId => RemotePanelVisible ? remoteSeat : null;
    internal event Action? RemoteDemandChanged;

    private static bool HasRemoteToken(JsonElement panel) =>
        panel.TryGetProperty("RemoteToken", out var token) && token.ValueKind != JsonValueKind.Null;

    internal static void CheckRemotePanel(string screenshot)
    {
        var w = new GridControlPanelWindow(screenshot + ".control-panel-command.json", new(), () => {})
        {
            ShowActivated=false, ShowInTaskbar=false, Left=-3200, Top=20, WindowStartupLocation=WindowStartupLocation.Manual
        };
        try
        {
            w.Show();
            w.UpdateLayout();
            w.CheckShipMap();
            w.Refresh(JsonSerializer.SerializeToElement(new { SeatId="seat", SeatOccupied=true }), "Connected", 92);
            foreach (int tab in new[] { 0, 1, 2 })
            {
                w.managementTabs.SelectedIndex = tab;
                w.UpdateLayout();
                if (!w.gridPagesById[RemotePageId].IsVisible || w.RemotePanelVisible || w.remoteTimer.IsEnabled)
                    throw new InvalidDataException("Remote navigation or telemetry demand failed.");
            }
            if (!RemoteGridFeature.Available)
            {
                var tab = w.gridPagesById[RemotePageId];
                if (w.managementTabs.Items[w.managementTabs.Items.Count - 1] != tab)
                    throw new InvalidDataException("Disabled remote access should follow all available grid tools.");
                w.RestoreView(new GridManagementView { Tab = RemotePageId });
                if (tab.IsEnabled || tab.Header is not StackPanel label ||
                    !label.Children.OfType<TextBlock>().Any(t => t.Text == "(Coming Soon)" && t.Foreground == Brushes.Yellow) ||
                    w.managementTabs.SelectedIndex != 0 || w.RemotePanelVisible || w.remoteTimer.IsEnabled ||
                    w.RemoteGridId != null || w.RemoteSeatId != null)
                    throw new InvalidDataException("Remote placeholder or saved tab fallback failed.");
                return;
            }
            w.managementTabs.SelectedItem = w.gridPagesById[RemotePageId];
            w.UpdateLayout();
            if (!w.remotePicker.IsVisible || !w.remoteTimer.IsEnabled || w.report != null)
                throw new InvalidDataException("Remote page did not open with an empty Control Panel.");
            var target = new RemoteChoice("station","Station");
            long now = Environment.TickCount64;
            w.AcceptRemote(new(92,now-12,"seat",[target],null));
            w.remotePicker.SelectedIndex = 0;
            w.AcceptRemote(new(92,now-10,"seat",[target],new("station","seat|station",[],[],null,null,RemoteToken:"test")));
            if (w.RemoteGridId != "station" || w.report?.RemoteToken != "test")
                throw new InvalidDataException("Remote panel selection failed.");
            w.AcceptRemote(new(92,now-8,"seat",[],null));
            if (w.remoteGrid != null || w.report != null || w.remotePicker.Items.Count != 0)
                throw new InvalidDataException("Revocation failed to clear the remote grid.");
            foreach (RemoteSnapshot refused in new RemoteSnapshot[]{
                new(92,now-700,"seat",[target],null), new(91,now,"seat",[target],null), new(92,now,"old",[target],null)})
            {
                w.AcceptRemote(refused);
                if (w.remoteChoices.Length > 0) throw new InvalidDataException("Invalid remote offer.");
            }
            w.Refresh(JsonSerializer.SerializeToElement(new { WorldId="save", SeatOccupied=false,
                Player = new { Identity="123", Alive=true, OnFoot=true } }), "Connected", 92);
            w.AcceptRemote(new(92, Environment.TickCount64, "save/suit/123", [target], null));
            w.remotePicker.SelectedIndex = 0;
            if (w.RemoteGridId != "station" || w.RemoteSeatId != "save/suit/123")
                throw new InvalidDataException("On-foot grid selection failed.");
            w.managementTabs.SelectedIndex = 1;
            if (w.RemotePanelVisible || w.remoteTimer.IsEnabled || w.remoteGrid != null)
                throw new InvalidDataException("Cargo should not request the remote Control Panel.");
            w.managementTabs.SelectedIndex = 0;
            w.UpdateLayout();
            if (!w.map.IsVisible || w.remotePicker.IsVisible) throw new InvalidDataException("Local panel did not return.");
        }
        finally { w.Close(); }
    }

    private StackPanel BuildControlSidebar()
    {
        var sidebar = new StackPanel();
        sidebar.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 10) });
        sidebar.Children.Add(new TextBlock { Text = "Equipment filters", Foreground = Muted,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 0, 0, 10) });
        remoteTimer.Tick += (_, _) => ReadRemotePanel();
        return sidebar;
    }

    private FrameworkElement BuildRemoteSelector()
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new Label { Content = "_Remote grid", Target = remotePicker, Foreground = Text,
            Padding = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(remotePicker);
        remoteHeader.Children.Add(row);
        remoteHeader.Children.Add(remoteHint);
        remotePicker.DropDownOpened += (_, _) => { if (!RemoteFresh) ClearRemote(); };
        remotePicker.SelectionChanged += (_, _) =>
        {
            if (updatingPicker || remotePicker.SelectedIndex < 0 || pending != null) return;
            if (!RemoteFresh || !RemotePanelVisible) { ClearRemote(); return; }
            remoteGrid = remoteChoices[remotePicker.SelectedIndex];
            feedback = null;
            RefreshPanel(null);
            UpdateRemoteHint();
            RemoteDemandChanged?.Invoke();
        };
        return remoteHeader;
    }

    private void UpdateRemoteHint()
    {
        if (!OnRemotePage) return;
        remoteHint.Text = !live || remoteProcess == null ? "Connect to a running game to check remote access." :
            gridManagementUnavailable ?? (remoteSeat == null ? "Enter a control seat or activate your suit antenna on foot." :
            !RemoteFresh ? "Waiting for the SE2 antenna and permission check…" :
            remoteStatus ?? (remoteChoices.Length == 0 ? "No accessible grids in two-way antenna range." :
            remoteGrid == null ? "Select an owned or shared grid. Only broadcasting grids with control access appear." :
            report == null ? "Checking the selected grid…" :
            "Remote Control Panel connected. Cargo and Power Management stay on your seated grid."));
    }

    private void PopulateRemotePicker()
    {
        updatingPicker = true;
        try
        {
            var duplicateNames = remoteChoices.GroupBy(c => c.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            remotePicker.ItemsSource = remoteChoices.Select(c =>
                string.IsNullOrWhiteSpace(c.Name) ? $"Grid · {c.Id.Split('/').Last()}" :
                duplicateNames.Contains(c.Name) ? $"{c.Name} · {c.Id.Split('/').Last()}" : c.Name).ToArray();
            remotePicker.SelectedIndex = Array.FindIndex(remoteChoices, c => c.Id == remoteGrid?.Id);
            remotePicker.IsEnabled = remoteChoices.Length > 0 && pending == null;
        }
        finally { updatingPicker = false; }
        UpdateRemoteHint();
    }

    private void UpdateRemoteDemand()
    {
        if (RemotePanelVisible) remoteTimer.Start();
        else StopRemoteReader();
        UpdateRemoteHint();
        RemoteDemandChanged?.Invoke();
    }

    private void UpdateRemoteContext(JsonElement? frame, int? process)
    {
        var seat = MfdDisplayWindow.String(frame, "SeatId");
        if (string.IsNullOrEmpty(seat) || MfdDisplayWindow.Bool(frame, "SeatOccupied") == false)
        {
            var player = MfdDisplayWindow.Member(frame, "Player");
            string world = MfdDisplayWindow.String(frame, "WorldId");
            string identity = MfdDisplayWindow.String(player, "Identity");
            seat = MfdDisplayWindow.Bool(player, "OnFoot") == true && MfdDisplayWindow.Bool(player, "Alive") != false &&
                world.Length > 0 && identity.Length > 0 ? $"{world}/suit/{identity}" : null;
        }
        if (seat == remoteSeat && process == remoteProcess) return;
        StopRemoteReader();
        remoteSeat = seat;
        remoteProcess = process;
        UpdateRemoteDemand();
    }

    private void StopRemoteReader()
    {
        remoteGeneration++;
        lastRemoteWrite = default;
        remoteTimer.Stop();
        remotePicker.IsDropDownOpen = false;
        ClearRemote();
    }

    private void ClearRemote()
    {
        remoteChoices = [];
        remoteStatus = null;
        remoteSample = 0;
        if (remoteGrid != null)
        {
            remoteGrid = null;
            pending = null;
            feedback = null;
            RefreshPanel(null);
            RemoteDemandChanged?.Invoke();
        }
        PopulateRemotePicker();
    }

    private async void ReadRemotePanel()
    {
        if (!RemoteFresh && (remoteGrid != null || remoteChoices.Length > 0)) ClearRemote();
        if (readingRemote || remoteProcess == null || remoteSeat == null || !RemotePanelVisible) return;
        readingRemote = true;
        int generation = remoteGeneration;
        string path = remoteBase + ".remote.json";
        try
        {
            var previous = lastRemoteWrite;
            var (written, update) = await Task.Run(() =>
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var timestamp = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                return (timestamp, timestamp == previous ? null : JsonSerializer.Deserialize<RemoteSnapshot>(stream));
            });
            if (generation == remoteGeneration && RemotePanelVisible && written != previous)
            {
                lastRemoteWrite = written;
                AcceptRemote(update);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (generation == remoteGeneration && !RemoteFresh) ClearRemote();
        }
        finally { readingRemote = false; }
    }

    private void AcceptRemote(RemoteSnapshot? update)
    {
        if (!RemotePanelVisible || update?.Choices == null || update.ProcessId != remoteProcess || update.SeatId != remoteSeat ||
            Environment.TickCount64 - update.Sample is < 0 or >= 500)
        {
            ClearRemote();
            return;
        }
        if (update.Sample <= remoteSample) return;
        remoteSample = update.Sample;
        remoteStatus = update.Status;
        if (!remoteChoices.SequenceEqual(update.Choices))
        {
            remoteChoices = update.Choices;
            PopulateRemotePicker();
        }
        UpdateRemoteHint();
        if (remoteGrid == null) return;
        var choice = remoteChoices.FirstOrDefault(item => item.Id == remoteGrid.Id);
        if (choice == null)
        {
            remoteGrid = null;
            pending = null;
            feedback = null;
            RefreshPanel(null);
            UpdateRemoteHint();
            RemoteDemandChanged?.Invoke();
            return;
        }
        remoteGrid = choice;
        var panel = update.Panel;
        if (panel is not { RemoteToken.Length: > 0, Items: not null, Groups: not null } ||
            panel.GridId != choice.Id || panel.SeatId != remoteSeat + "|" + choice.Id)
            panel = null;
        RefreshPanel(null, panel);
        UpdateRemoteHint();
    }
}
