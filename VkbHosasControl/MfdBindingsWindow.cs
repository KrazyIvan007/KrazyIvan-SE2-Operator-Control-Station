using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed class MfdBindingsWindow : Window
{
    private readonly Profile profile;
    private readonly Func<HashSet<MfdButton>> readButtons;
    private readonly Action changed;
    private readonly ComboBox display = new() { ItemsSource = new[] { "MFD 1", "MFD 2", "MFD 3", "MFD 4" }, SelectedIndex = 0 };
    private readonly StackPanel rows = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };
    private readonly DispatcherTimer controllerTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly Se2Binding[] gameBindings;
    private readonly List<Button> editButtons = [];
    private string? captureAction;
    private bool captureKeyboard;
    private HashSet<MfdButton> ignored = [];
    private HashSet<MfdButton> best = [];

    public MfdBindingsWindow(Profile profile, Func<HashSet<MfdButton>> readButtons, Action changed)
    {
        this.profile = profile;
        this.readButtons = readButtons;
        this.changed = changed;
        try { gameBindings = Se2Bindings.Read().Rows; }
        catch { gameBindings = []; }

        Title = "MFD bindings";
        Width = 770;
        Height = 616;
        MinWidth = 620;
        MinHeight = 455;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = ResourceBrush("Text");
        Background = ResourceBrush("Shell");
        FontSize = 14;
        var body = new DockPanel { Margin = new Thickness(18) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "Flight MFD shortcuts", FontSize = 25, Foreground = ResourceBrush("Accent") });
        header.Children.Add(new TextBlock
        {
            Text = "Choose an MFD, then record a key or hold controller buttons together. Shortcuts run while SE2 has focus. Changes are stored in the selected profile.",
            Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap
        });
        if (gameBindings.Length == 0)
            header.Children.Add(new TextBlock
            {
                Text = "SE2’s keyboard controls are unavailable. Conflict checks still use the assignments in this profile.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gold
            });
        display.Width = 130;
        display.HorizontalAlignment = HorizontalAlignment.Left;
        display.Margin = new Thickness(0, 7, 0, 11);
        display.SelectionChanged += (_, _) => { StopCapture(); RenderRows(); };
        header.Children.Add(display);
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);

        var footer = new StackPanel();
        footer.Children.Add(status);
        var close = new Button { Content = "Done", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        body.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = body;
        PreviewKeyDown += CaptureKey;
        controllerTimer.Tick += (_, _) => CaptureButtons();
        Deactivated += (_, _) => StopCapture();
        Closed += (_, _) => StopCapture();
        AppTextSize.FitDialog(this, body, MinWidth);
        RenderRows();
    }

    private Brush ResourceBrush(string key) => (Brush)Application.Current.FindResource(key);

    private void RenderRows()
    {
        var saved = profile.ReadMfdBindings();
        rows.Children.Clear();
        editButtons.Clear();
        foreach (var (action, label) in MfdBinding.Actions)
        {
            var binding = saved.FirstOrDefault(item => item.Display == display.SelectedIndex && item.Action == action);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 9), LastChildFill = true };
            var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var keyboard = new Button { Content = "Keyboard", Margin = new Thickness(4, 0, 0, 0) };
            var controller = new Button { Content = "Controller", Margin = new Thickness(4, 0, 0, 0) };
            var clear = new Button { Content = "Clear", Margin = new Thickness(4, 0, 0, 0), IsEnabled = binding != null };
            keyboard.Click += (_, _) => BeginCapture(action, true);
            controller.Click += (_, _) => BeginCapture(action, false);
            clear.Click += (_, _) => SetBinding(action, null);
            actions.Children.Add(keyboard);
            actions.Children.Add(controller);
            actions.Children.Add(clear);
            editButtons.AddRange([keyboard, controller]);
            if (binding != null) editButtons.Add(clear);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            caption.Children.Add(new TextBlock { Text = binding?.Caption ?? "Unassigned", TextWrapping = TextWrapping.Wrap });
            if (binding != null && ConflictLabel(binding, saved) is { Length: > 0 } conflict)
                caption.Children.Add(new TextBlock { Text = "Conflict: " + conflict, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gold });
            row.Children.Add(caption);
            rows.Children.Add(row);
        }
    }

    private string ConflictLabel(MfdBinding binding, List<MfdBinding> saved)
    {
        string[] presses = ["Single", "Double"];
        var keys = binding.Keys.Select(key => new InputId("keyboard", "Keyboard", key.ToString(CultureInfo.InvariantCulture)));
        var buttons = binding.Buttons.Select(button => new InputId(button.Device, "Button", button.Number.ToString(CultureInfo.InvariantCulture)));
        var actions = keys.Concat(buttons).SelectMany(input => presses.SelectMany(press => profile.Assignments(input, press)))
            .Select(GameActions.Display);
        IEnumerable<string> native = binding.Keys.Length == 0 ? [] : gameBindings.Where(row =>
            new[] { row.Primary, row.Secondary }.SelectMany(value => value.Split(" / ", StringSplitOptions.TrimEntries))
                .Any(control => control.Split(" + ", StringSplitOptions.TrimEntries).Any(component =>
                    string.Equals(NormalizeKey(component), NormalizeKey(MfdBinding.KeyName(binding.Keys[^1])), StringComparison.OrdinalIgnoreCase))))
            .Select(row => "SE2 " + row.Action);
        var overlaps = saved.Where(other => !ReferenceEquals(other, binding) && other.Action != null &&
            (IsSubset(other, binding) || IsSubset(binding, other)))
            .Select(other => $"MFD {other.Display + 1} {MfdBinding.Actions.FirstOrDefault(action => action.Id == other.Action).Label}");
        return string.Join(", ", actions.Concat(native).Concat(overlaps).Distinct());
    }

    private static string NormalizeKey(string key) => key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])
        ? key[1..] : key.Replace(" ", "");

    private static bool IsSubset(MfdBinding a, MfdBinding b)
        => a.Keys.Length + a.Buttons.Length > 0 && a.Keys.All(b.Keys.Contains) && a.Buttons.All(b.Buttons.Contains);

    private void SetBinding(string action, MfdBinding? binding)
    {
        profile.SetMfdBinding(display.SelectedIndex, action, binding);
        changed();
        StopCapture();
        RenderRows();
    }

    private void BeginCapture(string action, bool keyboard)
    {
        StopCapture();
        captureAction = action;
        captureKeyboard = keyboard;
        display.IsEnabled = false;
        foreach (var button in editButtons) button.IsEnabled = false;
        if (keyboard)
        {
            status.Text = "Press a key or a shortcut with Ctrl, Alt, Shift, or Windows. Esc cancels.";
            return;
        }
        try
        {
            ignored = readButtons();
            controllerTimer.Start();
            status.Text = "Press and hold the buttons together, then release to save. Use Hardware setup → Identify to pair devices. Esc cancels.";
        }
        catch (Exception ex)
        {
            StopCapture();
            status.Text = ex.Message;
        }
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        if (captureAction is not { } action) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { StopCapture(); return; }
        if (!captureKeyboard || e.IsRepeat || key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0) return;
        var modifiers = new List<int>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers.Add(0x11);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers.Add(0x12);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers.Add(0x10);
        if (MainWindow.MfdKeyDown(0x5B)) modifiers.Add(0x5B);
        if (MainWindow.MfdKeyDown(0x5C)) modifiers.Add(0x5C);
        modifiers.Add(virtualKey);
        SetBinding(action, new(display.SelectedIndex, action, modifiers.ToArray(), []));
    }

    private void CaptureButtons()
    {
        if (captureAction is not { } action || captureKeyboard) return;
        try
        {
            var down = readButtons();
            ignored.IntersectWith(down);
            down.ExceptWith(ignored);
            if (down.Count > best.Count)
            {
                best = down;
                status.Text = new MfdBinding(display.SelectedIndex, action, [], down.ToArray()).Caption + " · release to save";
            }
            else if (best.Count > 0 && !down.Overlaps(best))
                SetBinding(action, new(display.SelectedIndex, action, [],
                    best.OrderBy(button => button.Device, StringComparer.OrdinalIgnoreCase).ThenBy(button => button.Number).ToArray()));
        }
        catch (Exception ex)
        {
            StopCapture();
            status.Text = ex.Message;
        }
    }

    private void StopCapture()
    {
        if (captureAction == null) return;
        captureAction = null;
        controllerTimer.Stop();
        ignored = [];
        best = [];
        display.IsEnabled = true;
        foreach (var button in editButtons) button.IsEnabled = true;
        status.Text = "";
    }
}
