using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void EditOrbitSettings(View deviceView, Point hat)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Title = $"Orbit Settings — {hat.Label}", Owner = this, Content = panel, Width = 490,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Panel"), Foreground = (Brush)FindResource("Text")
        };
        panel.Children.Add(new TextBlock { Text = "Orbit input", Margin = new Thickness(0,0,0,4) });
        var source = new ComboBox { ItemsSource = new[] { "Directions with automatic POV diagonals", "Learned directions only", "Two analog axes" } };
        panel.Children.Add(source);
        panel.Children.Add(new TextBlock
        {
            Text = "For camera control with a ministick, choose Two analog axes and detect both axes on the hat screen. To assign other functions, select Custom analog axes on the hat screen instead.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,10)
        });
        var reverseX = Check("Reverse horizontal");
        var reverseY = Check("Reverse vertical");
        var speed = SliderRow("Orbit speed", 25, 300, 5);
        var deadzone = SliderRow("Analog dead zone", 0, 80, 1);
        source.SelectionChanged += (_,_) => deadzone.IsEnabled = source.SelectedIndex == 2;
        Load(profile.ReadOrbitTuning(deviceView,hat));

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,10,0,0) };
        var reset = new Button { Content = "Restore defaults", Margin = new Thickness(0,0,6,0) };
        reset.Click += (_,_) => Load(new OrbitTuning());
        var apply = new Button { Content = "Apply", IsDefault = true, Margin = new Thickness(0,0,6,0) };
        apply.Click += (_,_) => dialog.DialogResult = true;
        buttons.Children.Add(reset);
        buttons.Children.Add(apply);
        bool saveProfile = false;
        var save = new Button { Content = ProfileSaveLabel, Margin = new Thickness(0,0,6,0) };
        save.Click += (_, _) => { saveProfile = true; dialog.DialogResult = true; };
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        panel.Children.Add(buttons);
        AppTextSize.FitDialog(dialog,panel,490);
        if (dialog.ShowDialog() != true) return;
        profile.SaveOrbitTuning(deviceView,hat,new OrbitTuning(source.SelectedIndex == 2, source.SelectedIndex == 0,
            reverseX.IsChecked == true, reverseY.IsChecked == true, speed.Value / 100, deadzone.Value / 100));
        Change("Orbit settings updated.");
        if (saveProfile) SaveChangesToProfile(this);
        Render();

        CheckBox Check(string title)
        {
            var box = new CheckBox { Content = title, Foreground = dialog.Foreground, Margin = new Thickness(0,0,0,7) };
            panel.Children.Add(box);
            return box;
        }

        Slider SliderRow(string title, double min, double max, double step)
        {
            var label = new TextBlock { Margin = new Thickness(0,6,0,2) };
            var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true };
            System.Windows.Automation.AutomationProperties.SetName(slider,title);
            slider.ValueChanged += (_,_) => label.Text = $"{title} · {slider.Value:0}%";
            label.Text = $"{title} · {slider.Value:0}%";
            panel.Children.Add(label);
            panel.Children.Add(slider);
            return slider;
        }

        void Load(OrbitTuning tuning)
        {
            source.SelectedIndex = tuning.Analog ? 2 : tuning.AutoDiagonals ? 0 : 1;
            reverseX.IsChecked = tuning.ReverseHorizontal;
            reverseY.IsChecked = tuning.ReverseVertical;
            speed.Value = tuning.Speed * 100;
            deadzone.Value = tuning.Deadzone * 100;
        }
    }
}
