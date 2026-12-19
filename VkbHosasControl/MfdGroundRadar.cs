using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly GroundRadarView groundRadar = new();
    private DockPanel? groundRadarContent;
    private string? groundRadarGrid;
    private readonly TextBlock safeZoneLabel = new()
    {
        Text = "(SAFE ZONE)", Foreground = Brushes.LightGreen, FontWeight = FontWeights.Bold,
        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2),
        Visibility = Visibility.Collapsed
    };
    internal bool ShowingGroundRadar => ActiveTelemetryPage == "Ground Radar";
    private bool manualDockingActive
    {
        get => settings.ManualDockingActive;
        set { settings.ManualDockingActive = value; RefreshManualButton(); }
    }
    private StackPanel? asteroidControls;
    private Button? inspectRock;
    internal bool RadarOreEnabled
    {
        get => radar.OreEnabled;
        set => radar.OreEnabled = value;
    }
    private Window? rockInspector;
    private Button? manualButton;
    private void RefreshManualButton()
    {
        if (manualButton == null) return;
        manualButton.Visibility = settings.TopoManualDocking ? Visibility.Visible : Visibility.Collapsed;
        manualButton.Content = TopoManualDockingActive ? "Exit Docking View" : "Enter Docking View";
    }
    internal bool TopoManualDockingActive => settings.TopoManualDocking && manualDockingActive;
    internal bool TopoDockingRequested => settings.TopoDockingView || TopoManualDockingActive;
    internal const int DefaultDockingViewRange = 250;
    private static readonly int[] DockingRangeSteps =
        [20, 30, 40, 50, 60, 70, 80, 90, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000, 2000, 3000, 4000, 5000];
    private int dockingViewRange = DefaultDockingViewRange;
    private Action<int>? showDockingViewRange;
    internal Action<int>? DockingViewRangeChanged { get; set; }

    internal void SetDockingViewRange(int meters)
    {
        dockingViewRange = meters;
        groundRadar.DockingRange = TopoDockingRequested ? meters : 0;
        showDockingViewRange?.Invoke(meters);
    }

    internal void SetDockingShipTransparency(int percent) => groundRadar.ShipTransparency = percent;

    internal void MoveDockingCamera(double yaw, double pitch)
    {
        if (ShowingGroundRadar) groundRadar.MoveDockingCamera(yaw, pitch);
    }

    internal void ResetDockingCamera()
    {
        if (ShowingGroundRadar && groundRadar.IsDockingCameraActive) groundRadar.ResetDockingCamera();
    }

    internal void ToggleManualDockingView()
    {
        if (!settings.TopoManualDocking) return;
        manualDockingActive = !manualDockingActive;
        groundRadar.ManualDocking = manualDockingActive;
        if (manualDockingActive) groundRadar.ResetDockingCamera();
        if (manualDockingActive && settings.Page != "Ground Radar") SetPage("Ground Radar");
        if (!manualDockingActive) groundRadar.DockingRange = 0;
        changed();
    }
    private bool spaceRange;
    private Action? refreshRange;
    internal int GroundRadarRangeMeters => TopoViews.RangeFor(settings,spaceRange);

    private UIElement GroundRadarContent()
    {
        if (groundRadarContent != null) return groundRadarContent;
        var range = new ComboBox { MinWidth = 65 };
        var normal = new[] { 500 }.Concat(Enumerable.Range(1,10).Select(km=>km*1000)).ToArray();
        int[] space = [100, ..normal];
        bool updating=false;
        refreshRange=()=>
        {
            updating=true;
            var meters=spaceRange ? space : normal;
            range.ItemsSource=meters.Select(m=>m<1000 ? $"{m} m" : $"{m/1000} km").ToArray();
            range.ToolTip=spaceRange ? "Space range · Saved separately for this profile" :
                "Gravity range · Saved separately for this profile";
            range.SelectedIndex=Array.IndexOf(meters,GroundRadarRangeMeters);
            groundRadar.AltitudeLimit=GroundRadarRangeMeters;
            updating=false;
        };
        refreshRange();
        range.SelectionChanged += (_, _) =>
        {
            if (updating || range.SelectedIndex < 0) return;
            int meters=(spaceRange ? space : normal)[range.SelectedIndex];
            TopoViews.SetRange(spaceRange,meters);
            groundRadar.AltitudeLimit = GroundRadarRangeMeters;
            if (TopoRangeChanged != null) TopoRangeChanged();
            else changed();
        };
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (settings.TopoManualDocking) settings.TopoDockingView = false;
        var docking = new CheckBox { Content = "Auto Docking View", IsChecked = settings.TopoDockingView,
            Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var manual = new CheckBox { Content = "Manual Docking View", IsChecked = settings.TopoManualDocking,
            Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            ToolTip = "Use Enter Docking View or assign Toggle Topo Radar Docking View in MFD Bindings." };
        docking.Click += (_, _) =>
        {
            settings.TopoDockingView = docking.IsChecked == true;
            if (settings.TopoDockingView) groundRadar.ResetDockingCamera();
            if (settings.TopoDockingView) settings.TopoManualDocking = manualDockingActive = false;
            manual.IsChecked = settings.TopoManualDocking;
            groundRadar.ManualDocking = TopoManualDockingActive;
            if (!TopoDockingRequested) groundRadar.DockingRange = 0;
            changed();
        };
        manual.Click += (_, _) =>
        {
            settings.TopoManualDocking = manual.IsChecked == true;
            if (settings.TopoManualDocking) settings.TopoDockingView = false;
            docking.IsChecked = settings.TopoDockingView;
            manualDockingActive = false;
            groundRadar.ManualDocking = false;
            groundRadar.DockingRange = 0;
            changed();
        };
        toolbar.Children.Add(docking);
        toolbar.Children.Add(manual);
        toolbar.Children.Add(new TextBlock { Text = "Detection range", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0), Foreground = Ink });
        toolbar.Children.Add(range);
        groundRadar.AltitudeLimit = GroundRadarRangeMeters;
        DockPanel.SetDock(toolbar, Dock.Top);
        groundRadarContent = new DockPanel();
        DockPanel.SetDock(safeZoneLabel, Dock.Top);
        groundRadarContent.Children.Add(safeZoneLabel);
        groundRadarContent.Children.Add(toolbar);
        var dockingRangeControls = BuildDockingRangeControls();
        DockPanel.SetDock(dockingRangeControls, Dock.Top);
        groundRadarContent.Children.Add(dockingRangeControls);
        groundRadarContent.Children.Add(groundRadar);
        return groundRadarContent;
    }

    private WrapPanel BuildDockingRangeControls()
    {
        var controls = new WrapPanel { Margin = new Thickness(6, 0, 6, 4) };
        var input = new TextBox { Width = 65, Background = Brushes.White, MaxLength = 16,
            VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Enter 20–5,000 metres. Press Enter or Apply." };
        var fewer = new Button { Content = "−", MinWidth = 24, ToolTip = "Decrease Docking View range" };
        var more = new Button { Content = "+", MinWidth = 24, ToolTip = "Increase Docking View range" };
        var apply = new Button { Content = "Apply", Margin = new Thickness(6, 0, 0, 0) };
        controls.Children.Add(new Label { Content = "Docking range", Target = input, Foreground = Ink });
        controls.Children.Add(fewer);
        controls.Children.Add(input);
        controls.Children.Add(more);
        controls.Children.Add(new TextBlock { Text = "m", Foreground = Ink, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0) });
        controls.Children.Add(apply);
        manualButton = NavigationButton("Enter Docking View", ToggleManualDockingView);
        RefreshManualButton();
        controls.Children.Add(manualButton);
        var saveView = new Button
        {
            Content = "Set View As Default Zoom/Angle", Margin = new Thickness(6, 0, 0, 0),
            IsEnabled = groundRadar.IsDockingCameraActive,
            ToolTip = "Save the current orbit angle and wheel zoom for this display and seat."
        };
        var savedView = new TextBlock { Foreground = Ink, Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center };
        var resetMap = new Button { Content = "Reset Topo View", Margin = new Thickness(6,0,0,0),
            ToolTip = "Return to the original forward view on this grid." };
        updateViewButtons = () =>
        {
            bool docked = groundRadar.IsDockingCameraActive;
            saveView.IsEnabled = docked || groundRadarGrid != null;
            saveView.Content = docked ? "Set View As Default Zoom/Angle" : "Set as New Grid Default";
            saveView.ToolTip = docked ? "Save the orbit and zoom for this display and seat."
                : "Use this angle for new grids in this profile. Existing grids keep their own views.";
            resetMap.Visibility = docked ? Visibility.Collapsed : Visibility.Visible;
            resetMap.IsEnabled = groundRadarGrid != null;
            savedView.Text = "";
        };
        groundRadar.ToolTip = "Drag to orbit. Double-click to restore the saved default.";
        groundRadar.DockingActiveChanged += _ => updateViewButtons();
        groundRadar.TopoOrbitEnded += reset =>
        {
            if (groundRadarGrid is not { } grid) return;
            if (reset) groundRadar.SetTopoOrbit(TopoViews.Default);
            SaveTopoView?.Invoke(grid, groundRadar.Orbit, false);
            savedView.Text = "";
        };
        resetMap.Click += (_,_) =>
        {
            if (groundRadarGrid is not { } grid) return;
            groundRadar.SetTopoOrbit(null);
            SaveTopoView?.Invoke(grid,groundRadar.Orbit,false);
            savedView.Text = "";
        };
        updateViewButtons();
        saveView.Click += (_, _) =>
        {
            if (!groundRadar.IsDockingCameraActive)
            {
                if (groundRadarGrid is not { } grid) return;
                SaveTopoView?.Invoke(grid, groundRadar.Orbit, true);
                savedView.Text = "New grid default saved";
                return;
            }
            settings.DockingCamera = groundRadar.DockingCamera;
            groundRadar.SetDefaultDockingCamera(settings.DockingCamera);
            changed();
            savedView.Text = "Default view saved";
        };
        controls.Children.Add(saveView);
        controls.Children.Add(resetMap);
        controls.Children.Add(savedView);
        var style = new ComboBox
        {
            ItemsSource = new[] { "Solid", "Contour", "Wireframe" },
            SelectedIndex = Math.Clamp(settings.AsteroidStyle,0,2), MinWidth=104,
            ToolTip = "Choose asteroid shading. Detected deposits use the Radar ore filter."
        };
        groundRadar.AsteroidStyle = style.SelectedIndex;
        style.SelectionChanged += (_,_) =>
        {
            if (style.SelectedIndex < 0) return;
            settings.AsteroidStyle = groundRadar.AsteroidStyle = style.SelectedIndex;
            groundRadar.InvalidateVisual();
            changed();
        };
        asteroidControls = new StackPanel { Orientation=Orientation.Horizontal, Visibility=Visibility.Collapsed };
        asteroidControls.Children.Add(new Label { Content="Asteroids", Target=style, Foreground=Ink });
        asteroidControls.Children.Add(style);
        inspectRock=NavigationButton("Inspect Scan",()=>
        {
            var detail=groundRadar.Inspect(this);
            if (detail==null) return;
            rockInspector?.Close();
            rockInspector=detail;
            detail.Closed+=(_,_)=>rockInspector=null;
            detail.Show();
        });
        inspectRock.ToolTip="Open a snapshot of loaded asteroids. Orbit and zoom independently of the live display.";
        ToolTipService.SetShowOnDisabled(inspectRock,true);
        inspectRock.IsEnabled=groundRadar.CanInspect;
        asteroidControls.Children.Add(inspectRock);
        controls.Children.Add(asteroidControls);
        bool Parse(out int meters) => int.TryParse(input.Text, NumberStyles.Integer | NumberStyles.AllowThousands,
            CultureInfo.CurrentCulture, out meters) && meters is >= 20 and <= 5000;
        void Validate()
        {
            bool valid = Parse(out int meters);
            input.Foreground = valid ? Brushes.Black : Brushes.DarkRed;
            apply.IsEnabled = valid && meters != dockingViewRange;
        }
        void Commit(int meters)
        {
            SetDockingViewRange(meters);
            DockingViewRangeChanged?.Invoke(meters);
        }
        input.TextChanged += (_, _) => Validate();
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (Parse(out int meters)) Commit(meters);
        };
        apply.Click += (_, _) => { if (Parse(out int meters)) Commit(meters); };
        fewer.Click += (_, _) => Commit(DockingRangeSteps.Last(step => step < dockingViewRange));
        more.Click += (_, _) => Commit(DockingRangeSteps.First(step => step > dockingViewRange));
        showDockingViewRange = meters =>
        {
            input.Text = meters.ToString(CultureInfo.CurrentCulture);
            fewer.IsEnabled = meters > DockingRangeSteps[0];
            more.IsEnabled = meters < DockingRangeSteps[^1];
            Validate();
        };
        showDockingViewRange(dockingViewRange);
        return controls;
    }

    internal void RefreshGroundRadar(string? grid, GroundRadarView.Snapshot? sample, DateTimeOffset captured)
    {
        var currentGrid = String(frame, "GridId");
        if (string.IsNullOrEmpty(currentGrid)) SelectTopoGrid(null);
        else if (grid == currentGrid && sample != null) SelectTopoGrid(grid);
        groundRadar.ManualDocking = TopoManualDockingActive;
        groundRadar.DockingRange = TopoDockingRequested ? dockingViewRange : 0;
        if (grid == null || grid != currentGrid)
            groundRadar.Update(null, default);
        else
            groundRadar.Update(sample, captured, settings.RadarContacts, settings.RadarShowGps,
                settings.RadarShowRadio ? navigation?.Selected(NavigationWorld(frame)) : null);
        if (grid!=null && grid==currentGrid && sample is { Range:>0 })
        {
            bool space=sample is { Altitude:null, Flight:null };
            if (spaceRange!=space)
            {
                int prior=GroundRadarRangeMeters;
                spaceRange=space;
                refreshRange?.Invoke();
                if (prior!=GroundRadarRangeMeters) MotionDemandChanged?.Invoke();
            }
        }
        if (inspectRock != null) inspectRock.IsEnabled=groundRadar.CanInspect;
        if (asteroidControls != null)
            asteroidControls.Visibility = grid != null && grid == currentGrid && sample is { Altitude:null, Range:>0 } &&
                !groundRadar.IsDockingCameraActive && !TopoManualDockingActive ? Visibility.Visible : Visibility.Collapsed;
        safeZoneLabel.Visibility = grid != null && grid == currentGrid && groundRadar.InSafeZone
            ? Visibility.Visible : Visibility.Collapsed;
    }
}

internal sealed record DockingCameraView(double Yaw, double Pitch, double Zoom);

internal sealed partial class GroundRadarView : FrameworkElement
{
    internal sealed record Target(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id);
    internal sealed record StaticShape(Vertex[] Corners, Vertex[] Connectors, Vertex[][]? Parts = null,
        Vertex[][]? DockingParts = null, bool Mobile = false);
    internal sealed record Snapshot(double? Altitude, int Size, double Range, double?[] Heights,
        Target[] Contacts, double ShipX, double ShipY, double Heading = 0, double Pitch = 0,
        double Roll = 0, double GroundElevation = 0, long PatchId = 0, StaticShape[]? StaticGrids = null,
        DockingSnapshot? Docking = null, Vertex[][]? SpaceVoxels = null, bool InSafeZone = false,
        FlightReadout? Flight = null, Rock[]? Asteroids = null);
    internal sealed record ScanPoint(double X,double Y,double Z)
    {
        internal bool Valid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    }
    internal sealed record Rock(float[] Points, int[] Indices, bool Partial = false, string? Body = null, ScanPoint? Marker = null);
    internal sealed record FlightReadout(double PitchDegrees, double? BankDegrees, double? Speed, double? Altitude);
    internal bool InSafeZone => latest?.InSafeZone == true;
    internal sealed record DockingSnapshot(int Range, StaticShape[] Grids, Vertex[][] ShipParts,
        Vertex[] ShipBounds, Vertex? ShipConnector, Vertex? TargetConnector, bool Automatic = true, Vertex[][]? Voxels = null);

    private static readonly Brush[] Palette =
    [
        Paint("#14243B"), Paint("#16354E"), Paint("#184556"), Paint("#205B60"),
        Paint("#326F72"), Paint("#4C8388"), Paint("#719BA2"), Paint("#94B2BC")
    ];
    private static readonly Pen Contour = Line("#70A9B7", .7);
    private static readonly Pen MajorContour = Line("#AFE8EB", 1.15);
    private const int ContourMeters = 3;
    private const int PlanetaryContourMeters = 20;
    private static readonly Pen ShipOutline = Line("#09131F", 2);
    private static readonly Pen OpeningLeader = Line("#FF7D87", 1.1);
    private static readonly Pen MarkerOutline = new(Brushes.Black, 1.5);
    private static readonly Pen StaticEdge = Line("#D9EBFF", 1);
    private static readonly Pen HeightGuide = Line("#D8FFE091", 1.2);
    private static readonly Pen MobileEdge = Line("#B2FFEF", 1);
    private static readonly Brush[] HullFaces = [Paint("#81BBE5"), Paint("#649BC4"), Paint("#3E719A")];
    private static readonly Brush[] StationFaces = [Paint("#A9C4E1"), Paint("#829FC2"), Paint("#546D90")];
    private static readonly Brush[] MobileFaces = [Paint("#75E0C3"), Paint("#49B9A4"), Paint("#327D74")];
    private static readonly Pen HullEdge = Line("#B6EEFF", 1.25);
    internal const int DefaultShipTransparency = 65;
    private int shipTransparency = DefaultShipTransparency;
    private (DockingSnapshot Frame, Size Size, DockingCameraView Camera, DrawingGroup Faces, Geometry? Outline)? hullCache;
    private (DockingSnapshot Frame, Size Size, DockingCameraView Camera, DrawingGroup Scene)? dockingSceneCache;

    internal int ShipTransparency
    {
        get => shipTransparency;
        set
        {
            int percent = Math.Clamp(value, 0, 100);
            if (shipTransparency == percent) return;
            shipTransparency = percent;
            InvalidateVisual();
        }
    }
    private static readonly Pen ConnectorRing = Line("#62FF93", 1.6);
    internal readonly record struct Vertex(double X, double Y, double Elevation);
    private readonly record struct Pose(double X, double Y, double Altitude, double Heading, double Pitch, double Roll);
    private Snapshot? snapshot;
    private Snapshot? latest;
    private Pose pose, targetPose;
    private double terrainOpacity;
    private bool terrainExpected, animating;
    private long lastRender;
    private long lastPulseRender;
    private DateTimeOffset timestamp;
    private RadarContactKinds kinds;
    private bool gps;
    private HashSet<string>? frequencies;
    private double altitudeLimit = 1000;
    private int dockingRange;
    private const int DockingHoldMilliseconds = 1500;
    private DockingSnapshot? dockingFrame;
    private static readonly double DefaultDockingPitch = Math.Atan2(.56, .78);
    private double dockingYaw;
    private double dockingPitch = DefaultDockingPitch;
    private double dockingZoom = 1;
    private DockingCameraView defaultDockingCamera = new(0, DefaultDockingPitch, 1);
    internal DockingCameraView DockingCamera => new(dockingYaw, dockingPitch, dockingZoom);
    internal event Action<bool>? DockingActiveChanged;
    private WpfPoint? orbitPointer;
    private WpfPoint orbitStart;
    private bool resetOnClick;
    private long lastDockingFrame;
    private double dockingPulse;
    private bool DockingActive => dockingRange > 0 && dockingFrame != null;
    internal bool IsDockingCameraActive => DockingActive;
    internal bool ManualDocking
    {
        private get;
        set
        {
            if (field == value) return;
            field = value;
            ClearDocking();
        }
    }
    internal int DockingRange
    {
        set
        {
            if (dockingRange == value) return;
            dockingRange = value;
            ClearDocking();
        }
    }

    internal void ClearDocking()
    {
        bool hadFrame = dockingFrame != null;
        dockingFrame = null;
        hullCache = null;
        dockingSceneCache = null;
        if (hadFrame) DockingActiveChanged?.Invoke(false);
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
    }

    internal void ResetDockingCamera()
    {
        (dockingYaw, dockingPitch, dockingZoom) = defaultDockingCamera;
        InvalidateVisual();
    }

    internal void SetDefaultDockingCamera(DockingCameraView? view)
    {
        defaultDockingCamera = view is { } saved &&
            double.IsFinite(saved.Yaw) && double.IsFinite(saved.Pitch) && double.IsFinite(saved.Zoom)
            ? new(Math.IEEERemainder(saved.Yaw, 2 * Math.PI), Math.Clamp(saved.Pitch, -Math.PI / 2, Math.PI / 2),
                Math.Clamp(saved.Zoom, .25, 16))
            : new(0, DefaultDockingPitch, 1);
        ResetDockingCamera();
    }

    internal void MoveDockingCamera(double yaw, double pitch)
    {
        if (!DockingActive) return;
        dockingYaw = Math.IEEERemainder(dockingYaw + yaw, 2 * Math.PI);
        dockingPitch = Math.Clamp(dockingPitch + pitch, -Math.PI / 2, Math.PI / 2);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!DockingActive && (latest == null || ManualDocking && dockingRange > 0)) return;
        if (!CaptureMouse()) return;
        draggingMap = !DockingActive;
        dragOrigin = draggingMap ? orbit : null;
        orbitPointer = orbitStart = e.GetPosition(this);
        resetOnClick = e.ClickCount == 2;
        Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!DockingActive) return;
        dockingZoom = Math.Clamp(dockingZoom * Math.Pow(1.18, e.Delta / 120d), .25, 16);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (orbitPointer is not { } previous || !IsMouseCaptured) return;
        var current = e.GetPosition(this);
        if (resetOnClick && (current - orbitStart).LengthSquared < 16) return;
        resetOnClick = false;
        var delta = current - previous;
        orbitPointer = current;
        if (draggingMap) MoveTopoOrbit(delta.X * .012,delta.Y * .012);
        else MoveDockingCamera(delta.X * .012, delta.Y * .012);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (orbitPointer == null) return;
        if (resetOnClick)
        {
            if (draggingMap) { dragOrigin = null; TopoOrbitEnded?.Invoke(true); }
            else ResetDockingCamera();
        }
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        orbitPointer = null;
        Cursor = null;
        bool save = draggingMap && dragOrigin != null && dragOrigin != orbit;
        draggingMap = false;
        dragOrigin = null;
        if (save) TopoOrbitEnded?.Invoke(false);
        if (DockingActive) lastDockingFrame = Environment.TickCount64;
        InvalidateVisual();
    }
    internal double AltitudeLimit
    {
        set
        {
            altitudeLimit = value;
            RefreshTarget();
        }
    }

    internal GroundRadarView()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Animate();
            else StopAnimation();
        };
    }

    internal void Update(Snapshot? sample, DateTimeOffset captured, RadarContactKinds filters = RadarContactKinds.All,
        bool showGps = true, HashSet<string>? selectedFrequencies = null)
    {
        if (IsMouseCaptured) return;
        bool displayChanged = kinds != filters || gps != showGps || !ReferenceEquals(frequencies, selectedFrequencies);
        (kinds, gps, frequencies) = (filters, showGps, selectedFrequencies);
        if (sample == null)
        {
            if (latest == null || DateTimeOffset.UtcNow - timestamp < TimeSpan.FromMilliseconds(450)) return;
            latest = null;
            timestamp = default;
        }
        else
        {
            if (captured == timestamp && !displayChanged) return;
            if (captured != timestamp)
            {
                latest = sample;
                if (dockingRange > 0 && latest?.Docking is { } docking && docking.Range == dockingRange &&
                    (ManualDocking || docking.Automatic))
                {
                    bool wasActive = DockingActive;
                    dockingFrame = docking;
                    lastDockingFrame = Environment.TickCount64;
                    if (!wasActive) DockingActiveChanged?.Invoke(true);
                }
            }
            timestamp = captured;
        }
        RefreshTarget();
    }

    private void RefreshTarget()
    {
        terrainExpected = latest is { Altitude: { } altitude, Size: >= 2 and <= 33, Range: > 0 } &&
            altitude <= altitudeLimit && latest.Heights?.Length == latest.Size * latest.Size;
        if (terrainExpected && latest is { } incoming)
        {
            targetPose = new(incoming.ShipX, incoming.ShipY, incoming.Altitude!.Value,
                incoming.Heading, incoming.Pitch, incoming.Roll);
            if (snapshot == null || terrainOpacity == 0) pose = targetPose;
            else if (snapshot.PatchId != incoming.PatchId)
                pose = pose with { X = targetPose.X, Y = targetPose.Y };
            snapshot = incoming;
        }
        Animate();
        InvalidateVisual();
    }

    private bool windowVisible = true;

    internal void SetWindowVisible(bool visible)
    {
        windowVisible = visible;
        if (visible) Animate();
        else
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            StopAnimation();
        }
    }

    private void Animate()
    {
        if (animating || !IsVisible || !windowVisible) return;
        animating = true;
        lastRender = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += RenderFrame;
    }

    private void StopAnimation()
    {
        if (!animating) return;
        CompositionTarget.Rendering -= RenderFrame;
        animating = false;
    }

    private void RenderFrame(object? sender, EventArgs args)
    {
        if (DockingActive && !IsMouseCaptured && Environment.TickCount64 - lastDockingFrame >= DockingHoldMilliseconds)
            ClearDocking();
        long now = Stopwatch.GetTimestamp();
        double seconds = Math.Clamp(Stopwatch.GetElapsedTime(lastRender, now).TotalSeconds, 0, .1);
        lastRender = now;
        double fade = terrainExpected ? 1 : 0;
        double previousOpacity = terrainOpacity;
        terrainOpacity += Math.Clamp(fade - terrainOpacity, -seconds / .85, seconds / .35);
        if (!terrainExpected && terrainOpacity <= 0) snapshot = null;
        double step = 1 - Math.Exp(-seconds / .12);
        double headingError = Math.IEEERemainder(targetPose.Heading - pose.Heading, 2 * Math.PI);
        var next = new Pose(
            pose.X + (targetPose.X - pose.X) * step, pose.Y + (targetPose.Y - pose.Y) * step,
            pose.Altitude + (targetPose.Altitude - pose.Altitude) * step, pose.Heading + headingError * step,
            pose.Pitch + (targetPose.Pitch - pose.Pitch) * step, pose.Roll + (targetPose.Roll - pose.Roll) * step);
        bool settling = Math.Abs(next.X - targetPose.X) + Math.Abs(next.Y - targetPose.Y) > .0005 ||
            Math.Abs(next.Altitude - targetPose.Altitude) > .25 || Math.Abs(headingError) > .001 ||
            Math.Abs(next.Pitch - targetPose.Pitch) + Math.Abs(next.Roll - targetPose.Roll) > .001;
        pose = settling ? next : targetPose;
        bool pulsing = DockingActive ? !IsMouseCaptured
            : (terrainExpected ? snapshot : latest)?.StaticGrids?.Any(grid => grid.Connectors.Length > 0) == true;
        bool pulseDue = pulsing && Stopwatch.GetElapsedTime(lastPulseRender, now).TotalMilliseconds >= 50;
        if (pulseDue) lastPulseRender = now;
        if (settling || previousOpacity != terrainOpacity || pulseDue) InvalidateVisual();
        if (!pulsing && (!settling || snapshot == null) && Math.Abs(terrainOpacity - fade) < .001) StopAnimation();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawRectangle(MfdDisplayWindow.Surface, null, new Rect(RenderSize));
        if (DockingActive)
        {
            DrawDocking(drawing);
            return;
        }
        if (ManualDocking && dockingRange > 0)
        {
            DrawText(drawing, "Waiting for Docking View geometry", new WpfPoint(10, 8), MfdDisplayWindow.Accent);
            return;
        }
        // Flight instruments belong to the regular map only. Both docking modes
        // (including the waiting state above) leave the whole camera unobstructed.
        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        DrawMap(drawing);
        if (latest?.Flight is { } flight) DrawFlight(drawing, flight);
        drawing.Pop();
    }

    private void DrawMap(DrawingContext drawing)
    {
        if (latest is { Altitude: null, Range: > 0 } space && (space.SpaceVoxels is { Length: > 0 } ||
            space.StaticGrids is { Length: > 0 } || space.Asteroids is { Length: > 0 } || space.Contacts.Any(Visible)))
        {
            DrawSpaceVoxels(drawing, space);
            return;
        }
        if (snapshot is not { } data || terrainOpacity <= 0)
        {
            DrawMapTitle(drawing);
            DrawStatus(drawing, 1);
            return;
        }
        double transition = terrainOpacity * terrainOpacity * (3 - 2 * terrainOpacity);
        drawing.PushOpacity(transition);
        var known = data.Heights.OfType<double>().Where(double.IsFinite).ToArray();
        double minimum = known.Length > 0 ? known.Min() : 0;
        double maximum = known.Length > 0 ? known.Max() : 0;
        double center = (maximum + minimum) / 2;
        double relief = Math.Max(140, maximum - minimum);
        double headingSin = Math.Sin(pose.Heading+orbit.Yaw), headingCos = Math.Cos(pose.Heading+orbit.Yaw);
        double bank = Math.Clamp(pose.Roll, -.8, .8) * .14;
        double shipElevation = data.GroundElevation + pose.Altitude;
        double tilt = Math.Clamp(PlanetTilt+orbit.Tilt, .34, Math.PI/2);
        double depth = Math.Clamp(Math.Sin(tilt) + Math.Clamp(pose.Pitch,-.8,.8)*.09, .30, 1);
        double lift = ActualHeight * .46 * Math.Cos(tilt) / Math.Max(relief, Math.Abs(shipElevation - center));
        WpfPoint Position(Vertex point, double scale)
        {
            double dx = point.X - pose.X, dy = point.Y - pose.Y;
            double across = dx * headingCos - dy * headingSin;
            double ahead = dx * headingSin + dy * headingCos;
            double screenX = across * scale;
            double screenY = -ahead * scale * depth - (point.Elevation - center) * lift;
            return new(ActualWidth / 2 + screenX - screenY * bank, ActualHeight * .47 + screenY + screenX * bank);
        }
        double horizontal = reliefSurface.Draw(drawing, RenderSize, data, pose, orbit, center, relief, lift, depth, Position);
        WpfPoint Project(Vertex point) => Position(point, horizontal);
        foreach (var target in data.Contacts ?? [])
        {
            if (!Visible(target)) continue;
            var point = Project(new(target.X, target.Y, target.Elevation));
            if (target.Kind == "TerrainOpening")
            {
                DrawOpening(drawing, point, target.Name ?? "Possible cave / tunnel");
                continue;
            }
            var brush = target.Kind switch
            {
                "Ore" => Brushes.Gold,
                "Radio" => MfdDisplayWindow.Accent,
                "GPS" => MfdDisplayWindow.Ink,
                _ => target.Relation == "Hostile" ? MfdDisplayWindow.Red : Brushes.White
            };
            drawing.DrawEllipse(brush, MarkerOutline, point, 4, 4);
        }
        double pulse = Environment.TickCount64 % 1600 / 1600d;
        foreach (var grid in data.StaticGrids ?? [])
        {
            var parts = grid.Parts is { Length: > 0 } wideParts ? wideParts : [grid.Corners];
            foreach (var part in parts)
            {
                DrawMapBlock(drawing, grid, part, Project, data.Range);
            }
            DrawSmallGrid(drawing, grid, Project);
            foreach (var connector in grid.Connectors)
            {
                DrawConnector(drawing, Project(connector), pulse);
            }
        }
        // Use actual elevations for both grid types, their connectors and our ship.
        var ship = Project(new(pose.X, pose.Y, shipElevation));
        var footprint = Project(new(pose.X, pose.Y, data.GroundElevation));
        if ((footprint - ship).Length > 16)
        {
            drawing.DrawLine(HeightGuide, ship, footprint);
            drawing.DrawEllipse(ShipOutline.Brush, HeightGuide, footprint, 4, 2.5);
        }
        DrawShipMarker(drawing, ship, depth, bank);
        DrawLegend(drawing, center, relief);
        drawing.Pop();
        DrawMapTitle(drawing);
        DrawStatus(drawing, 1 - transition);
    }

    internal int AsteroidStyle { get; set; }
    private readonly Ocs.Lcd.RockRaster rockRaster = new();
    private System.Windows.Media.Imaging.WriteableBitmap? rockImage;
    private static readonly Brush OreInk=Paint("#76FFAD"), OreHalo=Paint("#3570FF93");
    private static readonly Pen OreRing=Line("#99FFC3",1.4);
    private static readonly Brush SampleInk=Paint("#FFBF62"), SampleHalo=Paint("#38FFB84C");
    private static readonly Pen SampleRing=Line("#FFBF62",1.4);

    private void DrawAsteroids(DrawingContext drawing, Snapshot space, WpfPoint origin,
        double scale, double limit, double angle)
    {
        if (space.Asteroids is not { Length:>0 } rocks || ActualWidth<1 || ActualHeight<1) return;
        double ratio=Math.Min(1,900/Math.Max(ActualWidth,ActualHeight));
        int w=Math.Max(1,(int)Math.Round(ActualWidth*ratio)),h=Math.Max(1,(int)Math.Round(ActualHeight*ratio));
        rockRaster.Begin(w,h,origin.X*ratio,origin.Y*ratio,scale*ratio,limit,orbit.Yaw,angle,AsteroidStyle);
        foreach (var rock in rocks)
            if (rock is { Points:not null, Indices:not null })
                rockRaster.Add(rock.Points,rock.Indices,space.Range,rock.Partial);
        if (rockImage==null || rockImage.PixelWidth!=w || rockImage.PixelHeight!=h)
            rockImage=new(w,h,96,96,PixelFormats.Bgra32,null);
        rockImage.WritePixels(new Int32Rect(0,0,w,h),rockRaster.Pixels,w*4,0);
        drawing.DrawImage(rockImage,new Rect(RenderSize));
    }

    private void DrawDeposits(DrawingContext drawing, Snapshot space, Func<Vertex,WpfPoint> project, double limit)
    {
        if (!kinds.HasFlag(RadarContactKinds.Ore)) return;
        var occupied=new List<Rect>();
        double Distance(Target t) => Math.Sqrt((t.X*t.X+t.Y*t.Y)*space.Range*space.Range+t.Elevation*t.Elevation);
        foreach (var target in space.Contacts.Where(t=>t.Kind=="Ore" && Distance(t)<=limit).OrderBy(Distance))
        {
            var point=project(new(target.X,target.Y,target.Elevation));
            if (point.X<0 || point.X>ActualWidth || point.Y<26 || point.Y>ActualHeight-27) continue;
            bool estimate=target.Relation=="Sample";
            var ink=estimate ? SampleInk : OreInk;
            drawing.DrawEllipse(estimate ? SampleHalo : OreHalo,null,point,9,9);
            drawing.DrawEllipse(ink,MarkerOutline,point,3,3);
            drawing.DrawEllipse(null,estimate ? SampleRing : OreRing,point,6,6);
            if (occupied.Count>=5 || ActualWidth<210) continue;
            string name=string.IsNullOrWhiteSpace(target.Name) ? "Ore" : target.Name;
            if (name.Length>16) name=name[..15]+"…";
            string text=$"{(estimate ? "Possible " : "")}{name}  {Distance(target):N0} m";
            var label=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"),12,ink,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double width=label.Width+12;
            var box=new Rect(point.X+width+12<ActualWidth ? point.X+11 : point.X-width-11,point.Y-10,width,20);
            if (box.Left<0 || box.Top<25 || box.Bottom>ActualHeight-28 || occupied.Any(b=>b.IntersectsWith(box)) ||
                box.IntersectsWith(new Rect(ActualWidth*.5-16,ActualHeight*.52-16,32,32))) continue;
            drawing.DrawRoundedRectangle(MfdDisplayWindow.Surface,null,box,3,3);
            drawing.DrawText(label,new WpfPoint(box.X+6,box.Y+2));
            occupied.Add(box);
        }
    }

    private void DrawSpaceVoxels(DrawingContext drawing, Snapshot space)
    {
        double limit = Math.Min(altitudeLimit, space.Range);
        double scale = Math.Max(1, Math.Min(ActualWidth - 24, ActualHeight - 55)) / (2.05 * limit);
        var origin = new WpfPoint(ActualWidth / 2, ActualHeight * .52);
        double angle = Math.Clamp(SpaceTilt+orbit.Tilt,-Math.PI/2,Math.PI/2);
        double sn = Math.Sin(orbit.Yaw), cs = Math.Cos(orbit.Yaw), sp = Math.Sin(angle), cp = Math.Cos(angle);
        double Ahead(Vertex v) => (v.X*sn + v.Y*cs)*space.Range;
        double Depth(Vertex v) => Ahead(v)*cp - v.Elevation*sp;
        WpfPoint Project(Vertex v) => origin + new Vector((v.X*cs-v.Y*sn)*space.Range,
            -Ahead(v)*sp - v.Elevation*cp) * scale;
        DrawAsteroids(drawing,space,origin,scale,limit,angle);
        if (space.SpaceVoxels is { Length:>0 } fallback)
            DrawVoxelSurfaces(drawing, limit>=space.Range ? fallback : fallback.Where(face=>face.All(v=>
                (v.X*v.X+v.Y*v.Y)*space.Range*space.Range+v.Elevation*v.Elevation<=limit*limit)).ToArray(), Project, Depth);
        double pulse = Environment.TickCount64 % 1600 / 1600d;
        foreach (var grid in space.StaticGrids ?? [])
        {
            foreach (var part in grid.Parts is { Length: > 0 } parts ? parts : [grid.Corners])
                DrawMapBlock(drawing, grid, part, Project, space.Range);
            DrawSmallGrid(drawing, grid, Project);
            foreach (var connector in grid.Connectors) DrawConnector(drawing, Project(connector), pulse);
        }
        DrawDeposits(drawing,space,Project,limit);
        DrawShipMarker(drawing,origin,sp,0);
        DrawText(drawing, "Topo Radar · Space", new WpfPoint(10, 8), MfdDisplayWindow.Accent);
        string info = space.Asteroids is { Length: > 0 } && float.IsFinite(rockRaster.Closest)
            ? $"Nearest surface ≈ {rockRaster.Closest:N0} m" : "Space scan";
        if (space.Asteroids is {Length:>0} scans && float.IsFinite(rockRaster.Closest))
        {
            if (scans[0].Partial) info=$"Partial  ·  ≈ {rockRaster.Closest:N0} m";
            if (AsteroidStyle==1 && ActualWidth>320) info += $"  ·  {limit*.03:0} m contours";
        }
        else if (space.SpaceVoxels is { Length:>0 }) info="Partial  ·  Points only";
        DrawText(drawing, info, new WpfPoint(10, ActualHeight-22), MfdDisplayWindow.Ink);
        if (ActualWidth>340)
        {
            double step=limit/3;
            step=step>=1000 ? Math.Floor(step/500)*500 : step>=100 ? Math.Floor(step/100)*100 : 25;
            var edge=new WpfPoint(ActualWidth-12,ActualHeight-8);
            drawing.DrawLine(MajorContour,edge-new Vector(step*scale,0),edge);
            DrawText(drawing, $"{step:N0} m",edge-new Vector(Math.Max(52,step*scale),18),MfdDisplayWindow.Ink);
        }
    }

    private static void DrawSmallGrid(DrawingContext drawing, StaticShape grid, Func<Vertex, WpfPoint> project)
    {
        var outline = grid.Corners.Select(project).ToArray();
        if (outline.Length > 0 && outline.Max(p => p.X) - outline.Min(p => p.X) < 6 &&
            outline.Max(p => p.Y) - outline.Min(p => p.Y) < 6)
            drawing.DrawEllipse((grid.Mobile ? MobileFaces : StationFaces)[0], grid.Mobile ? MobileEdge : StaticEdge,
                new WpfPoint(outline.Average(p => p.X), outline.Average(p => p.Y)), 3, 3);
    }

    private static void DrawMapBlock(DrawingContext drawing, StaticShape grid, Vertex[] part,
        Func<Vertex, WpfPoint> project, double range)
    {
        var faces = grid.Mobile ? MobileFaces : StationFaces;
        DrawGridPart(drawing, part, project, faces[0], grid.Mobile ? MobileEdge : StaticEdge, faces, range);
    }

    private void DrawDocking(DrawingContext drawing)
    {
        if (dockingFrame is not { Range: > 0 } frame) return;
        string hullStatus = frame.ShipParts.Length == 0 ? " · Hull estimate" : "";
        DrawText(drawing, $"Topo Radar · Docking View · {dockingRange} m{hullStatus}", new WpfPoint(10, 8), MfdDisplayWindow.Accent);
        double width = Math.Max(1, ActualWidth - 24);
        double height = Math.Max(1, ActualHeight - 56);
        double yawCos = Math.Cos(dockingYaw), yawSin = Math.Sin(dockingYaw);
        double pitchCos = Math.Cos(dockingPitch), pitchSin = Math.Sin(dockingPitch);
        double Ahead(Vertex vertex) => (vertex.X * yawSin + vertex.Y * yawCos) * frame.Range;
        double Depth(Vertex vertex) => Ahead(vertex) * pitchCos - vertex.Elevation * pitchSin;
        Vector Offset(Vertex vertex) => new((vertex.X * yawCos - vertex.Y * yawSin) * frame.Range,
            -Ahead(vertex) * pitchSin - vertex.Elevation * pitchCos);

        var voxels = frame.Voxels ?? [];
        // Docking range is measured between ports, not from the center of the ship.
        // A bow or stern connector can put the target outside the nominal camera.
        var extent = frame.ShipBounds.Concat(new[] { frame.ShipConnector, frame.TargetConnector }.OfType<Vertex>())
            .Select(Offset).ToArray();
        double halfWidth = Math.Max(1, extent.Select(point => Math.Abs(point.X)).DefaultIfEmpty().Max());
        double halfHeight = Math.Max(1, extent.Select(point => Math.Abs(point.Y)).DefaultIfEmpty().Max());
        double nominalRadius = frame.Range;
        double scale = Math.Min(Math.Min(width, height) / (2 * nominalRadius) * dockingZoom,
            Math.Min(width / (2.2 * halfWidth), height / (2.2 * halfHeight)));
        var origin = new WpfPoint(ActualWidth / 2, 30 + height / 2);
        WpfPoint Project(Vertex vertex) => origin + Offset(vertex) * scale;

        drawing.PushClip(new RectangleGeometry(new Rect(0, 27, ActualWidth, Math.Max(0, ActualHeight - 27))));
        var camera = DockingCamera;
        if (dockingSceneCache is not { } scene || !ReferenceEquals(scene.Frame, frame) ||
            scene.Size != RenderSize || scene.Camera != camera)
        {
            var stationScene = new DrawingGroup();
            var structures = frame.Grids.SelectMany(grid => grid.DockingParts is { Length: > 0 } detailed ? detailed :
                    grid.Parts is { Length: > 0 } coarse ? coarse : [grid.Corners],
                (grid, part) => (Part: part, Terrain: false, grid.Mobile)).Where(item => item.Part.Length is 3 or 8);
            var elevations = voxels.SelectMany(face => face).Select(point => point.Elevation).ToArray();
            double low = elevations.Length > 0 ? elevations.Min() : 0;
            double relief = elevations.Length > 0 ? Math.Max(3, elevations.Max() - low) : 3;
            using (var layer = stationScene.Open())
            {
                foreach (var (part, terrain, mobile) in structures.Concat(voxels.Where(face => face.Length is 1 or 3)
                             .Select(face => (Part: face, Terrain: true, Mobile: false))).OrderByDescending(item => item.Part.Average(Depth)))
                {
                    var shades = mobile ? MobileFaces : StationFaces;
                    if (terrain) DrawVoxelSurface(layer, part, Project, low, relief);
                    else if (part.Length == 8) DrawDockingBlock(layer, part, Project, Depth, shades);
                    else DrawGridPart(layer, part, Project, shades[1], null, shades, frame.Range);
                }
            }
            stationScene.Freeze();
            dockingSceneCache = (frame, RenderSize, camera, stationScene);
        }
        drawing.DrawDrawing(dockingSceneCache.Value.Scene);

        if (shipTransparency < 100)
        {
            if (hullCache is not { } cached || !ReferenceEquals(cached.Frame, frame) ||
                cached.Size != RenderSize || cached.Camera != camera)
            {
                var parts = frame.ShipParts.Length > 0 ? frame.ShipParts : [frame.ShipBounds];
                var faces = new DrawingGroup();
                using (var layer = faces.Open())
                    foreach (var part in parts.OrderByDescending(part => part.Average(Depth)))
                    {
                        if (part.Length == 8) DrawDockingBlock(layer, part, Project, Depth, HullFaces);
                        else DrawGridPart(layer, part, Project, HullFaces[1], null, HullFaces, frame.Range);
                    }
                faces.Freeze();
                // Detailed hulls already have shaded edges. Avoid a costly polygon union on the UI thread.
                var outline = parts.Length <= 64 && parts.All(part => part.Length == 8) ? OutlineHull(parts, Project) : null;
                hullCache = (frame, RenderSize, camera, faces, outline);
            }
            var hull = hullCache.Value.Outline;
            double opacity = 1 - shipTransparency / 100d;
            drawing.PushOpacity(opacity);
            drawing.DrawDrawing(hullCache.Value.Faces);
            drawing.Pop();
            if (hull != null)
            {
                drawing.PushOpacity(Math.Sqrt(opacity));
                drawing.DrawGeometry(null, HullEdge, hull);
                drawing.Pop();
            }
        }

        if (!IsMouseCaptured) dockingPulse = Environment.TickCount64 % 1600 / 1600d;
        double pulse = dockingPulse;
        foreach (var connector in frame.Grids.SelectMany(grid => grid.Connectors))
            if (frame.TargetConnector != connector) DrawConnector(drawing, Project(connector), pulse);
        if (frame.TargetConnector is { } target) DrawConnector(drawing, Project(target), pulse);
        if (frame.ShipConnector is { } ship) DrawConnector(drawing, Project(ship), (pulse + .5) % 1, true);
        drawing.Pop();
        DrawText(drawing, "Drag to orbit · Scroll to zoom · Double-click to reset", new WpfPoint(10, ActualHeight - 20), MfdDisplayWindow.Ink);
    }

    private static void DrawVoxelSurfaces(DrawingContext drawing, Vertex[][] faces, Func<Vertex, WpfPoint> project,
        Func<Vertex,double> depth)
    {
        if (faces.Length == 0) return;
        var elevations = faces.SelectMany(face => face).Select(point => point.Elevation).ToArray();
        double minimum = elevations.Min(), relief = Math.Max(3, elevations.Max() - minimum);
        foreach (var face in faces.OrderByDescending(face => face.Average(depth)))
            DrawVoxelSurface(drawing, face, project, minimum, relief);
    }

    private static void DrawVoxelSurface(DrawingContext drawing, Vertex[] face, Func<Vertex, WpfPoint> project,
        double minimum, double relief)
    {
        if (face.Length == 1)
        {
            drawing.DrawEllipse(Contour.Brush, null, project(face[0]), 1.5, 1.5);
            return;
        }
        if (face.Length != 3) return;
        var (a, b, c) = (face[0], face[1], face[2]);
        int band = (int)Math.Clamp(((a.Elevation + b.Elevation + c.Elevation) / 3 - minimum) /
            relief * Palette.Length, 0, Palette.Length - 1);
        drawing.DrawGeometry(Palette[band], null, Triangle(project(a), project(b), project(c)));
        DrawContours(drawing, a, b, c, project);
    }

    private static void DrawContours(DrawingContext drawing, Vertex a, Vertex b, Vertex c,
        Func<Vertex, WpfPoint> project, int contourMeters = ContourMeters)
    {
        int start = (int)Math.Ceiling(Math.Min(a.Elevation, Math.Min(b.Elevation, c.Elevation)) / contourMeters);
        int end = (int)Math.Floor(Math.Max(a.Elevation, Math.Max(b.Elevation, c.Elevation)) / contourMeters);
        // Thin distant or steep faces while keeping levels on the selected contour grid.
        int stride = Math.Max(1, (int)Math.Ceiling((end - start) / 32d));
        for (int level = (int)Math.Ceiling(start / (double)stride) * stride; level <= end; level += stride)
        {
            double elevation = level * contourMeters;
            var first = Cross(a, b, elevation);
            var second = Cross(b, c, elevation);
            var third = Cross(c, a, elevation);
            if ((first ?? second) is { } from && (third ?? second) is { } to && from != to)
                drawing.DrawLine(level % 5 == 0 ? MajorContour : Contour, project(from), project(to));
        }
    }

    private static void DrawConnector(DrawingContext drawing, WpfPoint point, double pulse, bool own = false)
    {
        if (own)
        {
            var diamond = new StreamGeometry();
            using (var path = diamond.Open())
            {
                path.BeginFigure(point + new Vector(0, -6), true, true);
                path.LineTo(point + new Vector(6, 0), true, false);
                path.LineTo(point + new Vector(0, 6), true, false);
                path.LineTo(point + new Vector(-6, 0), true, false);
            }
            drawing.DrawGeometry(ConnectorRing.Brush, MarkerOutline, diamond);
        }
        else
            drawing.DrawEllipse(ConnectorRing.Brush, MarkerOutline, point, 2.5, 2.5);
        drawing.PushOpacity(1 - pulse * .85);
        drawing.DrawEllipse(null, ConnectorRing, point, 6 + pulse * 9, 6 + pulse * 9);
        drawing.Pop();
    }

    private static void DrawBlock(DrawingContext drawing, Vertex[] part, Func<Vertex, WpfPoint> project, Brush fill, Pen edge)
    {
        if (part.Length != 8) return;
        var box = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var path = box.Open())
            AppendBox(path, part, project);
        drawing.DrawGeometry(fill, edge, box);
    }

    private static PathGeometry OutlineHull(Vertex[][] parts, Func<Vertex, WpfPoint> project)
    {
        // A single nonzero fill removes overlapping faces before the hull receives tint or an outline.
        var projected = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var path = projected.Open())
            foreach (var part in parts)
                if (part.Length == 8) AppendBox(path, part, project);
        var outline = projected.GetOutlinedPathGeometry(.1, ToleranceType.Absolute);
        outline.Freeze();
        return outline;
    }

    internal static void CheckHullOutline()
    {
        static Vertex[] Box(int left) => Enumerable.Range(0, 8)
            .Select(i => new Vertex(left + (i & 1), (i >> 1) & 1, (i >> 2) & 1)).ToArray();
        var outline = OutlineHull([Box(0), Box(1)],
            vertex => new WpfPoint(vertex.X + .4 * vertex.Y, vertex.Elevation + .4 * vertex.Y));
        if (outline.Figures.Count != 1 || !outline.FillContains(new WpfPoint(1.2, .7)))
            throw new InvalidOperationException("Joined ship modules should have one outline with no internal seam.");
    }

    internal static void CheckDockingCameraContinuity()
    {
        var radar = new GroundRadarView { DockingRange = 250 };
        var data = JsonSerializer.SerializeToElement(new Snapshot(null, 0, 250, [], [], 0, 0,
            Docking: new DockingSnapshot(250, [], [], [], null, null))).Deserialize<Snapshot>();
        var now = DateTimeOffset.UtcNow;
        radar.Update(data, now);
        radar.MoveDockingCamera(.4, -.15);
        var orbit = radar.DockingCamera;
        radar.ClearDocking();
        radar.Update(data, now.AddMilliseconds(1500));
        if (radar.DockingCamera != orbit)
            throw new InvalidOperationException("Resuming docking telemetry reset the camera orbit.");
    }

    private static void AppendBox(StreamGeometryContext path, Vertex[] part, Func<Vertex, WpfPoint> project)
    {
        var points = part.Select(project).ToArray();
        foreach (var face in BoxFaces)
        {
            path.BeginFigure(points[face[0]], true, true);
            bool reverse = Vector.CrossProduct(points[face[1]] - points[face[0]],
                points[face[2]] - points[face[0]]) < 0;
            for (int i = 1; i < face.Length; i++)
                path.LineTo(points[face[reverse ? face.Length - i : i]], true, false);
        }
    }

    private static void DrawGridPart(DrawingContext drawing, Vertex[] part, Func<Vertex, WpfPoint> project,
        Brush fill, Pen? edge, Brush[] shades, double range)
    {
        if (part.Length == 3)
        {
            System.Numerics.Vector3 Direction(Vertex to) => new((float)((to.X - part[0].X) * range),
                (float)((to.Y - part[0].Y) * range), (float)(to.Elevation - part[0].Elevation));
            var normal = System.Numerics.Vector3.Cross(Direction(part[1]), Direction(part[2]));
            float magnitude = normal.Length();
            float light = magnitude > .0001f
                ? Math.Abs(System.Numerics.Vector3.Dot(normal, new(-.38f, .35f, .855f))) / magnitude : .5f;
            drawing.DrawGeometry(shades[light >= .72f ? 0 : light >= .36f ? 1 : 2], null,
                Triangle(project(part[0]), project(part[1]), project(part[2])));
        }
        else if (part.Length == 8 && edge != null) DrawBlock(drawing, part, project, fill, edge);
    }

    private static void DrawDockingBlock(DrawingContext drawing, Vertex[] part, Func<Vertex, WpfPoint> project,
        Func<Vertex, double> depth, Brush[] shades)
    {
        var points = part.Select(project).ToArray();
        var depths = part.Select(depth).ToArray();
        double FaceDepth(int face) => BoxFaces[face].Average(index => depths[index]);
        var visible = Enumerable.Range(0, 3)
            .Select(axis => FaceDepth(2 * axis) < FaceDepth(2 * axis + 1) ? 2 * axis : 2 * axis + 1);
        foreach (int face in visible.OrderByDescending(FaceDepth))
        {
            var indices = BoxFaces[face];
            if (Math.Abs(Vector.CrossProduct(points[indices[1]] - points[indices[0]],
                points[indices[3]] - points[indices[0]])) < .15) continue;
            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(points[indices[0]], true, true);
                path.LineTo(points[indices[1]], true, false);
                path.LineTo(points[indices[2]], true, false);
                path.LineTo(points[indices[3]], true, false);
            }
            drawing.DrawGeometry(shades[face / 2], null, shape);
        }
    }

    private void DrawStatus(DrawingContext drawing, double opacity)
    {
        if (opacity <= 0) return;
        var status = new FormattedText("[No Topography Detected]", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            22, Brushes.Yellow, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, ActualWidth - 20), TextAlignment = TextAlignment.Center
        };
        double top = Math.Max(35, (ActualHeight - status.Height) / 2);
        drawing.PushOpacity(opacity);
        drawing.DrawRoundedRectangle(MfdDisplayWindow.Surface, null,
            new Rect(Math.Max(3, (ActualWidth - status.Width) / 2 - 8), top - 3, status.Width + 16, status.Height + 6), 4, 4);
        drawing.DrawText(status, new WpfPoint(10, top));
        drawing.Pop();
    }

    private static Vertex? Cross(Vertex a, Vertex b, double elevation)
    {
        if ((a.Elevation < elevation) == (b.Elevation < elevation)) return null;
        double fraction = (elevation - a.Elevation) / (b.Elevation - a.Elevation);
        return new(a.X + (b.X - a.X) * fraction, a.Y + (b.Y - a.Y) * fraction, elevation);
    }

    private static StreamGeometry Triangle(WpfPoint a, WpfPoint b, WpfPoint c)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(a, true, true);
            path.LineTo(b, true, false);
            path.LineTo(c, true, false);
        }
        return shape;
    }

    private static readonly int[][] BoxFaces =
        [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];

    private bool Visible(Target target)
    {
        if (target.Kind == "TerrainOpening") return true;
        if (target.Kind == "GPS") return gps;
        if (target.Kind == "Radio") return target.Id != null && frequencies?.Contains(target.Id) == true;
        if (target.Kind == "Ore") return kinds.HasFlag(RadarContactKinds.Ore);
        return target.Relation.ToUpperInvariant() switch
        {
            "HOSTILE" or "ENEMY" or "ENEMIES" => true,
            "FRIENDLY" or "FRIEND" or "ALLIED" or "ALLY" or "OWNER" or "FACTIONSHARE" => kinds.HasFlag(RadarContactKinds.Friendly),
            _ => kinds.HasFlag(RadarContactKinds.Neutral)
        };
    }

    private void DrawOpening(DrawingContext drawing, WpfPoint point, string caption)
    {
        if (point.X < 0 || point.X > ActualWidth || point.Y < 0 || point.Y > ActualHeight) return;
        var label = new FormattedText(caption, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, MfdDisplayWindow.Red, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double x = Math.Clamp(point.X + 17, 5, Math.Max(5, ActualWidth - label.Width - 10));
        double y = Math.Clamp(point.Y - 26, 49, Math.Max(49, ActualHeight - 42));
        var anchor = new WpfPoint(x > point.X ? x : x + label.Width, y + label.Height);
        drawing.DrawLine(OpeningLeader, point, anchor);
        drawing.DrawEllipse(MfdDisplayWindow.Surface, OpeningLeader, point, 4, 4);
        drawing.DrawRoundedRectangle(MfdDisplayWindow.Surface, null, new Rect(x - 3, y - 2, label.Width + 6, label.Height + 4), 3, 3);
        drawing.DrawText(label, new WpfPoint(x, y));
    }

    private void DrawText(DrawingContext drawing, string text, WpfPoint point, Brush brush, double? width = null)
    {
        var label = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (width is > 0) label.MaxTextWidth = width.Value;
        drawing.DrawText(label, point);
    }

    private static Brush Paint(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(string color, double width)
    {
        var pen = new Pen(Paint(color), width);
        pen.Freeze();
        return pen;
    }
}
