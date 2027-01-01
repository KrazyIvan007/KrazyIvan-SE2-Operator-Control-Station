using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed record InputId(string Device, string Kind, string Value, int Angle = 0)
{
    public string Display => Kind switch
    {
        "AxisDirection" => $"Axis {Value} {(Angle < 0 ? "−" : "+")}",
        "Keyboard" => $"Windows VK {Value}",
        "Axis" => $"Axis {Value}",
        "Hat" => $"POV {Value} / {Angle / 100d:g}°",
        _ => $"Button {Value}"
    };
}

internal sealed record Point(string Key, string Label, double X, double Y, string Kind = "Button", InputId? Known = null, HatLayout Hat = HatLayout.Unspecified, bool Legacy = false);
internal sealed record OrbitTuning(bool Analog = false, bool AutoDiagonals = true,
    bool ReverseHorizontal = false, bool ReverseVertical = false, double Speed = 1, double Deadzone = .15);
internal sealed record View(string Device, string Name, string Photo, Point[] Points, string? Slot = null, string? Alias = null, bool ShowCustom = true, bool RequiresCustom = false);

internal static class Views
{
    private static Point P(string label, double x, double y, string kind = "Button", HatLayout hat = HatLayout.Unspecified, string? caption = null) =>
        new(label, caption ?? label, x / 250, y / 192, kind, Hat: hat);
    private static Point A(string device, string label, string axis, double x, double y) =>
        new(label, label, x / 250, y / 192, "Axis", new(device, "Axis", axis));

    private static Point Thrustmaster(string label,double x,double y,string kind = "Button",string? axis = null) =>
        new(label,label,(x-200)/800,y/630,kind,axis == null ? null : new("left","Axis",axis));

    public static readonly View[] All =
    [
        .. VkbModuleViews.All,
        .. SemViews.All,
        .. VirpilViews.All,
        .. VirpilCm2Views.All,
        .. VirpilThrottleViews.All,
        .. VirpilPanelViews.All,
        .. SolRViews.All,
        .. WheelAndPedalViews.All,
        .. ScgViews.All,
        .. StecsViews.All,
        .. HardwareSchematics.All,
        .. AzeronViews.All,
        new("TFRP","Pedals","TFRP",[
            new("Rudder","Rudder (sliding rails)",.48,.63,"Axis"),
            new("Left toe brake","Left toe brake",.39,.12,"Axis"),
            new("Right toe brake","Right toe brake",.79,.18,"Axis")
        ]),
        new("left", "Grip", "LeftFront", [
            P("A1 / upper hat",175,28,hat:HatLayout.MiniStick,caption:"A1 / upper ministick"), P("A2 / inner hat",161,42,hat:HatLayout.FourWayClick,caption:"Inner hat"), P("A3 / lower hat",178,48,hat:HatLayout.FourWayClick,caption:"Lower hat"),
            P("A4 / red button",160,61,caption:"A2 / red button"), P("Thumb control",132,70,hat:HatLayout.FourWayClick,caption:"C1 / thumb hat"), P("Pinky button",105,81),
            A("left","Stick X","X",124,108), A("left","Stick Y","Y",129,113), A("left","Grip twist","RZ",110,92)
        ]),
        new("left", "Base", "LeftAngle", [
            P("Base F2",99,132),P("Base F1",122,133),P("Base F3",143,134),
            P("Left encoder up",96,148),P("Left encoder down",96,157),
            P("Base throttle",122,155,"Axis"),P("Right encoder up",145,149),P("Right encoder down",145,158)
        ]),
        new("left", "Trigger side", "LeftSide", [
            P("Main trigger",86,65),P("Second trigger stage",92,68),P("Auxiliary trigger pull",72.5,71),
            P("Auxiliary trigger push",68.5,69),P("Thumb control",70,49,hat:HatLayout.FourWayClick,caption:"C1 / thumb hat"),P("Pinky button",155,90)
        ]),
        new("left", "Opposite side", "LeftRear", [
            P("A4 / red button",135,51,caption:"A2 / red button"),P("Grip underside",107,79),
            P("Base F2",150,124),P("Base F1",163,128),P("Base F3",174,133)
        ]),
        new("right", "Grip", "RightFront", [
            P("A1 / upper control",103,248-220,hat:HatLayout.FourWayClick,caption:"A1 / upper hat"), P("A2 / upper right hat",129,249-220,hat:HatLayout.FourWayClick,caption:"A4 / upper right hat"),
            P("A3 / center hat",115,258-220,hat:HatLayout.FourWayClick,caption:"A3 / center hat"), P("A4 / red button",99,262-220,caption:"A2 / red button"),
            P("Thumb control",108,292-220),P("Pinky button",141,327-220),
            A("right","Stick X","X",122,342-220),A("right","Stick Y","Y",126,348-220),A("right","Grip twist","RZ",120,318-220)
        ]),
        new("right", "Base", "RightAngle", [
            P("Base F2",86,121),P("Base F1",99,125),P("Base F3",112,130),
            P("Left encoder up",64,142),P("Left encoder down",60,147),
            P("Base throttle",77,145,"Axis"),P("Right encoder up",89,153),P("Right encoder down",90,158)
        ]),
        new("right", "Trigger side", "RightSide", [
            P("Main trigger",160,61),P("Second trigger stage",158,67),
            P("Auxiliary trigger pull",170,56),P("Pinky button",113,106)
        ]),
        new("right", "Opposite side", "RightRear", [
            P("Thumb control",136,70),P("Grip underside",143,86)
        ]),
        new("t16000m","Grip","T16000Front",[
            Thrustmaster("POV hat",601,32,"HatControl") with { Hat = HatLayout.EightWay },
            Thrustmaster("Grip button – left",550,43), Thrustmaster("Grip button – right",651,42),
            Thrustmaster("Grip button – lower",603,100),
            Thrustmaster("Stick X",584,397,"Axis","X"), Thrustmaster("Stick Y",603,416,"Axis","Y"),
            Thrustmaster("Grip twist",613,247,"Axis","RZ")
        ]),
        new("t16000m","Trigger side","T16000Trigger",[
            new("Trigger","Trigger",(401d-240)/800,158d/630),
        ]),
        new("t16000m","Base","T16000Front",[
            Thrustmaster("Left bank rear – outer",421,385),Thrustmaster("Left bank rear – middle",448,386),Thrustmaster("Left bank rear – inner",478,384),
            Thrustmaster("Left bank front – outer",415,408),Thrustmaster("Left bank front – middle",442,415),Thrustmaster("Left bank front – inner",473,419),
            Thrustmaster("Right bank rear – inner",720,383),Thrustmaster("Right bank rear – middle",749,385),Thrustmaster("Right bank rear – outer",777,386),
            Thrustmaster("Right bank front – inner",724,418),Thrustmaster("Right bank front – middle",753,414),Thrustmaster("Right bank front – outer",783,409),
            Thrustmaster("Throttle slider",597,516,"Axis","Slider1")
        ]),
    ];
}

internal sealed class ProfileLoadException(string path, Exception cause)
    : IOException(cause.Message, cause)
{
    internal string ProfilePath { get; } = path;
}

internal sealed partial class Profile
{
    public static string Root => Path.Combine(App.DataHome, "SpaceEngineers2", "VkbHosas");
    public static string Active => Path.Combine(Root, "bindings.json");
    public static string Library => Path.Combine(Root, "profiles");
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    private static readonly string[] AxisFunctions = ["Strafe","Forward","Lift","Pitch","Yaw","Roll","Steering"];
    private static readonly string[] ButtonFunctions = ["Dampeners","ToggleSpeedLimit","Lights","ParkingBrake","Power","GridPowerOn","GridPowerOff",..ShipControls.Labels.Keys,"ExitSeat","Boost","Target",
        "ThirdPersonZoomIn","ThirdPersonZoomOut"];
    public JsonObject Data { get; }
    private JsonObject Axes => (JsonObject)Data["Axes"]!;
    private JsonObject Devices => (JsonObject)Data["Devices"]!;
    private JsonArray Buttons => (JsonArray)Data["Buttons"]!;

    private Profile(JsonObject data) => Data = data;
    public string VehicleMode { get => (string?)Data["VehicleMode"] ?? "Auto"; set => Data["VehicleMode"] = value; }

    internal List<MfdBinding> ReadMfdBindings()
        => Data["MfdBindings"] is JsonArray bindings
            ? bindings.Deserialize<List<MfdBinding>>() ?? []
            : [];

    internal void SetMfdBinding(int display, string action, MfdBinding? binding, bool alternate = false)
    {
        var bindings = ReadMfdBindings();
        bindings.RemoveAll(item => item.Display == display && item.Action == action && item.Alternate == alternate);
        if (binding != null) bindings.Add(binding with { Alternate = alternate });
        Data["MfdBindings"] = JsonSerializer.SerializeToNode(bindings);
    }

    public static Profile Open(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("Expected a HOSAS profile object.");
        if (root["Axes"] is not JsonObject axis || root["Buttons"] is not JsonArray buttons || root["Devices"] is not JsonObject devices
            || devices["left"] is not JsonValue || devices["right"] is not JsonValue)
            throw new InvalidDataException("The profile must contain VKB devices, axes and buttons.");
        foreach (var item in axis)
            if (item.Value is not JsonObject binding || binding["Device"] is not JsonValue || binding["Axis"] is not JsonValue)
                throw new InvalidDataException($"Invalid axis binding for {item.Key}.");
        foreach (var item in buttons)
            if (item is not JsonObject binding || binding["Device"] is not JsonValue || binding["Action"] is not JsonValue)
                throw new InvalidDataException("A button binding is missing its action or device.");
        return new Profile(root);
    }

    internal string? CompatibilityNote =>
        Data["BoostSpaceBrake"] is JsonValue brake && brake.TryGetValue<bool>(out bool enabled) && enabled
            ? "This profile enables Space Brake (BoostSpaceBrake). SE2OCS removed Space Brake in v1.3.0, so it will not engage. Your Boost binding and other saved settings are still available."
            : null;

    internal static Profile OpenCompatible(string path, JsonObject? legacyHardware)
    {
        try
        {
            var profile = Open(path);
            profile.EnsureHardware(legacyHardware);
            _ = profile.VehicleMode;
            _ = profile.ReadMfdBindings();
            _ = profile.Tracking;
            _ = profile.TobiiDeadZone;
            foreach (var slot in Catalog.SlotsFor(profile))
                _ = profile.HardwareFor(slot);
            return profile;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or InvalidOperationException or FormatException)
        {
            throw new ProfileLoadException(path, ex);
        }
    }

    public static Profile OpenAtStartup(string activePath,string? lastBackup,JsonObject? legacyHardware)
    {
        if (File.Exists(activePath)) return OpenCompatible(activePath, legacyHardware);
        if (lastBackup != null && File.Exists(lastBackup))
        {
            var backup = OpenCompatible(lastBackup, legacyHardware);
            backup.Save(activePath);
            return backup;
        }
        var profile = Empty();
        profile.EnsureHardware(legacyHardware);
        return profile;
    }

    public static Profile Empty()
    {
        return new Profile(new JsonObject
        {
            ["VehicleMode"] = "Auto", ["LogControls"] = true,
            ["Devices"] = new JsonObject { ["left"] = "VKBsim Gladiator NXT OT  L SEM", ["right"] = "VKBsim Gladiator NXT R" },
            ["Axes"] = new JsonObject(), ["Buttons"] = new JsonArray()
        });
    }

    public static Profile Blank()
    {
        var profile = Empty();
        profile.SetDevice("left","");
        profile.SetDevice("right","");
        foreach (var slot in Catalog.Slots) profile.SetHardware(slot,slot.Type,"None","None","");
        return profile;
    }

    internal static Profile ForImport(Profile template)
    {
        var profile=Empty();
        profile.CopyHardwareFrom(template);
        profile.EnsureHardware(null);
        return profile;
    }

    internal void StageImport(string slot,ImportInput input)
    {
        Data["ImportedControls"] ??= new JsonObject();
        Data["ImportedControls"]![slot] ??= new JsonObject();
        Data["ImportedControls"]![slot]![Guid.NewGuid().ToString("N")]=JsonSerializer.SerializeToNode(input);
    }

    internal Point[] ImportedPoints(string slot) => Data["ImportedControls"]?[slot] is JsonObject controls
        ? controls.Select(item=> {
            var imported=item.Value!.Deserialize<ImportInput>()!;
            return new Point(item.Key,$"{imported.Label} · {imported.Key}",0,0,imported.Axis ? "Axis" : "Button");
        }).ToArray() : [];

    internal ImportInput? ImportedInput(View view,Point point) =>
        view.Name=="Imported inputs"
            ? Data["ImportedControls"]?[view.Slot ?? view.Device]?[point.Key]?.Deserialize<ImportInput>() : null;

    internal bool ConfirmImportedInput(View view,Point point,InputId input,bool reverse)
    {
        var imported=ImportedInput(view,point);
        if(imported==null || imported.Assignments.Length==0) return true;
        var previous=Input(view,point);
        if (imported.Axis != (input.Kind=="Axis") ||
            imported.Assignments.Any(a=>EditorAssignments(input,a.Press)
                .Any(existing=>!imported.Assignments.Any(i=>i.Target==GameActions.Stored(existing) && i.Press==a.Press)))) return false;
        // A full axis action can only belong to one physical axis. Don't silently
        // steal another control's assignment while matching the diagram.
        if (imported.Axis && imported.Assignments.Any(a=>Axes[a.Target]!=null &&
            !Matches(Axes[a.Target],input) && (previous==null || !Matches(Axes[a.Target],previous)))) return false;
        foreach(var assignment in imported.Assignments)
        {
            if(previous!=null && previous!=input && Assignments(previous,assignment.Press).Contains(assignment.Target))
                Assign(previous,assignment.Target,"Unassigned",assignment.Press);
            Assign(input,null,assignment.Target,assignment.Press);
            if(input.Kind=="Axis") Tune(assignment.Target,reverse,.06,1);
        }
        Data["ConfirmedImports"] ??= new JsonObject();
        Data["ConfirmedImports"]![HatKey(view,point)]=true;
        return true;
    }

    public HeadDeadZone TobiiDeadZone
    {
        get => Data["TobiiSetup"]?["DeadZone"]?.Deserialize<HeadDeadZone>() ?? new();
        set
        {
            Data["TobiiSetup"] ??= new JsonObject();
            Data["TobiiSetup"]!["DeadZone"]=JsonSerializer.SerializeToNode(value);
        }
    }

    public string TobiiSource
    {
        get => (string?)Data["TobiiSetup"]?["Source"] ?? "Direct";
        set
        {
            Data["TobiiSetup"] ??= new JsonObject();
            Data["TobiiSetup"]!["Source"]=value;
        }
    }

    public string TrackerModel
    {
        get => (string?)Data["TobiiSetup"]?["TrackerModel"] ?? "Tobii5";
        set
        {
            Data["TobiiSetup"] ??= new JsonObject();
            Data["TobiiSetup"]!["TrackerModel"]=value;
        }
    }

    public int TobiiPort
    {
        get => (int?)Data["TobiiSetup"]?["Port"] is >= 1 and <= 65535 and var port ? port : 4242;
        set
        {
            Data["TobiiSetup"] ??= new JsonObject();
            Data["TobiiSetup"]!["Port"] = value;
        }
    }

    public void EnsureHardware(JsonObject? legacy)
    {
        if (Data["Hardware"] is JsonObject) return;
        var setup = new JsonObject();
        foreach (var slot in Catalog.Slots)
        {
            var previous = legacy?[slot.Id];
            var model = (string?)previous?["Model"] ?? (slot.DefaultModel.Length > 0 ? slot.DefaultModel : "None");
            var brand = Catalog.Models.FirstOrDefault(item => item.Name == model)?.Brand ?? "None";
            setup[slot.Id] = new JsonObject
            {
                ["Type"] = (string?)previous?["Type"] ?? slot.Type, ["Brand"] = brand, ["Model"] = model
            };
        }
        Data["Hardware"] = setup;
    }

    public (bool Enabled,bool Ship,bool Vehicle,bool OnFoot) Tracking =>
        ((bool?)Data["TobiiSetup"]?["Enabled"] ?? false,(bool?)Data["TobiiSetup"]?["Ship"] ?? true,
            (bool?)Data["TobiiSetup"]?["Vehicle"] ?? true,(bool?)Data["TobiiSetup"]?["OnFoot"] ?? false);

    public void SetTracking(bool enabled,bool ship,bool vehicle,bool onFoot)
    {
        if (Tracking.Enabled != enabled) Data.Remove("TrackingShortcutEnabled");
        Data["TobiiSetup"] ??= new JsonObject();
        var tracking=Data["TobiiSetup"]!;
        tracking["Enabled"]=enabled; tracking["Ship"]=ship; tracking["Vehicle"]=vehicle; tracking["OnFoot"]=onFoot;
    }

    public (string Type,string Model) HardwareFor(Slot slot)
        => ((string?)Data["Hardware"]?[slot.Id]?["Type"] ?? slot.Type,
            (string?)Data["Hardware"]?[slot.Id]?["Model"] ?? slot.DefaultModel);

    public void SetHardware(Slot slot,string type,string brand,string model,string selector)
    {
        EnsureHardware(null);
        Data["Hardware"]![slot.Id] = new JsonObject { ["Type"] = type, ["Brand"] = brand, ["Model"] = model };
        if (string.IsNullOrWhiteSpace(selector) && slot.Id is not ("left" or "right"))
            Devices.Remove(slot.Id);
        else if (!string.IsNullOrWhiteSpace(selector))
            SetDevice(slot.Id,selector);
    }

    internal string? MatchControllers(IReadOnlyDictionary<string, Guid> identified)
    {
        var slots = Catalog.SlotsFor(this).ToDictionary(slot => slot.Id, slot => slot.Label, StringComparer.Ordinal);
        if (identified.Any(pair => !slots.ContainsKey(pair.Key) || pair.Value == Guid.Empty))
            return "A matched controller or hardware slot is unavailable.";

        var proposed = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (string slot in slots.Keys)
        {
            if (identified.TryGetValue(slot, out var current) || Guid.TryParse(DeviceSelector(slot), out current))
                proposed[slot] = current;
        }
        foreach (var shared in proposed.GroupBy(pair => pair.Value))
        {
            var aliases = shared.Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
            if (aliases.Count <= 1 || !aliases.Any(identified.ContainsKey) || aliases.SetEquals(["left", "sem"]))
                continue;
            return "Identify separate devices for " + string.Join(", ", aliases.Select(slot => slots[slot])) + ".";
        }

        foreach (var (slot, id) in identified)
        {
            if (slot == "sem" && DeviceSelector("sem") == null && proposed.GetValueOrDefault("left") == id)
                continue;
            SetDevice(slot, id.ToString("D"));
        }
        return null;
    }

    internal void RemoveExtraPanel(Slot slot)
    {
        if (!Catalog.IsExtraPanel(slot) || Data["Hardware"] is not JsonObject hardware || !hardware.Remove(slot.Id))
            return;

        // An added panel number can be reused. Remove only this slot's mappings, even
        // if another slot shares the same Windows controller or has a similar name.
        string id = slot.Id;
        Devices.Remove(id);
        foreach (string field in new[] { "CustomDevices", "ImportedControls" })
            (Data[field] as JsonObject)?.Remove(id);
        foreach (string field in new[] { "VisualControls", "UnlearnedControls", "CustomCallouts", "HatCallouts",
            "CustomAnalogHats", "HatOrbits", "HatOrbitTuning", "AxisDefaults", "ConfirmedImports" })
        {
            if (Data[field] is not JsonObject controls) continue;
            foreach (var key in controls.Select(pair => pair.Key).Where(key => key.StartsWith(id + ":", StringComparison.Ordinal)).ToArray())
                controls.Remove(key);
        }

        bool UsesPanel(JsonNode? item) => item is JsonObject row && (string?)row["Device"] == id;
        foreach (var axis in Axes.Where(pair => UsesPanel(pair.Value)).Select(pair => pair.Key).ToArray())
            Axes.Remove(axis);
        void RemoveRows(string field, Func<JsonNode?, bool> usesPanel)
        {
            if (Data[field] is not JsonArray rows) return;
            for (int i = rows.Count - 1; i >= 0; --i)
                if (usesPanel(rows[i])) rows.RemoveAt(i);
        }
        RemoveRows("Buttons", UsesPanel);
        RemoveRows("HardwareShortcuts", row => UsesPanel(row?["Input"]));
        // Never turn a chord into a simpler shortcut that could fire unintentionally.
        RemoveRows("MfdBindings", row => row?["Buttons"] is JsonArray inputs && inputs.Any(UsesPanel));
    }

    internal void CopyHardwareFrom(Profile source)
    {
        if (source.Data["Hardware"] is JsonObject hardware)
        {
            // Hardware Setup saves the open profile and its disk copies separately.
            // Apply the same removals without copying unrelated unsaved binding edits.
            foreach (var slot in Catalog.SlotsFor(this))
                if (Catalog.IsExtraPanel(slot) && !hardware.ContainsKey(slot.Id)) RemoveExtraPanel(slot);
            Data["Hardware"] = hardware.DeepClone();
        }
        Data["Devices"] = source.Devices.DeepClone();
        if (source.Data["CustomDevices"] is JsonObject layouts) Data["CustomDevices"] = layouts.DeepClone();
        else Data.Remove("CustomDevices");
    }

    public string? DeviceSelector(string alias) => (string?)Devices[alias];
    public void SetDevice(string alias, string selector) => Devices[alias] = selector;
    public IEnumerable<string> Aliases => Devices.Select(item => item.Key);
    public static string[] Functions(InputId? input, string kind)
    {
        string[] native = (input?.Kind ?? kind) switch
    {
        "Keyboard" => ["Unassigned","TobiiRecenter","TobiiToggle", .. ButtonFunctions, "MoveForward", "MoveBack", "StrafeLeft", "StrafeRight",
            "LiftUp", "LiftDown", "PitchUp", "PitchDown", "YawLeft", "YawRight", "RollLeft", "RollRight", "SteerLeft", "SteerRight"],
        "Axis" => ["Unassigned", .. AxisFunctions],
        "Any" => ["Unassigned","TobiiRecenter","TobiiToggle", .. ButtonFunctions, .. AxisFunctions],
            _ => ["Unassigned","TobiiRecenter","TobiiToggle", .. ButtonFunctions]
        };
        var display=DisplayShortcut.Digital(input) ? DisplayShortcut.All
            .Where(a=>a.Action!="OrbitDockingHat" || input!.Kind=="Hat").Select(a=>a.Label) : [];
        return [..native.Select(GameActions.Display), ..display, ..GameActions.Choices((input?.Kind ?? kind)=="Axis")];
    }

    public InputId? Input(View view, Point point)
    {
        var key = (view.Slot ?? view.Device) + ":" + point.Key;
        if ((bool?)Data["UnlearnedControls"]?[key] == true) return null;
        if (Data["VisualControls"]?[key] is JsonObject learned)
            return learned.Deserialize<InputId>();
        var known = point.Known ?? Views.All.Where(candidate => candidate.Device == view.Device).SelectMany(candidate => candidate.Points)
            .FirstOrDefault(candidate => candidate.Key == point.Key && candidate.Known != null)?.Known;
        return known == null || (view.Device == "sem" && view.Alias is not (null or "left"))
            ? null : known with { Device = view.Alias ?? known.Device };
    }

    public bool IsHat(View view,Point point)
        => HatSlots.IsHat(point) || (bool?)Data["HatCallouts"]?[(view.Slot ?? view.Device) + ":" + point.Key] == true;

    private static string HatKey(View view,Point hat) => (view.Slot ?? view.Device)+":"+hat.Key;

    public bool IsHatOrbit(View view,Point hat) => Data["HatOrbits"]?[HatKey(view,hat)] != null;

    internal bool CustomHat(View view,Point hat) => !IsHatOrbit(view,hat) &&
        ((bool?)Data["CustomAnalogHats"]?[HatKey(view,hat)] ?? hat.Hat==HatLayout.AnalogClick);

    internal void SetHatMode(View view,Point hat,bool custom,bool orbit)
    {
        if (orbit && Data["HatOrbitTuning"]?[HatKey(view,hat)]==null &&
            (hat.Hat==HatLayout.AnalogClick || CustomHat(view,hat) &&
                (Input(view,HatAxis(view,hat,"horizontal"))!=null || Input(view,HatAxis(view,hat,"vertical"))!=null)))
            SaveOrbitTuning(view,hat,new OrbitTuning(Analog:true));
        Data["CustomAnalogHats"] ??= new JsonObject();
        Data["CustomAnalogHats"]![HatKey(view,hat)]=custom;
        SetHatOrbit(view,hat,orbit);
    }

    // Both editors share the learned pair. Respect the older analog-X/Y locations
    // and an explicit Forget, even if both sets of callouts exist in a profile.
    internal Point HatAxis(View view,Point hat,string channel)
    {
        var camera=OrbitAxis(hat,channel);
        var legacy=HatSlots.Part(hat,channel=="horizontal" ? "analog-X" : "analog-Y","Axis");
        var key=HatKey(view,camera);
        return Data["VisualControls"]?[key]!=null || Data["UnlearnedControls"]?[key]!=null ? camera : legacy;
    }

    public OrbitTuning ReadOrbitTuning(View view, Point hat) =>
        Data["HatOrbitTuning"]?[HatKey(view,hat)]?.Deserialize<OrbitTuning>() ?? new();

    public void SaveOrbitTuning(View view, Point hat, OrbitTuning tuning)
    {
        Data["HatOrbitTuning"] ??= new JsonObject();
        Data["HatOrbitTuning"]![HatKey(view,hat)] = JsonSerializer.SerializeToNode(tuning);
        RefreshHatOrbit(view,hat);
    }

    public static Point OrbitAxis(Point hat, string channel) => HatSlots.Part(hat, "orbit-" + channel, "Axis");

    public void SetHatOrbit(View view,Point hat,bool enabled)
    {
        Data["HatOrbits"] ??= new JsonObject();
        var orbits=(JsonObject)Data["HatOrbits"]!;
        var key=HatKey(view,hat);
        if (!enabled) { orbits.Remove(key); return; }
        var directions=new JsonArray();
        foreach (var (direction,_,angle) in HatSlots.DirectionsFor(hat))
        {
            var input=HatDirection(view,hat,HatSlots.Part(hat,direction,"Direction"),angle);
            if (input==null || input.Kind is not ("Hat" or "Button" or "AxisDirection")) continue;
            var entry=new JsonObject { ["Device"]=input.Device,["Action"]="WholeHatOrbit" };
            if (input.Kind=="Hat") { entry["Hat"]=int.Parse(input.Value); entry["Angle"]=input.Angle; }
            else if (input.Kind=="Button") entry["Button"]=int.Parse(input.Value);
            else { entry["Axis"]=input.Value; entry["Direction"]=input.Angle; }
            directions.Add(new JsonObject { ["Angle"]=angle/100d,["Input"]=entry });
        }
        var tuning = ReadOrbitTuning(view,hat);
        var binding = JsonSerializer.SerializeToNode(tuning)!.AsObject();
        binding["Directions"] = directions;
        binding["Horizontal"] = Axis("horizontal");
        binding["Vertical"] = Axis("vertical");
        orbits[key] = binding;

        JsonObject? Axis(string channel) => Input(view,HatAxis(view,hat,channel)) is { Kind: "Axis" } input
            ? new JsonObject { ["Device"] = input.Device, ["Axis"] = input.Value, ["Deadzone"] = 0 }
            : null;
    }

    public void RefreshHatOrbit(View view,Point hat)
    {
        if (IsHatOrbit(view,hat)) SetHatOrbit(view,hat,true);
    }

    public void MarkHat(View view,Point point)
    {
        Data["HatCallouts"] ??= new JsonObject();
        Data["HatCallouts"]![(view.Slot ?? view.Device) + ":" + point.Key] = true;
    }

    public InputId? HatDirection(View view, Point hat, Point slot, int angle)
    {
        if (Input(view,slot) is { } learned) return learned;
        if ((bool?)Data["UnlearnedControls"]?[(view.Slot ?? view.Device) + ":" + slot.Key] == true) return null;
        if (angle < 0) return null;
        if (Input(view,hat) is {Kind:"Hat"} old) return old with {Angle=angle};
        foreach (var (key,_,_) in HatSlots.Directions)
            if (Input(view,HatSlots.Part(hat,key,"Direction")) is {Kind:"Hat"} direction)
                return direction with {Angle=angle};
        return null;
    }

    public void Learn(View view, Point point, InputId input)
    {
        if (Data["UnlearnedControls"] is JsonObject cleared) cleared.Remove((view.Slot ?? view.Device) + ":" + point.Key);
        Data["VisualControls"] ??= new JsonObject();
        Data["VisualControls"]![(view.Slot ?? view.Device) + ":" + point.Key] = JsonSerializer.SerializeToNode(input);
        MatchDetectedInput(view,input);
    }

    public void Forget(View view,Point point)
    {
        var key=(view.Slot ?? view.Device)+":"+point.Key;
        if (Data["VisualControls"] is JsonObject captured) captured.Remove(key);
        Data["UnlearnedControls"] ??= new JsonObject();
        Data["UnlearnedControls"]![key]=true;
    }

    public Point[] Points(View view)
    {
        var points = view.Points.Where(point => !point.Legacy || Input(view,point) != null);
        if (!view.ShowCustom || Data["CustomCallouts"]?[(view.Slot ?? view.Device) + ":" + view.Photo] is not JsonArray custom)
            return points.ToArray();
        return [.. points, .. custom.Select(node => node!.Deserialize<Point>()!)];
    }

    public Point Add(View view, string label, double x, double y)
    {
        var point = new Point(Guid.NewGuid().ToString("N"), label, x, y, "Any");
        Data["CustomCallouts"] ??= new JsonObject();
        Data["CustomCallouts"]![(view.Slot ?? view.Device) + ":" + view.Photo] ??= new JsonArray();
        ((JsonArray)Data["CustomCallouts"]![(view.Slot ?? view.Device) + ":" + view.Photo]!).Add(JsonSerializer.SerializeToNode(point));
        return point;
    }

    private bool IsDevice(JsonNode? binding, InputId input)
    {
        var alias = (string?)binding?["Device"];
        return alias != null && SameDevice(alias, input.Device);
    }

    private bool SameDevice(string first, string second) => first == second ||
        DeviceSelector(first) is { Length: > 0 } selector &&
        string.Equals(selector, DeviceSelector(second), StringComparison.OrdinalIgnoreCase);

    internal bool SameControl(InputId first, InputId second) =>
        first.Kind == second.Kind && first.Value == second.Value && first.Angle == second.Angle &&
        (first.Kind == "Keyboard" || SameDevice(first.Device, second.Device));

    private bool Matches(JsonNode? binding, InputId input) => IsDevice(binding, input) && input.Kind switch
    {
        "Axis" => (string?)binding?["Axis"] == input.Value,
        "AxisDirection" => (string?)binding?["Axis"] == input.Value && (int?)binding?["Direction"] == input.Angle,
        "Hat" => (int?)binding?["Hat"] == int.Parse(input.Value) && ((int?)binding?["Angle"] ?? 0) == input.Angle,
        _ => (int?)binding?["Button"] == int.Parse(input.Value)
    };

    private static bool IsPress(JsonNode? binding,string press)
        => string.Equals((string?)binding?["Press"] ?? "Single",press,StringComparison.OrdinalIgnoreCase);

    internal bool HasShipHold(InputId? input) => input is { Kind: "Button" or "Keyboard" or "Hat" } &&
        Assignments(input, ButtonGesture.ShipHold).Contains("Boost",StringComparer.OrdinalIgnoreCase);

    internal bool HasBoostPress(InputId input) =>
        new[] { "Single", "Double", "Long" }.Any(p => Assignments(input,p).Contains("Boost",StringComparer.OrdinalIgnoreCase));

    public string[] Assignments(InputId? input,string press="Single")
    {
        if (input == null) return [];
        if (input.Kind == "Keyboard")
            return (Data["KeyboardBindings"] as JsonArray ?? new JsonArray())
                .Where(item => (int?)item?["VirtualKey"] == int.Parse(input.Value) && IsPress(item,press))
                .Select(item => (string)item!["Action"]!).ToArray();
        return input.Kind == "Axis"
            ? Axes.Where(item => Matches(item.Value, input)).Select(item => item.Key).ToArray()
            : Buttons.Where(item => Matches(item, input) && IsPress(item,press)).Select(item => (string)item!["Action"]!).ToArray();
    }

    public void Assign(InputId input, string? previous, string next,string press="Single")
    {
        if (input.Kind == "Keyboard")
        {
            Data["KeyboardBindings"] ??= new JsonArray();
            var keys = (JsonArray)Data["KeyboardBindings"]!;
            var vk = int.Parse(input.Value);
            for (var i = keys.Count - 1; i >= 0; i--)
                if ((int?)keys[i]?["VirtualKey"] == vk && IsPress(keys[i],press)) keys.RemoveAt(i);
            if (next != "Unassigned") keys.Add(new JsonObject { ["VirtualKey"] = vk, ["Action"] = next, ["Press"] = press });
            return;
        }
        if (input.Kind == "Axis")
        {
            var properties = next == "Unassigned" ? null : Axes[next]?.DeepClone() as JsonObject;
            if (previous != null && Matches(Axes[previous], input)) Axes.Remove(previous);
            if (next == "Unassigned") return;
            properties ??= new JsonObject { ["Min"] = 0, ["Center"] = 32768, ["Max"] = 65535, ["Invert"] = AxisReverse(input,null), ["Deadzone"] = .06, ["Exponent"] = 1d };
            properties["Device"] = input.Device;
            properties["Axis"] = input.Value;
            Axes[next] = properties;
            return;
        }
        for (var i = Buttons.Count - 1; i >= 0; i--)
            if (Matches(Buttons[i], input) && IsPress(Buttons[i],press) && (previous == null || (string?)Buttons[i]?["Action"] == previous))
                Buttons.RemoveAt(i);
        if (next == "Unassigned") return;
        var item = new JsonObject { ["Device"] = input.Device, ["Action"] = next, ["Press"] = press };
        if (input.Kind == "Hat") { item["Hat"] = int.Parse(input.Value); item["Angle"] = input.Angle; }
        else if (input.Kind == "AxisDirection") { item["Axis"] = input.Value; item["Direction"] = input.Angle; }
        else item["Button"] = int.Parse(input.Value);
        Buttons.Add(item);
    }

    public bool AxisReverse(InputId input,string? function) => function != null
        ? (bool?)Axes[function]?["Invert"] ?? false
        : (bool?)Data["AxisDefaults"]?[input.Device + ":" + input.Value] ?? false;

    public void SetAxisReverse(InputId input,string? function,bool reverse)
    {
        if (function != null && Axes[function] is JsonObject binding)
        {
            binding["Invert"] = reverse;
            return;
        }
        Data["AxisDefaults"] ??= new JsonObject();
        Data["AxisDefaults"]![input.Device + ":" + input.Value] = reverse;
    }

    public (bool Invert, double Deadzone, double Curve) Tuning(string function) =>
        ((bool?)Axes[function]?["Invert"] ?? false, ReadAxisNumber(Axes[function]?["Deadzone"],.06),
            ReadAxisNumber(Axes[function]?["Exponent"],1));

    private static double ReadAxisNumber(JsonNode? node,double fallback)
    {
        if (node is not JsonValue value) return fallback;
        if (value.TryGetValue<double>(out var number)) return double.IsFinite(number) ? number : fallback;
        return value.TryGetValue<int>(out var integer) ? integer : fallback;
    }

    public void Tune(string function, bool invert, double deadzone, double curve)
    {
        if (Axes[function] is not JsonObject binding) return;
        binding["Invert"] = invert; binding["Deadzone"] = deadzone; binding["Exponent"] = curve;
    }

    internal static void SaveField(string activePath, string? namedPath, string key, JsonNode value)
    {
        void Patch(string path)
        {
            var saved = File.Exists(path) ? Open(path) : Empty();
            saved.Data[key] = value.DeepClone();
            saved.Save(path);
        }
        Patch(activePath);
        if (namedPath != null && !string.Equals(namedPath,activePath,StringComparison.OrdinalIgnoreCase)
            && File.Exists(namedPath)) Patch(namedPath);
    }

    internal Profile CopyForSaveAs()
    {
        var copy = new Profile(Data.DeepClone().AsObject());
        copy.CaptureTrackingShortcut();
        copy.Data["MfdRadarProfileId"] = Guid.NewGuid().ToString("N");
        return copy;
    }

    private void CaptureTrackingShortcut()
    {
        if (Data["MfdRadarProfileId"] is JsonValue key && key.TryGetValue<string>(out var id) &&
            TrackingShortcut.Read(id,Tracking.Enabled) is bool tracking)
            Data["TrackingShortcutEnabled"] = tracking;
    }

    public void Save(string path,bool overwrite = true)
    {
        CaptureTrackingShortcut();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, Data.ToJsonString(Format));
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

















