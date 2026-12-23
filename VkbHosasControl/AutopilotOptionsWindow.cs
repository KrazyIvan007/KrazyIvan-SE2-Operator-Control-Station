using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private FrameworkElement AutopilotOptions(MfdCoordinator coordinator, Action finish)
    {
        var panel = MfdSetupWindow.Options("Autopilot Settings");
        TextBox Field(string label, double current)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var input = new TextBox { Text = current.ToString(), Width = 76 };
            row.Children.Add(new Label { Content = label, Target = input, Foreground = Brushes.White, Width = 305 });
            row.Children.Add(input);
            panel.Children.Add(row);
            return input;
        }
        var space = Field("Space hull clearance (50–2000 m)", coordinator.AutopilotSpaceClearance);
        var surface = Field("Surface hull clearance (25–500 m)", coordinator.AutopilotSurfaceClearance);
        var pilot = Field("Pilot separation distance (1–2000 m)", coordinator.AutopilotPilotDistance);
        panel.Children.Add(new TextBlock
        {
            Text = "With Continue while I walk aboard on, braking starts beyond this distance from the nearest ship block, even on jetpack. Default 200 m.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        var escape = Field("Time beyond gravity (5–180 seconds)", coordinator.AutopilotEscapeSeconds);
        var speed = Field("Maximum speed (5–300 m/s)", coordinator.AutopilotMaxSpeed);
        void SpeedChanged(int value) => speed.Text = value.ToString();
        speed.Loaded += (_, _) =>
        {
            SpeedChanged(coordinator.AutopilotMaxSpeed);
            coordinator.AutopilotSpeedChanged += SpeedChanged;
        };
        speed.Unloaded += (_, _) => coordinator.AutopilotSpeedChanged -= SpeedChanged;
        var face = new CheckBox { Content = "Face direction of travel", IsChecked = coordinator.AutopilotFaceTravel,
            Foreground = Brushes.White, Margin = new Thickness(4, 4, 0, 4) };
        panel.Children.Add(face);
        panel.Children.Add(new TextBlock
        {
            Text = "Turn toward travel when thrust allows. Autopilot ignores manual pitch, yaw and roll. Use thrust or Take Control for immediate control. Cancel Autopilot brakes first.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Escape Gravity keeps flying past the boundary to leave room for braking. The timer resets if the ship re-enters gravity.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "In Single Player and as host, ships coast on clear, straight space legs. Dampeners stay armed for turns and braking. Clear descents can use gravity within the speed limit.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0)
        });
        var error = new TextBlock { Foreground = Brushes.Gold, Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(error);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var save = new Button { Content = "Apply Options", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        bool ApplyOptions()
        {
            if (!double.TryParse(pilot.Text, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.CurrentCulture, out double pilotMeters) ||
                !double.IsFinite(pilotMeters) || pilotMeters is < 1 or > 2000)
            {
                error.Text = "Enter a pilot separation distance from 1 to 2000 metres.";
                error.Visibility = Visibility.Visible;
                return false;
            }
            if (!int.TryParse(space.Text, out int spaceMeters) || spaceMeters is < 50 or > 2000 ||
                !int.TryParse(surface.Text, out int surfaceMeters) || surfaceMeters is < 25 or > 500 ||
                !int.TryParse(escape.Text, out int escapeTime) || escapeTime is < 5 or > 180 ||
                !int.TryParse(speed.Text, out int maxSpeed) || maxSpeed is < 5 or > 300)
            {
                error.Text = "Enter whole numbers for clearances, time and speed within the ranges shown.";
                error.Visibility = Visibility.Visible;
                return false;
            }
            error.Text = "";
            error.Visibility = Visibility.Collapsed;
            coordinator.AutopilotSpaceClearance = spaceMeters;
            coordinator.AutopilotSurfaceClearance = surfaceMeters;
            coordinator.AutopilotPilotDistance = pilotMeters;
            coordinator.AutopilotEscapeSeconds = escapeTime;
            coordinator.AutopilotMaxSpeed = maxSpeed;
            coordinator.AutopilotFaceTravel = face.IsChecked == true;
            CaptureMfdSettings();
            FlushMfdLayout();
            return true;
        }
        save.Click += (_, _) => { if (ApplyOptions()) finish(); };
        buttons.Children.Add(save);
        buttons.Children.Add(MfdSetupWindow.Cancel(finish));
        panel.Children.Add(buttons);
        return MfdSetupWindow.Scroll(panel, ApplyOptions);
    }
}
