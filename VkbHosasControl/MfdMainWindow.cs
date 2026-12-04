using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

public partial class MainWindow
{
    private MfdCoordinator? mfd;
    private Profile? mfdProfile;
    private Window? mfdSetup;
    private DispatcherTimer? mfdSaveTimer;
    private bool mfdLayoutPending;

    private void SynchronizeMfdProfile()
    {
        if (ReferenceEquals(profile, mfdProfile)) return;
        mfdSaveTimer?.Stop();
        if (mfd == null)
        {
            mfd = new MfdCoordinator();
            mfd.Changed += CaptureMfdSettings;
            Closed += (_, _) => mfd.Dispose();
        }
        mfdProfile = profile;
        MfdDisplaySettings[]? settings = null;
        try { settings = profile.Data["MfdDisplays"]?.Deserialize<MfdDisplaySettings[]>(); }
        catch (JsonException) { }
        mfd.Restore(settings);
        mfdSetup?.Close();
    }

    private void CaptureMfdSettings()
    {
        if (mfd == null) return;
        profile.Data["MfdDisplays"] = JsonSerializer.SerializeToNode(mfd.Settings);
        mfdLayoutPending = true;
        if (mfdSaveTimer == null)
        {
            mfdSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            mfdSaveTimer.Tick += (_, _) => FlushMfdLayout();
        }
        mfdSaveTimer.Stop();
        mfdSaveTimer.Start();
    }

    private void FlushMfdLayout()
    {
        mfdSaveTimer?.Stop();
        if (!mfdLayoutPending || !ReferenceEquals(profile, mfdProfile)) return;
        var layout = profile.Data["MfdDisplays"];
        try
        {
            string? savedPath = selectedProfilePath;
            if (savedPath != null && !SamePath(savedPath, Profile.Active) && File.Exists(savedPath))
                SaveLayout(savedPath);
            SaveLayout(Profile.Active);
            mfdLayoutPending = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetStatus("Could not save the MFD layout. " + ex.Message);
        }

        void SaveLayout(string path)
        {
            var saved = File.Exists(path) ? Profile.Open(path) : Profile.Empty();
            saved.Data["MfdDisplays"] = layout?.DeepClone();
            saved.Save(path);
        }
    }

    private void MfdCommand(int index, string action) => mfd?.Command(index, action);

    private void MfdClick(object sender, RoutedEventArgs e)
    {
        SynchronizeMfdProfile();
        if (mfdSetup != null)
        {
            mfdSetup.Activate();
            return;
        }
        var coordinator = mfd!;
        var setup = new Window
        {
            Title = "Flight MFD Setup", Owner = this, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, FontSize = FontSize, Background = Background, Foreground = Foreground
        };
        mfdSetup = setup;
        var layout = new StackPanel { Margin = new Thickness(22) };
        setup.Content = layout;
        layout.Children.Add(new TextBlock { Text = "Flight MFDs", FontSize = 23, Margin = new Thickness(0, 0, 0, 12) });
        var toggleAll = new Button
        {
            MinWidth = 145, Margin = new Thickness(0, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Hide every open MFD, or show all four when none are open."
        };
        toggleAll.Click += (_, _) => coordinator.ToggleAll();
        layout.Children.Add(toggleAll);
        var checks = new (CheckBox Show, CheckBox Top)[4];
        for (int i = 0; i < checks.Length; i++)
        {
            int index = i;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5) };
            var show = new CheckBox { Content = $"Show MFD {i + 1}", Foreground = Brushes.White, MinWidth = 133, VerticalAlignment = VerticalAlignment.Center };
            var top = new CheckBox { Content = "Always on top", Foreground = Brushes.White, MinWidth = 130, VerticalAlignment = VerticalAlignment.Center };
            var opacity = new Slider { Minimum = 0.35, Maximum = 1, Width = 115, Value = coordinator.Settings[i].Opacity,
                ToolTip = "Window opacity", VerticalAlignment = VerticalAlignment.Center };
            show.Click += (_, _) => coordinator.Show(index, show.IsChecked == true);
            top.Click += (_, _) => coordinator.Topmost(index, top.IsChecked == true);
            opacity.ValueChanged += (_, _) => coordinator.Opacity(index, opacity.Value);
            checks[i] = (show, top);
            row.Children.Add(show);
            row.Children.Add(top);
            row.Children.Add(new TextBlock { Text = "Opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(opacity);
            layout.Children.Add(row);
        }
        void RefreshChecks()
        {
            toggleAll.Content = coordinator.AnyVisible ? "Hide All MFDs" : "Show All MFDs";
            for (int i = 0; i < checks.Length; i++)
            {
                checks[i].Show.IsChecked = coordinator.Settings[i].Enabled;
                checks[i].Top.IsChecked = coordinator.Settings[i].AlwaysOnTop;
            }
        }
        RefreshChecks();
        coordinator.Changed += RefreshChecks;
        setup.Closed += (_, _) =>
        {
            coordinator.Changed -= RefreshChecks;
            mfdSetup = null;
        };
        var bindings = new Button { Content = "MFD bindings", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        bindings.Click += (_, _) => OpenMfdBindings(setup);
        layout.Children.Add(bindings);
        setup.Show();
    }
}
