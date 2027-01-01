using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static VkbHosasControl.MfdDisplayWindow;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

[Flags]
public enum RadarContactKinds
{
    Friendly = 1, Neutral = 2, Hostile = 4, Ore = 8,
    All = Friendly | Neutral | Hostile | Ore
}

internal sealed class MfdDisplayRadar : DockPanel
{
    private readonly TextBlock range = Label("",Accent,13);
    private readonly TextBlock counts = Label("",Muted,11);
    private readonly TextBlock coordinates = Label("",Ink,12);
    private readonly TextBlock shipSpeed = Label("",Ink,12);
    private readonly TextBlock speedLimiter = Label("",Accent,12);
    private readonly TextBlock location = Label("",Ink,11);
    private readonly Button zoomIn;
    private readonly Button zoomOut;
    private readonly RadarSurface surface = new();
    private readonly DispatcherTimer sweepTimer = new() { Interval=TimeSpan.FromMilliseconds(60) };
    private JsonElement? lastFrame;
    private Contact[] contacts = [];
    private RadarContactKinds visibleKinds;
    private readonly CheckBox oreFilter = new();
    internal bool OreEnabled
    {
        get => visibleKinds.HasFlag(RadarContactKinds.Ore);
        set => oreFilter.IsChecked = value;
    }
    private readonly HashSet<string> lastSelected = new(StringComparer.Ordinal);
    private bool showRadio;
    private bool showGps;

    public MfdDisplayRadar(Action<int> zoom,int initialRange, RadarContactKinds visible = RadarContactKinds.All, Action<RadarContactKinds>? saveFilters = null, RadarContactKinds details = 0, Action<RadarContactKinds>? saveDetails = null, Func<IReadOnlyDictionary<string,string>?>? readPalette = null,
        bool showRadio = true, bool showGps = true, Action<bool, bool>? saveNavigationFilters = null, bool compact = false)
    {
        visibleKinds = visible | RadarContactKinds.Hostile;
        this.showRadio = showRadio;
        this.showGps = showGps;
        surface.DetailKinds = details;
        surface.ReadPalette = readPalette;
        Background=Surface;
        var rail=new DockPanel { LastChildFill=true,Margin=new Thickness(7,3,7,3) };
        var controls=new StackPanel { Orientation=Orientation.Horizontal };
        if (!compact)
        {
            var heading=Label("RADAR",Ink,14);
            heading.FontWeight=FontWeights.SemiBold;
            heading.VerticalAlignment=VerticalAlignment.Center;
            heading.Margin=new Thickness(1,0,16,0);
            controls.Children.Add(heading);
            rail.SizeChanged+=(_,e)=>heading.Visibility=e.NewSize.Width<410 ? Visibility.Collapsed : Visibility.Visible;
        }
        zoomOut=Button("−","Zoom out to a longer radar range",(_,_)=>zoom(1));
        zoomIn=Button("+","Zoom in to a shorter radar range",(_,_)=>zoom(-1));
        range.Margin=new Thickness(5,0,5,0);
        range.VerticalAlignment=VerticalAlignment.Center;
        controls.Children.Add(zoomOut);
        controls.Children.Add(range);
        controls.Children.Add(zoomIn);
        DockPanel.SetDock(controls,Dock.Left);
        rail.Children.Add(controls);
        counts.Margin=new Thickness(8,0,0,0);
        counts.VerticalAlignment=VerticalAlignment.Center;
        counts.TextTrimming=TextTrimming.CharacterEllipsis;
        rail.Children.Add(counts);
        DockPanel.SetDock(rail,Dock.Top);
        Children.Add(rail);

        var filters = new WrapPanel { Margin = new Thickness(7, 0, 7, 3) };
        foreach (var kind in new[] { RadarContactKinds.Friendly, RadarContactKinds.Neutral, RadarContactKinds.Hostile, RadarContactKinds.Ore })
        {
            var column = new StackPanel();
            if (kind == RadarContactKinds.Hostile)
            {
                column.Children.Add(new TextBlock
                {
                    Text = "Hostile (always on)", Foreground = Ink, Margin = new Thickness(0, 0, 10, 3),
                    ToolTip = "Hostile contacts are always shown within the selected range."
                });
            }
            else
            {
                var check = kind == RadarContactKinds.Ore ? oreFilter : new CheckBox();
                check.Content = kind.ToString();
                check.IsChecked = visibleKinds.HasFlag(kind);
                check.Foreground = Ink;
                check.Margin = new Thickness(0, 0, 10, 3);
                check.ToolTip = $"Show or hide {kind.ToString().ToLowerInvariant()} contacts on this MFD";
                void ApplyFilter(object sender, RoutedEventArgs e)
                {
                    SetVisibility(check.IsChecked == true ? visibleKinds | kind : visibleKinds & ~kind);
                    saveFilters?.Invoke(visibleKinds);
                }
                check.Checked += ApplyFilter;
                check.Unchecked += ApplyFilter;
                column.Children.Add(check);
            }
            var detail = new CheckBox
            {
                Content = kind == RadarContactKinds.Ore ? "Ore names" : "Details",
                Foreground = Muted, IsChecked = details.HasFlag(kind),
                Margin = new Thickness(0, 0, 10, 3),
                ToolTip = kind == RadarContactKinds.Ore ? "Show detected ore names" :
                    $"Show name and estimated size for {kind.ToString().ToLowerInvariant()} contacts"
            };
            detail.Click += (_, _) =>
            {
                surface.DetailKinds = detail.IsChecked == true ? surface.DetailKinds | kind : surface.DetailKinds & ~kind;
                surface.InvalidateVisual();
                saveDetails?.Invoke(surface.DetailKinds);
            };
            column.Children.Add(detail);
            filters.Children.Add(column);
        }
        foreach (bool isRadio in new[] { true, false })
        {
            var layer = new CheckBox
            {
                Content = isRadio ? "Radio" : "GPS", IsChecked = isRadio ? showRadio : showGps,
                Foreground = Ink, Margin = new Thickness(0, 0, 10, 3),
                ToolTip = isRadio ? "Show checked frequencies" : "Show active GPS points"
            };
            layer.Click += (_, _) =>
            {
                if (isRadio) this.showRadio = layer.IsChecked == true;
                else this.showGps = layer.IsChecked == true;
                FilterContacts();
                saveNavigationFilters?.Invoke(this.showRadio, this.showGps);
            };
            filters.Children.Add(layer);
        }
        DockPanel.SetDock(filters, Dock.Top);
        {
            filters.Visibility=Visibility.Collapsed;
            var toggle=Button("Filters","Show or hide radar filters",(_,_) =>
                filters.Visibility=filters.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
            toggle.MinHeight=zoomIn.MinHeight=zoomOut.MinHeight=compact ? 36 : 31;
            zoomIn.MinWidth=zoomOut.MinWidth=compact ? 40 : 32;
            controls.Children.Add(toggle);
        }
        Children.Add(filters);

        coordinates.Margin = new Thickness(8,4,4,5);
        var footer = new Grid { Background=ColorBrush("#0E1C29") };
        footer.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        footer.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(3,GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(2,GridUnitType.Star) });
        footer.Children.Add(coordinates);
        var speedLine=new WrapPanel { Margin=new Thickness(8,0,4,2) };
        shipSpeed.Margin=new Thickness(0,0,16,4);
        shipSpeed.FontWeight=speedLimiter.FontWeight=FontWeights.SemiBold;
        speedLine.Children.Add(shipSpeed);
        speedLine.Children.Add(speedLimiter);
        Grid.SetRow(speedLine,1);
        Grid.SetColumnSpan(speedLine,2);
        footer.Children.Add(speedLine);
        var right = new StackPanel { Margin=new Thickness(4,4,8,5) };
        location.TextAlignment = TextAlignment.Right;
        right.Children.Add(location);
        var legend = Label("St = Static   Sh = Ship", Muted, 10);
        legend.TextAlignment = TextAlignment.Right;
        right.Children.Add(legend);
        System.Windows.Controls.Grid.SetColumn(right,1);
        footer.Children.Add(right);
        DockPanel.SetDock(footer, Dock.Bottom);
        if (!compact) Children.Add(footer);
        Children.Add(surface);
        sweepTimer.Tick+=(_,_)=>surface.InvalidateVisual();
        SetRange(initialRange);
    }

    public void Start() => sweepTimer.Start();
    public void Stop() => sweepTimer.Stop();

    public void SetRange(int meters)
    {
        surface.Range=meters;
        range.Text=Distance(meters);
        zoomIn.IsEnabled=meters>RadarRanges[0];
        zoomOut.IsEnabled=meters<RadarRanges[^1];
        FilterContacts();
    }

    private JsonElement? lastRadarOverride;

    public void Update(JsonElement? frame, IReadOnlySet<string>? selected = null, JsonElement? radarOverride = null)
    {
        if (Nullable.Equals(lastFrame,frame) && Nullable.Equals(lastRadarOverride,radarOverride) &&
            (selected == null ? lastSelected.Count == 0 : lastSelected.SetEquals(selected))) return;
        lastFrame=frame;
        lastRadarOverride=radarOverride;
        lastSelected.Clear();
        if (selected != null) lastSelected.UnionWith(selected);
        range.Text=Distance(surface.Range);
        var radar=radarOverride ?? Member(frame,"Radar");
        double sourceRange=OptionalNumber(radar,"Range") is >0 and var reportedRange ? reportedRange : 5000;
        var found=new List<Contact>();
        foreach (var item in Items(Member(radar,"Contacts")))
        {
            if (OptionalNumber(item,"X") is not { } x || OptionalNumber(item,"Y") is not { } y) continue;
            found.Add(new Contact(x*sourceRange,y*sourceRange,OptionalNumber(item,"Z")*sourceRange,String(item,"Relation"), String(item,"Kind") == "Ore", String(item,"Name"), OptionalNumber(item,"LengthMeters"), Bool(item,"Static"), Bool(item,"LockedTarget")==true, Bool(item,"HasSeatedPlayer")==true,
                Items(Member(item,"PlayerNames")).Where(player => player.ValueKind==JsonValueKind.String).Select(player => player.GetString() ?? "").ToArray()));
        }
        var radio = Member(frame, "Radio");
        if (Bool(radio, "AntennaEnabled") == true)
            foreach (var frequency in Items(Member(radio, "Contacts")))
                if (lastSelected.Contains(String(frequency, "Id"))) AddNavigationContact(frequency, radar, "Radio", found);

        foreach (var point in Items(Member(Member(frame, "Gps"), "Points")))
            if (Bool(point, "Visible") == true) AddNavigationContact(point, radar, "GPS", found);

        contacts=found.ToArray();
        var position = Member(radar,"WorldPosition");
        coordinates.Text = $"WORLD   X {Coordinate(position,"X")}    Y {Coordinate(position,"Y")}    Z {Coordinate(position,"Z")}";
        var altitude = OptionalNumber(radar,"AltitudeAgl");
        var gravity = Bool(radar,"InGravity");
        coordinates.Text += "\nAbove Ground Level: " + (altitude is double height ? Distance(height) :
            gravity == false ? "(none)" : "Unavailable");
        double? speed = OptionalNumber(radar,"SpeedMetersPerSecond");
        shipSpeed.Text = "Ship speed   " + (speed is double v && double.IsFinite(v) && v>=0 ? $"{v:0.0} m/s" : "— m/s");
        speedLimiter.Text = SpeedLimiterText(frame);
        location.Text = $"System: {Location(radar,"System")}\nSector: {Location(radar,"Sector")}\nPlanet: {Location(radar,"Planet",Bool(radar,"PlanetKnown")==true)}";
        FilterContacts();
    }

    private static void AddNavigationContact(JsonElement contact, JsonElement? radar, string layer, List<Contact> found)
    {
        double? radarX = OptionalNumber(contact, "RadarX");
        double? radarY = OptionalNumber(contact, "RadarY");
        double? radarZ = OptionalNumber(contact, "RadarZ");
        // GPS world positions stay fixed. Their older cached offsets must not
        // override the pose delivered by the existing-contact stream.
        if (layer == "GPS" || radarX == null || radarY == null || radarZ == null)
        {
            var origin = Member(radar, "WorldPosition");
            if (OptionalNumber(contact, "X") is { } x && OptionalNumber(contact, "Y") is { } y &&
                OptionalNumber(contact, "Z") is { } z && OptionalNumber(origin, "X") is { } ox &&
                OptionalNumber(origin, "Y") is { } oy && OptionalNumber(origin, "Z") is { } oz)
            {
                if (Project("Right") is { } projectedX && Project("Backward") is { } projectedY &&
                    Project("Up") is { } projectedZ)
                    (radarX, radarY, radarZ) = (projectedX, projectedY, projectedZ);

                double? Project(string axis)
                {
                    var direction = Member(radar, axis);
                    return OptionalNumber(direction, "X") is { } dx && OptionalNumber(direction, "Y") is { } dy &&
                        OptionalNumber(direction, "Z") is { } dz ? (x - ox) * dx + (y - oy) * dy + (z - oz) * dz : null;
                }
            }
        }
        if (radarX is not { } rx || radarY is not { } ry || radarZ is not { } rz ||
            !double.IsFinite(rx * rx + ry * ry + rz * rz)) return;
        string name = String(contact, "Name");
        found.Add(new(rx, ry, rz, "", false, string.IsNullOrWhiteSpace(name) ? layer : name,
            null, null, false, false, [], layer));
    }

    private static bool? Bool(JsonElement? value, string key) => Member(value, key)?.ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false, _ => null
    };

    internal static void CheckContactTypes()
    {
        using var frame = JsonDocument.Parse("""
            {"Radar":{"Range":5000,"Contacts":[
              {"X":0.04,"Y":0.02,"Z":-0.01,"Relation":"Friendly"},
              {"X":0.08,"Y":0.02,"Z":0.01,"Kind":"Ore"},
              {"X":0.5,"Y":0.05,"Z":0.01,"Kind":"Grid","Relation":"Hostile"}
            ]}}
            """);
        var radar = new MfdDisplayRadar(_ => { }, 5000);
        var camera = radar.surface.Camera;
        var original = RadarRenderChecks.Render(radar.surface);
        camera.Drag(new(30,-25),true);
        var shifted = RadarRenderChecks.Render(radar.surface);
        if (camera.Yaw != 0 || camera.Tilt != 0 || camera.Offset != new Vector(30,-25) ||
            original.SequenceEqual(shifted)) throw new System.IO.InvalidDataException("Radar pan failed.");
        camera.Drag(new(40,20),false);
        camera.Wheel(120);
        if (camera.Yaw == 0 || camera.Tilt == 0 || camera.Zoom <= 1 || radar.surface.Range != 5000)
            throw new System.IO.InvalidDataException("Radar rotation and zoom must preserve range.");
        camera.Reset();
        var anchor=new WpfPoint(337,157);
        camera.Wheel(600,anchor);
        camera.Drag(new(53,23),false);
        double sn=Math.Sin(camera.Yaw),cs=Math.Cos(camera.Yaw);
        var origin=new WpfPoint(240,360*.54);
        var planar=anchor-origin;
        double vx=planar.X,vy=planar.Y/Math.Sin(camera.Pitch(0));
        var projected=origin+camera.Offset+new Vector(vx*cs-vy*sn,(vx*sn+vy*cs)*Math.Sin(camera.Pitch(camera.Tilt)))*camera.Zoom;
        if ((projected-anchor).Length>.01) throw new System.IO.InvalidDataException("Radar focus drifted.");
        camera.Reset();
        radar.Update(frame.RootElement);
        if (radar.counts.Text != "2 grids · 1 ore" ||
            !radar.surface.Contacts.Any(contact => contact.IsOre && contact.Z > 0))
            throw new System.IO.InvalidDataException("The radar did not distinguish ore from grid contacts.");
        radar.SetVisibility(RadarContactKinds.All & ~RadarContactKinds.Ore);
        if (radar.counts.Text != "2 grids · 0 ore") throw new System.IO.InvalidDataException("Ore should be hidden.");
        radar.SetVisibility(RadarContactKinds.All);
        radar.SetRange(500);
        if (radar.counts.Text != "1 grid · 1 ore")
            throw new System.IO.InvalidDataException("Radar range did not filter both contact types.");

        using var targets = JsonDocument.Parse("""
            {"SpeedLimitEnabled":true,"Radar":{"Range":5000,"System":"Sol","SpeedMetersPerSecond":49.83,"Sector":"Orbit","PlanetKnown":true,"InGravity":false,"Contacts":[
              {"X":0.01,"Y":0,"Z":0,"Relation":"Hostile","LockedTarget":true,"Name":"Locked ship","LengthMeters":90,"Static":false,
               "HasSeatedPlayer":true,"PlayerNames":["Crewmate"]},
              {"X":0.03,"Y":0,"Z":0,"Relation":"Hostile","LockedTarget":true},
              {"X":0.02,"Y":0,"Z":0,"Relation":"Hostile","HasSeatedPlayer":true},
              {"X":0.04,"Y":0,"Z":0.2,"Relation":"Hostile","LockedTarget":true}
            ]}}
            """);
        radar.SetVisibility(0);
        radar.Update(targets.RootElement);
        if (radar.surface.Contacts.Length != 3 || radar.surface.Contacts[0].MarkerColor != "LockedPlayer" ||
            radar.surface.Contacts[0].Caption != "Locked ship · Large-Sh · Crewmate" ||
            radar.surface.Contacts[1].MarkerColor != "Locked" || radar.contacts[2].MarkerColor != "Player" ||
            !radar.shipSpeed.Text.Contains($"{49.83:0.0} m/s",StringComparison.Ordinal) ||
            radar.speedLimiter.Text!="Speed Limiter: Enabled" ||
                !radar.location.Text.Contains("Planet: None",StringComparison.Ordinal) ||
            !radar.coordinates.Text.Contains("Above Ground Level: (none)",StringComparison.Ordinal))
            throw new System.IO.InvalidDataException("Radar target overrides, player marker styles, or location captions were incorrect.");
        using var longRange = JsonDocument.Parse("""
            {"Radar":{"Range":20000,"Contacts":[
              {"X":0.95,"Y":0,"Z":0,"Relation":"Hostile"},
              {"X":1.01,"Y":0,"Z":0,"Relation":"Hostile"},
              {"X":0.01,"Y":0,"Z":0,"Relation":"Friendly"}
            ]}}
            """);
        var olderProfile = new MfdDisplayRadar(_ => { }, 20000, visible: 0);
        olderProfile.Update(longRange.RootElement);
        if (olderProfile.speedLimiter.Text!="Speed Limiter: Unavailable")
            throw new System.IO.InvalidDataException("An unknown speed limiter state was reported as a confirmed setting.");
        using var disabled=JsonDocument.Parse("""{"SpeedLimitEnabled":false,"Radar":{"Range":20000}}""");
        radar.Update(disabled.RootElement);
        if(radar.speedLimiter.Text!="Speed Limiter: Disabled") throw new System.IO.InvalidDataException("Speed limiter failed to update.");
        if (olderProfile.surface.Contacts is not [var hostile] || hostile.Kind != RadarContactKinds.Hostile ||
            Math.Abs(hostile.DistanceSquared - 19_000d * 19_000) > 1)
            throw new System.IO.InvalidDataException("Hostiles inside 20 km must remain visible with contact filters off.");
    }

    internal static void CheckNavigationLayers()
    {
        using var frame = JsonDocument.Parse("""
            {"Radar":{"WorldPosition":{"X":100,"Y":0,"Z":0},
                "Right":{"X":1,"Y":0,"Z":0},"Backward":{"X":0,"Y":0,"Z":1},"Up":{"X":0,"Y":1,"Z":0}},
             "Radio":{"AntennaEnabled":true,"Contacts":[
                {"Id":"alpha","Name":"Alpha","RadarX":200,"RadarY":0,"RadarZ":0},
                {"Id":"beta","Name":"Beta","RadarX":0,"RadarY":10000,"RadarZ":10},
                {"Id":"gamma","Name":"Gamma","RadarX":50,"RadarY":0,"RadarZ":0}]},
             "Gps":{"Points":[
                {"Name":"Camp","X":300,"Y":10,"Z":-40,"Visible":true,"RadarX":200,"RadarY":-40,"RadarZ":10},
                {"Name":"Hidden","X":350,"Y":0,"Z":100,"Visible":false}]}}
            """);
        var selected = new HashSet<string>(["alpha", "beta"]);
        var radar = new MfdDisplayRadar(_ => { }, 100);
        radar.Update(frame.RootElement, selected);
        if (radar.surface.Contacts.Length != 3 ||
            !radar.surface.Contacts.Any(c => c is { Name: "Camp", X: 200, Y: -40, Z: 10, Layer: "GPS" }) ||
            !radar.surface.Contacts.Any(c => c is { Name: "Beta", Layer: "Radio" }))
            throw new System.IO.InvalidDataException("Radio selection or active GPS projection failed.");
        using var motion = JsonDocument.Parse("""
            {"Range":5000,"WorldPosition":{"X":200,"Y":0,"Z":0},
             "Right":{"X":0,"Y":0,"Z":1},"Backward":{"X":-1,"Y":0,"Z":0},"Up":{"X":0,"Y":1,"Z":0},
             "Contacts":[{"X":0.004,"Y":0.006,"Z":-0.002,"Kind":"Ore"}]}
            """);
        radar.Update(frame.RootElement, selected, motion.RootElement);
        if (!radar.surface.Contacts.Any(c => c is { Name: "Camp", X: -40, Y: -100, Z: 10, Layer: "GPS" }) ||
            !radar.surface.Contacts.Any(c => c is { IsOre: true, X: 20, Y: 30, Z: -10 }))
            throw new System.IO.InvalidDataException("GPS and existing ore did not follow the latest radar motion frame.");
        if (OreMarkerY(150, -75, 200) >= OreMarkerY(150, -95, 200))
            throw new System.IO.InvalidDataException("Deep ore markers stopped moving near the radar boundary.");
        selected.Remove("alpha");
        radar.Update(frame.RootElement, selected);
        if (radar.surface.Contacts.Length != 2)
            throw new System.IO.InvalidDataException("Radar did not refresh after a frequency was unchecked.");
        radar.showRadio = false;
        radar.FilterContacts();
        if (radar.surface.Contacts is not [{ Name: "Camp" }])
            throw new System.IO.InvalidDataException("The Radio filter affected the GPS overlay.");
        radar.showRadio = true;
        radar.showGps = false;
        radar.FilterContacts();
        if (radar.surface.Contacts is not [{ Name: "Beta" }])
            throw new System.IO.InvalidDataException("The GPS filter affected the Radio overlay.");
    }

    private static double OreMarkerY(double baseY, double lift, double height)
    {
        // Keep underground markers moving even when their uncompressed vertical
        // projection would put them below the display and pin them to its edge.
        double available = lift >= 0 ? baseY - 9 : height - 9 - baseY;
        if (available <= 0) return Math.Clamp(baseY, 9, height - 9);
        return baseY - available * Math.Tanh(lift / available);
    }
    private void SetVisibility(RadarContactKinds kinds)
    {
        visibleKinds = kinds | RadarContactKinds.Hostile;
        FilterContacts();
    }

    private void FilterContacts()
    {
        var limit=(double)surface.Range*surface.Range;
        surface.Contacts = contacts.Where(contact => contact.Layer switch
        {
            "Radio" => showRadio,
            "GPS" => showGps,
            _ => (contact.LockedTarget || visibleKinds.HasFlag(contact.Kind)) && contact.DistanceSquared <= limit
        }).ToArray();
        int ore = surface.Contacts.Count(contact => contact.IsOre);
        int grids = surface.Contacts.Count(contact => contact.Layer == null && !contact.IsOre);
        counts.Text = $"{grids} {(grids == 1 ? "grid" : "grids")} · {ore} ore";
        int radio = surface.Contacts.Count(contact => contact.Layer == "Radio");
        int gps = surface.Contacts.Count(contact => contact.Layer == "GPS");
        if (radio > 0) counts.Text += $" · {radio} radio";
        if (gps > 0) counts.Text += $" · {gps} GPS";
        surface.Units = MfdUnits.For(lastFrame);
        if (surface.Contacts.Any(contact=>contact.Z is null)) counts.Text+=" · Some elevations unavailable";
        surface.InvalidateVisual();
    }

    private string Distance(double meters) => MfdUnits.For(lastFrame).Distance(meters);

    private string Coordinate(JsonElement? position,string axis) =>
        OptionalNumber(position,axis) is { } component ? Distance(component) : "—";

    private static string Location(JsonElement? radar,string key,bool knownEmpty = false)
    {
        var name = String(radar,key);
        return string.IsNullOrWhiteSpace(name) ? (knownEmpty ? "None" : "Unavailable") : name;
    }

    private sealed record Contact(double X,double Y,double? Z,string Relation,bool IsOre,string Name,double? LengthMeters,
        bool? Static,bool LockedTarget,bool HasSeatedPlayer,string[] PlayerNames,string? Layer = null)
    {
        internal double DistanceSquared => X*X + Y*Y + (Z ?? 0)*(Z ?? 0);
        internal string MarkerColor => Layer ?? (IsOre ? "Ore" : LockedTarget ? (HasSeatedPlayer ? "LockedPlayer" : "Locked") :
            HasSeatedPlayer ? "Player" : Kind.ToString());

        internal string Caption
        {
            get
            {
                string size = LengthMeters is > 0 and var meters ?
                    (meters < 26 ? "Small" : meters < 90 ? "Medium" : "Large") : "";
                string suffix = Static switch { true => "St", false => "Sh", _ => "" };
                if (suffix.Length != 0) size = size.Length == 0 ? suffix : size + "-" + suffix;
                string players = string.Join(", ",PlayerNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct());
                return string.Join(" · ", new[] { Name, size, players }.Where(value => !string.IsNullOrWhiteSpace(value)));
            }
        }

        internal RadarContactKinds Kind => IsOre ? RadarContactKinds.Ore : Relation.ToUpperInvariant() switch
        {
            "FRIENDLY" or "FRIEND" or "ALLIED" or "ALLY" or "OWNER" or "FACTIONSHARE" => RadarContactKinds.Friendly,
            "HOSTILE" or "ENEMY" or "ENEMIES" => RadarContactKinds.Hostile,
            _ => RadarContactKinds.Neutral
        };
    }

    private sealed class RadarSurface : FrameworkElement
    {
        private static readonly Brush Plane=ColorBrush("#102A3A");
        private static readonly Pen Ring=Stroke(ColorBrush("#409CAE"),1);
        private static readonly Pen FarRing=Stroke(Accent,1.2);
        private static readonly Pen Grid=Stroke(Line,1);
        private static readonly Pen Sweep=Stroke(ColorBrush("#7857CBDE"),1.6);
        private static readonly Pen Ownship=Stroke(Accent,1.4);
        private static readonly StreamGeometry OreShape = CreateOreShape();
        private static readonly StreamGeometry GpsShape = CreateGpsShape();
        private static readonly Brush RadioBlue = ColorBrush("#35A8FF");
        private static readonly Brush GpsGrey = ColorBrush("#D6DCE4");
        private readonly Stopwatch elapsed=Stopwatch.StartNew();
        private readonly Dictionary<string,(Brush Brush,Pen Stalk,Pen Outline)> markerPens = new(StringComparer.Ordinal);

        internal readonly MfdPlotCamera Camera;
        internal RadarSurface() => Camera = new(this, InvalidateVisual);

        internal int Range { get; set; }=5000;
        internal Contact[] Contacts { get; set; }=[];
        internal RadarContactKinds DetailKinds { get; set; }
        internal MfdUnits Units { get; set; } = new("MetersPerSecond", "Meters", "Kilograms");
        internal Func<IReadOnlyDictionary<string,string>?>? ReadPalette { get; set; }

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            double width=ActualWidth,height=ActualHeight;
            if (width<30 || height<30) return;

            var bounds=new Rect(0,0,width,height);
            drawing.PushClip(new RectangleGeometry(bounds));
            drawing.DrawRectangle(Surface,null,bounds);
            var center=new WpfPoint(width/2,height*.54)+Camera.Offset;
            double baseRadius=Math.Min(width*.45,height*1.08);
            double baseDepth=Math.Min(height*.27,baseRadius*.45);
            double pitch=Camera.Pitch(Camera.Tilt);
            double rx=baseRadius*Camera.Zoom, ry=rx*Math.Sin(pitch);
            double heightScale=baseDepth*1.7*Camera.Zoom*Math.Cos(pitch)/
                Math.Sqrt(1-Math.Pow(baseDepth/baseRadius,2));
            double sn=Math.Sin(Camera.Yaw), cs=Math.Cos(Camera.Yaw);
            WpfPoint Project(double x,double y) =>
                new(center.X+(x*cs-y*sn)*rx,center.Y+(x*sn+y*cs)*ry);
            drawing.DrawEllipse(Plane,FarRing,center,rx,ry);
            for (int ring=1;ring<4;ring++)
                drawing.DrawEllipse(null,Ring,center,rx*ring/4,ry*ring/4);
            drawing.DrawLine(Grid,Project(-1,0),Project(1,0));
            drawing.DrawLine(Grid,Project(0,-1),Project(0,1));

            double sweepAngle=elapsed.Elapsed.TotalSeconds*Math.Tau/6;
            drawing.DrawLine(Sweep,center,Project(Math.Cos(sweepAngle),Math.Sin(sweepAngle)));
            double bearing = Math.Atan2(sn*rx,cs*ry)*180/Math.PI;
            drawing.PushTransform(new RotateTransform(bearing,center.X,center.Y));
            DrawTriangle(drawing,center,6,null,Ownship);
            drawing.Pop();

            var colors = ReadPalette?.Invoke();
            var markers = new List<(Contact Contact,WpfPoint Position,Brush Brush)>();
            foreach (var contact in Contacts.OrderBy(contact => contact.Layer != null).ThenBy(contact => contact.LockedTarget).ThenBy(contact => contact.Y))
            {
                var planarDistance = Math.Sqrt(contact.X * contact.X + contact.Y * contact.Y);
                var scale = contact.Layer == null ? Range : Math.Max(Range, planarDistance);
                var point = Project(contact.X/scale,contact.Y/scale);
                var style = GetMarkerPens(colors,contact.MarkerColor);
                double lift = Math.Clamp((contact.Z ?? 0)/scale, -1, 1)*heightScale;
                if (Math.Abs(lift)>0.000001) lift = Math.CopySign(Math.Max(12*Math.Min(1,Math.Cos(pitch)*2),Math.Abs(lift)),lift);
                // At a deliberate crop, let markers leave the viewport with
                // their stalks instead of collecting along the moving edge.
                double markerY = Camera.Zoom > 1 || Camera.Pan != default ? point.Y - lift :
                    contact.IsOre ? OreMarkerY(point.Y, lift, height) : Math.Clamp(point.Y - lift, 9, height - 9);
                var marker = new WpfPoint(point.X, markerY);
                if (lift!=0)
                {
                    drawing.DrawEllipse(style.Brush,null,point,2,2);
                    drawing.DrawLine(style.Stalk,point,marker);
                }
                if (!bounds.Contains(marker)) continue;
                if (contact.Layer == "Radio")
                {
                    drawing.DrawRectangle(style.Brush, null, new Rect(marker.X - 7, marker.Y - 7, 14, 14));
                    markers.Add((contact, marker, style.Brush));
                }
                else if (contact.Layer == "GPS")
                {
                    drawing.PushTransform(new TranslateTransform(marker.X, marker.Y));
                    drawing.DrawGeometry(style.Brush, null, GpsShape);
                    drawing.Pop();
                    markers.Add((contact, marker, style.Brush));
                }
                else if (contact.IsOre)
                {
                    drawing.PushTransform(new TranslateTransform(marker.X,marker.Y));
                    drawing.DrawGeometry(Surface,style.Outline,OreShape);
                    drawing.Pop();
                    if (DetailKinds.HasFlag(RadarContactKinds.Ore) && !string.IsNullOrWhiteSpace(contact.Name))
                        markers.Add((contact, marker, style.Brush));
                }
                else
                {
                    if (contact.LockedTarget) DrawTriangle(drawing, marker, 11, null, Ownship);
                    DrawTriangle(drawing,marker,contact.LockedTarget ? 7 : 6,style.Brush,null);
                    if (contact.LockedTarget || DetailKinds.HasFlag(contact.Kind))
                        markers.Add((contact,marker,style.Brush));
                }
            }

            var labels = new List<Rect>();
            foreach (var (contact,marker,brush) in markers.OrderByDescending(item => item.Contact.Layer != null).ThenByDescending(item => item.Contact.LockedTarget).ThenByDescending(item => item.Contact.HasSeatedPlayer))
            {
                var caption = contact.Layer == null ? contact.Caption : $"{contact.Name} · {Units.Distance(Math.Sqrt(contact.DistanceSquared))}";
                if (caption.Length==0) continue;
                var text = new FormattedText(caption, System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                {
                    MaxTextWidth=Math.Max(20,width*.42), Trimming=TextTrimming.CharacterEllipsis, MaxLineCount=1
                };
                double left = marker.X + 9;
                if (left + text.Width > width - 3) left = Math.Max(2, marker.X - text.Width - 9);
                var boundsLabel = new Rect(left,Math.Clamp(marker.Y-7,0,Math.Max(0,height-text.Height)),text.Width+2,text.Height);
                if (labels.Any(other => other.IntersectsWith(boundsLabel)))
                {
                    if (contact.Layer == null) continue;
                    for (int step = 1; step <= 5 && labels.Any(other => other.IntersectsWith(boundsLabel)); step++)
                        boundsLabel.Y = Math.Clamp(marker.Y - 7 + (step % 2 == 0 ? -1 : 1) *
                            ((step + 1) / 2) * text.Height, 0, Math.Max(0, height - text.Height));
                    if (labels.Any(other => other.IntersectsWith(boundsLabel))) continue;
                }
                labels.Add(boundsLabel);
                drawing.DrawRoundedRectangle(Surface,null,boundsLabel,2,2);
                drawing.DrawText(text,boundsLabel.TopLeft);
            }

            drawing.Pop();
        }

        private (Brush Brush,Pen Stalk,Pen Outline) GetMarkerPens(IReadOnlyDictionary<string,string>? colors,string key)
        {
            var brush = key switch { "Radio" => RadioBlue, "GPS" => GpsGrey, _ => RadarPalette.BrushFor(colors,key) };
            if (markerPens.TryGetValue(key,out var style) && ReferenceEquals(style.Brush,brush)) return style;
            style = (brush,Stroke(brush,1.1),Stroke(brush,1.8));
            markerPens[key] = style;
            return style;
        }

        private static StreamGeometry CreateGpsShape()
        {
            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(new WpfPoint(3, -7), true, true);
                path.PolyLineTo([new(7, -3), new(7, 3), new(3, 7), new(-3, 7),
                    new(-7, 3), new(-7, -3), new(-3, -7)], true, false);
            }
            shape.Freeze();
            return shape;
        }

        private static StreamGeometry CreateOreShape()
        {
            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(new WpfPoint(0,-7),true,true);
                double[] radii = [5.3,6.8,5.5,7.1,5.2,6.6,5.5,7.3,5.1,6.7,5.7];
                for (int i=0;i<radii.Length;i++)
                {
                    double angle = (i+1)*Math.Tau/(radii.Length+1);
                    path.LineTo(new WpfPoint(Math.Sin(angle)*radii[i],-Math.Cos(angle)*radii[i]),true,false);
                }
            }
            shape.Freeze();
            return shape;
        }

        private static Pen Stroke(Brush color,double thickness)
        {
            var pen=new Pen(color,thickness);
            pen.Freeze();
            return pen;
        }

        private static void DrawTriangle(DrawingContext drawing,WpfPoint center,double size,Brush? fill,Pen? edge)
        {
            var shape=new StreamGeometry();
            using (var path=shape.Open())
            {
                path.BeginFigure(new WpfPoint(center.X,center.Y-size),fill is not null,true);
                path.LineTo(new WpfPoint(center.X-size*.85,center.Y+size*.58),true,false);
                path.LineTo(new WpfPoint(center.X+size*.85,center.Y+size*.58),true,false);
            }
            drawing.DrawGeometry(fill,edge,shape);
        }
    }
}
