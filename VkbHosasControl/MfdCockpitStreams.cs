using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private sealed record StreamScreen(string Id, string Name, string? Page)
    {
        public string Label => Page == null ? Name : $"{Name} · {Page}";
    }

    private Button? streamButton;
    private TextBlock? streamFeedback;
    private WrapPanel? streamControls;
    private string? pendingStream;
    private string? pendingStreamContext;
    private long streamSentAt;

    private UIElement BuildCockpitStreamControls()
    {
        streamButton = NavigationButton("Stream to Cockpit", ChooseCockpitStream);
        streamFeedback = Label("", Muted, 11);
        streamFeedback.MaxWidth = 270;
        streamFeedback.TextWrapping = TextWrapping.Wrap;
        streamFeedback.VerticalAlignment = VerticalAlignment.Center;
        streamControls = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        streamControls.Children.Add(streamButton);
        streamControls.Children.Add(streamFeedback);
        return streamControls;
    }

    private static bool IsCockpitTextPage(string page) =>
        page is "Systems" or "Cargo" or "Mining" or "Connected Grids" or "Radio" or "GPS" or "Combat";

    private void RefreshCockpitStreamControls()
    {
        if (streamControls == null || streamButton == null || streamFeedback == null) return;
        var report = Member(frame, "CockpitStreams");
        streamControls.Visibility = navigation != null && IsCockpitTextPage(settings.Page)
            ? Visibility.Visible : Visibility.Collapsed;
        string context = String(report, "Context");
        if (pendingStream != null && context != pendingStreamContext)
        {
            pendingStream = null;
            streamFeedback.Text = "";
        }
        if (pendingStream != null && String(report, "CommandId") == pendingStream)
        {
            pendingStream = null;
            streamFeedback.Text = String(report, "Message");
        }
        if (pendingStream != null && Environment.TickCount64 - streamSentAt > 10000)
        {
            pendingStream = null;
            streamFeedback.Text = "SE2 did not confirm the request.";
        }
        streamButton.IsEnabled = pendingStream == null;
        streamButton.ToolTip = CockpitStreamUnavailable(report) ?? "Send this page to a cockpit or grid LCD.";
        ToolTipService.SetShowOnDisabled(streamButton, true);
    }

    private void ChooseCockpitStream()
    {
        var report = Member(frame, "CockpitStreams");
        string context = String(report, "Context");
        string page = settings.Page;
        if (CockpitStreamUnavailable(report) is { } reason)
        {
            MessageBox.Show(this, reason, "Stream to Cockpit", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (navigation == null ||
            Member(report, "Screens") is not { ValueKind: JsonValueKind.Array } available) return;
        var screens = available.EnumerateArray().Select(screen => new StreamScreen(String(screen, "Id"),
            String(screen, "Name"), String(screen, "Page") is { Length: > 0 } assigned ? assigned : null)).ToArray();
        var picker = new ComboBox
        {
            ItemsSource = screens, DisplayMemberPath = nameof(StreamScreen.Label),
            SelectedItem = screens.FirstOrDefault(screen => screen.Page == page) ?? screens.FirstOrDefault(),
            MinHeight = 30, Margin = new Thickness(0, 8, 0, 12)
        };
        var dialog = new Window
        {
            Owner = this, Title = $"Stream {page} to Cockpit", Width = 510, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Background = Shell, Foreground = Ink
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        var hint = Label("Choose a screen on the current grid. OCS saves the assignment for this cockpit and updates that LCD while you are seated.", Ink, 12);
        hint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(hint);
        panel.Children.Add(picker);
        var actions = new WrapPanel();
        var assign = NavigationButton("Start Stream", () => Send(page));
        var stop = NavigationButton("Stop Stream", () => Send(null));
        var previous = NavigationButton("Previous Page", () => Send(null, -1));
        var next = NavigationButton("Next Page", () => Send(null, 1));
        var cancel = NavigationButton("Close", dialog.Close);
        actions.Children.Add(assign);
        actions.Children.Add(stop);
        actions.Children.Add(previous);
        actions.Children.Add(next);
        actions.Children.Add(cancel);
        panel.Children.Add(actions);
        var feedback = Label("", Muted, 11);
        feedback.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(feedback);
        dialog.Content = panel;
        picker.SelectionChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        refresh.Tick += (_, _) =>
        {
            var latest = Member(frame, "CockpitStreams");
            if (String(latest, "Context") == context &&
                Member(latest, "Screens") is { ValueKind: JsonValueKind.Array } current)
            {
                var changed = current.EnumerateArray().Select(item => new StreamScreen(String(item, "Id"), String(item, "Name"),
                    String(item, "Page") is { Length: > 0 } assigned ? assigned : null)).ToArray();
                if (!screens.SequenceEqual(changed))
                {
                    string? selectedId = (picker.SelectedItem as StreamScreen)?.Id;
                    screens = changed;
                    picker.ItemsSource = screens;
                    picker.SelectedItem = screens.FirstOrDefault(item => item.Id == selectedId) ?? screens.FirstOrDefault();
                }
            }
            feedback.Text = streamFeedback?.Text ?? "";
            UpdateButtons();
        };
        refresh.Start();
        try { dialog.ShowDialog(); }
        finally { refresh.Stop(); }

        void UpdateButtons()
        {
            var screen = picker.SelectedItem as StreamScreen;
            bool ready = pendingStream == null && IsNavigationFrameFresh &&
                String(Member(frame, "CockpitStreams"), "Context") == context;
            assign.IsEnabled = ready && screen != null;
            stop.IsEnabled = previous.IsEnabled = next.IsEnabled = ready && screen?.Page != null;
        }

        void Send(string? selectedPage, int direction = 0)
        {
            if (pendingStream != null) return;
            if (picker.SelectedItem is not StreamScreen screen) return;
            if (!IsNavigationFrameFresh || String(Member(frame, "CockpitStreams"), "Context") != context)
            {
                MessageBox.Show(dialog, "You left the cockpit. Close the picker and reopen it from the current seat.", dialog.Title);
                return;
            }
            if (selectedPage != null && MessageBox.Show(dialog,
                    $"Use {screen.Name} for the {selectedPage} feed? OCS will take over the LCD text while streaming.",
                    dialog.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            try
            {
                pendingStream = navigation.SendCockpitStream(context, screen.Id, selectedPage, cockpitSlot, direction);
                pendingStreamContext = context;
                streamSentAt = Environment.TickCount64;
                streamFeedback!.Text = "Waiting for SE2…";
                if (direction == 0) dialog.Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(dialog, "Could not queue the request. Wait for the current request or return to the cockpit.", dialog.Title);
            }
        }
    }

    private string? CockpitStreamUnavailable(JsonElement? report)
    {
        if (!IsNavigationFrameFresh)
            return "OCS needs live telemetry from Space Engineers 2. Launch the game from OCS and take a control seat.";
        if (String(report, "Context").Length == 0)
            return String(report, "Message") is { Length: > 0 } reason ? reason : "Take a control seat on the grid with the LCD.";
        return Member(report, "Screens") is { ValueKind: JsonValueKind.Array } screens && screens.GetArrayLength() > 0
            ? null : "No supported LCD surfaces were found on the current grid.";
    }
}
