using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void EditRadarColors(Window owner, MfdCoordinator coordinator)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var dialog = new Window
        {
            Owner = owner, Title = "Radar contact colors", Content = panel,
            Width = 445, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
        };
        panel.Children.Add(new TextBlock
        {
            Text = "Choose a preset or enter a color as #RRGGBB. Colors are saved in the active profile.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        var fields = new Dictionary<string,TextBox>();
        foreach (var (key, defaultColor) in RadarPalette.Defaults)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
            string caption = key switch { "Locked" => "Locked target", "Player" => "Seated player",
                "LockedPlayer" => "Locked seated player", _ => key };
            row.Children.Add(new TextBlock { Text = caption, Width = 145, VerticalAlignment = VerticalAlignment.Center });
            var sample = new Border { Width = 24, Height = 20, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(3) };
            row.Children.Add(sample);
            var hex = new TextBox { Text = coordinator.Palette?.GetValueOrDefault(key) ?? defaultColor, Width = 85, MaxLength = 7 };
            void Preview() => sample.Background = RadarPalette.BrushFor(new Dictionary<string,string> { [key] = hex.Text }, key);
            hex.TextChanged += (_, _) => Preview();
            Preview();
            fields.Add(key,hex);
            row.Children.Add(hex);
            var presets = new ComboBox { Width = 90, Margin = new Thickness(7, 0, 0, 0), ToolTip = $"Preset for {caption}" };
            var choices = RadarPalette.Defaults.Values.Concat(new[] { "#FFFFFF", "#00B7FF", "#EFBF70", "#996633" }).Distinct().ToArray();
            foreach (var choice in choices)
                presets.Items.Add(new ComboBoxItem { Tag = choice, Content = new Border
                {
                    Width = 46, Height = 16, CornerRadius = new CornerRadius(2),
                    Background = RadarPalette.BrushFor(new Dictionary<string,string> { [key] = choice }, key)
                }});
            presets.SelectionChanged += (_, _) =>
            {
                if (presets.SelectedItem is ComboBoxItem { Tag: string selection }) hex.Text = selection;
            };
            row.Children.Add(presets);
            panel.Children.Add(row);
        }
        var error = new TextBlock { Foreground = Brushes.Gold, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(error);
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var reset = new Button { Content = "Reset to Defaults", Margin = new Thickness(0, 0, 7, 0) };
        var apply = new Button { Content = "Apply colors", IsDefault = true, Margin = new Thickness(0, 0, 7, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        reset.Click += (_, _) =>
        {
            foreach (var (key, hex) in fields) hex.Text = RadarPalette.Defaults[key];
        };
        apply.Click += (_, _) =>
        {
            if (fields.Any(pair => !IsHexColor(pair.Value.Text)))
            {
                error.Text = "Enter six hexadecimal digits after # for each color.";
                return;
            }
            coordinator.SetPalette(fields.ToDictionary(pair => pair.Key, pair => pair.Value.Text.ToUpperInvariant()));
            dialog.DialogResult = true;
        };
        footer.Children.Add(reset); footer.Children.Add(apply); footer.Children.Add(cancel);
        panel.Children.Add(footer);
        dialog.ShowDialog();
    }

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
