using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed record MfdButton(string Device, int Number,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? PovAngle = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Axis = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    int Direction = 0)
{
    internal const int AnyPovDirection = -1;

    internal bool IsDown(VkbDevices.Device device)
    {
        if (Axis!=null) return device.AxisPressed(Axis,Direction);
        if (PovAngle is not { } angle) return device.Pressed(Number);
        int direction = ReadPov(device);
        return direction >= 0 && (angle == AnyPovDirection || direction == angle);
    }

    internal int ReadPov(VkbDevices.Device device)
    {
        var hats = device.State?.PointOfViewControllers;
        return hats != null && Number > 0 && Number <= hats.Length && hats[Number - 1] is >= 0 and < 36000
            ? hats[Number - 1] : -1;
    }

    internal InputId Input => Axis!=null ? new(Device,"AxisDirection",Axis,Direction) : new(Device, PovAngle.HasValue ? "Hat" : "Button",
        Number.ToString(CultureInfo.InvariantCulture), PovAngle ?? 0);

    internal string ControlName => Axis!=null ? Input.Display : PovAngle is not { } angle ? $"Button {Number}" :
        $"Hat {Number} · {angle switch { AnyPovDirection => "Whole hat", 0 => "Up", 9000 => "Right", 18000 => "Down", 27000 => "Left", _ => $"{angle / 100d:0.##}°" }}";
}

internal sealed record MfdBinding(int Display, string Action, int[] Keys, MfdButton[] Buttons)
{
    public string Press { get; init; } = "Single";
    internal string GestureId => PressCatalog.Chord(Keys, Buttons.Select(b =>
        b.Axis!=null ? PressCatalog.AxisId(b.Device,b.Axis,b.Direction) : PressCatalog.Control(b.Device,b.Number,b.PovAngle)));
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Alternate { get; init; }
    internal const int Shared = -1;
    internal const string ToggleFlight = "ToggleFlightMfds";
    internal const string ToggleFps = "ToggleFpsRadar";
    internal const string CancelFlight = "CancelAutopilot";
    internal const string StopFlight = "StopAutopilot";
    internal static bool IsShared(string action) => action is ToggleFlight or ToggleFps or CancelFlight or StopFlight;
    internal static string SetupPage(string action) => action switch
    {
        ToggleFlight or ToggleFps or "ShowHide" or "AlwaysOnTop" or "NextPage" or "PreviousPage" or
            "NextCockpitPage" or "PreviousCockpitPage" => MfdSetupWindow.Home,
        CancelFlight or StopFlight => "Autopilot",
        "ZoomIn" or "ZoomOut" or "CycleTargetReadout" or "NarrowTargetScan" or "WidenTargetScan" => "Radar",
        "ToggleLandingThrustLimit" => "Landing Assist",
        "ToggleTopoDocking" or "ResetDockingCamera" => "Ground Radar",
        _ when action.StartsWith("OrbitDocking", StringComparison.Ordinal) => "Ground Radar",
        _ => MfdSetupWindow.Bindings
    };
    internal bool ValidTarget => IsShared(Action) ? Display == Shared : Display is >= 0 and < 4;
    internal static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];
    internal static readonly (string Id, string Label)[] Actions =
    [
        (ToggleFlight, "Toggle Flight MFDs"), (ToggleFps, "Toggle FPS Radar"),
        (CancelFlight, "Take Control"), (StopFlight, "Cancel Autopilot"),
        ("ShowHide", "Show / hide"), ("NextPage", "Next page"), ("PreviousPage", "Previous page"),
        ("NextCockpitPage", "Next Cockpit Page"), ("PreviousCockpitPage", "Previous Cockpit Page"),
        ("AlwaysOnTop", "Toggle always on top"), ("ZoomIn", "Radar zoom in"), ("ZoomOut", "Radar zoom out"),
        ("CycleTargetReadout", "Cycle Target Readout"), ("NarrowTargetScan", "Narrow Target Scan"),
        ("WidenTargetScan", "Widen Target Scan"),
        ("ToggleLandingThrustLimit", "Toggle Landing Thrust Limit Assist"),
        ("ToggleTopoDocking", "Toggle Topo Radar Docking View"),
        ("OrbitDockingHat", "Docking View Whole Hat Orbit"),
        ("OrbitDockingLeft", "Docking View Orbit Left"), ("OrbitDockingRight", "Docking View Orbit Right"),
        ("OrbitDockingUp", "Docking View Orbit Up"), ("OrbitDockingDown", "Docking View Orbit Down"),
        ("OrbitDockingUpLeft", "Docking View Orbit Up-Left"), ("OrbitDockingUpRight", "Docking View Orbit Up-Right"),
        ("OrbitDockingDownLeft", "Docking View Orbit Down-Left"), ("OrbitDockingDownRight", "Docking View Orbit Down-Right"),
        ("ResetDockingCamera", "Reset Docking View Camera")
    ];

    [System.Text.Json.Serialization.JsonIgnore]
    public string Caption => string.Join(" + ", Keys.Select(KeyName).Concat(
        Buttons.Select(button => $"{Catalog.Slots.FirstOrDefault(slot => slot.Id == button.Device)?.Label ?? button.Device} · {button.ControlName}")));

    internal bool RepeatWhileHeld => Action.StartsWith("OrbitDocking", StringComparison.Ordinal);

    internal static string KeyName(int key) => key switch
    {
        0x10 => "Shift",
        0x11 => "Ctrl",
        0x12 => "Alt",
        _ => KeyInterop.KeyFromVirtualKey(key).ToString()
    };
}

// A pressed shortcut is armed by release. Reset when entering the game or changing profiles.
internal sealed class MfdBindingEdge
{
    private bool armed;
    private long? repeatAt;

    public bool Update(bool? down, bool active, bool modifiersMatch = true, bool repeat = false, long now = 0)
    {
        if (down == null || !active) { armed = false; repeatAt = null; return false; }
        if (!down.Value) { armed = true; repeatAt = null; return false; }
        if (!modifiersMatch) repeatAt = null;
        var fire = armed && modifiersMatch;
        armed = false;
        if (repeat && (fire || repeatAt is { } next && now >= next))
        {
            repeatAt = now + 50;
            return true;
        }
        return fire;
    }
}

public partial class MainWindow
{
    private static void CheckMfdBindingPersistence()
    {
        var testProfile = Profile.Blank();
        var first = new MfdBinding(0, "ShowHide", [], [new("left", 3), new("right", 7), new("right", 1, 0)]);
        var second = new MfdBinding(1, "AlwaysOnTop", [0x11, 0x4D], []);
        testProfile.SetMfdBinding(first.Display, first.Action, first);
        testProfile.SetMfdBinding(second.Display, second.Action, second);
        var restored = testProfile.ReadMfdBindings();
        if (restored.Count != 2 || restored[0].Display != 0 || restored[0].Action != "ShowHide"
            || !restored[0].Buttons.SequenceEqual(first.Buttons) || restored[1].Display != 1
            || restored[1].Action != "AlwaysOnTop" || !restored[1].Keys.SequenceEqual(second.Keys))
            throw new System.IO.InvalidDataException("MFD shortcut profiles did not round-trip independently.");
        testProfile.SetMfdBinding(first.Display, first.Action, null);
        if (testProfile.ReadMfdBindings().Single().Display != 1)
            throw new System.IO.InvalidDataException("Clearing an MFD shortcut affected another window.");
        var wholeHat = new MfdBinding(0, "OrbitDockingHat", [], [new("left", 2, MfdButton.AnyPovDirection)]);
        testProfile.SetMfdBinding(wholeHat.Display, wholeHat.Action, wholeHat);
        if (!testProfile.ReadMfdBindings().Single(binding => binding.Action == wholeHat.Action).Buttons.SequenceEqual(wholeHat.Buttons))
            throw new System.IO.InvalidDataException("The whole hat binding did not round-trip.");

        foreach (var action in new[] { MfdBinding.ToggleFlight, MfdBinding.ToggleFps, MfdBinding.CancelFlight, MfdBinding.StopFlight, "ShowHide" })
        {
            int display = MfdBinding.IsShared(action) ? MfdBinding.Shared : 2;
            var primary = new MfdBinding(display, action, [], [new("left", 7)]);
            var alternate = new MfdBinding(display, action, [0x11, 0x4D], []) { Alternate = true, Press = "Long" };
            testProfile.SetMfdBinding(display, action, primary);
            testProfile.SetMfdBinding(display, action, alternate, true);
            var pair = testProfile.ReadMfdBindings().Where(item => item.Action == action).ToArray();
            if (pair.Length != 2 || pair.Any(item => !item.ValidTarget || item.RepeatWhileHeld) ||
                !pair.Single(item => !item.Alternate).Buttons.SequenceEqual(primary.Buttons) ||
                !pair.Single(item => item.Alternate).Keys.SequenceEqual(alternate.Keys) ||
                pair.Single(item => item.Alternate).Press != "Long")
                throw new System.IO.InvalidDataException("The two MFD binding slots must work independently.");
            testProfile.SetMfdBinding(display, action, null);
            if (!testProfile.ReadMfdBindings().Single(item => item.Action == action).Alternate)
                throw new System.IO.InvalidDataException("Clearing the primary also cleared the alternate.");
            testProfile.SetMfdBinding(display, action, null, true);
        }

        var edge = new MfdBindingEdge();
        if (edge.Update(true, false) || edge.Update(true, true) || edge.Update(false, true) ||
            !edge.Update(true, true) || edge.Update(true, true) || edge.Update(null, true) ||
            edge.Update(true, true) || edge.Update(false, true) || edge.Update(true, true, false) ||
            edge.Update(true, true) || edge.Update(false, true) || !edge.Update(true, true))
            throw new System.IO.InvalidDataException("MFD shortcut focus, release, or modifier handling failed.");
        var held = new MfdBindingEdge();
        if (held.Update(false, true, repeat: true) || !held.Update(true, true, repeat: true) ||
            held.Update(true, true, repeat: true, now: 25) || !held.Update(true, true, repeat: true, now: 50) ||
            held.Update(true, false, repeat: true, now: 100) || held.Update(true, true, repeat: true, now: 125))
            throw new System.IO.InvalidDataException("Docking orbit shortcut did not repeat or reset on focus loss.");
    }

    private VkbDevices? mfdInput;
    private readonly DispatcherTimer mfdBindingTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private Profile? mfdBindingProfile;
    private JsonNode? mfdBindingJson;
    private (MfdBinding Binding, MfdBindingEdge Edge, ButtonGesture Gesture, PressModes Modes, bool UsesBoost)[] mfdActiveBindings = [];
    private PressCatalog pressCatalog = new();
    private readonly BoostShortcutSignal boostSignal = new();
    private bool hasBoostShortcuts;
    private uint mfdForegroundPid;

    private void InitializeMfdBindings()
    {
        var button = new Button { Content = "MFD bindings", Margin = new Thickness(0, 12, 0, 0) };
        button.Click += (_, _) => OpenMfdBindings();
        relatedShortcuts.Foreground=(System.Windows.Media.Brush)FindResource("Muted");
        relatedShortcuts.Visibility=Visibility.Collapsed;
        Inspector.Children.Add(relatedShortcuts);
        Inspector.Children.Add(button);
        InitializeHardwareShortcuts();
        mfdBindingTimer.Tick += (_, _) => PollMfdBindings();
        Loaded += (_, _) => mfdBindingTimer.Start();
        Closed += (_, _) => { mfdBindingTimer.Stop(); mfdInput?.Dispose(); boostSignal.Dispose(); };
    }

    private void OpenMfdBindings() => Try(() => ShowMfdSetup(MfdSetupWindow.Bindings));

    private Dictionary<string, VkbDevices.Device> MfdControllers()
    {
        // Use the same DirectInput detection/alias rules as the binding inspector.
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return new(StringComparer.OrdinalIgnoreCase);
        mfdInput ??= new VkbDevices(_ => { });
        var devices = mfdInput.Poll(handle).Where(device => device.State != null).ToArray();
        var mapped = new Dictionary<string, VkbDevices.Device>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in profile.Aliases)
        {
            var matches = devices.Where(device => MatchesDevice(profile.DeviceSelector(alias), device)).Take(2).ToArray();
            if (matches.Length == 1) mapped.Add(alias, matches[0]);
        }
        return mapped;
    }

    private HashSet<MfdButton> ReadMfdControllerButtons() => MfdControllers()
        .OrderByDescending(pair => Guid.TryParse(profile.DeviceSelector(pair.Key), out _))
        .DistinctBy(pair => pair.Value.Info.InstanceGuid)
        .SelectMany(pair => pair.Value.State!.Buttons.Select((down, index) => (down, index))
            .Where(button => button.down).Select(button => new MfdButton(pair.Key, button.index + 1))
            .Concat(pair.Value.State.PointOfViewControllers.Select((angle, index) => (angle, index))
                .Where(hat => hat.angle is >= 0 and < 36000).Select(hat => new MfdButton(pair.Key, hat.index + 1, hat.angle))))
        .ToHashSet();

    private void PollMfdBindings()
    {
        try
        {
            var node = profile.Data["MfdBindings"];
            if (!ReferenceEquals(mfdBindingProfile, profile) || !ReferenceEquals(mfdBindingJson, node) ||
                !ReferenceEquals(shortcutNode,profile.Data["HardwareShortcuts"]))
            {
                pressCatalog = PressCatalog.Read(System.Text.Json.JsonSerializer.SerializeToElement(new
                {
                    Buttons = profile.Data["Buttons"], KeyboardBindings = profile.Data["KeyboardBindings"],
                    MfdBindings = node, HardwareShortcuts = profile.Data["HardwareShortcuts"], HatOrbits = profile.Data["HatOrbits"]
                }));
                shortcutProfile = null;
                mfdBindingProfile = profile;
                mfdBindingJson = node;
                mfdActiveBindings = profile.ReadMfdBindings().Where(binding => binding.ValidTarget
                    && MfdBinding.Actions.Any(action => action.Id == binding.Action)
                    && binding.Keys != null && binding.Buttons != null && binding.Keys.Length + binding.Buttons.Length > 0)
                    .Concat(DesktopTriggers())
                    .Select(binding => (binding, new MfdBindingEdge(), new ButtonGesture(), pressCatalog[binding.GestureId],
                        pressCatalog.UsesBoost(binding.Keys, binding.Buttons.Select(b =>
                            new PressCatalog.Button(b.Device, b.Number, b.PovAngle, b.Axis, b.Direction))))).ToArray();
                RefreshHardwareShortcutCache();
                hasBoostShortcuts = mfdActiveBindings.Any(item => item.UsesBoost) || hardwareShortcuts.Any(item => item.UsesBoost);
            }
            if (mfdActiveBindings.Length == 0 && hardwareShortcuts.Length == 0) return;
            var active = MfdGameHasFocus();
            bool reserveBoost = active && hasBoostShortcuts && boostSignal.Read(mfdForegroundPid);
            var controllers = active && (hardwareShortcuts.Length > 0 || mfdActiveBindings.Any(item => item.Binding.Buttons.Length != 0))
                ? MfdControllers() : null;
            PollHardwareShortcuts(active, controllers, reserveBoost);
            long now = Environment.TickCount64;
            HashSet<(int, string)>? fired = null;
            foreach (var (binding, edge, gesture, modes, usesBoost) in mfdActiveBindings)
            {
                bool? down = null;
                var modifiersMatch = true;
                if (active && !(reserveBoost && usesBoost) &&
                    (binding.Buttons.Length == 0 || binding.Buttons.All(button => controllers!.ContainsKey(button.Device) && !pressCatalog.IsOrbitAxis(button.Device,button.Axis))))
                {
                    down = (binding.Keys.Length == 0 || MfdKeyDown(binding.Keys[^1])) &&
                           binding.Buttons.All(button => button.IsDown(controllers![button.Device]));
                    if (down.Value && binding.Keys.Length != 0)
                        modifiersMatch = MfdBinding.Modifiers.All(key => binding.Keys.Contains(key) == MfdKeyDown(key));
                }
                var result = gesture.Update(modifiersMatch ? down : null, now, modes);
                bool triggered = result != null && ButtonGesture.Mode(result) == ButtonGesture.Mode(binding.Press);
                if (binding.RepeatWhileHeld
                    ? !edge.Update(down == null ? null : triggered, active, modifiersMatch, true, now)
                    : !triggered || !gesture.Started) continue;
                // Both slots can fire in the same poll. Toggling twice would cancel the command.
                if (!(fired ??= []).Add((binding.Display, binding.Action))) continue;
                if (desktopActions.TryGetValue(binding.Action,out var sequence)) desktopRun.Start(sequence,now);
                else if (binding.Action == "OrbitDockingHat")
                {
                    if (binding.Buttons is [var hat] && hat.PovAngle == MfdButton.AnyPovDirection &&
                        hat.ReadPov(controllers![hat.Device]) is >= 0 and var angle)
                        mfd?.OrbitDockingHat(binding.Display, angle);
                }
                else MfdCommand(binding.Display, binding.Action);
            }
            RunDesktopStep(active,now);
        }
        catch (Exception ex)
        {
            foreach (var (_, edge, gesture, modes, _) in mfdActiveBindings)
            {
                gesture.Update(null, 0, modes);
                edge.Update(null, false);
            }
            desktopRun.Cancel();
            PollHardwareShortcuts(false, null);
            SetStatus("Shortcut input: " + ex.Message);
        }
    }

    internal static bool MfdKeyDown(int key) => (MfdGetAsyncKeyState(key) & 0x8000) != 0;

    private bool MfdGameHasFocus() => GameFocus.IsSE2(out mfdForegroundPid);

    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short MfdGetAsyncKeyState(int key);

}
