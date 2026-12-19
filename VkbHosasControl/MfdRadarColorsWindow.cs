using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record RateField(string Label, int Current, Action<int> Save);
    private FrameworkElement RadarOptions(MfdCoordinator coordinator, Action finish) => MfdColorsPage(finish,
        "Radar Options", $"{MfdStreamRate.RangeLabel} New contacts are checked in batches. Existing contacts include grids, GPS and ore. Rates are saved in the active profile.",
        RadarPalette.Defaults, coordinator.Palette, colors => coordinator.SetPalette(colors), null,
        new RateField("New Contact Stream Rate", coordinator.RadarDiscoveryRate, value => coordinator.RadarDiscoveryRate = value),
        new RateField("Existing Contact Stream Rate", coordinator.RadarTrackingRate, value => coordinator.RadarTrackingRate = value));

    private FrameworkElement LandingOptions(MfdCoordinator coordinator, Action finish)
    {
        if (coordinator.LandingGrid is not { } grid)
        {
            var panel = MfdSetupWindow.Options("Landing Assist MFD Options");
            panel.Children.Add(new TextBlock { Text = "Enter a grid seat to choose its Landing Assist options.", TextWrapping = TextWrapping.Wrap });
            return MfdSetupWindow.Scroll(panel);
        }
        var settings = coordinator.LandingForGrid(grid);
        return MfdColorsPage(finish, "Landing Assist MFD Options", $"{MfdStreamRate.RangeLabel} Settings are saved for this grid.",
            LandingSettings.Defaults, settings.Colors, colors =>
            {
                settings.Colors = colors;
                coordinator.MotionSettingsChanged();
            }, settings,
            new RateField("Stream Rate", settings.StreamRate, value => settings.StreamRate = value));
    }

    private FrameworkElement MfdColorsPage(Action finish, string title, string description, IReadOnlyDictionary<string, string> defaults,
        IReadOnlyDictionary<string, string>? current, Action<Dictionary<string, string>> save,
        LandingSettings? landing, params RateField[] rates)
    {
        var panel = MfdSetupWindow.Options(title);
        panel.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        var rateControls = new List<(RateField Field, ComboBox Options)>();
        foreach (var rate in rates)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            var options = new ComboBox { Width = 72, ItemsSource = Enumerable.Range(MfdStreamRate.MinimumHz,
                MfdStreamRate.MaximumHz - MfdStreamRate.MinimumHz + 1), SelectedItem = MfdStreamRate.Clamp(rate.Current) };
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
        var cancel = MfdSetupWindow.Cancel(finish);
        reset.Click += (_, _) =>
        {
            foreach (var (key, hex) in fields) hex.Text = defaults[key];
            foreach (var (_, options) in rateControls) options.SelectedItem = MfdStreamRate.DefaultHz;
            if (thrustPercent != null) thrustPercent.Text = LandingSettings.DefaultThrustPercent.ToString();
            if (showLockable != null) showLockable.IsChecked = true;
        };
        bool ApplyOptions()
        {
            error.Text = "";
            if (fields.Any(pair => !IsHexColor(pair.Value.Text)))
            {
                error.Text = "Enter six hexadecimal digits after # for each color.";
                return false;
            }
            if (landing != null && thrustPercent != null)
            {
                if (!LandingSettings.TryPercent(thrustPercent.Text, out int percent))
                {
                    error.Text = "Enter a whole thrust limit percentage from 1 to 100.";
                    return false;
                }
                landing.ThrustLimitPercent = percent;
                landing.HighlightLockable = showLockable?.IsChecked == true;
            }
            foreach (var (field, options) in rateControls)
                if (options.SelectedItem is int value) field.Save(value);
            save(fields.ToDictionary(pair => pair.Key, pair => pair.Value.Text.ToUpperInvariant()));
            FlushMfdLayout();
            RefreshDashboard();
            return true;
        }
        apply.Click += (_, _) => { if (ApplyOptions()) finish(); };
        footer.Children.Add(reset); footer.Children.Add(apply); footer.Children.Add(cancel);
        panel.Children.Add(footer);
        return MfdSetupWindow.Scroll(panel, ApplyOptions);
    }

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
