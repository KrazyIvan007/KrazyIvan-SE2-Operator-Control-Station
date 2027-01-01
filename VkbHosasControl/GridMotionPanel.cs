using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private sealed record MotionReport(string Kind, string? Blocked, string? Token, string? Notice = null,
        string? SavedKind = null);
    private sealed record MotionChange(string Grid, string Seat, string Token, string From, string To);

    private readonly Border motionPanel = new()
    {
        Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 7, 10, 7),
        Visibility = Visibility.Collapsed
    };
    private readonly TextBlock motionLabel = new()
    {
        Foreground = (Brush)Application.Current.FindResource("Accent"), FontWeight = FontWeights.SemiBold,
        FontSize = 15, TextWrapping = TextWrapping.Wrap
    };
    private readonly TextBlock motionHint = new()
    {
        Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
    };
    private readonly TextBlock guestMotionNotice = new()
    {
        Text = "(Coming Soon)", Foreground = Brushes.Yellow,
        TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed
    };
    private readonly Button convertMotion = new();
    private readonly Button rememberMotion = new() { Content="Remember type", Margin=new Thickness(0,0,6,0),
        ToolTip="Save this grid’s current type in this world without converting or unlocking it." };
    private readonly Button confirmMotion = new() { Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button cancelMotion = new() { Content = "Cancel" };
    private MotionChange? proposedMotion;
    private (string Id, string To)? sentMotion;

    private Border BuildGridMotionRow()
    {
        var row = new DockPanel();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        DockPanel.SetDock(actions, Dock.Right);
        actions.Children.Add(rememberMotion);
        actions.Children.Add(convertMotion);
        actions.Children.Add(guestMotionNotice);
        actions.Children.Add(confirmMotion);
        actions.Children.Add(cancelMotion);
        row.Children.Add(actions);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(motionLabel);
        info.Children.Add(motionHint);
        row.Children.Add(info);
        motionPanel.Child = row;
        rememberMotion.Click += (_,_) =>
        {
            if (MotionChoice() is { } choice)
                Send("RememberGridMotion",value:choice.From,expected:choice.From,targetId:choice.Token);
        };
        convertMotion.Click += (_, _) =>
        {
            proposedMotion = MotionChoice();
            if (proposedMotion != null) feedback = null;
            SynchronizeActions();
        };
        cancelMotion.Click += (_, _) =>
        {
            proposedMotion = null;
            RefreshGridMotion();
        };
        confirmMotion.Click += (_, _) =>
        {
            var choice = proposedMotion;
            proposedMotion = null;
            if (choice != null && choice == MotionChoice())
            {
                Send("SetGridMotion", value: choice.To, expected: choice.From, targetId: choice.Token);
                if (pending is { } request) sentMotion = (request.Id, choice.To);
            }
            RefreshGridMotion();
        };
        motionPanel.IsVisibleChanged += (_, _) =>
        {
            if (!motionPanel.IsVisible) proposedMotion = null;
        };
        return motionPanel;
    }

    private MotionChange? MotionChoice()
    {
        if (!live || pending != null || gridManagementUnavailable != null || OnRemotePage || remoteGrid != null ||
            report is not { RemoteToken: null, Motion: { Kind: "Ship" or "Station", Blocked: null, Token.Length: > 0 } state } current ||
            latestLocalFrame is not { } frame || !frame.TryGetProperty("SeatOccupied", out var seated) ||
            seated.ValueKind != JsonValueKind.True || MfdDisplayWindow.String(frame, "SeatId") != current.SeatId ||
            MfdDisplayWindow.String(frame, "GridId") != current.GridId) return null;
        return new(current.GridId, current.SeatId, state.Token, state.Kind, state.Kind == "Ship" ? "Station" : "Ship");
    }

    private void RefreshGridMotion()
    {
        if (pending == null) sentMotion = null;
        bool localPanel = !OnRemotePage && remoteGrid == null && managementTabs.SelectedIndex == 0;
        bool guest = localPanel && live && latestLocalFrame is { } frame &&
            frame.TryGetProperty("MultiplayerPlaytest", out var playtest) && playtest.ValueKind == JsonValueKind.True &&
            frame.TryGetProperty("SeatOccupied", out var occupied) && occupied.ValueKind == JsonValueKind.True &&
            (gridManagementUnavailable != null || report is not { Motion: not null });
        guestMotionNotice.Visibility = guest ? Visibility.Visible : Visibility.Collapsed;
        rememberMotion.Visibility = Visibility.Collapsed;
        if (guest)
        {
            proposedMotion = null;
            motionPanel.Visibility = Visibility.Visible;
            motionLabel.Text = "Grid type";
            motionHint.Text = "Only the host can convert their own grid. Guest conversion is planned.";
            motionHint.Foreground = Muted;
            convertMotion.Content = "Ship ↔ Station";
            convertMotion.IsEnabled = false;
            convertMotion.Visibility = Visibility.Visible;
            confirmMotion.Visibility = cancelMotion.Visibility = Visibility.Collapsed;
            confirmMotion.IsEnabled = false;
            return;
        }
        if (!localPanel || report is not { RemoteToken: null, Motion: { } state })
        {
            proposedMotion = null;
            motionPanel.Visibility = Visibility.Collapsed;
            return;
        }
        motionPanel.Visibility = Visibility.Visible;
        var choice = MotionChoice();
        if (proposedMotion != choice) proposedMotion = null;
        bool confirming = proposedMotion != null;
        rememberMotion.Visibility = !confirming && choice != null && state.SavedKind != state.Kind
            ? Visibility.Visible : Visibility.Collapsed;
        motionLabel.Text = $"Grid type  ·  {state.Kind}";
        motionHint.Text = state.Blocked ?? (confirming
            ? state.Kind == "Ship" ? "Convert to Station? OCS saves this choice automatically for this world."
                : "Convert to Ship? Check lift first in gravity. OCS saves this choice automatically for this world."
            : state.Notice ?? "Conversions apply only to this grid. Docked grids keep their type.");
        if (state.Blocked != null && state.Notice != null) motionHint.Text += " " + state.Notice;
        motionHint.Foreground = confirming ? Text : Muted;
        convertMotion.Content = state.Kind switch
        {
            "Ship" => "Convert to Station",
            "Station" => "Convert to Ship",
            _ => "Convert grid"
        };
        convertMotion.IsEnabled = choice != null;
        convertMotion.Visibility = confirming ? Visibility.Collapsed : Visibility.Visible;
        confirmMotion.Content = $"Confirm {choice?.To}";
        confirmMotion.Visibility = cancelMotion.Visibility = confirming ? Visibility.Visible : Visibility.Collapsed;
        confirmMotion.IsEnabled = confirming;
    }

    private string MotionReceipt(string id, Report current)
    {
        if (sentMotion is not { } sent || sent.Id != id) return "Control Panel updated in SE2.";
        sentMotion = null;
        if (current.Motion?.Kind != sent.To)
            return "SE2 did not retain the requested type. Check the grid and its terrain support.";
        return current.Motion.SavedKind == sent.To
            ? $"Converted to {sent.To} and saved for this world."
            : $"SE2 confirmed conversion to {sent.To}.";
    }
}
