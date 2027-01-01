using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal static partial class BindingReview
{
    private static string? ReadText(JsonObject row, string name) =>
        row[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? ReadNumber(JsonObject row, string name) =>
        row[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    internal static IEnumerable<(string Action, string Input)> Assignments(Profile profile)
    {
        if (profile.Data["Buttons"] is JsonArray buttons)
        {
            foreach (var row in buttons.OfType<JsonObject>())
            {
                if (ReadText(row, "Action") is not { Length: > 0 } action) continue;
                var device = ReadText(row, "Device") ?? "Controller";
                var control = row switch
                {
                    _ when ReadNumber(row, "Hat") is int hat =>
                        $"POV {hat} / {(ReadNumber(row, "Angle") ?? 0) / 100d:g}°",
                    _ when ReadText(row, "Axis") is string axis && ReadNumber(row, "Direction") is int direction =>
                        $"Axis {axis} {(direction < 0 ? "−" : "+")}",
                    _ when ReadNumber(row, "Button") is int button => $"Button {button}",
                    _ => null
                };
                if (control != null) yield return (GameActions.ButtonToken(action), $"{device} · {control} · {Press(row)}");
            }
        }
        if (profile.Data["KeyboardBindings"] is JsonArray keys)
        {
            foreach (var row in keys.OfType<JsonObject>())
                if (ReadText(row, "Action") is { Length: > 0 } action && ReadNumber(row, "VirtualKey") is int key)
                    yield return (GameActions.ButtonToken(action), $"Keyboard · {MfdBinding.KeyName(key)} · {Press(row)}");
        }
        if (profile.Data["Axes"] is JsonObject axes)
        {
            foreach (var (action, value) in axes)
                if (value is JsonObject row && ReadText(row, "Axis") is string axis)
                    yield return (action, $"{ReadText(row, "Device")} · Axis {axis} · Analog");
        }
    }

    private static string Press(JsonObject row) =>
        ReadText(row,"Press") == SE2VkbHosas.ButtonGesture.ShipHold ? "Ship hold" :
            SE2VkbHosas.ButtonGesture.Mode(ReadText(row, "Press")) + " press";

    internal static string Report(Profile profile)
    {
        var matches = Assignments(profile)
            .Where(binding => binding.Action != "Unassigned")
            .GroupBy(binding => GameActions.Token(binding.Action), StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .OrderBy(group => GameActions.Display(group.Key), StringComparer.CurrentCultureIgnoreCase)
            .Select(group => GameActions.Display(group.Key) + Environment.NewLine
                + string.Join(Environment.NewLine, group.Select(binding => "  " + binding.Input)))
            .ToArray();
        return matches.Length == 0 ? "No duplicate action assignments found."
            : string.Join(Environment.NewLine + Environment.NewLine, matches);
    }

    internal static void Show(Profile profile, Window owner)
    {
        var background = (Brush)Application.Current.FindResource("Shell");
        var foreground = (Brush)Application.Current.FindResource("Text");
        var content = new DockPanel { Margin = new Thickness(18) };
        var heading = new TextBlock
        {
            Text = "Shared inputs across OCS and SE2. Check the action context before changing a shortcut. Native actions may also respond with extra modifiers.",
            Foreground = foreground, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(heading, Dock.Top);
        content.Children.Add(heading);
        var close = new Button
        {
            Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(close, Dock.Bottom);
        content.Children.Add(close);
        content.Children.Add(new TextBox
        {
            Text = Review(profile), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = background, Foreground = foreground, Padding = new Thickness(10)
        });
        new Window
        {
            Title = "Review Bindings", Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Width = 760, Height = 590, MinWidth = 360, MinHeight = 250,
            Background = background, Foreground = foreground, Content = content
        }.ShowDialog();
    }
}
