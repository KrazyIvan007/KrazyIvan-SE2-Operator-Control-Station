using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

// This is an edit-time check. Opening an older profile must never rewrite its controls.
internal sealed record BoostConflict(InputId Input, string Action)
{
    private static bool Digital(InputId input) => input.Kind is "Button" or "Keyboard" or "Hat";

    internal static bool Reserved(Profile profile, InputId input) =>
        Digital(input) && (profile.HasShipHold(input) || profile.HasBoostPress(input));

    internal static bool Seated(string action) => action switch
    {
        "Unassigned" or "Boost" => false,
        _ when action.StartsWith("game:", StringComparison.Ordinal) =>
            SE2VkbHosas.NativeButton.Parse(action, out var id, out _) && GameActions.FlightActions.Contains(id),
        _ => true // OCS movement, ship systems, camera and tracking commands
    };

    // A chord is suppressed if any one of its inputs is reserved, even on a different press type.
    internal static IEnumerable<InputId> Inputs(MfdBinding binding)
    {
        foreach (int key in binding.Keys)
        {
            yield return Key(key);
            // MFD capture stores generic modifiers. The keyboard diagram has separate left/right keys.
            if (key is 16 or 17 or 18)
            {
                int left = 160 + 2 * (key - 16);
                yield return Key(left);
                yield return Key(left + 1);
            }
        }
        foreach (var button in binding.Buttons)
        {
            if (button.PovAngle != MfdButton.AnyPovDirection) yield return button.Input;
            else for (int angle = 0; angle < 36000; angle += 4500)
                yield return button.Input with { Angle = angle };
        }
    }

    internal static InputId Key(int key) => new("keyboard", "Keyboard", key.ToString(CultureInfo.InvariantCulture));

    private static string MfdLabel(string action) =>
        MfdBinding.Actions.FirstOrDefault(item => item.Id == action).Label ?? action;

    internal static BoostConflict? ForMfd(Profile profile, MfdBinding binding) =>
        binding.Action != MfdBinding.ToggleFps && Inputs(binding).FirstOrDefault(i => Reserved(profile, i)) is { } input
            ? new(input, MfdLabel(binding.Action)) : null;

    internal static BoostConflict? ForEdit(Profile profile, InputId input, string press, string? previous, string action)
    {
        if (previous!=null) previous=GameActions.Stored(previous);
        if (!Digital(input) || action == "Unassigned" || action == previous) return null;
        if (action != "Boost")
            return Seated(action) && Reserved(profile, input) ? new(input, GameActions.Display(action)) : null;

        // Also guard the opposite order: reserving a button that already controls the ship.
        foreach (var slot in new[] { "Single", "Double", "Long" })
            foreach (var bound in profile.Assignments(input, slot))
                if (!(slot == press && (bound == previous || input.Kind == "Keyboard")) && Seated(bound))
                    return new(input, GameActions.Display(bound));

        foreach (var binding in profile.ReadMfdBindings())
            if (binding.Action != MfdBinding.ToggleFps && Inputs(binding).Any(i => profile.SameControl(i, input)))
                return new(input, MfdLabel(binding.Action));

        var shortcuts = MainWindow.ReadHardwareShortcuts(profile).Where(s => profile.SameControl(s.Input, input)).ToArray();
        if (shortcuts.Length > 0)
        {
            var rows = MainWindow.ReadGameBindings();
            foreach (var shortcut in shortcuts)
                if (ForShortcut(shortcut, rows) is { } conflict) return conflict;
        }
        return null;
    }

    internal static BoostConflict? ForShortcut(HardwareShortcut shortcut, Se2Binding[] rows) =>
        MainWindow.ShortcutActions(shortcut, rows).FirstOrDefault(r => GameActions.FlightActions.Contains(r.Id)) is { } row
            ? new(shortcut.Input, row.Action) : null;

    internal Window Dialog(Window owner)
    {
        var dialog = new Window
        {
            Title = "Incompatible with Boost keybind", Owner = owner, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Width = 460, SizeToContent = SizeToContent.Height, Background = (Brush)owner.FindResource("Shell"),
            Foreground = (Brush)owner.FindResource("Text")
        };
        string control = Input.Kind == "Keyboard" ? MfdBinding.KeyName(int.Parse(Input.Value, CultureInfo.InvariantCulture))
            : (Catalog.Slots.FirstOrDefault(slot => slot.Id == Input.Device)?.Label ?? Input.Device) + " · " + Input.Display;
        var body = new StackPanel { Margin = new Thickness(20) };
        body.Children.Add(new TextBlock { Text = control, Foreground = (Brush)owner.FindResource("Accent"),
            FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = $"“{Action}” is incompatible with the Boost keybind. Boost reserves this control while seated with reserve thrusters ready.",
            Margin = new Thickness(0, 10, 0, 10), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "Would you like to try again or cancel?", TextWrapping = TextWrapping.Wrap });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var retry = new Button { Content = "Try Again", IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        retry.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(retry);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 });
        body.Children.Add(buttons);
        dialog.Content = body;
        AppTextSize.FitDialog(dialog, body, 300);
        return dialog;
    }

    internal bool Retry(Window owner) => Dialog(owner).ShowDialog() == true;

    internal static void Check()
    {
        var profile = Profile.Blank();
        var button = new InputId("left", "Button", "3");
        var other = button with { Device = "right" };
        var hat = new InputId("left", "Hat", "1", 9000);
        var key = Key(75);
        profile.Assign(button, null, "Boost", "ShipHold");
        profile.Assign(key, null, "Boost");
        profile.Assign(hat, null, "Boost", "Double");
        var original = profile.Data.ToJsonString();
        foreach (string press in new[] { "Single", "Double", "Long" })
        {
            foreach (var input in new[] { button, key, hat })
                if (ForEdit(profile, input, press, null, "ParkingBrake") == null)
                    throw new InvalidDataException($"Missed Boost conflict for {input.Display} / {press}.");
            foreach (var input in new[] { other, hat with { Angle = 0 }, button with { Kind = "Axis", Value = "X" } })
                if (ForEdit(profile, input, press, null, "Power") != null)
                    throw new InvalidDataException("Boost warning crossed physical inputs.");
        }
        foreach (var action in GameActions.Available)
        {
            bool expected = action.Name is "ToggleParkingBrakes" or "TerminalScreen" or "MoveForward";
            if ((expected || action.Name is "Crouch" or "InventoryScreen" or "ToggleCamera") &&
                (ForEdit(profile, button, "Long", null, action.Token) != null) != expected)
                throw new InvalidDataException("Incorrect ship Boost scope for " + action.Name);
        }
        var cancel = new MfdBinding(MfdBinding.Shared, MfdBinding.CancelFlight, [], [new("left", 3)]) { Alternate = true };
        if (ForMfd(profile, cancel) == null || ForMfd(profile, cancel with { Action = MfdBinding.ToggleFps }) != null ||
            ForMfd(profile, new(1, "OrbitDockingHat", [], [new("left", 1, MfdButton.AnyPovDirection)])) == null ||
            ForMfd(profile, new(1, "ZoomIn", [17, 75], [])) == null ||
            ForEdit(profile, button, "Single", null, "Unassigned") != null || original != profile.Data.ToJsonString())
            throw new InvalidDataException("Incorrect Boost shortcut conflict or change to the original assignments.");
        profile.SetMfdBinding(cancel.Display, cancel.Action, cancel with { Buttons = [new("right", 3)] }, true);
        if (ForEdit(profile, other, "ShipHold", null, "Boost") == null)
            throw new InvalidDataException("Boost would shadow an existing alternate Cancel Autopilot binding.");
    }
}
