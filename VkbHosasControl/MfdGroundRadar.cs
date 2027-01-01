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
    internal Func<MfdDisplaySettings>? PanelTopoSource { get; set; }
    private MfdDisplaySettings DockingMode => PanelTopoSource?.Invoke() ?? settings;
    internal bool TopoManualDockingActive => DockingMode is { TopoManualDocking:true, ManualDockingActive:true };
    internal bool TopoDockingRequested => DockingMode is { TopoManualDocking:true } mode
        ? mode.ManualDockingActive : DockingMode.TopoDockingView;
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
            ToolTip = "Choose Enter Docking View to keep this camera on even without a nearby port. Exit with the same button or your docking keybind." };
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
        if (panelHost == null)
        {
            toolbar.Children.Add(docking);
            toolbar.Children.Add(manual);
        }
        toolbar.Children.Add(new TextBlock { Text = "Detection range", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0), Foreground = Ink });
        toolbar.Children.Add(range);
        groundRadar.AltitudeLimit = GroundRadarRangeMeters;
        DockPanel.SetDock(toolbar, Dock.Top);
        groundRadarContent = new DockPanel();
        DockPanel.SetDock(safeZoneLabel, Dock.Top);
        groundRadarContent.Children.Add(safeZoneLabel);
        if(panelHost==null)
        {
            var rail=new DockPanel {Margin=new Thickness(4,2,4,5)};
            var heading=DisplayHeading("TOPO RADAR");
            heading.Margin=new Thickness(1,0,12,0);
            heading.VerticalAlignment=VerticalAlignment.Center;
            rail.Children.Add(heading);
            rail.Children.Add(toolbar);
            rail.SizeChanged+=(_,e)=>heading.Visibility=e.NewSize.Width>=590 ? Visibility.Visible : Visibility.Collapsed;
            DockPanel.SetDock(rail,Dock.Top);
            groundRadarContent.Children.Add(rail);
        }
        else if (!settings.TopoManualDocking) groundRadarContent.Children.Add(toolbar);
        var dockingRangeControls = BuildDockingRangeControls(toolbar);
        DockPanel.SetDock(dockingRangeControls, Dock.Top);
        if (panelHost == null || settings.TopoManualDocking) groundRadarContent.Children.Add(dockingRangeControls);
        else if (asteroidControls != null)
        {
            dockingRangeControls.Children.Remove(asteroidControls);
            DockPanel.SetDock(asteroidControls,Dock.Top);
            groundRadarContent.Children.Add(asteroidControls);
        }
        groundRadarContent.Children.Add(groundRadar);
        return groundRadarContent;
    }

    private WrapPanel BuildDockingRangeControls(WrapPanel topoToolbar)
    {
        var controls = new WrapPanel { Margin = new Thickness(6, 0, 6, 4) };
        var input = new TextBox { Width = 65, MaxLength = 16,
            VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Enter 20–5,000 metres. Press Enter or Apply." };
        var fewer = new Button { Content = "−", MinWidth = 24, ToolTip = "Decrease Docking View range" };
        var more = new Button { Content = "+", MinWidth = 24, ToolTip = "Increase Docking View range" };
        var apply = new Button { Content = "Apply", Margin = new Thickness(6, 0, 0, 0) };
        controls.Children.Add(new Label { Content = panelHost == null ? "Docking range" : "Range", Target = input, Foreground = Ink });
        controls.Children.Add(fewer);
        controls.Children.Add(input);
        controls.Children.Add(more);
        controls.Children.Add(new TextBlock { Text = "m", Foreground = Ink, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0) });
        controls.Children.Add(apply);
        manualButton = NavigationButton("Enter Docking View", ToggleManualDockingView);
        manualButton.ToolTip = "Stays on away from connectors and when you return to this seat. Exit to restore Topo Radar.";
        RefreshManualButton();
        if (panelHost == null) controls.Children.Add(manualButton);
        var saveView = new Button
        {
            Content = "Set Default View", Margin = new Thickness(6,0,0,0),
            Padding = new Thickness(9,5,9,5), MinHeight=32
        };
        var savedView = new TextBlock { Foreground = Ink, Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center };
        var resetMap = new Button { Content = "Reset Topo View", Margin = new Thickness(6,0,0,0),
            ToolTip = "Return to the original forward view on this grid." };
        updateViewButtons = () =>
        {
            bool docked = groundRadar.IsDockingCameraActive;
            bool dockingMode = docked || TopoManualDockingActive;
            saveView.IsEnabled = groundRadarGrid != null && SaveTopoView != null &&
                (!dockingMode || docked && String(frame,"SeatId").Length>0);
            saveView.ToolTip = dockingMode
                ? panelHost==null ? "Save the docking angle, pan and zoom for this MFD and seat."
                    : "Save the docking angle, pan and zoom for Command Panel on this seat."
                : "Save the Topo angle, pan and zoom for this grid and new grids in this profile. Other grids keep their views.";
            resetMap.Visibility = docked ? Visibility.Collapsed : Visibility.Visible;
            resetMap.IsEnabled = groundRadarGrid != null;
            savedView.Text = "";
        };
        groundRadar.ToolTip = "Drag to orbit. Right-drag to pan. Scroll to zoom. Double-click an asteroid for Detail Scan or empty space to reset.";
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
            if (groundRadarGrid is not { } grid || grid!=String(frame,"GridId") || SaveTopoView==null) return;
            if (!groundRadar.IsDockingCameraActive)
            {
                if (TopoManualDockingActive) return;
                SaveTopoView(grid,groundRadar.Orbit,true);
            }
            else
            {
                string seat=String(frame,"SeatId");
                if (seat.Length==0) return;
                settings.DockingCamera=groundRadar.DockingCamera;
                if (panelHost!=null)
                {
                    TopoViews.PanelDockingBySeat ??= new(StringComparer.Ordinal);
                    TopoViews.PanelDockingBySeat[seat]=settings.DockingCamera;
                }
                groundRadar.SetDefaultDockingCamera(settings.DockingCamera);
                changed();
            }
            savedView.Text = "Saved";
        };
        if (!groundRadar.LandingPerspective)
        {
            // A Topo tile keeps its original toolbar when it switches to the docking camera.
            var row=panelHost!=null && !settings.TopoManualDocking ? topoToolbar : controls;
            row.Children.Add(saveView);
            if (panelHost==null) row.Children.Add(resetMap);
            row.Children.Add(savedView);
        }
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
        void OpenScan(string? key)
        {
            var detail=groundRadar.Inspect((Window?)panelHost ?? this,key);
            if (detail==null) return;
            rockInspector?.Close();
            rockInspector=detail;
            detail.Closed+=(_,_)=>rockInspector=null;
            detail.Show();
        }
        groundRadar.InspectRequested=OpenScan;
        inspectRock=NavigationButton("Detail Scan",()=>OpenScan(null));
        inspectRock.ToolTip="Open the nearest scan, or double-click a specific asteroid on the map.";
        ToolTipService.SetShowOnDisabled(inspectRock,true);
        inspectRock.IsEnabled=groundRadar.CanInspect;
        asteroidControls.Children.Add(inspectRock);
        if (panelHost == null || !settings.TopoManualDocking) controls.Children.Add(asteroidControls);
        bool Parse(out int meters) => int.TryParse(input.Text, NumberStyles.Integer | NumberStyles.AllowThousands,
            CultureInfo.CurrentCulture, out meters) && meters is >= 20 and <= 5000;
        void Validate()
        {
            bool valid = Parse(out int meters);
            input.Foreground = valid ? Brushes.White : Brushes.LightSalmon;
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

    internal void ShowPanelSample(GroundRadarView.Snapshot terrain)
    {
        RefreshGroundRadar("demo/1",terrain,DateTimeOffset.UtcNow);
        groundRadar.ShowSampleTerrain();
    }

    internal void RefreshGroundRadar(string? grid, GroundRadarView.Snapshot? sample, DateTimeOffset captured)
    {
        var currentGrid = String(frame, "GridId");
        if (string.IsNullOrEmpty(currentGrid)) SelectTopoGrid(null);
        else if (grid == currentGrid && sample != null) SelectTopoGrid(grid);
        else if (groundRadarGrid!=currentGrid) SelectTopoGrid(null);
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
                (!groundRadar.IsDockingCameraActive || TopoManualDockingActive) ? Visibility.Visible : Visibility.Collapsed;
        safeZoneLabel.Visibility = grid != null && grid == currentGrid && groundRadar.InSafeZone
            ? Visibility.Visible : Visibility.Collapsed;
    }
}

internal sealed record DockingCameraView(double Yaw, double Pitch, double Zoom, ViewPan Pan = default);

internal sealed partial class GroundRadarView : FrameworkElement
{
    internal sealed record Target(double X, double Y, double Elevation, string Kind, string Relation, string? Name, string? Id, float? OreFraction = null);
    internal sealed record StaticShape(Vertex[] Corners, Vertex[] Connectors, Vertex[][]? Parts = null,
        Vertex[][]? DockingParts = null, bool Mobile = false, bool Partial = false);
    internal sealed record Snapshot(double? Altitude, int Size, double Range, double?[] Heights,
        Target[] Contacts, double ShipX, double ShipY, double Heading = 0, double Pitch = 0,
        double Roll = 0, double GroundElevation = 0, long PatchId = 0, StaticShape[]? StaticGrids = null,
        DockingSnapshot? Docking = null, Vertex[][]? SpaceVoxels = null, bool InSafeZone = false,
        FlightReadout? Flight = null, Rock[]? Asteroids = null, Ocs.Lcd.TopoShip? ShipModel = null);
    internal sealed record ScanPoint(double X,double Y,double Z)
    {
        internal bool Valid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    }
    internal sealed record Rock(float[] Points, int[] Indices, bool Partial = false, string? Body = null, ScanPoint? Marker = null);
    internal sealed record FlightReadout(double PitchDegrees, double? BankDegrees, double? Speed, double? Altitude, double? GravityG = null);
    internal bool InSafeZone => latest?.InSafeZone == true;
    internal sealed record DockingSnapshot(int Range, StaticShape[] Grids, Vertex[][] ShipParts,
        Vertex[] ShipBounds, Vertex? ShipConnector, Vertex? TargetConnector, bool Automatic = true, Vertex[][]? Voxels = null,
        Vertex? RockOrigin = null, double RockRadius = 0, bool PartialHull = false);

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
    private static readonly Pen HeightGuide = Line("#EAB3D4FF", 1.2);
    private static readonly Pen MobileEdge = Line("#B2FFEF", 1);
    private static readonly Brush[] HullFaces = [Paint("#81BBE5"), Paint("#649BC4"), Paint("#3E719A")];
    private static readonly Brush[] StationFaces = [Paint("#A9C4E1"), Paint("#829FC2"), Paint("#546D90")];
    private static readonly Brush[] MobileFaces = [Paint("#75E0C3"), Paint("#49B9A4"), Paint("#327D74")];
    private static readonly Pen HullEdge = Line("#B6EEFF", 1.25);
    internal const int DefaultShipTransparency = 65;
    private int shipTransparency = DefaultShipTransparency;
    private (DockingSnapshot Frame, OrbitProjection View, Vector Pan, DrawingGroup Faces, Geometry? Outline)? hullCache;
    private (DockingSnapshot Frame, OrbitProjection View, Vector Pan, DrawingGroup Scene)? dockingSceneCache;

    // Deserialization gives even a stationary ship a new object identity on
    // every update. Compare the exact local vertices and projection used for
    // the frozen drawing. Connectors and lock indicators remain live.
    private static bool SameParts(Vertex[][]? a, Vertex[][]? b)
    {
        if (ReferenceEquals(a,b)) return true;
        if (a==null || b==null || a.Length!=b.Length) return false;
        for (int i=0;i<a.Length;i++)
            if (!a[i].AsSpan().SequenceEqual(b[i])) return false;
        return true;
    }

    private static bool SameHull(DockingSnapshot a,DockingSnapshot b) =>
        ReferenceEquals(a,b) || a.Range==b.Range && SameParts(a.ShipParts,b.ShipParts) &&
        (a.ShipParts.Length>0 || a.ShipBounds.AsSpan().SequenceEqual(b.ShipBounds));

    private static bool SameStation(DockingSnapshot a,DockingSnapshot b)
    {
        if (ReferenceEquals(a,b)) return true;
        if (a.Range!=b.Range || a.Grids.Length!=b.Grids.Length || !SameParts(a.Voxels,b.Voxels)) return false;
        for (int i=0;i<a.Grids.Length;i++)
        {
            var x=a.Grids[i];
            var y=b.Grids[i];
            if (x.Mobile!=y.Mobile || !x.Corners.AsSpan().SequenceEqual(y.Corners) ||
                !SameParts(x.Parts,y.Parts) || !SameParts(x.DockingParts,y.DockingParts)) return false;
        }
        return true;
    }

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
    internal bool CompactInstruments { get; set; }
    internal bool LandingPerspective { get; set; }
    internal void ShowSampleTerrain()
    {
        if (terrainExpected) terrainOpacity=1;
    }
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
    private Snapshot? dockingMap;
    private static readonly double DefaultDockingPitch = Math.Atan2(.56, .78);
    private double dockingYaw;
    private double dockingPitch = DefaultDockingPitch;
    private double dockingZoom = 1;
    private DockingCameraView defaultDockingCamera = new(0, DefaultDockingPitch, 1);
    private ViewPan dockingPan;
    private bool panning;
    internal DockingCameraView DockingCamera => new(dockingYaw, dockingPitch, dockingZoom, dockingPan);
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
        dockingMap = null;
        hullCache = null;
        dockingSceneCache = null;
        if (hadFrame) DockingActiveChanged?.Invoke(false);
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
    }

    internal void ResetDockingCamera()
    {
        dockFocus=null;
        orbitPivot=null;
        (dockingYaw, dockingPitch, dockingZoom, dockingPan) = defaultDockingCamera;
        InvalidateVisual();
    }

    internal void SetDefaultDockingCamera(DockingCameraView? view)
    {
        defaultDockingCamera = view is { } saved &&
            double.IsFinite(saved.Yaw) && double.IsFinite(saved.Pitch) && double.IsFinite(saved.Zoom)
            ? new(Math.IEEERemainder(saved.Yaw, 2 * Math.PI), Math.Clamp(saved.Pitch, -Math.PI / 2, Math.PI / 2),
                Math.Clamp(saved.Zoom, .25, 64),saved.Pan)
            : new(0, DefaultDockingPitch, 1);
        ResetDockingCamera();
    }

    internal void MoveDockingCamera(double yaw, double pitch)
    {
        if (!DockingActive) return;
        var frame=dockingFrame!;
        var before=DockingProjection(frame);
        var focus=dockFocus??new WpfPoint(ActualWidth/2,30+Math.Max(1,ActualHeight-56)/2);
        if (dockingPan!=default || dockingZoom>1 || dockFocus.HasValue)
            orbitPivot ??= PickFocus(focus,before,dockingPan.Offset(RenderSize,dockingZoom),frame,null);
        dockingYaw = Math.IEEERemainder(dockingYaw + yaw, 2 * Math.PI);
        dockingPitch = Math.Clamp(dockingPitch + pitch, -Math.PI / 2, Math.PI / 2);
        if (orbitPivot is { } point) dockingPan=DockingProjection(frame).CenterOn(point,focus,RenderSize,dockingZoom);
        if (!IsMouseCaptured) orbitPivot=null;
        InvalidateVisual();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (IsMouseCaptured || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        if (!DockingActive && (latest == null || ManualDocking && dockingRange > 0)) return;
        if (!CaptureMouse()) return;
        draggingMap = !DockingActive;
        dragOrigin = draggingMap ? orbit : null;
        orbitPointer = orbitStart = e.GetPosition(this);
        panning = e.ChangedButton == MouseButton.Right;
        resetOnClick = !panning && e.ClickCount == 2;
        orbitPivot=null;
        Cursor = panning ? Cursors.SizeAll : Cursors.Hand;
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta != 0 && ZoomCamera(e.Delta,e.GetPosition(this))) e.Handled = true;
    }

    internal bool ZoomCamera(int delta, WpfPoint? mouse=null)
    {
        double factor = ViewPan.Wheel(delta);
        if (DockingActive)
        {
            var before=DockingProjection(dockingFrame!);
            var offset=dockingPan.Offset(RenderSize,dockingZoom);
            double next=Math.Clamp(dockingZoom*factor,.25,64);
            if (next==dockingZoom) return true;
            dockingZoom=next;
            if (mouse is { } at && before.Scale>0)
                dockingPan=DockingProjection(dockingFrame!).CenterOn(before.Pick(at,offset,0),at,RenderSize,next);
            dockFocus=next>1 ? mouse : null;
            orbitPivot=null;
            InvalidateVisual();
        }
        else
        {
            if (latest == null || ManualDocking && dockingRange > 0) return false;
            var previous = orbit;
            double next=Math.Clamp(orbit.Zoom*factor,.25,64);
            if (next==orbit.Zoom) return true;
            var pan=mouse is { } at ? orbit.Pan.ZoomAt(at,MapCenter,RenderSize,orbit.Zoom,next) : orbit.Pan;
            SetTopoOrbit(orbit with { Zoom=next, Pan=pan });
            mapFocus=next>1 ? mouse : null;
            orbitPivot=null;
            if (orbit != previous && !draggingMap) TopoOrbitEnded?.Invoke(false);
        }
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (orbitPointer is not { } previous || !IsMouseCaptured) return;
        if (ViewPan.Released(e,panning)) { ReleaseMouseCapture(); return; }
        var current = e.GetPosition(this);
        if (resetOnClick && (current - orbitStart).LengthSquared < 16) return;
        resetOnClick = false;
        var delta = current - previous;
        orbitPointer = current;
        if (panning) PanBy(delta,draggingMap);
        else if (draggingMap) MoveTopoOrbit(delta.X * .012,delta.Y * .012);
        else MoveDockingCamera(delta.X * .012, delta.Y * .012);
        e.Handled = true;
    }

    internal void PanBy(Vector delta, bool map)
    {
        orbitPivot=null;
        if (map)
        {
            mapFocus=null;
            SetTopoOrbit(orbit with { Pan = orbit.Pan.Move(delta,RenderSize,orbit.Zoom) });
        }
        else
        {
            dockFocus=null;
            dockingPan = dockingPan.Move(delta,RenderSize,dockingZoom);
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (orbitPointer == null || e.ChangedButton!=(panning ? MouseButton.Right : MouseButton.Left)) return;
        if (resetOnClick && InspectRequested != null && PickRock(e.GetPosition(this)) is { } key)
        {
            ReleaseMouseCapture();
            e.Handled = true;
            InspectRequested(key);
            return;
        }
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
        orbitPivot=null;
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
                bool unchanged=ReferenceEquals(latest,sample) && !displayChanged;
                latest = sample;
                if (dockingRange > 0 && latest?.Docking is { } docking && docking.Range == dockingRange &&
                    (ManualDocking || docking.Automatic))
                {
                    bool wasActive = DockingActive;
                    dockingFrame = docking;
                    dockingMap = docking.RockOrigin != null ? latest : null;
                    lastDockingFrame = Environment.TickCount64;
                    if (!wasActive) { unchanged=false; DockingActiveChanged?.Invoke(true); }
                }
                // Advance freshness and docking hold even when all visible data
                // is identical. The independent pulse/pose animation continues.
                if (unchanged) { timestamp=captured; return; }
            }
            timestamp = captured;
        }
        RefreshTarget();
    }

    private readonly RadarRepaint repaint = new();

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
        repaint.Request(this);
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
        if (settling || previousOpacity != terrainOpacity || pulseDue) repaint.Request(this);
        if (!pulsing && (!settling || snapshot == null) && Math.Abs(terrainOpacity - fade) < .001) StopAnimation();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawRectangle(MfdDisplayWindow.Surface, null, new Rect(RenderSize));
        renderedRocks=null;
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
        if (latest is { Altitude: null, Range: > 0 } space)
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
        var view=PlanetView(data,orbit);
        var (center,relief,headingSin,headingCos,bank,shipElevation,tilt,depth,lift,pan)=view;
        WpfPoint Position(Vertex point,double scale) => PlanetPosition(point,scale,view);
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
        double Depth(Vertex p) => ((p.X-pose.X)*headingSin + (p.Y-pose.Y)*headingCos) *
            data.Range * Math.Cos(tilt) - (p.Elevation-center)*depth;
        foreach (var grid in data.StaticGrids ?? [])
        {
            DrawMapGrid(drawing, grid, Project, Depth, data.Range);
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
        DrawShipMarker(drawing, ship, tilt, latest?.Flight);
        DrawLegend(drawing, center, relief);
        drawing.Pop();
        DrawMapTitle(drawing);
        DrawStatus(drawing, 1 - transition);
    }

    internal int AsteroidStyle { get; set; }
    private readonly Ocs.Lcd.RockRaster rockRaster = new();
    private Rock[]? renderedRocks;
    internal Action<string?>? InspectRequested { get; set; }

    internal string? PickRock(WpfPoint point)
    {
        if (renderedRocks == null || ActualWidth <= 0 || ActualHeight <= 0 ||
            point.Y < 29 || point.Y > ActualHeight-24) return null;
        int id = rockRaster.Pick(point.X/ActualWidth,point.Y/ActualHeight);
        return (uint)id < renderedRocks.Length ? RockKey(renderedRocks[id], id) : null;
    }
    private System.Windows.Media.Imaging.WriteableBitmap? rockImage;
    private readonly record struct RockProjection(int Width,int Height,WpfPoint Origin,double Scale,
        double Range,double Limit,double Yaw,double Pitch,int Style);
    private RockProjection? lastProjection;
    private Rock[]? lastRocks;

    private static bool SameRocks(Rock[]? a, Rock[] b)
    {
        if (ReferenceEquals(a,b)) return true;
        if (a==null || a.Length!=b.Length) return false;
        for (int i=0;i<a.Length;i++)
            if (a[i]==null || b[i]==null || a[i].Partial!=b[i].Partial ||
                !a[i].Points.AsSpan().SequenceEqual(b[i].Points) ||
                !a[i].Indices.AsSpan().SequenceEqual(b[i].Indices)) return false;
        return true;
    }
    private static readonly Brush OreInk=Paint("#76FFAD"), OreHalo=Paint("#3570FF93");
    private static readonly Pen OreRing=Line("#99FFC3",1.4);
    private static readonly Brush SampleInk=Paint("#FFBF62"), SampleHalo=Paint("#38FFB84C");
    private static readonly Pen SampleRing=Line("#FFBF62",1.4);

    private void DrawAsteroids(DrawingContext drawing, Snapshot space, WpfPoint origin,
        double scale, double limit, double angle, bool docking = false)
    {
        if (space.Asteroids is not { Length:>0 } rocks || ActualWidth<1 || ActualHeight<1) return;
        double ratio=Math.Min(VisualTreeHelper.GetDpi(this).DpiScaleX,
            (docking ? 1600 : 1280)/Math.Max(ActualWidth,ActualHeight));
        int w=Math.Max(1,(int)Math.Round(ActualWidth*ratio)),h=Math.Max(1,(int)Math.Round(ActualHeight*ratio));
        renderedRocks=rocks;
        var projection=new RockProjection(w,h,new(origin.X*ratio,origin.Y*ratio),scale*ratio,space.Range,
            limit,docking ? dockingYaw : orbit.Yaw,angle,AsteroidStyle);
        if (rockImage==null || projection!=lastProjection || !SameRocks(lastRocks,rocks))
        {
            rockRaster.Begin(w,h,projection.Origin.X,projection.Origin.Y,projection.Scale,limit,projection.Yaw,angle,AsteroidStyle,enablePicking:true);
            for (int i=0;i<rocks.Length;i++)
                if (rocks[i] is { Points:not null, Indices:not null } rock)
                    rockRaster.Add(rock.Points,rock.Indices,space.Range,rock.Partial,i);
            if (rockImage==null || rockImage.PixelWidth!=w || rockImage.PixelHeight!=h)
                rockImage=new(w,h,96,96,PixelFormats.Bgra32,null);
            rockImage.WritePixels(new Int32Rect(0,0,w,h),rockRaster.Pixels,w*4,0);
            lastProjection=projection;
            lastRocks=rocks;
        }
        drawing.DrawImage(rockImage,new Rect(RenderSize));
        if (highlightedScan is not { } scan) return;
        for (int id=0;id<rocks.Length;id++)
        {
            if (RockKey(rocks[id],id)!=scan.Key) continue;
            if (rockRaster.VisibleBounds(id) is { } bounds)
            {
                double dx=ActualWidth/w,dy=ActualHeight/h;
                DrawScanRing(drawing,new Rect(bounds.X*dx,bounds.Y*dy,bounds.Width*dx,bounds.Height*dy),scan.Number);
            }
            break;
        }
    }

    private static readonly Pen ScanEdge=Line("#061622",4), ScanRim=Line("#52EBFF",1.6);
    private static readonly Brush ScanTag=Paint("#061622"), ScanInk=Paint("#86F4FF");

    private void DrawScanRing(DrawingContext drawing,Rect rock,int number)
    {
        var center=new WpfPoint(rock.X+rock.Width/2,rock.Y+rock.Height/2);
        double rx=Math.Max(12,rock.Width*.59+6),ry=Math.Max(12,rock.Height*.59+6);
        void Ring(Pen stroke)
        {
            drawing.DrawEllipse(null,stroke,center,rx,ry);
            for (int side=-1;side<=1;side+=2)
            {
                drawing.DrawLine(stroke,center+new Vector(side*(rx-3),0),center+new Vector(side*(rx+5),0));
                drawing.DrawLine(stroke,center+new Vector(0,side*(ry-3)),center+new Vector(0,side*(ry+5)));
            }
        }
        Ring(ScanEdge);
        Ring(ScanRim);
        var label=new FormattedText($"Scan {number}", CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),12,ScanInk,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double width=label.Width+14,height=label.Height+4;
        if (ActualWidth<width+8 || ActualHeight<height+56) return;
        double x=Math.Clamp(center.X-width/2,4,ActualWidth-width-4);
        double y=center.Y-ry-height-7;
        if (y<29) y=center.Y+ry+7;
        y=Math.Clamp(y,29,ActualHeight-height-24);
        drawing.DrawRoundedRectangle(ScanTag,ScanRim,new Rect(x,y,width,height),4,4);
        drawing.DrawText(label,new WpfPoint(x+7,y+2));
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
        var view=SpaceProjection(space,orbit);
        double scale=view.Scale;
        var origin=view.Origin+orbit.Pan.Offset(RenderSize,orbit.Zoom);
        double angle=view.Pitch;
        double sn = Math.Sin(orbit.Yaw), cs = Math.Cos(orbit.Yaw), sp = Math.Sin(angle), cp = Math.Cos(angle);
        double Ahead(Vertex v) => (v.X*sn + v.Y*cs)*space.Range;
        double Depth(Vertex v) => Ahead(v)*cp - v.Elevation*sp;
        WpfPoint Project(Vertex v) => origin + new Vector((v.X*cs-v.Y*sn)*space.Range,
            -Ahead(v)*sp - v.Elevation*cp) * scale;
        if (orbit.Zoom<=1.05)
            drawing.DrawEllipse(null,RangeRim,origin,limit*scale,Math.Max(.5,Math.Abs(sp)*limit*scale));
        DrawAsteroids(drawing,space,origin,scale,limit,angle);
        if (space.SpaceVoxels is { Length:>0 } fallback)
            DrawVoxelSurfaces(drawing, limit>=space.Range ? fallback : fallback.Where(face=>face.All(v=>
                (v.X*v.X+v.Y*v.Y)*space.Range*space.Range+v.Elevation*v.Elevation<=limit*limit)).ToArray(), Project, Depth);
        double pulse = Environment.TickCount64 % 1600 / 1600d;
        foreach (var grid in space.StaticGrids ?? [])
        {
            DrawMapGrid(drawing, grid, Project, Depth, space.Range);
            DrawSmallGrid(drawing, grid, Project);
            foreach (var connector in grid.Connectors) DrawConnector(drawing, Project(connector), pulse);
        }
        DrawDeposits(drawing,space,Project,limit);
        DrawShipMarker(drawing,origin,angle,null);
        DrawMapTitle(drawing,limit);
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
            double desired = Math.Min(limit, Math.Min(80, ActualWidth * .2) / scale);
            double unit = Math.Pow(10, Math.Floor(Math.Log10(desired)));
            double step = desired >= limit ? limit : unit * (desired / unit >= 5 ? 5 : desired / unit >= 2 ? 2 : 1);
            var edge=new WpfPoint(ActualWidth-12,ActualHeight-8);
            drawing.DrawLine(MajorContour,edge-new Vector(step*scale,0),edge);
            DrawText(drawing, RangeText(step),edge-new Vector(Math.Max(52,step*scale),18),MfdDisplayWindow.Ink);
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

    private static void DrawMapGrid(DrawingContext drawing, StaticShape grid,
        Func<Vertex, WpfPoint> project, Func<Vertex, double> depth, double range)
    {
        var shades = grid.Mobile ? MobileFaces : StationFaces;
        if (grid.Parts is not { Length: > 0 } parts)
        {
            DrawBlock(drawing, grid.Corners, project, shades[1], grid.Mobile ? MobileEdge : StaticEdge);
            return;
        }
        // Shade actual faces, without drawing the edges of every merged block.
        foreach (var part in parts.Where(p => p.Length is 3 or 8).OrderByDescending(p => p.Average(depth)))
        {
            if (part.Length == 8) DrawDockingBlock(drawing, part, project, depth, shades);
            else DrawGridPart(drawing, part, project, shades, range);
        }
    }

    private void DrawDocking(DrawingContext drawing)
    {
        if (dockingFrame is not { Range: > 0 } frame) return;
        string hullStatus = frame.ShipParts.Length == 0 ? " · Hull estimate" :
            frame.PartialHull || frame.Grids.Any(grid => grid.Partial) ? " · Partial grid" : "";
        string mode = LandingPerspective ? "Landing View" : "Topo Radar · Docking View";
        DrawText(drawing, $"{mode} · {dockingRange} m · {dockingZoom:0.##}×{hullStatus}", new WpfPoint(10, 8), MfdDisplayWindow.Accent);
        var view=DockingProjection(frame);
        double scale=view.Scale;
        var voxels = frame.Voxels ?? [];
        var offset=dockingPan.Offset(RenderSize,dockingZoom);
        double Depth(Vertex vertex) => CameraDepth(vertex,frame.Range,view);
        WpfPoint Project(Vertex vertex) => view.Project(Local(vertex,frame.Range))+offset;

        drawing.PushClip(new RectangleGeometry(new Rect(0, 27, ActualWidth, Math.Max(0, ActualHeight - 27))));
        if (frame.RockOrigin is { } seat && dockingMap is { } map)
            DrawAsteroids(drawing, map, Project(seat), scale, Math.Min(frame.RockRadius, altitudeLimit), dockingPitch, docking: true);
        if (dockingSceneCache is not { } scene || scene.View!=view || scene.Pan!=offset ||
            !SameStation(scene.Frame,frame))
        {
            var stationScene = new DrawingGroup();
            RenderOptions.SetEdgeMode(stationScene, EdgeMode.Aliased);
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
                    else DrawGridPart(layer, part, Project, shades, frame.Range);
                }
            }
            stationScene.Freeze();
            dockingSceneCache = (frame, view, offset, stationScene);
        }
        drawing.DrawDrawing(dockingSceneCache.Value.Scene);

        if (shipTransparency < 100)
        {
            if (hullCache is not { } cached || cached.View!=view || cached.Pan!=offset ||
                !SameHull(cached.Frame,frame))
            {
                var parts = frame.ShipParts.Length > 0 ? frame.ShipParts : [frame.ShipBounds];
                var faces = new DrawingGroup();
                RenderOptions.SetEdgeMode(faces, EdgeMode.Aliased);
                using (var layer = faces.Open())
                    foreach (var part in parts.OrderByDescending(part => part.Average(Depth)))
                    {
                        if (part.Length == 8) DrawDockingBlock(layer, part, Project, Depth, HullFaces);
                        else DrawGridPart(layer, part, Project, HullFaces, frame.Range);
                    }
                faces.Freeze();
                // Detailed hulls already have shaded edges. Avoid a costly polygon union on the UI thread.
                var outline = parts.Length <= 64 && parts.All(part => part.Length == 8) ? OutlineHull(parts, Project) : null;
                hullCache = (frame, view, offset, faces, outline);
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
        DrawText(drawing, renderedRocks == null ? "Drag to orbit · Right-drag to pan · Scroll to zoom" :
            "Scroll to zoom · Double-click a rock for Detail Scan", new WpfPoint(10, ActualHeight - 20), MfdDisplayWindow.Ink);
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
        var frame = new DockingSnapshot(100,[new StaticShape(Box(5),[],DockingParts:[Box(5)])],[Box(0)],[],null,null);
        var copy = JsonSerializer.SerializeToElement(frame).Deserialize<DockingSnapshot>()!;
        if (!SameHull(frame,copy) || !SameStation(frame,copy) ||
            SameHull(frame,copy with { ShipParts=[Box(1)] }) ||
            SameStation(frame,copy with { Grids=[copy.Grids[0] with { DockingParts=[Box(6)] }] }))
            throw new InvalidOperationException("Docking drawings must follow changes in ship and station geometry.");
    }

    internal static void CheckDockingCameraContinuity()
    {
        var radar = new GroundRadarView { DockingRange = 250 };
        var data = JsonSerializer.SerializeToElement(new Snapshot(null, 0, 250, [], [], 0, 0,
            Docking: new DockingSnapshot(250, [], [], [], null, null))).Deserialize<Snapshot>();
        var now = DateTimeOffset.UtcNow;
        radar.Update(data, now);
        if (!radar.ZoomCamera(120) || radar.DockingCamera.Zoom <= 1 || radar.Orbit.Zoom != 1)
            throw new InvalidOperationException("Docking wheel zoom affected the map.");
        radar.MoveDockingCamera(.4, -.15);
        var orbit = radar.DockingCamera;
        radar.ClearDocking();
        radar.Update(data, now.AddMilliseconds(1500));
        if (radar.DockingCamera != orbit)
            throw new InvalidOperationException("Resuming docking telemetry reset the camera orbit.");
        radar.ClearDocking();
        radar.ZoomCamera(120);
        radar.MoveTopoOrbit(.5,-.2);
        if (radar.Orbit.Zoom <= 1 || radar.DockingCamera != orbit)
            throw new InvalidOperationException("Map orbit or wheel zoom affected the wrong camera.");
        radar.ZoomCamera(-120);
        if (Math.Abs(radar.Orbit.Zoom - 1) > 1e-9 ||
            TopoOrbit.Normalize(JsonSerializer.Deserialize<TopoOrbit>("{}")).Zoom != 1)
            throw new InvalidOperationException("Old Topo views should start at the original scale.");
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
        Brush[] shades, double range)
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
    }

    private static void DrawDockingBlock(DrawingContext drawing, Vertex[] part, Func<Vertex, WpfPoint> project,
        Func<Vertex, double> depth, Brush[] shades)
    {
        Span<WpfPoint> points = stackalloc WpfPoint[8];
        Span<double> depths = stackalloc double[8];
        for (int i = 0; i < 8; i++)
        {
            points[i] = project(part[i]);
            depths[i] = depth(part[i]);
        }
        // Orthographic projection. Three front faces share edges but do not
        // overlap. Cull the opposite faces before creating any WPF geometry.
        for (int axis = 0; axis < 6; axis += 2)
        {
            var pair = BoxFaces[axis];
            int face = depths[pair[0]] + depths[pair[2]] <= depths[7-pair[0]] + depths[7-pair[2]]
                ? axis : axis + 1;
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
