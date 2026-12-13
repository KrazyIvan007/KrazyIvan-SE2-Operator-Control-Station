using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record RateField(string Label, int Min, int Max, int Default, int Current, Action<int> Save);
    private void EditRadarColors(Window owner, MfdCoordinator coordinator) => EditMfdColors(owner,
        "Radar Options", "Stream rates are in updates per second. Settings are saved in the active profile.",
        RadarPalette.Defaults, coordinator.Palette, colors => coordinator.SetPalette(colors), null,
        new RateField("New Contact Stream Rate", 1, 5, 3, coordinator.RadarDiscoveryRate, value => coordinator.RadarDiscoveryRate = value),
        new RateField("Existing Contact Stream Rate", 4, 20, 15, coordinator.RadarTrackingRate, value => coordinator.RadarTrackingRate = value));

    private void EditLandingColors(Window owner, MfdCoordinator coordinator)
    {
        if (coordinator.LandingGrid is not { } grid)
        {
            MessageBox.Show(owner, "Enter a grid seat to choose its Landing Assist options.", "Landing Assist MFD Options");
            return;
        }
        var settings = coordinator.LandingForGrid(grid);
        EditMfdColors(owner, "Landing Assist MFD Options", "Stream rate is in updates per second. Settings are saved for this grid.",
            LandingSettings.Defaults, settings.Colors, colors =>
            {
                settings.Colors = colors;
                coordinator.LandingColorsChanged();
            }, settings,
            new RateField("Stream Rate", 5, 20, 10, settings.StreamRate, value => settings.StreamRate = value));
    }

    private void EditMfdColors(Window owner, string title, string description, IReadOnlyDictionary<string, string> defaults,
        IReadOnlyDictionary<string, string>? current, Action<Dictionary<string, string>> save,
        LandingSettings? landing, params RateField[] rates)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var dialog = new Window
        {
            Owner = owner, Title = title, Content = panel,
            Width = 445, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
        };
        panel.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        var rateControls = new List<(RateField Field, ComboBox Options)>();
        foreach (var rate in rates)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            var options = new ComboBox { Width = 72, ItemsSource = Enumerable.Range(rate.Min, rate.Max - rate.Min + 1), SelectedItem = Math.Clamp(rate.Current, rate.Min, rate.Max) };
            row.Children.Add(new Label { Content = rate.Label, Target = options, Foreground = Brushes.White, Width = 236 });
            row.Children.Add(options);
            panel.Children.Add(row);
            rateControls.Add((rate, options));
        }
        panel.Children.Add(new TextBlock { Text = "Colors · presets or #RRGGBB", Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 6) });
        var fields = new Dictionary<string,TextBox>();
        foreach (var (key, defaultColor) in defaults)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
            string caption = key switch { "Locked" => "Locked target", "Player" => "Seated player",
                "LockedPlayer" => "Locked seated player", _ => key };
            row.Children.Add(new TextBlock { Text = caption, Width = 145, VerticalAlignment = VerticalAlignment.Center });
            var sample = new Border { Width = 24, Height = 20, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(3) };
            row.Children.Add(sample);
            var hex = new TextBox { Text = current?.GetValueOrDefault(key) ?? defaultColor, Width = 85, MaxLength = 7 };
            void Preview() => sample.Background = MfdDisplayWindow.ColorBrush(IsHexColor(hex.Text) ? hex.Text : defaultColor);
            hex.TextChanged += (_, _) => Preview();
            Preview();
            fields.Add(key,hex);
            row.Children.Add(hex);
            var presets = new ComboBox { Width = 90, Margin = new Thickness(7, 0, 0, 0), ToolTip = $"Preset for {caption}" };
            var choices = defaults.Values.Concat(new[] { "#FFFFFF", "#00B7FF", "#EFBF70", "#996633" }).Distinct().ToArray();
            foreach (var choice in choices)
                presets.Items.Add(new ComboBoxItem { Tag = choice, Content = new Border
                {
                    Width = 46, Height = 16, CornerRadius = new CornerRadius(2),
                    Background = MfdDisplayWindow.ColorBrush(choice)
                }});
            presets.SelectionChanged += (_, _) =>
            {
                if (presets.SelectedItem is ComboBoxItem { Tag: string selection }) hex.Text = selection;
            };
            row.Children.Add(presets);
            panel.Children.Add(row);
        }
        TextBox? thrustPercent = null;
        CheckBox? showLockable = null;
        if (landing != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 4) };
            thrustPercent = new TextBox { Width = 72, Text = Math.Clamp(landing.ThrustLimitPercent, 1, 100).ToString() };
            row.Children.Add(new Label { Content = "Landing thrust limit (%)", Target = thrustPercent, Foreground = Brushes.White, Width = 236 });
            row.Children.Add(thrustPercent);
            panel.Children.Add(row);
            panel.Children.Add(new TextBlock
            {
                Text = "Enter 1–100%. The default is 5%. When enabled, Landing Assist caps normal maneuvering thrust while an eligible connector is in range. Automatic gravity support continues. Boost Thrusters are unaffected by the Landing Assist thrust limit.",
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
            });
            showLockable = new CheckBox
            {
                Content = "Show yellow [LOCKABLE] cue", Foreground = Brushes.White,
                IsChecked = landing.HighlightLockable, Margin = new Thickness(0, 10, 0, 0),
                ToolTip = "Show when SE2 permits locking and the connectors still have room for finer alignment."
            };
            panel.Children.Add(showLockable);
        }
        var error = new TextBlock { Foreground = Brushes.Gold, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var reset = new Button { Content = "Reset to Defaults", Margin = new Thickness(0, 0, 7, 0) };
        var apply = new Button { Content = "Apply Options", IsDefault = true, Margin = new Thickness(0, 0, 7, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        reset.Click += (_, _) =>
        {
            foreach (var (key, hex) in fields) hex.Text = defaults[key];
            foreach (var (field, options) in rateControls) options.SelectedItem = field.Default;
            if (thrustPercent != null) thrustPercent.Text = "5";
            if (showLockable != null) showLockable.IsChecked = true;
        };
        apply.Click += (_, _) =>
        {
            if (fields.Any(pair => !IsHexColor(pair.Value.Text)))
            {
                error.Text = "Enter six hexadecimal digits after # for each color.";
                return;
            }
            if (landing != null && thrustPercent != null)
            {
                if (!int.TryParse(thrustPercent.Text, out int percent) || percent is < 1 or > 100)
                {
                    error.Text = "Enter a whole thrust limit percentage from 1 to 100.";
                    return;
                }
                landing.ThrustLimitPercent = percent;
                landing.HighlightLockable = showLockable?.IsChecked == true;
            }
            foreach (var (field, options) in rateControls)
                if (options.SelectedItem is int value) field.Save(value);
            save(fields.ToDictionary(pair => pair.Key, pair => pair.Value.Text.ToUpperInvariant()));
            dialog.DialogResult = true;
        };
        footer.Children.Add(reset); footer.Children.Add(apply); footer.Children.Add(cancel);
        panel.Children.Add(footer);
        dialog.ShowDialog();
    }

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
