using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed class MfdSetupWindow : Window
{
    internal const string Home = "MFD Home";
    internal const string Bindings = "MFD Bindings";
    private readonly StackPanel menu = new() { Margin = new Thickness(0, 18, 0, 12) };
    private readonly ContentControl pane = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly Dictionary<string, (Button Button, Func<Action, FrameworkElement> Build)> pages = new();
    private readonly Dictionary<string, FrameworkElement> drafts = new();
    private string? active;

    private readonly TextBlock saveStatus = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private sealed class OptionsScroll : ScrollViewer
    {
        internal Func<bool>? ApplyOptions { get; init; }
    }

    internal MfdSetupWindow(MainWindow owner, string seat)
    {
        Owner = owner;
        Title = string.IsNullOrEmpty(seat) ? "Flight MFD Setup" : $"Flight MFD Setup · {seat}";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontSize = owner.FontSize;
        Background = owner.Background;
        Foreground = owner.Foreground;
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(800, area.Width);
        MinHeight = Math.Min(430, area.Height);
        Width = Math.Min(1140, area.Width);
        Height = Math.Min(800, area.Height);
        var layout = new DockPanel();
        menu.Children.Add(new TextBlock
        {
            Text = "PAGE SETTINGS", FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(138, 201, 222)), Margin = new Thickness(14, 0, 0, 10)
        });
        var sidebar = new Border
        {
            Width = 204, Background = (Brush)owner.FindResource("NavigationSurface"),
            BorderBrush = (Brush)owner.FindResource("Line"), BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = menu }
        };
        DockPanel.SetDock(sidebar, Dock.Left);
        layout.Children.Add(sidebar);
        var footer = new DockPanel { Margin = new Thickness(22,9,22,12) };
        var save = new Button { Content = MainWindow.ProfileSaveLabel, Margin = new Thickness(10,0,0,0),
            Style = (Style)owner.FindResource("StationPrimary"),
            ToolTip = "Apply this page’s options and save all current profile changes, including keybinds." };
        save.Click += (_, _) =>
        {
            StopCapture();
            if (pane.Content is OptionsScroll options && options.ApplyOptions?.Invoke() == false)
            {
                saveStatus.Text = "Check the highlighted settings before saving.";
                options.ScrollToBottom();
                return;
            }
            owner.SaveChangesToProfile(this, text => saveStatus.Text = text);
        };
        DockPanel.SetDock(save, Dock.Right);
        footer.Children.Add(save);
        footer.Children.Add(saveStatus);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(pane);
        Content = layout;
        Deactivated += (_, _) => StopCapture();
        Closed += (_, _) => { StopCapture(); pane.Content = null; drafts.Clear(); };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || active is null or Home) return;
            e.Handled = true;
            Finish(active);
        };
    }

    internal void MarkBindingsChanged() => saveStatus.Text = "Keybinds changed. Save to keep them across restarts.";

    private MfdBindingsPage? Editor => pane.Content switch
    {
        MfdBindingsPage full => full,
        ScrollViewer { Content: StackPanel panel } => panel.Children.OfType<MfdBindingsPage>().SingleOrDefault(),
        _ => null
    };

    private void StopCapture() => Editor?.StopCapture();
    internal void RefreshBindings() => Editor?.RenderRows();
    internal void ShowTarget(int index) => Editor?.ShowTarget(index);

    internal void AddPage(string key, string title, Func<Action, FrameworkElement> build)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left },
            Tag = FindResource("Station."+(key switch { Home=>"mfd",Bindings=>"key","Radar"=>"radio","Ground Radar"=>"grid","Autopilot"=>"flight",_=>"gear" })),
            Style = (Style)FindResource("StationNav"), HorizontalContentAlignment=HorizontalAlignment.Left,
            MinHeight = 38, Margin = new Thickness(0, 0, 0, 2), Padding = new Thickness(10, 7, 6, 7),
            FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => Navigate(key);
        pages.Add(key, (button, build));
        menu.Children.Add(button);
    }

    private void Finish(string key)
    {
        drafts.Remove(key);
        Navigate(Home);
    }

    internal void Navigate(string key)
    {
        if (key == active) return;
        var (button, build) = pages[key];
        // Keep unapplied edits for this window only. Detached pages cannot
        // receive keyboard input or respond to the active page's default button.
        if (!drafts.TryGetValue(key, out var page))
        {
            page = build(() => Finish(key));
            drafts.Add(key, page);
        }
        StopCapture();
        if (active != null)
        {
            var previous = pages[active].Button;
            System.Windows.Controls.Primitives.Selector.SetIsSelected(previous,false);
            AutomationProperties.SetItemStatus(previous, "");
        }
        active = key;
        System.Windows.Controls.Primitives.Selector.SetIsSelected(button,true);
        AutomationProperties.SetItemStatus(button, "Selected");
        pane.Content = page;
        saveStatus.Text = "";
        Editor?.RenderRows();
    }

    internal void CheckNavigation(Action<Window, string> render)
    {
        int count = Application.Current.Windows.Count;
        foreach (var (key, name) in new[] { (Home, "setup"), (Bindings, "bindings"), ("Radar", "radar"),
                     ("Ground Radar", "topo"), ("Landing Assist", "landing"), ("Autopilot", "autopilot") })
        {
            var button = pages[key].Button;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UpdateLayout();
            if (active != key || pane.Content is not FrameworkElement content || !content.IsVisible ||
                GetWindow(content) != this || Application.Current.Windows.Count != count ||
                button.TranslatePoint(new System.Windows.Point(button.ActualWidth, 0), pane).X > 0 ||
                pages.Values.Count(p => AutomationProperties.GetItemStatus(p.Button) == "Selected") != 1)
                throw new InvalidOperationException("MFD navigation failed for " + key);
            if (Editor is not { } editor || key == Bindings && editor.SelectedAction != null ||
                key != Bindings && (editor.SelectedAction is not { } first || MfdBinding.SetupPage(first) != key))
                throw new InvalidOperationException("Missing contextual keybinds for " + key);
            render(this, name);
        }
        if (MfdBinding.Actions.Any(action => !pages.ContainsKey(MfdBinding.SetupPage(action.Id)) ||
            MfdBinding.SetupPage(action.Id) == Bindings))
            throw new InvalidOperationException("An MFD shortcut is missing its setup page.");
        Navigate("Ground Radar");
        UpdateLayout();
        var panel = (StackPanel)((ScrollViewer)pane.Content).Content;
        var slider = panel.Children.OfType<Slider>().Single();
        double original = slider.Value;
        slider.Value = original == 0 ? 75 : 0;
        Navigate(Home);
        UpdateLayout();
        Navigate("Ground Radar");
        UpdateLayout();
        if (((ScrollViewer)pane.Content).Content != panel || slider.Value == original)
            throw new InvalidOperationException("Switching MFD pages lost a draft.");
        panel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
            .Single(b => Equals(b.Content, "Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (active != Home || drafts.ContainsKey("Ground Radar"))
            throw new InvalidOperationException("Cancel did not discard the draft.");
    }

    internal static ScrollViewer Scroll(FrameworkElement content, Func<bool>? apply = null) => new OptionsScroll
    {
        ApplyOptions = apply,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Content = content
    };

    internal static StackPanel Options(string title)
    {
        var panel = new StackPanel
        {
            Margin = new Thickness(22, 18, 22, 20), MaxWidth = 708, MinWidth = 405,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        panel.Children.Add(new TextBlock
        {
            Text = title, FontSize = 21, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("Accent"), Margin = new Thickness(0, 0, 0, 14)
        });
        return panel;
    }

    internal static Button Cancel(Action finish)
    {
        var button = new Button { Content = "Cancel" };
        button.Click += (_, _) => finish();
        return button;
    }
}
