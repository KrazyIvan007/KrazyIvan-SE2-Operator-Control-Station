using System.Text.Json;
using SharpDX.DirectInput;

namespace SE2VkbHosas;

internal sealed record AxisBinding(string Device, string Axis, bool Invert = false,
    float Deadzone = .06f, float Exponent = 1f, int Min = 0, int Center = 32768, int Max = 65535)
{
    public float Read(JoystickState? state)
    {
        if (state == null || Min >= Center || Center >= Max)
            return 0;
        var raw = Axis.ToUpperInvariant() switch
        {
            "X" => state.X,
            "Y" => state.Y,
            "Z" => state.Z,
            "RX" => state.RotationX,
            "RY" => state.RotationY,
            "RZ" => state.RotationZ,
            "SLIDER1" => state.Sliders[0],
            "SLIDER2" => state.Sliders[1],
            _ => Center
        };
        var distance = raw - (float)Center;
        var magnitude = Math.Clamp(Math.Abs(distance) / (distance < 0 ? Center - (float)Min : Max - (float)Center), 0, 1);
        var deadzone = Math.Clamp(Deadzone, 0, .95f);
        var shaped = MathF.Pow(Math.Max(0, magnitude - deadzone) / (1 - deadzone), Math.Clamp(Exponent, .2f, 5f));
        return MathF.CopySign(shaped, distance) * (Invert ? -1 : 1);
    }
}

internal sealed record ButtonBinding(string Device, string Action, int Button = 0, int Hat = 0, int Angle = 0, string? Axis = null, int Direction = 0, string Press = "Single")
{
    public bool Read(VkbDevices.Device device)
    {
        if (Button > 0)
            return device.Pressed(Button);
        if (Axis != null && Direction is -1 or 1)
            return device.AxisPressed(Axis,Direction);
        var povs = device.State?.PointOfViewControllers;
        return povs != null && Hat > 0 && Hat <= povs.Length && povs[Hat - 1] == Angle;
    }
}

internal sealed record OrbitDirection(double Angle,ButtonBinding Input);
internal sealed record HatOrbitBinding(OrbitDirection[] Directions, bool AutoDiagonals = true,
    bool Analog = false, AxisBinding? Horizontal = null, AxisBinding? Vertical = null,
    bool ReverseHorizontal = false, bool ReverseVertical = false, float Speed = 1, float Deadzone = .15f)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public OrbitDirection[] ResolvedDirections { get; } =
        Analog ? [] : AutoDiagonals ? AddPovDiagonals(Directions) : Directions;

    private static OrbitDirection[] AddPovDiagonals(OrbitDirection[] directions)
    {
        var resolved = directions.ToList();
        foreach (var from in directions.Where(direction => direction.Input.Hat > 0))
        {
            var input = from.Input;
            int nextAngle = (input.Angle + 9000) % 36000;
            var to = directions.FirstOrDefault(candidate => candidate.Input.Device == input.Device &&
                candidate.Input.Hat == input.Hat && candidate.Input.Angle == nextAngle);
            if (to == null) continue;
            int diagonal = (input.Angle + 4500) % 36000;
            if (resolved.Any(candidate => candidate.Input.Device == input.Device &&
                candidate.Input.Hat == input.Hat && candidate.Input.Angle == diagonal)) continue;
            // Average along the shortest arc so the north-west diagonal wraps correctly at zero.
            double difference = (to.Angle - from.Angle + 540) % 360 - 180;
            if (Math.Abs(difference) != 90) continue;
            resolved.Add(new OrbitDirection((from.Angle + difference / 2 + 360) % 360, input with { Angle = diagonal }));
        }
        return resolved.ToArray();
    }
}

internal sealed record KeyboardBinding(int VirtualKey, string Action, string Press = "Single");

internal sealed record TrackerSettings(int Port = 4242, bool Enabled = false, bool Ship = true,
    bool Vehicle = true, bool OnFoot = false, string Source = "Direct", HeadDeadZone? DeadZone = null);

internal sealed class HosasSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public string VehicleMode { get; init; } = "Auto";
    public bool LogControls { get; init; } = true;
    public bool EnableBoostThrusters { get; init; }
    public TrackerSettings TobiiSetup { get; init; } = new();
    public string? MfdRadarProfileId { get; init; }
    public bool? TrackingShortcutEnabled { get; init; }
    public Dictionary<string, string> Devices { get; init; } = new()
    {
        ["left"] = "VKBsim Gladiator NXT OT  L SEM",
        ["right"] = "VKBsim Gladiator NXT R"
    };
    public Dictionary<string, AxisBinding> Axes { get; init; } = new()
    {
        ["Strafe"] = new("left", "X", true),
        ["Forward"] = new("left", "Y"),
        ["Lift"] = new("left", "RZ"),
        ["Pitch"] = new("right", "Y"),
        ["Yaw"] = new("right", "X"),
        ["Roll"] = new("right", "RZ"),
        ["Steering"] = new("right", "X", true)
    };
    public ButtonBinding[] Buttons { get; init; } = [];
    public Dictionary<string,HatOrbitBinding> HatOrbits { get; init; } = new();
    public KeyboardBinding[] KeyboardBindings { get; init; } = [];
    internal PressCatalog Gestures { get; private set; } = new();
    internal Dictionary<string,CustomAction> CustomActions { get; private set; } = new();

    public static HosasSettings Load(string path)
    {
        if (File.Exists(path))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var loaded = document.RootElement.Deserialize<HosasSettings>(Json)
                ?? throw new InvalidDataException("HOSAS settings must be a JSON object.");
            loaded.Gestures = PressCatalog.Read(document.RootElement);
            loaded.CustomActions = CustomAction.Read(document.RootElement);
            return loaded;
        }
        var settings = new HosasSettings();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Json));
        return settings;
    }

    public float ReadAxis(string name, IEnumerable<VkbDevices.Device> devices)
    {
        if (!Axes.TryGetValue(name, out var binding))
        {
            if (name != "Steering")
                return 0;
            binding = new("right", "X", true);
        }
        if (Gestures.IsOrbitAxis(binding.Device,binding.Axis)) return 0;
        return binding.Read(FindDevice(binding.Device, devices)?.State);
    }

    public VkbDevices.Device? FindDevice(string alias, IEnumerable<VkbDevices.Device> devices)
    {
        if (!Devices.TryGetValue(alias, out var selector))
            return null;
        var matches = devices.Where(device => Guid.TryParse(selector, out var id)
            ? device.Info.InstanceGuid == id
            : ProductName(device.Info.ProductName).Equals(ProductName(selector), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string ProductName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.StartsWith("VKBsim ", StringComparison.OrdinalIgnoreCase) ? trimmed[7..] : trimmed;
    }
}







