using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed class MfdBindingsPage : UserControl
{
    private readonly Profile profile;
    private readonly Func<HashSet<MfdButton>> readButtons;
    private readonly Action changed;
    private readonly ComboBox display = new() { ItemsSource = new[] { "MFD 1", "MFD 2", "MFD 3", "MFD 4" }, SelectedIndex = 0 };
    private readonly StackPanel rows = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };
    private readonly DispatcherTimer controllerTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly Se2Binding[] gameBindings;
    private readonly List<Control> editButtons = [];
    private string? captureAction;
    private bool captureKeyboard;
    private bool captureAlternate;
    private HashSet<MfdButton> ignored = [];
    private HashSet<MfdButton> best = [];

    private readonly ComboBox? selection;
    private readonly (string Id, string Label)[] available;
    private readonly TextBlock explanation = new() { TextWrapping = TextWrapping.Wrap };
    internal string? SelectedAction => selection is { SelectedIndex: >= 0 } ? available[selection.SelectedIndex].Id : null;

    public MfdBindingsPage(Profile profile, Func<HashSet<MfdButton>> readButtons, Action changed,
        Action? done = null, string? context = null, int initialDisplay = 0)
    {
        this.profile = profile;
        this.readButtons = readButtons;
        this.changed = changed;
        available = MfdBinding.Actions.Where(a => context == null || MfdBinding.SetupPage(a.Id) == context).ToArray();
        try { gameBindings = Se2Bindings.Read().Rows; }
        catch { gameBindings = []; }

        Focusable = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Foreground = ResourceBrush("Text");
        Background = ResourceBrush("Shell");
        FontSize = 14;
        PreviewKeyDown += CaptureKey;
        controllerTimer.Tick += (_, _) => CaptureButtons();
        Unloaded += (_, _) => StopCapture();
        LostKeyboardFocus += (_, _) => { if (!IsKeyboardFocusWithin) StopCapture(); };
        display.SelectedIndex = initialDisplay;
        display.SelectionChanged += (_, _) => { StopCapture(); RenderRows(); };
        System.Windows.Automation.AutomationProperties.SetName(display, "Target MFD");
        if (context != null)
        {
            var compact = new StackPanel();
            var line = new DockPanel { Margin = new Thickness(0,0,0,8) };
            line.Children.Add(new TextBlock { Text = "Keybinds", Foreground = ResourceBrush("Accent"),
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,12,0) });
            display.Width = 100;
            display.Margin = new Thickness(8,0,0,0);
            DockPanel.SetDock(display, Dock.Right);
            line.Children.Add(display);
            selection = new ComboBox { ItemsSource = available.Select(a => a.Label).ToArray(), SelectedIndex = 0 };
            System.Windows.Automation.AutomationProperties.SetName(selection, "Shortcut action");
            selection.SelectionChanged += (_, _) => { StopCapture(); RenderRows(); };
            if (available.Length == 1)
                line.Children.Add(new TextBlock { Text = available[0].Label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            else line.Children.Add(selection);
            compact.Children.Add(line);
            compact.Children.Add(rows);
            explanation.Foreground = ResourceBrush("Muted");
            compact.Children.Add(explanation);
            status.Margin = new Thickness(0,3,0,0);
            status.Visibility = Visibility.Collapsed;
            status.Foreground = ResourceBrush("Accent");
            compact.Children.Add(status);
            if (gameBindings.Length == 0)
                compact.Children.Add(new TextBlock { Text = "Native key conflict checks unavailable.", Foreground = Brushes.Gold });
            HorizontalAlignment = HorizontalAlignment.Left;
            Width = 708;
            Margin = new Thickness(0,context == MfdSetupWindow.Home ? 10 : 0,0,16);
            Content = new Border { BorderBrush = ResourceBrush("Line"), BorderThickness = new Thickness(1),
                Background = ResourceBrush("Panel"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12,10,12,8), Child = compact };
            AppTextSize.Scale(compact);
            RenderRows();
            return;
        }
        var body = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = MfdSetupWindow.Bindings, FontSize = 21,
            FontWeight = FontWeights.SemiBold, Foreground = ResourceBrush("Accent") });
        header.Children.Add(new TextBlock
        {
            Text = "Record a key, button or hat direction, then choose a press type. Double within 350 ms or hold for 0.6 seconds. Keep SE2 in focus. Choose Save changes to profile to keep your bindings.",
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
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);

        var footer = new StackPanel();
        footer.Children.Add(status);
        var close = new Button { Content = "Back to MFD Home", ToolTip = "Return to display options. Use Save changes to profile to keep new bindings.", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => done?.Invoke();
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        rows.MinWidth = 650;
        body.Children.Add(MfdSetupWindow.Scroll(rows));
        Content = body;
        AppTextSize.Scale(body);
        RenderRows();
    }

    private Brush ResourceBrush(string key) => (Brush)Application.Current.FindResource(key);

    internal void ShowTarget(int index)
    {
        if (index is >=0 and <4) display.SelectedIndex=index;
        RenderRows();
    }

    internal void RenderRows()
    {
        var saved = profile.ReadMfdBindings();
        rows.Children.Clear();
        editButtons.Clear();
        if (selection != null)
        {
            if (SelectedAction is not { } id) return;
            var label = available[selection.SelectedIndex].Label;
            display.Visibility = MfdBinding.IsShared(id) ? Visibility.Collapsed : Visibility.Visible;
            explanation.Text = id switch
            {
                MfdBinding.CancelFlight => "Take control with dampeners on. On foot, the ship brakes.",
                MfdBinding.StopFlight => "Brake to a stop before handing control back to the pilot.",
                "OrbitDockingHat" => "Move a POV hat, then center it to assign all directions.",
                _ when MfdBinding.IsShared(id) => "Works with SE2 in focus, even with the MFDs hidden.",
                _ => "Choose the MFD to control. Shortcuts work while SE2 has focus."
            };
            AddSlot(id, label, false);
            AddSlot(id, label, true);
            return;
        }
        rows.Children.Add(new TextBlock
        {
            Text = "Shared shortcuts", FontWeight = FontWeights.SemiBold, Foreground = ResourceBrush("Accent")
        });
        rows.Children.Add(new TextBlock
        {
            Text = "Toggle displays, brake with Cancel Autopilot or use Take Control, even with displays hidden.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 12)
        });
        foreach (var (action, label) in MfdBinding.Actions)
        {
            if (action == "ShowHide")
            {
                rows.Children.Add(new Separator { Margin = new Thickness(0, 5, 0, 10) });
                rows.Children.Add(new TextBlock { Text = "Individual display", FontWeight = FontWeights.SemiBold,
                    Foreground = ResourceBrush("Accent") });
                rows.Children.Add(display);
            }
            rows.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
            AddSlot(action, label, false);
            AddSlot(action, label, true);
        }

        void AddSlot(string action, string label, bool alternate)
        {
            string slot = alternate ? "Alternate" : "Primary";
            var binding = saved.FirstOrDefault(item => item.Display == Target(action) && item.Action == action && item.Alternate == alternate);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, alternate && selection == null ? 12 : 4), LastChildFill = true };
            var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var keyboard = new Button { Content = "Keyboard", Margin = new Thickness(4, 0, 0, 0) };
            keyboard.IsEnabled = action != "OrbitDockingHat";
            var controller = new Button { Content = "Controller", Margin = new Thickness(4, 0, 0, 0) };
            var clear = new Button { Content = "Clear", Margin = new Thickness(4, 0, 0, 0), IsEnabled = binding != null };
            keyboard.Click += (_, _) => BeginCapture(action, true, alternate);
            controller.Click += (_, _) => BeginCapture(action, false, alternate);
            clear.Click += (_, _) => SetBinding(action, null, alternate);
            if (action != "OrbitDockingHat")
            {
                string[] values = ["Single", "Double", "Long"];
                var press = new ComboBox { Width = 115, ItemsSource = new[] { "Single press", "Double press", "Long press" },
                    SelectedIndex = Math.Max(0, Array.IndexOf(values, binding?.Press)), IsEnabled = binding != null,
                    ToolTip = "Assign a key or button first. Double within 350 ms or hold for 0.6 seconds." };
                System.Windows.Automation.AutomationProperties.SetName(press, $"{label} {slot} press type");
                press.SelectionChanged += (_, _) =>
                {
                    if (binding != null && press.SelectedIndex >= 0)
                        SetBinding(action,binding with { Press = values[press.SelectedIndex] },alternate);
                };
                actions.Children.Add(press);
                if (binding != null) editButtons.Add(press);
            }
            actions.Children.Add(keyboard);
            actions.Children.Add(controller);
            actions.Children.Add(clear);
            foreach (var button in actions.Children.OfType<Button>())
                System.Windows.Automation.AutomationProperties.SetName(button, $"{label} {slot} {button.Content}");
            if (keyboard.IsEnabled) editButtons.Add(keyboard);
            editButtons.Add(controller);
            if (binding != null) editButtons.Add(clear);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            row.Children.Add(new TextBlock { Text = slot, Width = 80, Foreground = ResourceBrush("Muted"),
                VerticalAlignment = VerticalAlignment.Center });
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            caption.Children.Add(new TextBlock { Text = binding?.Caption ?? "Unassigned", TextWrapping = TextWrapping.Wrap });
            if (binding != null && ConflictLabel(binding, saved) is { Length: > 0 } conflict)
                caption.Children.Add(new TextBlock { Text = "Conflict: " + conflict, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gold });
            row.Children.Add(caption);
            rows.Children.Add(row);
        }
    }

    private string ConflictLabel(MfdBinding binding, List<MfdBinding> saved)
    {
        var inputs = BoostConflict.Inputs(binding).ToArray();
        var actions = inputs.SelectMany(input => profile.Assignments(input, binding.Press)).Select(GameActions.Display);
        if (BoostConflict.ForMfd(profile, binding) != null)
            actions = actions.Append(binding.Action is MfdBinding.CancelFlight or MfdBinding.StopFlight
                ? "Ship Boost shares this control. Use a separate flight interrupt if possible."
                : "Ship Boost takes priority while reserve thrusters are ready.");
        IEnumerable<string> native = binding.Keys.Length == 0 ? [] : gameBindings.Where(row =>
            new[] { row.Primary, row.Secondary }.SelectMany(value => value.Split(" / ", StringSplitOptions.TrimEntries))
                .Any(control => control.Split(" + ", StringSplitOptions.TrimEntries).Any(component =>
                    string.Equals(NormalizeKey(component), NormalizeKey(MfdBinding.KeyName(binding.Keys[^1])), StringComparison.OrdinalIgnoreCase))))
            .Select(row => "SE2 " + row.Action);
        var overlaps = saved.Where(other => !ReferenceEquals(other, binding) && other.Action != null &&
            (other.Press == binding.Press || other.GestureId != binding.GestureId) &&
            (IsSubset(other, binding) || IsSubset(binding, other)))
            .Select(other => (MfdBinding.IsShared(other.Action) ? "" : $"MFD {other.Display + 1} ") +
                MfdBinding.Actions.FirstOrDefault(action => action.Id == other.Action).Label +
                (other.Alternate ? " (alternate)" : " (primary)"));
        return string.Join(", ", actions.Concat(native).Concat(overlaps).Distinct());
    }

    private static string NormalizeKey(string key) => key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])
        ? key[1..] : key.Replace(" ", "");

    private static bool IsSubset(MfdBinding a, MfdBinding b)
        => a.Keys.Length + a.Buttons.Length > 0 && a.Keys.All(b.Keys.Contains) &&
            a.Buttons.All(input => b.Buttons.Any(other => input == other ||
                (input.Device == other.Device && input.Number == other.Number &&
                input.PovAngle.HasValue && other.PovAngle.HasValue &&
                (input.PovAngle == MfdButton.AnyPovDirection || other.PovAngle == MfdButton.AnyPovDirection))));

    private int Target(string action) => MfdBinding.IsShared(action) ? MfdBinding.Shared : display.SelectedIndex;

    private void SetBinding(string action, MfdBinding? binding, bool? alternate = null)
    {
        if (binding != null && BoostConflict.ForMfd(profile, binding) is { } conflict)
        {
            bool keyboard = binding.Keys.Length != 0;
            bool slot = alternate ?? captureAlternate;
            // Stop polling before opening the modal so the same release cannot be captured twice.
            StopCapture();
            RenderRows();
            if (conflict.Retry(Window.GetWindow(this))) BeginCapture(action, keyboard, slot);
            return;
        }
        if (binding != null && alternate == null && profile.ReadMfdBindings().FirstOrDefault(b =>
            b.Display == Target(action) && b.Action == action && b.Alternate == captureAlternate) is { } previous)
            binding = binding with { Press = previous.Press };
        profile.SetMfdBinding(Target(action), action, binding, alternate ?? captureAlternate);
        changed();
        StopCapture();
        RenderRows();
    }

    private void BeginCapture(string action, bool keyboard, bool alternate)
    {
        StopCapture();
        Focus();
        captureAction = action;
        status.Visibility = Visibility.Visible;
        captureKeyboard = keyboard;
        captureAlternate = alternate;
        if (selection != null) selection.IsEnabled = false;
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
            status.Text = action == "OrbitDockingHat"
                ? "Move the POV hat in any direction, then center it to save the whole hat. Esc cancels."
                : "Hold a hat direction or press the buttons together, then release to save. Use Hardware setup → Identify to pair devices. Esc cancels.";
        }
        catch (Exception ex)
        {
            StopCapture();
            status.Visibility = Visibility.Visible;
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
        SetBinding(action, new(Target(action), action, modifiers.ToArray(), []));
    }

    private void CaptureButtons()
    {
        if (captureAction is not { } action || captureKeyboard) return;
        try
        {
            var down = readButtons();
            ignored.IntersectWith(down);
            down.ExceptWith(ignored);
            if (action == "OrbitDockingHat")
            {
                down.RemoveWhere(button => !button.PovAngle.HasValue);
                if (down.Count == 1)
                {
                    best = [down.Single() with { PovAngle = MfdButton.AnyPovDirection }];
                    status.Text = "Center the POV hat to save the whole hat.";
                }
                else if (down.Count == 0 && best.Count == 1)
                    SetBinding(action, new(Target(action), action, [], best.ToArray()));
                return;
            }
            if (down.Count > best.Count)
            {
                best = down;
                status.Text = new MfdBinding(Target(action), action, [], down.ToArray()).Caption + " · release to save";
            }
            else if (best.Count > 0 && !down.Overlaps(best))
                SetBinding(action, new(Target(action), action, [],
                    best.OrderBy(button => button.Device, StringComparer.OrdinalIgnoreCase).ThenBy(button => button.Number).ToArray()));
        }
        catch (Exception ex)
        {
            StopCapture();
            status.Visibility = Visibility.Visible;
            status.Text = ex.Message;
        }
    }

    internal void StopCapture()
    {
        if (captureAction == null) return;
        captureAction = null;
        controllerTimer.Stop();
        ignored = [];
        best = [];
        display.IsEnabled = true;
        if (selection != null) selection.IsEnabled = true;
        foreach (var button in editButtons) button.IsEnabled = true;
        status.Text = "";
        if (selection != null) status.Visibility = Visibility.Collapsed;
    }
}
