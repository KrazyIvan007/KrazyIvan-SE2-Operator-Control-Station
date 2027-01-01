using System.Text.Json.Nodes;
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
    private MfdSetupWindow? mfdSetup;
    private DispatcherTimer? mfdSaveTimer;
    private bool mfdLayoutPending;
    private string? currentMfdSeat;
    private string currentMfdSeatName = "";
    private bool restoringMfds;

    private void SynchronizeMfdProfile()
    {
        if (ReferenceEquals(profile, mfdProfile)) return;
        mfdSaveTimer?.Stop();
        if (mfd == null)
        {
            var coordinator = new MfdCoordinator();
            var pages = new Dictionary<string, MfdPageOption>(StringComparer.Ordinal);
            void Register(string key, string title, Func<Action, FrameworkElement> build) =>
                pages.Add(key, new(title, () => ShowMfdSetup(key), build));
            Register("Radar", "Radar Options", finish => RadarOptions(coordinator, finish));
            Register("Ground Radar", "Topo Radar Options", finish => TopoRadarOptions(coordinator, finish));
            Register("Landing Assist", "Landing Assist MFD Options", finish => LandingOptions(coordinator, finish));
            Register("Autopilot", "Autopilot Settings", finish => AutopilotOptions(coordinator, finish));
            coordinator.PageOptions = pages;
            mfd = coordinator;
            mfd.GamePresence += SetGameRunning;
            mfd.Changed += CaptureMfdSettings;
            mfd.FpsRadarRangeChanged += () =>
            {
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            mfd.BoostPreferencesChanged += () =>
            {
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            if (!Environment.GetCommandLineArgs().Contains("--check")) mfd.SeatDetected += SwitchMfdSeat;
            Closed += (_, _) => mfd.Dispose();
        }
        // Controls can fire Changed while the next profile is being populated.
        // Do not serialize the previous seat or empty defaults over that profile.
        restoringMfds = true;
        try { LoadMfdProfile(mfd); }
        finally { restoringMfds = false; }
    }

    private void LoadMfdProfile(MfdCoordinator mfd)
    {
        mfd.CloseFlightPanel();
        mfdProfile = profile;
        mfd.Navigation.RadarProfile = Guid.TryParseExact(ReadLayoutString("MfdRadarProfileId"), "N", out var radarId)
            ? radarId.ToString("N") : Guid.NewGuid().ToString("N");
        mfd.Navigation.SaveRadarProfile = SaveRadarProfile;
        mfd.NotebookFolder = () => Guid.TryParse(profile.Data["NotesId"]?.ToString(),out var id) && id!=Guid.Empty
            ? NotesLibrary.Folder(id) : null;
        if (profile.Data["TobiiSetup"] != null && !Environment.GetCommandLineArgs().Contains("--check"))
        {
            try { SaveRadarProfile(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { SetStatus("Could not save the profile ID for tracking shortcuts. " + error.Message); }
        }
        mfdLayoutPending = false;
        mfd.RestoreGridView(ReadGridManagement(profile));
        Dictionary<string,string>? colors = null;
        try { colors = profile.Data["MfdRadarPalette"]?.Deserialize<Dictionary<string,string>>(); }
        catch (JsonException) { }
        mfd.SetPalette(colors, save: false);
        mfd.RadarDiscoveryRate = StreamRate(profile, "MfdRadarDiscoveryRate");
        mfd.RadarTrackingRate = StreamRate(profile, "MfdRadarTrackingRate");
        mfd.TopoRadarRate = StreamRate(profile, "MfdTopoRadarRate");
        try { mfd.TopoViews = profile.Data["MfdTopoViews"]?.Deserialize<TopoViewSettings>() ?? new(); }
        catch (JsonException) { mfd.TopoViews = new(); }
        try { mfd.SideTabWidths = profile.Data["MfdSideTabWidths"]?.Deserialize<Dictionary<string, double>>() ?? new(); }
        catch (JsonException) { mfd.SideTabWidths = new(); }
        mfd.DefaultLandingRate = StreamRate(profile, "MfdDefaultLandingRate");
        mfd.SetDockingShipTransparency(ReadRate("MfdDockingShipTransparency", GroundRadarView.DefaultShipTransparency, 0, 100));
        mfd.SetDockingViewRange(ReadRate("MfdDockingViewRange", MfdDisplayWindow.DefaultDockingViewRange, 20, 5000), save: false);
        mfd.RestoreFpsRadarRange(ReadRate("FpsRadarRange", FpsSettings.DefaultRange, 10, 100));
        mfd.RestoreFpsTransparency(profile.Data["FpsGridTransparency"] is JsonValue value && value.TryGetValue<int>(out var percent)
            ? Math.Clamp(percent,0,100) : null);
        try { mfd.RestoreFpsCamera(profile.Data["FpsRadarCamera"]?.Deserialize<FpsCamera>()); }
        catch (JsonException) { mfd.RestoreFpsCamera(null); }
        mfd.AutopilotSpaceClearance = ReadRate("MfdAutopilotSpaceClearance", 500, 50, 2000);
        mfd.AutopilotPilotDistance = profile.Data["MfdAutopilotPilotDistance"] is JsonValue separation &&
            separation.TryGetValue<double>(out var metres) && metres is >= 1 and <= 2000 ? metres : 200;
        mfd.AutopilotSurfaceClearance = ReadRate("MfdAutopilotSurfaceClearance", 75, 25, 500);
        mfd.AutopilotEscapeSeconds = ReadRate("MfdAutopilotEscapeSeconds", 30, 5, 180);
        mfd.AutopilotMaxSpeed = ReadRate("MfdAutopilotMaxSpeed", 100, 5, 300);
        mfd.AutopilotFaceTravel = profile.Data["MfdAutopilotFaceTravel"] is not JsonValue face ||
            !face.TryGetValue<bool>(out var follow) || follow;
        mfd.AlertsByGrid=ReadFlightAlerts(profile);
        // A copied profile can have its event choices but no local playback cache.
        if (!Environment.GetCommandLineArgs().Contains("--check"))
        {
            try
            {
                var root = Ocs.Audio.AudioLibrary.DirectoryFor(mfd.Navigation.RadarProfile);
                var files = mfd.AlertsByGrid.Values.SelectMany(x => x?.Sounds?.Files() ?? []);
                BuiltInAudio.Restore(root,files);
            }
            catch (Exception ex) { SetStatus("Could not restore built-in crew audio. " + ex.Message); }
        }
        Dictionary<string, HashSet<string>>? frequencies = null;
        try { frequencies = profile.Data["MfdRadioFrequencies"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.Frequencies = frequencies ?? new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>>? gpsSectors = null;
        try { gpsSectors = profile.Data["MfdGpsSectors"]?.Deserialize<Dictionary<string, HashSet<string>>>(); }
        catch (JsonException) { }
        mfd.Navigation.GpsSectors = gpsSectors ?? new(StringComparer.Ordinal);
        try { mfd.Navigation.GpsHomes = profile.Data["MfdGpsHomes"]?.Deserialize<Dictionary<string, GpsDestination>>() ?? new(); }
        catch (JsonException) { mfd.Navigation.GpsHomes = new(); }
        mfd.LandingSettingsByGrid = ReadLandingSettings(profile);
        mfd.LandingGrid = null;
        try { mfd.HiddenFlightGrids = profile.Data["MfdHiddenFlightGrids"]?.Deserialize<HashSet<string>>() ?? new(); }
        catch (JsonException) { mfd.HiddenFlightGrids = new(); }
        mfd.BoostPreferences.Enabled = ReadProfileFlag("EnableBoostThrusters");
        mfd.ConfigureSeatVisibility(ReadProfileFlag("MfdDisableWhenUnseated"), apply: false);
        currentMfdSeat = ReadLayoutString("MfdLastSeat");
        currentMfdSeatName = ReadLayoutString("MfdLastSeatName") ?? "";
        RestoreMfds();
        mfdSetup?.Close();
    }

    private static GridManagementView ReadGridManagement(Profile source)
    {
        // Presentation preferences are disposable. A bad filter, cargo row or
        // future view schema must not take the connector directory down with it.
        var viewNode = source.Data["GridManagementView"] as JsonObject;
        GridManagementView view;
        try { view = viewNode?.Deserialize<GridManagementView>() ?? new(); }
        catch (JsonException) { view = new(); }
        var node = source.Data["DockingDirectory"] as JsonObject ?? viewNode?["Docking"] as JsonObject;
        if (node == null) return view;
        var directory = new DockingDirectory();
        if(node["Disabled"] is JsonArray excluded)
            foreach(var item in excluded)
                if(item is JsonValue key && key.TryGetValue<string>(out var address) && !string.IsNullOrWhiteSpace(address))
                    directory.Disabled.Add(address);
        if (node["Receivers"] is JsonObject receivers)
            foreach (var (address,alias) in receivers)
                if (alias is JsonValue value && value.TryGetValue<string>(out var label) && !string.IsNullOrWhiteSpace(label))
                    directory.Receivers[address]=label;
        if (node["Routes"] is JsonObject routes)
            foreach (var (grid,list) in routes)
                if (list is JsonArray rows)
                    foreach (var row in rows)
                    {
                        DockRoute? route;
                        try { route=row?.Deserialize<DockRoute>(); }
                        catch (JsonException) { continue; }
                        if (route?.Pair is not {Ship.Length:>0,Station.Length:>0} pair || route.Id==Guid.Empty ||
                            string.IsNullOrWhiteSpace(route.Name) || grid!=DockingDirectory.Address(grid,pair.Ship.Split('/')[0]) ||
                            pair.Twist is double angle && !(Math.Abs(angle)<=Math.PI)) continue;
                        if (!directory.Routes.TryGetValue(grid,out var saved)) directory.Routes[grid]=saved=[];
                        if (saved.All(d=>d.Id!=route.Id)) saved.Add(route);
                    }
        view.Docking=directory;
        return view;
    }

    private static Dictionary<string,FlightAlerts> ReadFlightAlerts(Profile source)
    {
        var result=new Dictionary<string,FlightAlerts>(StringComparer.Ordinal);
        if(source.Data["MfdFlightAlerts"] is JsonObject entries)
            foreach(var (grid,item) in entries)
            {
                try { if(item?.Deserialize<FlightAlerts>() is { } saved) result[grid]=saved; }
                catch(JsonException) { /* Corruption in one ship must not reset another ship. */ }
            }
        return result;
    }

    private static Dictionary<string,LandingSettings> ReadLandingSettings(Profile source)
    {
        var result = new Dictionary<string,LandingSettings>(StringComparer.Ordinal);
        if (source.Data["MfdLandingByGrid"] is JsonObject settings)
            foreach (var (grid,row) in settings)
            {
                try { if (row?.Deserialize<LandingSettings>() is { } entry) result[grid]=entry; }
                catch (JsonException) { /* Only this grid's data is incompatible. */ }
            }
        return result;
    }

    private static bool CaptureGridPreferences(Profile source,GridManagementView view,
        Dictionary<string,LandingSettings> byGrid)
    {
        var directory=JsonSerializer.SerializeToNode(view.Docking);
        var landing=JsonSerializer.SerializeToNode(byGrid);
        bool edited=!JsonNode.DeepEquals(source.Data["DockingDirectory"],directory) ||
                    !JsonNode.DeepEquals(source.Data["MfdLandingByGrid"],landing);
        source.Data["DockingDirectory"]=directory;
        source.Data["MfdLandingByGrid"]=landing;
        source.Data["GridManagementView"]=JsonSerializer.SerializeToNode(view);
        return edited;
    }

    // Tracking shortcuts and LCD assignments use the same stable local profile ID.
    // SE2 keeps each screen's recovery state out of the portable profile.
    private void SaveRadarProfile()
    {
        if (mfd == null || !ReferenceEquals(profile,mfdProfile)) throw new IOException("Profile changed.");
        string id = mfd.Navigation.RadarProfile;
        if (ReadLayoutString("MfdRadarProfileId") == id) return;
        Profile.SaveField(Profile.Active,selectedProfilePath,"MfdRadarProfileId",JsonValue.Create(id)!);
        profile.Data["MfdRadarProfileId"] = id;
    }

    private bool ReadProfileFlag(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private static int StreamRate(Profile source, string key) =>
        source.Data[key] is JsonValue value && value.TryGetValue<int>(out int rate)
            ? MfdStreamRate.Clamp(rate) : MfdStreamRate.DefaultHz;

    private int ReadRate(string key, int fallback, int min, int max) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<int>(out int rate) ? Math.Clamp(rate, min, max) : fallback;

    private string? ReadLayoutString(string key) =>
        profile.Data[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private void SwitchMfdSeat(string seat, string name, bool newlyOccupied)
    {
        if (mfd == null) return;
        if (currentMfdSeat == seat)
        {
            if (newlyOccupied && IsMfdSeatLocked(profile, seat)) RestoreMfds();
            return;
        }
        mfd.CaptureGeometry();
        CaptureMfdSettings();
        currentMfdSeat = seat;
        currentMfdSeatName = name;
        RestoreMfds();
        CaptureMfdSettings();
        mfdSetup?.Close();
    }

    private void RestoreMfds()
    {
        var settings = ReadMfdLayout(profile, currentMfdSeat);
        bool prior=restoringMfds;
        restoringMfds = true;
        try
        {
            if (mfd == null) return;
            string? grid = currentMfdSeat?.LastIndexOf('/') is > 0 and var separator ? currentMfdSeat[..separator] : null;
            if (grid != null) mfd.LandingGrid = grid;
            mfd.Restore(settings, grid);
        }
        finally { restoringMfds = prior; }
    }

    private void CaptureMfdSettings()
    {
        if (mfd == null || restoringMfds || !ReferenceEquals(mfdProfile,profile)) return;
        WriteMfdLayout(profile, currentMfdSeat, currentMfdSeatName, mfd.Settings);
        profile.Data["MfdRadarPalette"] = JsonSerializer.SerializeToNode(mfd.Palette);
        profile.Data["MfdRadarDiscoveryRate"] = mfd.RadarDiscoveryRate;
        profile.Data["MfdRadarTrackingRate"] = mfd.RadarTrackingRate;
        profile.Data["MfdTopoRadarRate"] = mfd.TopoRadarRate;
        profile.Data["MfdTopoViews"] = JsonSerializer.SerializeToNode(mfd.TopoViews);
        profile.Data["MfdSideTabWidths"] = JsonSerializer.SerializeToNode(mfd.SideTabWidths);
        profile.Data["MfdDefaultLandingRate"] = mfd.DefaultLandingRate;
        profile.Data["MfdDockingShipTransparency"] = mfd.DockingShipTransparency;
        profile.Data["MfdDockingViewRange"] = mfd.DockingViewRange;
        profile.Data["FpsRadarRange"] = mfd.FpsRadarRange;
        profile.Data["FpsGridTransparency"] = mfd.FpsGridTransparency;
        profile.Data["FpsRadarCamera"] = JsonSerializer.SerializeToNode(mfd.SavedFpsCamera);
        profile.Data["MfdDisableWhenUnseated"] = mfd.DisableWhenUnseated;
        profile.Data["MfdHiddenFlightGrids"] = JsonSerializer.SerializeToNode(mfd.HiddenFlightGrids);
        profile.Data["MfdAutopilotSpaceClearance"] = mfd.AutopilotSpaceClearance;
        profile.Data["MfdAutopilotPilotDistance"] = mfd.AutopilotPilotDistance;
        profile.Data["MfdAutopilotSurfaceClearance"] = mfd.AutopilotSurfaceClearance;
        profile.Data["MfdAutopilotEscapeSeconds"] = mfd.AutopilotEscapeSeconds;
        profile.Data["MfdAutopilotMaxSpeed"] = mfd.AutopilotMaxSpeed;
        profile.Data["MfdAutopilotFaceTravel"] = mfd.AutopilotFaceTravel;
        var crew=JsonSerializer.SerializeToNode(mfd.AlertsByGrid);
        bool alertsEdited=!JsonNode.DeepEquals(profile.Data["MfdFlightAlerts"],crew);
        if(alertsEdited) profile.Data["MfdFlightAlerts"]=crew;
        profile.Data["MfdRadioFrequencies"] = JsonSerializer.SerializeToNode(mfd.Navigation.Frequencies);
        profile.Data["MfdGpsSectors"] = JsonSerializer.SerializeToNode(mfd.Navigation.GpsSectors);
        var homes = JsonSerializer.SerializeToNode(mfd.Navigation.GpsHomes);
        bool homeEdited = !JsonNode.DeepEquals(profile.Data["MfdGpsHomes"],homes);
        if (homeEdited) profile.Data["MfdGpsHomes"] = homes;
        bool gridEdited=CaptureGridPreferences(profile,mfd.GridView,mfd.LandingSettingsByGrid);
        profile.Data["EnableBoostThrusters"] = mfd.BoostPreferences.Enabled;
        profile.Data.Remove("BoostSpaceBrake");
        mfdLayoutPending = true;
        // Do not let continuous map/geometry updates postpone a safety setting.
        if ((gridEdited || alertsEdited || homeEdited) && !Environment.GetCommandLineArgs().Contains("--check"))
        {
            FlushMfdLayout();
            if (!mfdLayoutPending) return;
        }
        ScheduleMfdLayoutSave();
    }

    private void ScheduleMfdLayoutSave()
    {
        if (mfdSaveTimer == null)
        {
            mfdSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            mfdSaveTimer.Tick += (_, _) => FlushMfdLayout();
        }
        mfdSaveTimer.Stop();
        mfdSaveTimer.Start();
    }

    private static MfdDisplaySettings[]? ReadMfdLayout(Profile source, string? seat)
    {
        var seatLayout = seat != null && source.Data["MfdSeatDisplays"] is JsonObject seats ? seats[seat] : null;
        try { return (seatLayout ?? source.Data["MfdDefaultDisplays"] ?? source.Data["MfdDisplays"])?.Deserialize<MfdDisplaySettings[]>(); }
        catch (JsonException) { return null; }
    }

    private static void WriteMfdLayout(Profile target, string? seat, string seatName, MfdDisplaySettings[] settings)
    {
        var layout = JsonSerializer.SerializeToNode(settings);
        if (seat == null)
        {
            target.Data["MfdDisplays"] = layout;
            return;
        }
        if (target.Data["MfdSeatDisplays"] is not JsonObject seats)
        {
            seats = new JsonObject();
            target.Data["MfdSeatDisplays"] = seats;
        }
        if (!IsMfdSeatLocked(target, seat)) seats[seat] = layout;
        target.Data["MfdLastSeat"] = seat;
        target.Data["MfdLastSeatName"] = seatName;
    }

    private static bool IsMfdSeatLocked(Profile target, string seat) =>
        target.Data["MfdLockedSeats"] is JsonObject locks &&
        locks[seat] is JsonValue value && value.TryGetValue<bool>(out bool locked) && locked;

    private static void CheckMfdSeatLayouts()
    {
        var source = Profile.Blank();
        WriteMfdLayout(source, null, "", [new() { Page = "Damage" }]);
        WriteMfdLayout(source, "world/7/0,0,0", "Pilot", [new() { Page = "Systems", Enabled = true }]);
        WriteMfdLayout(source, "world/7/0,0,1", "Gunner", [new() { Page = "Combat",
            RadarDetails = RadarContactKinds.Hostile, ExpandedRows = ["combat-row"] }]);
        source.Data["MfdLockedSeats"] = new JsonObject { ["world/7/0,0,1"] = true };
        WriteMfdLayout(source, "world/7/0,0,1", "Gunner", [new() { Page = "Radar", Enabled = true }]);
        if (ReadMfdLayout(source, "new")?.Single().Page != "Damage")
            throw new InvalidDataException("The legacy MFD layout did not restore.");
        source.Data["MfdDefaultDisplays"] = JsonSerializer.SerializeToNode(new MfdDisplaySettings[]
        {
            new() { Page = "Radar", Enabled = true, TopoManualDocking = true, ManualDockingActive = true, DockingCamera = new(.5, -.3, 2),
                Monitor = new("Second display", 80, 25), Maximized = true, Left = 2000, Top = 25 }
        });
        var path = Path.GetTempFileName();
        try
        {
            source.Save(path);
            var reopened = Profile.Open(path);
            var pilot = ReadMfdLayout(reopened, "world/7/0,0,0")?.Single();
            var gunner = ReadMfdLayout(reopened, "world/7/0,0,1")?.Single();
            var empty = ReadMfdLayout(reopened, "world/7/0,0,2")?.Single();
            if (pilot is not { Page: "Systems", Enabled: true } ||
                gunner is not { Page: "Combat", Enabled: false, RadarDetails: RadarContactKinds.Hostile } ||
                !gunner.ExpandedRows.Contains("combat-row") || empty is not { Page: "Radar", Enabled: true } ||
                empty.DockingCamera != new DockingCameraView(.5, -.3, 2) || pilot.DockingCamera != null ||
                !empty.ManualDockingActive || pilot.ManualDockingActive ||
                empty.Monitor != new WindowDisplayLocation("Second display", 80, 25) || !empty.Maximized ||
                empty.Left != 2000 || empty.Top != 25 || pilot.Maximized ||
                (string?)reopened.Data["MfdLastSeat"] != "world/7/0,0,1")
                throw new InvalidDataException("Independent MFD layouts did not restore for each seat.");
            if (StreamRate(reopened, "MfdTopoRadarRate") != MfdStreamRate.DefaultHz)
                throw new InvalidDataException("Existing profile missing the Topo Radar default.");
            var placement = new ScanPlacement(125, 45, 720, 540, true, new("Second display", 125, 45));
            var views = new TopoViewSettings { InspectorPlacement = placement, InspectorStyle = 3 };
            var legacy = new MfdDisplaySettings { GroundRadarRangeMeters=3000, TopoSpaceCloseUp=true };
            if (views.RangeFor(legacy,true)!=100 || views.RangeFor(legacy,false)!=3000)
                throw new InvalidDataException("Could not read the previous Topo ranges.");
            views.SetRange(true,5000);
            views.SetRange(false,500);
            var first = new TopoOrbit(.6,-.24,3);
            var second = new TopoOrbit(-1.2,.3,.5);
            views.Save("world/7", first, true);
            views.Save("world/8", views.ForGrid("world/8"), false);
            views.Save("world/7", second, true);
            source.Data["MfdTopoViews"] = JsonSerializer.SerializeToNode(views);
            source.Data["MfdSideTabWidths"] = JsonSerializer.SerializeToNode(new Dictionary<string, double>
                { ["world/7/1"] = 80, ["world/7/2"] = 85, ["world/8/1"] = 96 });
            source.Data["MfdHiddenFlightGrids"] = JsonSerializer.SerializeToNode(new[] { "world/7" });
            source.Data["FpsGridTransparency"]=65;
            SaveLayout(source, path);
            var view=new GridManagementView();
            var pair=new PortAssignment("7/1,2,3","8/0,5,0",1.42);
            var route=new DockRoute(Guid.NewGuid(),"Dock",pair,"Parking","Base");
            view.Docking.Receivers["world/"+pair.Station]="Port";
            view.Docking.Routes["world/7"]=[route];
            var landing=new Dictionary<string,LandingSettings> {
                ["world/7"]=new(){ThrustLimitEnabled=true,NamedOnly=true,ThrustLimitPercent=8},
                ["other/7"]=new(){ThrustLimitEnabled=false,NamedOnly=false} };
            source.Data["GridManagementView"]=JsonSerializer.SerializeToNode(view);
            source.Data["GridManagementView"]!["Tab"]="obsolete";
            if (!ReadGridManagement(source).Docking.Enabled("world/7",route))
                throw new InvalidDataException("Legacy dock migration failed");
            CaptureGridPreferences(source,view,landing);
            source.Data["GridManagementView"]=null;
            source.Data["MfdLandingByGrid"]!["bad"]=new JsonObject {["Range"]="broken"};
            var alert=new FlightAlerts(Started:"7,44,22",Docked:"7,45,24",Sounds:new("launch.mp3",null,null,null,null,Docked:"dock.mp3"));
            source.Data["MfdFlightAlerts"]=JsonSerializer.SerializeToNode(new Dictionary<string,FlightAlerts> {
                ["world/7"]=alert, ["other/7"]=new(Arrival:"1,2,3") });
            source.Data["MfdFlightAlerts"]!["invalid"]=new JsonObject { ["Started"]=false };
            SaveLayout(source,path);
            var restored=Profile.Open(path);
            var crew=ReadFlightAlerts(restored);
            if(crew.Count!=2 || crew["world/7"]!=alert || crew["other/7"].Arrival!="1,2,3" ||
                ReadFlightAlerts(Profile.Blank()).Count!=0) throw new InvalidDataException("Crew alert isolation failed");
            var ports=ReadGridManagement(restored).Docking;
            var options=ReadLandingSettings(restored);
            if (!ports.Enabled("world/7",route) || ports.Enabled("other/7",route) ||
                options["world/7"] is not {ThrustLimitEnabled:true,NamedOnly:true,ThrustLimitPercent:8} ||
                options["other/7"].NamedOnly || ReadLandingSettings(Profile.Blank()).Count!=0)
                throw new InvalidDataException("Docking position or grid-specific Landing Assist lost on reload");
            view.Docking.Receivers.Clear();
            CaptureGridPreferences(source,view,landing);
            SaveLayout(source,path);
            if (ReadGridManagement(Profile.Open(path)).Docking.Enabled("world/7",route))
                throw new InvalidDataException("Disabled receiver became enabled on reload");
            if ((int?)Profile.Open(path).Data["FpsGridTransparency"]!=65 || Profile.Blank().Data["FpsGridTransparency"]!=null)
                throw new InvalidDataException("FPS transparency did not persist independently per profile.");
            var widths = Profile.Open(path).Data["MfdSideTabWidths"]?.Deserialize<Dictionary<string, double>>();
            if (widths == null || widths["world/7/1"] != 80 || widths["world/7/2"] != 85 ||
                widths["world/8/1"] != 96 || Profile.Blank().Data["MfdSideTabWidths"] != null)
                throw new InvalidDataException("Side button width did not stay with its profile, grid and display.");
            var hidden = Profile.Open(path).Data["MfdHiddenFlightGrids"]?.Deserialize<HashSet<string>>();
            if (hidden == null || !hidden.SetEquals(["world/7"]) || Profile.Blank().Data["MfdHiddenFlightGrids"] != null)
                throw new InvalidDataException("Flight display visibility did not stay with the profile and grid.");
            var angles = Profile.Open(path).Data["MfdTopoViews"]?.Deserialize<TopoViewSettings>();
            if (angles?.InspectorPlacement != placement || angles.InspectorStyle != 3 ||
                new TopoViewSettings() is not { InspectorPlacement:null, InspectorStyle:null })
                throw new InvalidDataException("Detail Scan lost its profile-wide placement or style.");
            if (angles?.RangeFor(new MfdDisplaySettings(),true)!=5000 || angles.RangeFor(legacy,false)!=500 ||
                new TopoViewSettings().RangeFor(legacy,true)!=100)
                throw new InvalidDataException("The profile lost its independent space or gravity detection range.");
            if (angles?.ForGrid("world/7") != second || angles.ForGrid("world/8") != first ||
                angles.ForGrid("other/7") != second || new TopoViewSettings().ForGrid("world/7") != new TopoOrbit())
                throw new InvalidDataException("Topo Radar lost a grid orbit or leaked its default across profiles.");
            foreach (int rate in new[] { 5, 20, 27, 40, 59, MfdStreamRate.MaximumHz })
            {
                source.Data["MfdTopoRadarRate"] = rate;
                SaveLayout(source, path);
                if (StreamRate(Profile.Open(path), "MfdTopoRadarRate") != rate)
                    throw new InvalidDataException($"Topo Radar did not restore {rate} Hz.");
            }
        }
        finally { File.Delete(path); }
    }

    private void FlushMfdLayout()
    {
        mfdSaveTimer?.Stop();
        if (!mfdLayoutPending || !ReferenceEquals(profile, mfdProfile)) return;
        try
        {
            string? savedPath = selectedProfilePath;
            if (savedPath != null && !SamePath(savedPath, Profile.Active) && File.Exists(savedPath))
                SaveLayout(profile, savedPath);
            SaveLayout(profile, Profile.Active);
            mfdLayoutPending = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetStatus("Could not save the MFD layout. " + ex.Message);
        }

    }

    private static void SaveLayout(Profile source, string path)
    {
        string[] fields = [
            "FlightPanels", "MfdGridNames", "MfdDisplays", "MfdDefaultDisplays", "MfdSeatDisplays", "MfdLastSeat", "MfdLastSeatName",
            "MfdRadarPalette", "MfdRadarDiscoveryRate", "MfdRadarTrackingRate", "MfdTopoRadarRate", "MfdTopoViews", "MfdSideTabWidths",
            "MfdDefaultLandingRate", "MfdDisableWhenUnseated", "MfdLockedSeats", "MfdHiddenFlightGrids",
            "MfdAutopilotSpaceClearance", "MfdAutopilotSurfaceClearance", "MfdAutopilotPilotDistance", "MfdAutopilotEscapeSeconds", "MfdAutopilotMaxSpeed",
            "MfdAutopilotFaceTravel",
            "MfdRadioFrequencies", "MfdGpsSectors", "MfdGpsHomes", "MfdLandingByGrid", "MfdFlightAlerts", "GridManagementView", "DockingDirectory", "EnableBoostThrusters",
            "MfdDockingShipTransparency", "MfdDockingViewRange", "FpsRadarRange", "FpsRadarCamera", "FpsGridTransparency"
        ];
        var saved = File.Exists(path) ? Profile.Open(path) : Profile.Empty();
        foreach (string field in fields) if (source.Data.ContainsKey(field) || field is not ("DockingDirectory" or "MfdLandingByGrid" or "MfdFlightAlerts" or "GridManagementView"))
            saved.Data[field] = source.Data[field]?.DeepClone();
        saved.Save(path);
    }

    private void MfdCommand(int index, string action)
    {
        if (action is MfdBinding.CancelFlight or MfdBinding.StopFlight)
        {
            if (mfd != null) SetStatus(mfd.InterruptFlight(action == MfdBinding.StopFlight));
        }
        else if (action == MfdBinding.ToggleFps) mfd?.ToggleFpsMfd(this);
        else if (action == MfdBinding.ToggleFlight) mfd?.ToggleFlightSet();
        else mfd?.Command(index, action);
    }

    private void MfdClick(object sender, RoutedEventArgs e) => ShowMfdSetup(MfdSetupWindow.Home);

    internal void CheckMfdSetupLayout(Action<Window, string> render)
    {
        ShowMfdSetup(MfdSetupWindow.Home);
        var setup = mfdSetup ?? throw new InvalidOperationException("Missing MFD setup.");
        try
        {
            setup.CheckNavigation(render);
            mfd!.PageOptions["Ground Radar"].Open();
            if (mfdSetup != setup) throw new InvalidOperationException("Duplicate setup window.");
        }
        finally { setup.Close(); }
    }

    private void ShowMfdSetup(string page)
    {
        SynchronizeMfdProfile();
        if (mfdSetup != null)
        {
            if (mfdSetup.WindowState == WindowState.Minimized) mfdSetup.WindowState = WindowState.Normal;
            mfdSetup.Navigate(page);
            mfdSetup.Activate();
            return;
        }
        var coordinator = mfd!;
        var setup = new MfdSetupWindow(this, currentMfdSeatName);
        mfdSetup = setup;
        var layout = new StackPanel { Margin = new Thickness(22, 6, 22, 16) };
        void ShortcutsChanged()
        {
            Change("MFD shortcuts updated.");
            RefreshInspector();
            Render();
            setup.MarkBindingsChanged();
        }
        FrameworkElement WithShortcuts(string pageKey, FrameworkElement page)
        {
            if (page is not ScrollViewer { Content: StackPanel panel }) return page;
            int selected = Array.FindIndex(coordinator.Settings, item => item.Page == pageKey);
            var shortcuts = new MfdBindingsPage(profile, ReadMfdControllerButtons, ShortcutsChanged,
                context: pageKey, initialDisplay: Math.Max(0, selected));
            if (pageKey == MfdSetupWindow.Home) panel.Children.Add(shortcuts);
            else panel.Children.Insert(1, shortcuts);
            return page;
        }
        setup.AddPage(MfdSetupWindow.Home, MfdSetupWindow.Home,
            _ => WithShortcuts(MfdSetupWindow.Home, MfdSetupWindow.Scroll(layout)));
        setup.AddPage(MfdSetupWindow.Bindings, MfdSetupWindow.Bindings, done =>
            new MfdBindingsPage(profile, ReadMfdControllerButtons, ShortcutsChanged, done));
        foreach (var (key, option) in coordinator.PageOptions)
            setup.AddPage(key, option.Title, done => WithShortcuts(key, option.Build(done)));
        StackPanel Section(string title)
        {
            var body=new StackPanel();
            body.Children.Add(new TextBlock { Text=title, Style=(Style)FindResource("StationHeading") });
            layout.Children.Add(new Border { Style=(Style)FindResource("StationCard"), Margin=new Thickness(0,8,0,4), Child=body });
            return body;
        }
        var displays=Section("FLIGHT DISPLAYS");
        var toggleAll = new Button
        {
            MinWidth = 145, Margin = new Thickness(0, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Hide every open MFD, or show all four when none are open."
        };
        toggleAll.Click += (_, _) => coordinator.ToggleAll();
        displays.Children.Add(toggleAll);
        var disableWhenUnseated = new CheckBox
        {
            Content = "Disable MFDs when not in a seat",
            Foreground = Brushes.White,
            IsChecked = coordinator.DisableWhenUnseated,
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "Hide desktop MFDs while you are out of a seat and restore the saved layout when you sit down."
        };
        disableWhenUnseated.Click += (_, _) => coordinator.ConfigureSeatVisibility(disableWhenUnseated.IsChecked == true);
        var seatControls = new StackPanel();
        if (currentMfdSeat is { } seat)
        {
            var seatLock = new CheckBox
            {
                Content = "Lock Saved Layout for This Seat", Foreground = Brushes.White,
                IsChecked = IsMfdSeatLocked(profile, seat), Margin = new Thickness(0, 3, 0, 8),
                ToolTip = "Keep this saved MFD layout. Temporary display changes are discarded when you return to this seat."
            };
            seatLock.Click += (_, _) =>
            {
                if (profile.Data["MfdLockedSeats"] is not JsonObject locks)
                    profile.Data["MfdLockedSeats"] = locks = new JsonObject();
                if (seatLock.IsChecked == true)
                {
                    coordinator.CaptureGeometry();
                    CaptureMfdSettings();
                    locks[seat] = true;
                }
                else
                {
                    locks.Remove(seat);
                    RestoreMfds();
                }
                CaptureMfdSettings();
                FlushMfdLayout();
            };
            seatControls.Children.Add(seatLock);
        }
        seatControls.Children.Add(disableWhenUnseated);
        var bezelStyles = MfdBezel.Styles;
        var positions = new (MfdPageButtonPosition Position, string Name)[]
        {
            (MfdPageButtonPosition.Top, "Top"),
            (MfdPageButtonPosition.Bottom, "Bottom"),
            (MfdPageButtonPosition.Left, "Left"),
            (MfdPageButtonPosition.Right, "Right"),
            (MfdPageButtonPosition.BothSides, "Both sides")
        };
        var checks = new (CheckBox Show, CheckBox Top, ComboBox Style, ComboBox PageButtons)[4];
        bool refreshing = false;
        for (int i = 0; i < checks.Length; i++)
        {
            int index = i;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5) };
            var show = new CheckBox { Content = $"Show MFD {i + 1}", Foreground = Brushes.White, MinWidth = 113, VerticalAlignment = VerticalAlignment.Center };
            var top = new CheckBox { Content = "Always on top", Foreground = Brushes.White, MinWidth = 123, VerticalAlignment = VerticalAlignment.Center };
            var opacity = new Slider { Minimum = 0.35, Maximum = 1, Width = 115, Value = coordinator.Settings[i].Opacity,
                ToolTip = "Window opacity", VerticalAlignment = VerticalAlignment.Center };
            show.Click += (_, _) => coordinator.Show(index, show.IsChecked == true);
            top.Click += (_, _) => coordinator.Topmost(index, top.IsChecked == true);
            opacity.ValueChanged += (_, _) => coordinator.Opacity(index, opacity.Value);
            var style = new ComboBox { Width = 116, ToolTip = $"MFD {i + 1} bezel style" };
            var bezel = new Label { Content = "Bezel", Target=style, Margin = new Thickness(16,0,8,0),
                VerticalAlignment=VerticalAlignment.Center };
            foreach (var option in bezelStyles) style.Items.Add(option.Name);
            void ApplyBezel()
            {
                if (refreshing || style.SelectedIndex < 0) return;
                var choice=bezelStyles[style.SelectedIndex].Style;
                coordinator.SetBezel(index,choice!=MfdBezelStyle.Borderless,choice);
            }
            style.SelectionChanged += (_, _) => ApplyBezel();
            var pageButtons = new ComboBox { Width = 97, ToolTip = $"MFD {i + 1} page button placement" };
            foreach (var option in positions) pageButtons.Items.Add(option.Name);
            pageButtons.SelectionChanged += (_, _) =>
            {
                if (!refreshing && pageButtons.SelectedIndex >= 0)
                    coordinator.SetPageButtonPosition(index, positions[pageButtons.SelectedIndex].Position);
            };
            checks[i] = (show, top, style, pageButtons);
            row.Children.Add(show);
            row.Children.Add(top);
            row.Children.Add(new TextBlock { Text = "Opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(opacity);
            row.Children.Add(bezel);
            row.Children.Add(style);
            row.Children.Add(new TextBlock { Text = "Page buttons", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
            row.Children.Add(pageButtons);
            displays.Children.Add(row);
        }
        void RefreshChecks()
        {
            refreshing = true;
            toggleAll.Content = coordinator.FlightSetHidden ? "Restore Flight MFDs" :
                coordinator.AnyVisible ? "Hide All MFDs" : "Show All MFDs";
            toggleAll.ToolTip = coordinator.FlightSetHidden ? "Restore the displays selected for this seat." :
                "Hide every open MFD, or show all four when none are open.";
            for (int i = 0; i < checks.Length; i++)
            {
                checks[i].Show.IsChecked = coordinator.Settings[i].Enabled;
                checks[i].Show.IsEnabled = !coordinator.FlightSetHidden;
                checks[i].Top.IsChecked = coordinator.Settings[i].AlwaysOnTop;
                var bezel = coordinator.Settings[i];
                checks[i].Style.SelectedIndex = MfdBezel.Index(bezel.ShowBezel,bezel.BezelStyle);
                checks[i].PageButtons.SelectedIndex = Math.Max(0, Array.FindIndex(positions, option => option.Position == bezel.PageButtonPosition));
            }
            refreshing = false;
        }
        RefreshChecks();
        coordinator.Changed += RefreshChecks;
        setup.Closed += (_, _) =>
        {
            coordinator.Changed -= RefreshChecks;
            mfdSetup = null;
        };
        var onFoot=Section("ON-FOOT DISPLAY");
        var fps = new Button { Content = coordinator.FpsToggleLabel, HorizontalAlignment = HorizontalAlignment.Left };
        void RefreshFpsButton()=>fps.Content=coordinator.FpsToggleLabel;
        coordinator.FpsEnabledChanged+=RefreshFpsButton;
        setup.Closed+=(_,_)=>coordinator.FpsEnabledChanged-=RefreshFpsButton;
        fps.Click += (_, _) => coordinator.ToggleFpsMfd(this);
        onFoot.Children.Add(fps);
        var seats=Section("SEAT LAYOUTS");
        seats.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(currentMfdSeatName)
                ? "No named seat selected. New seats inherit the profile default."
                : $"Layout for {currentMfdSeatName}. New seats inherit the profile default.",
            TextWrapping = TextWrapping.Wrap
        });
        seats.Children.Add(seatControls);
        var saveDefault = new Button
        {
            Content = "Save Current Layout as New Seat Default",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            ToolTip = "New seats in this profile start with the current display layout. Saved seat layouts take priority."
        };
        var defaultStatus = new TextBlock { Foreground = Brushes.White, Margin = new Thickness(0, 5, 0, 0) };
        saveDefault.Click += (_, _) =>
        {
            coordinator.CaptureGeometry();
            profile.Data["MfdDefaultDisplays"] = JsonSerializer.SerializeToNode(coordinator.Settings);
            CaptureMfdSettings();
            FlushMfdLayout();
            defaultStatus.Text = mfdLayoutPending ? "Could not save the default layout." : "Default layout saved for new seats.";
        };
        seats.Children.Add(saveDefault);
        seats.Children.Add(defaultStatus);
        if (Environment.GetCommandLineArgs().Contains("--check"))
        {
            setup.ShowActivated = false;
            setup.WindowStartupLocation = WindowStartupLocation.Manual;
            setup.Left = -3000;
            setup.Top = 30;
        }
        else TrackWorkspaceWindow(MfdSetupPlacement, setup);
        setup.Navigate(page);
        setup.Show();
    }

    private FrameworkElement TopoRadarOptions(MfdCoordinator coordinator, Action finish)
    {
        var panel = MfdSetupWindow.Options("Topo Radar Options");
        var rateRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var rate = new ComboBox
        {
            Width = 78, ItemsSource = Enumerable.Range(MfdStreamRate.MinimumHz,
                MfdStreamRate.MaximumHz - MfdStreamRate.MinimumHz + 1),
            SelectedItem = MfdStreamRate.Clamp(coordinator.TopoRadarRate)
        };
        DockPanel.SetDock(rate, Dock.Right);
        rateRow.Children.Add(rate);
        rateRow.Children.Add(new Label
        {
            Content = "Stream rate (Hz)", Target = rate, Foreground = Brushes.White,
            Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(rateRow);
        panel.Children.Add(new TextBlock
        {
            Text = $"Topo Radar and Docking View share this rate for the active profile. Choose {MfdStreamRate.MinimumHz}–{MfdStreamRate.MaximumHz} Hz (default {MfdStreamRate.DefaultHz} Hz).",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16)
        });
        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, Value = coordinator.DockingShipTransparency, IsSnapToTickEnabled = true, TickFrequency = 1,
            Margin = new Thickness(0, 6, 0, 8)
        };
        var label = new Label { Target = slider, Foreground = Brushes.White, Padding = new Thickness(0) };
        void Preview()
        {
            int percent = (int)slider.Value;
            label.Content = $"Docking View ship transparency · {percent}%";
            if (panel.IsVisible) coordinator.PreviewDockingShipTransparency(percent);
        }
        slider.ValueChanged += (_, _) => Preview();
        panel.IsVisibleChanged += (_, _) =>
        {
            if (panel.IsVisible) Preview();
            else coordinator.PreviewDockingShipTransparency(coordinator.DockingShipTransparency);
        };
        Preview();
        panel.Children.Add(label);
        panel.Children.Add(slider);
        panel.Children.Add(new TextBlock
        {
            Text = "Increase transparency to see terrain and station geometry through your ship. Docking connector markers stay visible.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
        });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var reset = new Button { Content = "Reset to Default", Margin = new Thickness(0, 0, 8, 0) };
        reset.Click += (_, _) =>
        {
            rate.SelectedItem = MfdStreamRate.DefaultHz;
            slider.Value = GroundRadarView.DefaultShipTransparency;
        };
        var apply = new Button { Content = "Apply", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        bool ApplyOptions()
        {
            coordinator.TopoRadarRate = (int)rate.SelectedItem;
            coordinator.SetDockingShipTransparency((int)slider.Value);
            coordinator.MotionSettingsChanged();
            FlushMfdLayout();
            RefreshDashboard();
            return true;
        }
        apply.Click += (_, _) => { if (ApplyOptions()) finish(); };
        actions.Children.Add(reset);
        actions.Children.Add(apply);
        actions.Children.Add(MfdSetupWindow.Cancel(finish));
        panel.Children.Add(actions);
        return MfdSetupWindow.Scroll(panel, ApplyOptions);
    }
}
