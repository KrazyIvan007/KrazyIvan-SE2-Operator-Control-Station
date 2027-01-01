using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace VkbHosasControl;

internal enum MfdPageButtonPosition { Top, Left, Right, BothSides, Bottom }

internal sealed class MfdDisplaySettings
{
    public bool Enabled { get; set; }
    public string Page { get; set; } = "Damage";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 570;
    public double Height { get; set; } = 410;
    public WindowDisplayLocation? Monitor { get; set; }
    public bool Maximized { get; set; }
    public double Opacity { get; set; } = 1;
    public bool AlwaysOnTop { get; set; }
    public bool ShowBezel { get; set; }
    public MfdBezelStyle BezelStyle { get; set; }
    public MfdPageButtonPosition PageButtonPosition { get; set; }
    public int RadarZoom { get; set; } = 5000;
    public bool RadarShowGps { get; set; } = true;
    public bool RadarShowRadio { get; set; } = true;
    public int GroundRadarRangeKm { get; set; } = 1;
    public int? GroundRadarRangeMeters { get; set; }
    public bool TopoSpaceCloseUp { get; set; }
    internal int TopoRange(bool space) => space && TopoSpaceCloseUp ? 100 :
        GroundRadarRangeMeters == 500 ? 500 : Math.Clamp(GroundRadarRangeMeters / 1000 ?? GroundRadarRangeKm, 1, 10) * 1000;
    public int AsteroidStyle { get; set; }
    public bool TopoDockingView { get; set; } = true;
    public bool TopoManualDocking { get; set; }
    public DockingCameraView? DockingCamera { get; set; }
    // A manual session stays on for this display and seat until the pilot exits it.
    public bool ManualDockingActive { get; set; }
    // The live camera is transient. Only the explicitly saved view belongs in a template.
    internal DockingCameraView? LiveDockingCamera { get; set; }
    public string TargetReadout { get; set; } = "Crosshair";
    public int TargetAngle { get; set; } = 30;
    public RadarContactKinds RadarContacts { get; set; } = RadarContactKinds.All;
    public RadarContactKinds RadarDetails { get; set; }
    public bool CargoTotalsCollapsed { get; set; }
    public HashSet<string> HiddenCargoKinds { get; set; } = [];
    public HashSet<string> ExpandedRows { get; set; } = [];
    public Dictionary<string,double> PageScrollOffsets { get; set; } = [];
}

internal sealed partial class MfdDisplayWindow : Window
{
    internal static readonly string[] Pages = ["Damage", "Cargo", "Systems", "Radar", "Ground Radar", "Combat", "Mining", "Connected Grids", "Radio", "Boost", "Landing Assist", "Autopilot"];
    internal static readonly int[] RadarRanges = [100, 250, 500, 1000, 2000, 5000, 10000, 20000];
    internal static readonly Brush Ink = ColorBrush("#E0F1F9");
    internal static readonly Brush Muted = ColorBrush("#91ADBF");
    internal static readonly Brush Accent = ColorBrush("#6CD7EE");
    internal static readonly Brush Shell = ColorBrush("#101B27");
    internal static readonly Brush Surface = ColorBrush("#0B141E");
    internal static readonly Brush Line = ColorBrush("#24475B");
    internal static readonly Brush Amber = ColorBrush("#FFBC69");
    internal static readonly Brush Red = ColorBrush("#FF6776");
    private static readonly Brush Intact = ColorBrush("#55788E");
    internal static readonly Brush PanelHull = ColorBrush("#50AECC");

    private readonly MfdDisplaySettings settings;
    private readonly int cockpitSlot;
    private readonly Action changed;
    private readonly ContentControl pageContent = new();
    private readonly DockPanel pageLayout = new() { LastChildFill = true };
    private const double MinHorizontalTabWidth = 50;
    private readonly UniformGrid horizontalButtons = new() { Columns = Pages.Length, MinWidth = Pages.Length * MinHorizontalTabWidth };
    private readonly DockPanel horizontalNavigation = new() { LastChildFill = true };
    private readonly ScrollViewer horizontalTabs = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false
    };
    private Button? tabsLeft;
    private Button? tabsRight;
    private readonly UniformGrid leftButtons = new() { Columns = 1 };
    private readonly UniformGrid rightButtons = new() { Columns = 1 };
    private readonly ScrollViewer leftTabs = SideTabScroll();
    private readonly ScrollViewer rightTabs = SideTabScroll();
    private readonly TextBlock nameText = Label("", Ink, 15);
    private readonly TextBlock connectionText = Label("", Muted, 12);
    private readonly Dictionary<string,Button> pageButtons = [];
    private readonly DispatcherTimer saveLayout = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly MfdDisplayRadar radar;
    private readonly MfdBezel bezel = new();
    private readonly Border screen = new() { BorderThickness = new Thickness(1), BorderBrush = Line, Background = Shell };
    private JsonElement? frame;
    internal bool PlayTestSession => Bool(frame,"MultiplayerPlaytest")==true;
    private string connection = "";
    private string? lastPageKey;
    private string? lastDamageSeat;
    private long lastDamageAt;
    private readonly TextBlock damageHoldNotice=Label("Showing last complete damage scan",Amber,12);
    private readonly IReadOnlyDictionary<string, MfdPageOption>? pageOptions;
    private readonly Button pageOptionsButton;
    internal event Action? MotionDemandChanged;
    private readonly FlightPanelWindow? panelHost;
    private bool panelRunning;
    private bool DisplayActive => panelHost != null ? panelRunning : IsVisible && WindowState != WindowState.Minimized;
    internal FrameworkElement Instrument => pageContent;
    internal bool LandingPerspective { set => groundRadar.LandingPerspective=value; }
    internal void SetInstrumentActive(bool active)
    {
        if (panelHost == null || panelRunning == active) return;
        panelRunning = active;
        UpdateRadarActivity();
    }
    internal string? ActiveTelemetryPage => DisplayActive &&
        !(settings.Page == "Ground Radar" && groundRadar.IsMouseCaptured) ? settings.Page : null;

    public MfdDisplayWindow(int number,MfdDisplaySettings settings,Action changed,Func<IReadOnlyDictionary<string,string>?>? readPalette = null, MfdNavigation? navigation = null,
        MfdBoostPreferences? boostPreferences = null, Action? saveBoostPreferences = null,
        IReadOnlyDictionary<string, MfdPageOption>? pageOptions = null, FlightPanelWindow? panelHost = null)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/KrazyIvan.SE2Controls;component/MfdScrollbars.xaml", UriKind.Relative)
        });
        this.settings = settings;
        this.pageOptions = pageOptions;
        groundRadar.SetDefaultDockingCamera(settings.DockingCamera);
        cockpitSlot = number;
        this.changed = changed;
        this.navigation = navigation;
        lcdPalette = readPalette;
        this.boostPreferences = boostPreferences;
        this.saveBoostPreferences = saveBoostPreferences;
        settings.HiddenCargoKinds ??= [];
        settings.ExpandedRows ??= [];
        settings.PageScrollOffsets ??= [];
        if (!Pages.Contains(settings.Page)) settings.Page = settings.Page == "GPS" ? "Autopilot" : Pages[0];
        if (settings.TargetReadout is not ("Crosshair" or "Ship Forward" or "Off"))
            settings.TargetReadout = "Crosshair";
        settings.TargetAngle = Math.Clamp(settings.TargetAngle, 5, 45);
        if (!RadarRanges.Contains(settings.RadarZoom)) settings.RadarZoom = RadarRanges[^1];
        this.panelHost = panelHost;
        groundRadar.CompactInstruments = panelHost != null;
        radar=new MfdDisplayRadar(ChangeRadarZoom,settings.RadarZoom,settings.RadarContacts,
            filters => { settings.RadarContacts=filters; changed(); },
            details: settings.RadarDetails, saveDetails: flags => { settings.RadarDetails=flags; changed(); }, readPalette: readPalette,
            showRadio: settings.RadarShowRadio, showGps: settings.RadarShowGps,
            compact: panelHost != null, saveNavigationFilters: (radio, gps) =>
            {
                settings.RadarShowRadio = radio;
                settings.RadarShowGps = gps;
                changed();
            });
        groundRadar.IsMouseCapturedChanged += (_, _) => MotionDemandChanged?.Invoke();
        Closed+=(_,_)=>radar.Stop();
        if (panelHost != null)
        {
            // Share the instrument and its renderer, without a desktop slot,
            // cockpit stream picker, HWND, placement callbacks or hotkeys.
            pageOptionsButton = new Button();
            pageContent.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pageContent.VerticalContentAlignment = VerticalAlignment.Stretch;
            Closed += (_,_) => rockInspector?.Close();
            return;
        }
        Title = $"SE2 Flight MFD {number}";
        MfdMouseGuard.Attach(this);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Background = Shell;
        Foreground = Ink;
        FontFamily = new FontFamily("Segoe UI");
        MinWidth = 340;
        MinHeight = 250;
        Opacity = Bounded(settings.Opacity,.3,1,1);
        Topmost = settings.AlwaysOnTop;
        bool restoreMaximized = SetPosition(number) && settings.Maximized;
        WindowChrome.SetWindowChrome(this,new WindowChrome { CaptionHeight=0, GlassFrameThickness=new Thickness(0),
            ResizeBorderThickness=new Thickness(7), CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false });

        UseLayoutRounding = true;
        screen.Background = DisplayBase;
        var layout = new DockPanel { LastChildFill=true,Margin=new Thickness(5) };
        var header = new DockPanel { LastChildFill=true,Background=DisplayCard,Margin=new Thickness(0,0,0,1) };
        var close = Button("×","Close this MFD",(_,_)=>Close());
        DockPanel.SetDock(close,Dock.Right);
        header.Children.Add(close);
        void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        var maximize = Button("□", "Maximize this MFD on its monitor", (_, _) => ToggleMaximize());
        DockPanel.SetDock(maximize, Dock.Right);
        header.Children.Add(maximize);
        pageOptionsButton = Button("Settings", "Open settings for this page", (_, _) =>
        {
            if (this.pageOptions?.GetValueOrDefault(settings.Page) is { } option) option.Open();
        });
        DockPanel.SetDock(pageOptionsButton, Dock.Right);
        header.Children.Add(pageOptionsButton);
        void UpdateMaximizeButton()
        {
            bool maximized = WindowState == WindowState.Maximized;
            maximize.Content = maximized ? "❐" : "□";
            string label = maximized ? "Restore this MFD to its previous size" : "Maximize this MFD on its monitor";
            maximize.ToolTip = label;
            System.Windows.Automation.AutomationProperties.SetName(maximize, label);
        }
        UpdateMaximizeButton();
        var title = new DockPanel { Margin = new Thickness(8, 3, 6, 3), Background = Brushes.Transparent };
        var numberText = Label($"MFD {number}", DisplayCyan, 13);
        numberText.FontWeight = nameText.FontWeight = FontWeights.SemiBold;
        nameText.Margin = new Thickness(0);
        numberText.Margin = new Thickness(0, 0, 10, 0);
        connectionText.Margin = new Thickness(0);
        numberText.VerticalAlignment = VerticalAlignment.Center;
        connectionText.MaxWidth = 168;
        connectionText.TextTrimming = TextTrimming.CharacterEllipsis;
        connectionText.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(connectionText, Dock.Right);
        DockPanel.SetDock(numberText, Dock.Left);
        title.Children.Add(connectionText);
        title.Children.Add(DisplayMark());
        title.Children.Add(numberText);
        var nameWidth = new GridNameFit { Child = nameText, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(nameWidth);
        title.MouseLeftButtonDown+=(_,e)=> {
            if (e.ClickCount == 2) { ToggleMaximize(); e.Handled = true; }
            else if (e.ButtonState == MouseButtonState.Pressed && WindowState == WindowState.Normal) DragMove();
        };
        header.Children.Add(title);
        DockPanel.SetDock(header,Dock.Top);
        layout.Children.Add(header);
        var status = BuildDisplayStatus();
        DockPanel.SetDock(status, Dock.Bottom);

        foreach (var page in Pages)
        {
            var pageTitle = PageTitle(page);
            var button=Button(pageTitle,$"Show {pageTitle} page",(_,_)=>SetPage(page));
            System.Windows.Automation.AutomationProperties.SetName(button, pageTitle);
            button.Padding=new Thickness(5,2,5,2);
            button.FontSize=12;
            button.FontWeight=FontWeights.SemiBold;
            button.BorderThickness=new Thickness(0,0,3,0);
            button.Template=(ControlTemplate)FindResource("OcsInstrumentTab");
            button.Content = new TextBlock { Text = pageTitle, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            pageButtons.Add(page,button);
        }

        DockPanel.SetDock(leftTabs, Dock.Left);
        DockPanel.SetDock(rightTabs, Dock.Right);
        leftTabs.Content = leftButtons;
        rightTabs.Content = rightButtons;
        SetupHorizontalNavigation();
        pageLayout.Children.Add(horizontalNavigation);
        pageLayout.Children.Add(leftTabs);
        pageLayout.Children.Add(rightTabs);
        SetupSideDividers();
        pageLayout.Children.Add(status);
        pageContent.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        pageContent.VerticalContentAlignment = VerticalAlignment.Stretch;
        pageLayout.Children.Add(new Border { Background=DisplayCard, BorderBrush=Line, BorderThickness=new Thickness(1),
            Padding=new Thickness(3), CornerRadius=new CornerRadius(5), Child=pageContent, ClipToBounds=true });
        horizontalNavigation.Background = leftTabs.Background = rightTabs.Background = DisplayRail;
        pageLayout.SizeChanged += (_,_) => FitDisplay();
        header.SizeChanged += (_,e) => connectionText.MaxWidth = Math.Clamp(e.NewSize.Width * .35, 65, 170);
        layout.Children.Add(pageLayout);
        RefreshPageButtons();
        var face = new Grid();
        screen.Child = layout;
        face.Children.Add(screen);
        face.Children.Add(bezel);
        Content = face;
        RefreshBezel();
        saveLayout.Tick+=(_,_)=>FlushLayout();
        LocationChanged+=(_,_)=>QueueLayout();
        SizeChanged+=(_,_)=>QueueLayout();
        StateChanged += (_, _) => { UpdateMaximizeButton(); QueueLayout(); UpdateRadarActivity(); };
        Loaded += (_, _) =>
        {
            if (!restoreMaximized) return;
            restoreMaximized = false;
            WindowState = WindowState.Maximized;
        };
        Closing += (_, _) => FlushLayout();
        IsVisibleChanged += (_, _) => UpdateRadarActivity();
        Refresh(null,"Waiting for Space Engineers 2");
    }

    private void UpdateRadarActivity()
    {
        if (!DisplayActive) homeReveal = null;
        if (ActiveTelemetryPage == "Radar" && ReferenceEquals(pageContent.Content, radar)) radar.Start();
        else radar.Stop();
        groundRadar.SetWindowVisible(DisplayActive);
        MotionDemandChanged?.Invoke();
    }

    internal void RefreshBezel()
    {
        screen.Margin = bezel.Apply(settings.ShowBezel,settings.BezelStyle);
    }

    private static ScrollViewer SideTabScroll() => new()
    {
        VerticalAlignment = VerticalAlignment.Top,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Focusable = false
    };

    private void SetupHorizontalNavigation()
    {
        tabsLeft = Button("‹", "Scroll MFD tabs left", (_, _) => ScrollHorizontalTabs(-1));
        tabsRight = Button("›", "Scroll MFD tabs right", (_, _) => ScrollHorizontalTabs(1));
        foreach (var arrow in new[] { tabsLeft, tabsRight })
        {
            arrow.Padding = new Thickness(5, 0, 5, 0);
            arrow.FontSize = 16;
            arrow.Margin = new Thickness(0);
            arrow.Visibility = Visibility.Collapsed;
        }
        DockPanel.SetDock(tabsLeft, Dock.Left);
        DockPanel.SetDock(tabsRight, Dock.Right);
        horizontalNavigation.Children.Add(tabsLeft);
        horizontalNavigation.Children.Add(tabsRight);
        horizontalTabs.Content = horizontalButtons;
        horizontalNavigation.Children.Add(horizontalTabs);

        horizontalNavigation.SizeChanged += (_, _) => RefreshHorizontalScroll();
        horizontalTabs.ScrollChanged += (_, _) => RefreshHorizontalScroll();
        horizontalTabs.PreviewMouseWheel += (_, e) =>
        {
            if (horizontalTabs.ScrollableWidth <= 0) return;
            ScrollHorizontalTabs(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        };
    }

    private void ScrollHorizontalTabs(int direction) =>
        horizontalTabs.ScrollToHorizontalOffset(horizontalTabs.HorizontalOffset + direction * 2 * horizontalButtons.Width / Pages.Length);

    private void RefreshHorizontalScroll()
    {
        bool overflow = horizontalNavigation.ActualWidth > 0 &&
            horizontalNavigation.ActualWidth + 0.5 < horizontalButtons.MinWidth;
        tabsLeft!.Visibility = tabsRight!.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        tabsLeft.IsEnabled = horizontalTabs.HorizontalOffset > 0.5;
        tabsRight.IsEnabled = horizontalTabs.HorizontalOffset + 0.5 < horizontalTabs.ScrollableWidth;
        var viewport = double.IsFinite(horizontalTabs.ViewportWidth) ? horizontalTabs.ViewportWidth : 0;
        // Show a whole number of buttons between the two navigation arrows.
        double minTab=horizontalButtons.MinWidth/Pages.Length;
        int visible=Math.Clamp((int)Math.Floor((viewport+.01)/minTab),1,Pages.Length);
        var width = Math.Max(horizontalButtons.MinWidth, viewport*Pages.Length/visible);
        if (horizontalButtons.Width != width) horizontalButtons.Width = width;
    }

    private void RevealCurrentTab()
    {
        if (!pageButtons.TryGetValue(settings.Page, out var button)) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (button.IsVisible) button.BringIntoView();
        }), DispatcherPriority.Loaded);
    }

    internal void RefreshPageButtons()
    {
        var position = settings.PageButtonPosition;
        bool left = position is MfdPageButtonPosition.Left or MfdPageButtonPosition.BothSides;
        bool right = position is MfdPageButtonPosition.Right or MfdPageButtonPosition.BothSides;
        bool bottom = position == MfdPageButtonPosition.Bottom;
        DockPanel.SetDock(horizontalNavigation, bottom ? Dock.Bottom : Dock.Top);
        horizontalNavigation.Margin = bottom ? new Thickness(0, 6, 0, 0) : new Thickness(0, 0, 0, 7);
        horizontalNavigation.Visibility = left || right ? Visibility.Collapsed : Visibility.Visible;
        leftTabs.Visibility = left ? Visibility.Visible : Visibility.Collapsed;
        rightTabs.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        leftDivider.Visibility = leftTabs.Visibility;
        rightDivider.Visibility = rightTabs.Visibility;
        FitSideButtons();
        horizontalButtons.Children.Clear();
        leftButtons.Children.Clear();
        rightButtons.Children.Clear();
        for (int i = 0; i < Pages.Length; i++)
        {
            var target = left && (!right || i < (Pages.Length + 1) / 2) ? leftButtons
                : right ? rightButtons : horizontalButtons;
            var button = pageButtons[Pages[i]];
            bool side = target != horizontalButtons;
            button.Margin = new Thickness(0);
            button.BorderThickness = target == leftButtons ? new Thickness(0,0,3,0)
                : target == rightButtons ? new Thickness(3,0,0,0)
                : bottom ? new Thickness(0,3,0,0) : new Thickness(0,0,0,3);
            var label = (TextBlock)button.Content;
            label.Text = ButtonTitle(Pages[i]);
            label.TextWrapping = TextWrapping.WrapWithOverflow;
            button.ToolTip = PageTitle(Pages[i]);
            target.Children.Add(button);
        }
        FitDisplay();
        MarkCurrentPage();
        RevealCurrentTab();
    }

    // Keep the saved page and telemetry key stable across versions.
    private static string PageTitle(string page) => page == "Ground Radar" ? "Topo Radar" : page;
    private static string ButtonTitle(string page) => page == "Connected Grids" ? "Docked" : PageTitle(page);

    internal bool HasPageButtonsAt(MfdPageButtonPosition position) => position switch
    {
        MfdPageButtonPosition.Left => leftButtons.Children.Count == Pages.Length,
        MfdPageButtonPosition.Right => rightButtons.Children.Count == Pages.Length,
        MfdPageButtonPosition.BothSides => leftButtons.Children.Count == (Pages.Length + 1) / 2 &&
                                           rightButtons.Children.Count == Pages.Length / 2,
        _ => horizontalButtons.Children.Count == Pages.Length && DockPanel.GetDock(horizontalNavigation) ==
             (position == MfdPageButtonPosition.Bottom ? Dock.Bottom : Dock.Top)
    };

    private sealed class GridNameFit : Decorator
    {
        private readonly ScaleTransform scale = new(1, 1);

        internal GridNameFit() => ClipToBounds = true;

        protected override Size MeasureOverride(Size constraint)
        {
            Child.Measure(new Size(double.PositiveInfinity, constraint.Height));
            return new Size(Math.Min(constraint.Width, Child.DesiredSize.Width), Child.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double width = Child.DesiredSize.Width;
            scale.ScaleX = width > size.Width ? Math.Max(.5, size.Width / width) : 1;
            Child.RenderTransform = scale;
            Child.Arrange(new Rect(0, 0, width, size.Height));
            return size;
        }
    }

    internal void CheckCompactTabs(string path)
    {
        var previous = settings.PageButtonPosition;
        try
        {
            foreach (var position in new[] { MfdPageButtonPosition.Top, MfdPageButtonPosition.Bottom })
            {
                settings.PageButtonPosition = position;
                RefreshPageButtons();
                horizontalTabs.ScrollToHorizontalOffset(0);
                UpdateLayout();
                if (leftDivider.IsVisible || rightDivider.IsVisible)
                    throw new InvalidOperationException("Unexpected side divider on horizontal MFD.");
                if (tabsRight is not { IsEnabled: true, Visibility: Visibility.Visible } || horizontalTabs.ScrollableWidth <= 0)
                    throw new InvalidOperationException("Compact horizontal MFD tabs cannot scroll to hidden pages.");
                CapturePreview(path + $".compact-tabs-{position}.png");
                horizontalTabs.ScrollToRightEnd();
                UpdateLayout();
                if (tabsLeft is not { IsEnabled: true } || tabsRight.IsEnabled)
                    throw new InvalidOperationException("Compact horizontal MFD tabs cannot reach the last page.");
                CapturePreview(path + $".compact-tabs-{position}-end.png");
            }
        }
        finally
        {
            settings.PageButtonPosition = previous;
            RefreshPageButtons();
        }
    }

    internal void CapturePreview(string path)
    {
        var view = (FrameworkElement)Content;
        UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),
            (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(path);
        encoder.Save(stream);
    }

    internal void CheckCompactHeader(string path)
    {
        Refresh(null, "Connected");
        if (nameText.RenderTransform is not ScaleTransform { ScaleX: 1 })
            throw new System.IO.InvalidDataException("The header was not laid out before the width check.");
        nameText.Text = string.Concat(Enumerable.Repeat("Ironstead Frontier Support Vessel ", 12));
        UpdateLayout();
        if (nameText.RenderTransform is not ScaleTransform { ScaleX: .5 })
            throw new System.IO.InvalidDataException("The long grid name did not stop compressing at 50%.");
        CapturePreview(path);
    }

    private bool SetPosition(int number)
    {
        var left=settings.Left;
        var top=settings.Top;
        if (left is double x && top is double y && double.IsFinite(x) && double.IsFinite(y) &&
            double.IsFinite(settings.Width) && double.IsFinite(settings.Height) &&
            settings.Width >= MinWidth && settings.Height >= MinHeight &&
            WindowMonitors.Restore(new Rect(x, y, settings.Width, settings.Height), settings.Monitor) is { } bounds)
        {
            Width = bounds.Width;
            Height = bounds.Height;
            Left = bounds.Left;
            Top = bounds.Top;
            return true;
        }
        var work=SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(570, work.Width));
        Height = Math.Max(MinHeight, Math.Min(410, work.Height));
        Left=work.Left+Math.Max(0,Math.Min(24+30*(number-1),work.Width-Width));
        Top=work.Top+Math.Max(0,Math.Min(24+30*(number-1),work.Height-Height));
        return false;
    }

    private void QueueLayout()
    {
        if (!IsLoaded) return;
        saveLayout.Stop();
        saveLayout.Start();
    }

    internal void FlushLayout()
    {
        saveLayout.Stop();
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top)) return;
        bool maximized = WindowState == WindowState.Maximized;
        var monitor = WindowMonitors.Locate(bounds);
        if (settings.Left == bounds.Left && settings.Top == bounds.Top && settings.Width == bounds.Width &&
            settings.Height == bounds.Height && settings.Maximized == maximized && settings.Monitor == monitor) return;
        settings.Left = bounds.Left;
        settings.Top = bounds.Top;
        settings.Width = bounds.Width;
        settings.Height = bounds.Height;
        settings.Maximized = maximized;
        settings.Monitor = monitor;
        changed();
    }

    public void SetAlwaysOnTop(bool enabled)
    {
        if (Topmost==enabled && settings.AlwaysOnTop==enabled) return;
        Topmost=enabled;
        settings.AlwaysOnTop=enabled;
        changed();
    }

    public void SetOpacity(double opacity)
    {
        var next=Bounded(opacity,.3,1,1);
        if (settings.Opacity==next && Opacity==next) return;
        Opacity=next;
        settings.Opacity=next;
        changed();
    }

    public void NextPage(int direction)
    {
        var index=Array.IndexOf(Pages,settings.Page);
        SetPage(Pages[(index+direction%Pages.Length+Pages.Length)%Pages.Length]);
    }

    private void SetPage(string page)
    {
        if (settings.Page==page) return;
        homeReveal = null;
        settings.Page=page;
        lastPageKey=null;
        DrawPage();
        RevealCurrentTab();
        changed();
    }

    internal void CycleTargetReadout()
    {
        settings.TargetReadout = settings.TargetReadout switch
        {
            "Crosshair" => "Ship Forward",
            "Ship Forward" => "Off",
            _ => "Crosshair"
        };
        RedrawTarget();
    }

    internal void ChangeTargetAngle(int change)
    {
        var angle = Math.Clamp(settings.TargetAngle + change, 5, 45);
        if (settings.TargetAngle == angle) return;
        settings.TargetAngle = angle;
        RedrawTarget();
    }

    private void RedrawTarget()
    {
        if (settings.Page == "Combat")
        {
            lastPageKey = null;
            DrawPage();
        }
        changed();
    }

    public void ChangeRadarZoom(int direction)
    {
        var index=Array.IndexOf(RadarRanges,settings.RadarZoom);
        var range=RadarRanges[Math.Clamp(index+direction,0,RadarRanges.Length-1)];
        if (range==settings.RadarZoom) return;
        settings.RadarZoom=range;
        radar.SetRange(range);
        changed();
    }

    public void Refresh(JsonElement? telemetry,string message)
    {
        if (telemetry == null) homeReveal = null;
        frame=telemetry;
        connection=message;
        var ship=String(telemetry,"Ship");
        nameText.Text=string.IsNullOrWhiteSpace(ship) ? "Ship telemetry" : ship;
        connectionText.Text=message;
        nameText.ToolTip = nameText.Text;
        connectionText.ToolTip = message;
        connectionText.Foreground=telemetry!=null && String(telemetry,"Status").Length==0 ? DisplayGreen : Amber;
        DrawPage();
    }

    private void DrawPage()
    {
        var option = pageOptions?.GetValueOrDefault(settings.Page);
        pageOptionsButton.Visibility = option == null ? Visibility.Collapsed : Visibility.Visible;
        pageOptionsButton.ToolTip = option?.Title;
        System.Windows.Automation.AutomationProperties.SetName(pageOptionsButton, option?.Title ?? "Page Options");
        if (panelHost == null)
        {
            RefreshCockpitStreamControls();
            UpdateDisplayStatus();
            if (markedPage!=settings.Page) MarkCurrentPage();
        }

        if (settings.Page == "Boost")
        {
            radar.Stop();
            DrawBoost(frame);
            return;
        }

        if (settings.Page == "Landing Assist")
        {
            radar.Stop();
            DrawLanding();
            return;
        }
        if (settings.Page == "Ground Radar")
        {
            radar.Stop();
            var content = GroundRadarContent();
            if (!ReferenceEquals(pageContent.Content, content)) pageContent.Content = content;
            return;
        }

        if (frame is { } navigationFrame)
        {
            switch (settings.Page)
            {
                case "Autopilot":
                    radar.Stop();
                    DrawAutopilot(navigationFrame);
                    return;
                case "Radio":
                    radar.Stop();
                    DrawRadio(navigationFrame);
                    return;
            }
        }

        var live=frame is { } data && String(data,"Status").Length==0;
        if (!live)
        {
            SetContent(connection,Label(connection,Muted,14));
            radar.Stop();
            return;
        }

        if (settings.Page=="Radar")
        {
            if (!ReferenceEquals(pageContent.Content,radar)) pageContent.Content=radar;
            lastPageKey=null;
            radar.Update(frame, navigation?.Selected(NavigationWorld(frame)), RadarMotionForFrame());
            if (ActiveTelemetryPage == "Radar") radar.Start();
            return;
        }

        radar.Stop();
        var snapshot=frame!.Value;
        switch (settings.Page)
        {
            case "Damage":
                // A seated grid must have at least the seat itself. An empty sample can
                // arrive while demand changes. Never flash a false all-clear on that frame.
                string seatId=String(snapshot,"SeatId");
                if (Number(snapshot,"Blocks")>0 && Bool(snapshot,"HullScanIncomplete")!=true)
                {
                    lastDamageSeat=seatId;
                    lastDamageAt=Environment.TickCount64;
                    if (damageHoldNotice.Parent==damageBody) damageBody.Children.Remove(damageHoldNotice);
                }
                else
                {
                    if (seatId.Length>0 && seatId==lastDamageSeat && Bool(snapshot,"SeatOccupied")==true &&
                        lastPageKey?.StartsWith("Damage|",StringComparison.Ordinal)==true &&
                        Environment.TickCount64-lastDamageAt<2500)
                    {
                        connectionText.Text="Holding last damage scan";
                        if (panelHost!=null && damageHoldNotice.Parent==null)
                            damageBody.Children.Insert(0,damageHoldNotice);
                    }
                    else SetContent("Hull scan pending",Label("Waiting for a complete damage scan",Muted,14));
                    break;
                }
                if (IsNew("Damage",snapshot,"Top","Side","Damaged","Missing","Blocks","Damage","SeatId","GridId","HullCells","HullPanes"))
                    pageContent.Content=Damage(snapshot);
                break;
            case "Cargo":
                if (IsNew("Cargo",snapshot,"Cargo","GridId","Ship"))
                    pageContent.Content=Cargo(snapshot);
                break;
            case "Combat":
                if (IsNewCombat(snapshot))
                    pageContent.Content=Combat(snapshot);
                break;
            case "Mining":
                if (IsNewMining(snapshot))
                    pageContent.Content=Mining(snapshot);
                break;
            case "Connected Grids":
                if (IsNew("Connected Grids",snapshot,"Connected","GridId"))
                    pageContent.Content=ConnectedGrids(snapshot);
                break;
            case "Systems":
                var totals=Member(snapshot,"Cargo");
                if (IsNew($"Systems|{String(totals,"Status")}|{OptionalNumber(totals,"Used")}|{OptionalNumber(totals,"Capacity")}",
                    snapshot,"Systems","SpeedLimitEnabled","Thrust","Details","GridId","Ship"))
                    pageContent.Content=Systems(snapshot);
                break;
        }
    }

    private bool IsNew(string page,JsonElement data,params string[] keys)
    {
        var key=page+"|"+MfdUnits.For(data)+"|"+string.Join("|",keys.Select(name=>Member(data,name)?.GetRawText() ?? ""));
        if (lastPageKey==key) return false;
        lastPageKey=key;
        return true;
    }

    private void SetContent(string key,UIElement content)
    {
        var state="Standby|"+key;
        if (lastPageKey==state) return;
        lastPageKey=state;
        pageContent.Content=content;
    }

    private UIElement Damage(JsonElement data)
    {
        var body=damageBody;
        bool solid = (damageViews ??= new HullViews(panelHost!=null ? pageContent : null)).Update(data);
        KeepViews(body,solid ? damageViews : null);
        body.Children.Insert(0,DamageSummary(data,compact:panelHost!=null));
        if (solid)
        {
            if (damageViews.Parent == null) body.Children.Add(damageViews);
        }
        else
        {
            // Older game plug-ins only send projected rows.
            var silhouettes=new UniformGrid { Rows=1,Margin=new Thickness(0,2,0,6) };
            silhouettes.Children.Add(Silhouette("TOP VIEW",Member(data,"Top")));
            silhouettes.Children.Add(Silhouette("SIDE VIEW",Member(data,"Side")));
            body.Children.Add(silhouettes);
        }
        var legend=new WrapPanel();
        foreach(var (text,color) in new[]{("Intact",Muted),("Damaged",Amber),("Recently missing",Red)})
            legend.Children.Add(new TextBlock { Text=text,Foreground=color, Margin=new Thickness(0,0,15,6) });
        body.Children.Add(legend);
        var details=Items(Member(data,"Damage")).ToArray();
        if (details.Length==0) Add(body,"No damaged blocks reported",Muted);
        foreach (var detail in details) Add(body,Text(detail),Amber);
        return damagePanel ??= StatePanel("Damage",panelHost==null ? DisplayHeading("DAMAGE / GRID INTEGRITY") : null,body);
    }

    private static UIElement Silhouette(string title, JsonElement? rows, Func<char, Brush?>? colorForCell = null)
    {
        var items=Items(rows).Select(Text).ToArray();
        var columns=Math.Max(1,items.Select(row=>row.Length).DefaultIfEmpty(0).Max());
        var panel=new StackPanel { Margin=new Thickness(0,0,5,0) };
        Add(panel,title,Accent,11);
        var drawing=new DrawingGroup();
        using (var context=drawing.Open())
        {
            context.DrawRectangle(Surface,null,new Rect(0,0,columns*8,Math.Max(1,items.Length)*8));
            for(var y=0;y<items.Length;y++)
                for(var x=0;x<items[y].Length;x++)
                {
                    char cell = items[y][x];
                    var color = colorForCell != null ? colorForCell(cell) :
                        cell switch { '1' => Intact, '2' => Amber, '3' => Red, _ => null };
                    if(color!=null) context.DrawRectangle(color,null,new Rect(x*8,y*8,7,7));
                }
        }

        var image=new Image { Source=new DrawingImage(drawing),Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Top,MaxHeight=140 };
        panel.Children.Add(image);
        return panel;
    }

    private static void AddBar(Panel target,double percent)
    {
        target.Children.Add(new ProgressBar { Height=7,Minimum=0,Maximum=100,Value=Bounded(percent,0,100,0),
            Foreground=Accent,Background=Line,Margin=new Thickness(0,0,0,6) });
    }

    private static double Percent(double used,double capacity) => capacity>0 ? Bounded(used/capacity*100,0,100,0) : 0;
    internal static double Bounded(double value,double min,double max,double fallback) =>
        Math.Clamp(double.IsFinite(value) ? value : fallback,min,max);
    internal static JsonElement? Member(JsonElement? value,string key) =>
        value is { ValueKind:JsonValueKind.Object } item && item.TryGetProperty(key,out var property) ? property : null;
    internal static double Number(JsonElement? value,string key) => OptionalNumber(value,key) ?? 0;
    internal static double? OptionalNumber(JsonElement? value,string key) =>
        Member(value,key) is { ValueKind:JsonValueKind.Number } item && item.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
    internal static string String(JsonElement? value,string key) => Member(value,key) is { } item ? Text(item) : "";
    private static string Text(JsonElement item) => item.ValueKind==JsonValueKind.String ? item.GetString() ?? "" : item.ToString();
    internal static IEnumerable<JsonElement> Items(JsonElement? value) =>
        value is { ValueKind:JsonValueKind.Array } item ? item.EnumerateArray().ToArray() : [];
    internal static Brush ColorBrush(string color)
    {
        var brush=(Brush)new BrushConverter().ConvertFromString(color)!;
        brush.Freeze();
        return brush;
    }
    internal static TextBlock Label(string text,Brush brush,double size) =>
        new() { Text=text,Foreground=brush,FontSize=size,Margin=new Thickness(0,0,0,4),TextWrapping=TextWrapping.Wrap };
    internal static void Add(Panel target,string text,Brush color,double size=13) => target.Children.Add(Label(text,color,size));

    internal static Button Button(string text,string tip,RoutedEventHandler clicked)
    {
        var button=new Button { Content=text,ToolTip=tip,Background=Surface,Foreground=Ink,BorderBrush=Line,
            Margin=new Thickness(2,1,2,1),Padding=new Thickness(8,3,8,3),MinHeight=24 };
        System.Windows.Automation.AutomationProperties.SetName(button,tip);
        WindowChrome.SetIsHitTestVisibleInChrome(button,true);
        button.Click+=clicked;
        return button;
    }
}
