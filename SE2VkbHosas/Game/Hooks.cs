using System.Reflection;
using System.Runtime.InteropServices;
using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.VRage.Core.Platform;
using Keen.VRage.Core.Input;
using Keen.VRage.Core;
using Keen.VRage.Library.Utils;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Cockpit;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class Hooks
{
    public static Feature Main = null!;
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
    private static FieldInfo movement = null!, observedCockpit = null!, observedBlock = null!;
    private static MethodInfo update = null!;
    private static readonly Dictionary<string, MethodInfo> actions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> held = new(StringComparer.OrdinalIgnoreCase);
    private static CockpitInputHandlerComponent? cockpit;
    private static VkbDevices? hardware;
    private static readonly NativeActions nativeActions = new();
    private static readonly PressBindings pressBindings = new();
    private static HashSet<string> previousPresses = new(StringComparer.OrdinalIgnoreCase);
    private static HosasSettings? settings;
    private static bool armed;
    private static bool boostReady;
    private static readonly LandingThrustLimit landingThrust = new();
    private static float appliedLandingLimit = 1;

    private static DateTime settingsWriteTime;
    private static long nextSettingsCheck;
    private static Axes current;
    private static bool rover;
    private static long nextGridCheck;
    private readonly record struct Axes(float X, float Y, float Z, float Pitch, float Yaw, float Roll);
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "VkbHosas", "bindings.json");

    public static void Declare()
    {
        var type = typeof(CockpitInputHandlerComponent);
        Main = Feature.Define("VKB HOSAS cockpit input", f =>
        {
            movement = f.NeedField(type, "_movementInputs")!;
            observedBlock = f.NeedField(type, "_observedBlock")!;
            observedCockpit = f.NeedField(type, "_observedCockpit")!;
            update = (MethodInfo)f.NeedMethod(type, "UpdateControlData")!;
            foreach (var (key, method) in new (string, string)[]
            {
                ("Dampeners", "ToggleDampeners"), ("Lights", "ToggleLights"),
                ("ParkingBrake", "ToggleParkingBrakes"), ("Power", "TogglePower"),
                ("ExitSeat", "InteractionActivated"), ("Target", "TargetGrid")
            })
                actions[key] = (MethodInfo)f.NeedMethod(type, method, [typeof(bool), typeof(ControlActivation)])!;
            f.Postfix(type, "Activate", typeof(Hooks), nameof(Seat));
            f.Prefix(type, "Deactivate", typeof(Hooks), nameof(Leave));
            f.Prefix(type, "UpdateControlData", typeof(Hooks), nameof(AddTranslation));
            f.Postfix(type, "UpdateControlData", typeof(Hooks), nameof(RestoreTranslation));
            f.Prefix(type, "UpdateRotationData", typeof(Hooks), nameof(AddRotation));
            f.Postfix(type, "UpdateRotationData", typeof(Hooks), nameof(RestoreRotation));
            f.Prefix(type, "ComputeReticlePositioning", typeof(Hooks), nameof(AddRotation));
            f.Postfix(type, "ComputeReticlePositioning", typeof(Hooks), nameof(RestoreRotation));
            f.Postfix(typeof(InputDeviceManager), "ProcessInput", typeof(Hooks), nameof(Poll));
        });
    }

    private static void Seat(CockpitInputHandlerComponent __instance)
    {
        cockpit = __instance;
        nextGridCheck = 0;
        armed = false;
        boostReady = false;
        current = default;
        appliedLandingLimit = 1;
        landingThrust.Read(null);
        held.Clear();
    }

    private static void Leave(CockpitInputHandlerComponent __instance)
    {
        if (ReferenceEquals(cockpit, __instance))
        {
            cockpit = null;
            armed = false;
            boostReady = false;
            current = default;
            held.Clear();
            BoostThrusters.Queue(null, settings?.EnableBoostThrusters == true, false, false, default);
        }
    }

    private static void Poll(IInputProcessor? inputProcessor)
    {
        var windows = Singleton<VRageCore>.Instance.Engine.FirstOrDefault<IPlatformWindows>();
        if (windows == null || windows.WindowHandle == 0)
        {
            BoostThrusters.Queue(null, false, false, false, default);
            return;
        }
        RefreshSettings();
        if (settings == null)
            return;
        hardware ??= new VkbDevices(Log.Write, backgroundDiscovery: true);
        var devices = hardware.Poll(windows.WindowHandle,settings.Devices.Values);
        var focused=windows.Window.IsActive && !windows.Window.ShowCursor;
        if (!windows.Window.IsActive) pressBindings.Reset();
        var triggered=windows.Window.IsActive ? pressBindings.Read(settings,devices,
            virtualKey => (GetAsyncKeyState(virtualKey) & 0x8000) != 0,Environment.TickCount64,350)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var edges=triggered.Except(previousPresses,StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        previousPresses=triggered;
        if (focused && cockpit != null) RefreshVehicleMode(cockpit);
        TrackerCamera.Tick(settings.TobiiSetup,windows.WindowHandle,focused,cockpit != null,rover,edges);
        var orbit=HatOrbit.Read(settings,devices,focused,cockpit!=null,triggered);
        Main.Run(() => nativeActions.Update(inputProcessor,settings,devices,windows.Window.IsActive,triggered,orbit,focused && cockpit == null));
        if (settings.LogControls && windows.Window.IsActive)
        {
            foreach (var device in devices)
            {
                if (device.State == null || device.Previous == null)
                    continue;
                for (var button = 1; button <= device.State.Buttons.Length; button++)
                    if (device.Pressed(button) && !device.WasPressed(button))
                        Log.Write($"Controller {device.Info.ProductName.Trim()} button {button}");
                var hats = device.State.PointOfViewControllers;
                for (var i = 0; i < hats.Length; i++)
                    if (hats[i] >= 0 && hats[i] < 36000 && hats[i] != device.Previous.PointOfViewControllers[i])
                        Log.Write($"Controller {device.Info.ProductName.Trim()} hat {i + 1} angle {hats[i]}");
            }
        }

        var seat = cockpit;
        if (seat == null)
        {
            BoostThrusters.Queue(null, settings.EnableBoostThrusters, false, false, default);
            return;
        }
        var enabled = focused
            && observedCockpit.GetValue(seat) is CockpitControllableComponent { IsEnabled: true };
        var pressed = enabled ? new HashSet<string>(triggered,StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        Axes next = default;
        if (enabled)
        {
            float Axis(string axis, string positive, string negative)
                => Math.Clamp(settings!.ReadAxis(axis, devices) + (pressed.Contains(positive) ? 1 : 0)
                    - (pressed.Contains(negative) ? 1 : 0), -1, 1);

            var forward = Axis("Forward", "MoveForward", "MoveBack");
            next = rover
                ? new Axes(Axis("Steering", "SteerRight", "SteerLeft"), forward, 0, 0, 0, 0)
                : new Axes(Axis("Strafe", "StrafeRight", "StrafeLeft"), forward, Axis("Lift", "LiftUp", "LiftDown"),
                    Axis("Pitch", "PitchUp", "PitchDown"), Axis("Yaw", "YawRight", "YawLeft"), Axis("Roll", "RollRight", "RollLeft"));
            pressed.RemoveWhere(action => !actions.ContainsKey(action) && !action.Equals("Boost", StringComparison.OrdinalIgnoreCase));
        }
        // Require centered sticks after seating, focus loss, or a menu. Treat already held switches as the baseline.
        if (!enabled)
        {
            armed = false;
            boostReady = false;
        }
        else if (!armed && next == default)
        {
            armed = true;
            held.Clear();
            held.UnionWith(pressed);
        }
        if (!armed)
        {
            next = default;
            pressed.Clear();
        }

        var previous = current;
        current = next;
        float landingLimit = ReadLandingLimit(seat);
        if (previous != current || current != default || landingLimit != appliedLandingLimit)
            update.Invoke(seat, null);

        var native = (MovementInputs)movement.GetValue(seat)!;
        AddLinear(ref native, current);
        var boostMappings = settings.Buttons.Where(binding => binding.Action.Equals("Boost", StringComparison.OrdinalIgnoreCase));
        bool boostInputAvailable = !boostMappings.Any() ||
            settings.KeyboardBindings.Any(binding => binding.Action.Equals("Boost", StringComparison.OrdinalIgnoreCase)) ||
            boostMappings.Any(binding => settings.FindDevice(binding.Device, devices)?.State != null);
        bool flightSeat = !rover && observedCockpit.GetValue(seat) is CockpitControllableComponent { IsEnabled: true };
        if (!enabled || !boostInputAvailable) boostReady = false;
        else if (!triggered.Contains("Boost")) boostReady = true;
        BoostThrusters.Queue(observedBlock.GetValue(seat) as CubeBlockComponent,
            settings.EnableBoostThrusters, flightSeat && boostInputAvailable,
            armed && boostReady && pressed.Contains("Boost"), native);

        foreach (var action in pressed.Except(held, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (!ReferenceEquals(cockpit, seat))
                return;
            if (!actions.TryGetValue(action, out var nativeAction)) continue;
            nativeAction.Invoke(seat, [true, ControlActivation.Start]);
            Log.Write($"Cockpit action: {action}");
        }
        if (!ReferenceEquals(cockpit, seat))
            return;
        held.Clear();
        held.UnionWith(pressed);
    }

    private static void RefreshVehicleMode(CockpitInputHandlerComponent seat)
    {
        var now = Environment.TickCount64;
        if (now < nextGridCheck)
            return;
        var firstCheck = nextGridCheck == 0;
        nextGridCheck = now + 1000;
        var previous = rover;
        rover = string.Equals(settings!.VehicleMode, "Rover", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(settings.VehicleMode, "Auto", StringComparison.OrdinalIgnoreCase)
            && observedBlock.GetValue(seat) is CubeBlockComponent block)
        {
            block.Grid.VisitAllBlocksWithComponent<WheelCornerModuleComponent>(_ => rover = true);
        }
        if (firstCheck || previous != rover)
        {
            armed = false;
            boostReady = false;
            Log.Write($"VKB cockpit profile: {(rover ? "Rover" : "Ship")}");
        }
    }

    private static void RefreshSettings()
    {
        var now = Environment.TickCount64;
        if (now < nextSettingsCheck)
            return;
        nextSettingsCheck = now + 1000;
        var writeTime = File.GetLastWriteTimeUtc(SettingsPath);
        if (settings != null && writeTime == settingsWriteTime)
            return;
        try
        {
            settings = HosasSettings.Load(SettingsPath);
            pressBindings.Reset();
            previousPresses.Clear();
            settingsWriteTime = File.GetLastWriteTimeUtc(SettingsPath);
            armed = false;
            boostReady = false;
            nextGridCheck = 0;
            Log.Write($"Loaded HOSAS bindings from {SettingsPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Write($"Could not load HOSAS bindings: {ex.Message}");
        }
    }

    private static float Mix(float original, float additional) => Math.Clamp(original + additional, 0f, 1f);

    private static float ReadLandingLimit(CockpitInputHandlerComponent seat) =>
        landingThrust.Read(!rover && observedCockpit.GetValue(seat) is CockpitControllableComponent { IsEnabled: true }
            ? observedBlock.GetValue(seat) as CubeBlockComponent : null);

    private static void AddTranslation(CockpitInputHandlerComponent __instance,
        out MovementInputs? __state)
    {
        __state = null;
        var axes = current;
        if (!ReferenceEquals(cockpit, __instance))
            return;
        float limit = appliedLandingLimit = ReadLandingLimit(__instance);
        if (axes == default && limit >= 1) return;
        var input = (MovementInputs)movement.GetValue(__instance)!;
        __state = input;
        AddLinear(ref input, axes);
        if (limit < 1) LandingThrustLimit.ClampTranslation(ref input, limit);
        movement.SetValue(__instance, input);
    }

    private static void AddLinear(ref MovementInputs input, Axes axes)
    {
        input.Forward = Mix(input.Forward, Math.Max(axes.Y, 0));
        input.Backward = Mix(input.Backward, Math.Max(-axes.Y, 0));
        input.Right = Mix(input.Right, Math.Max(axes.X, 0));
        input.Left = Mix(input.Left, Math.Max(-axes.X, 0));
        input.Up = Mix(input.Up, Math.Max(axes.Z, 0));
        input.Down = Mix(input.Down, Math.Max(-axes.Z, 0));
    }

    private static void RestoreTranslation(CockpitInputHandlerComponent __instance,
        MovementInputs? __state)
    {
        if (__state is not { } restored)
            return;
        var native = (MovementInputs)movement.GetValue(__instance)!;
        restored.Pitch = native.Pitch;
        restored.Yaw = native.Yaw;
        movement.SetValue(__instance, restored);
    }

    private static void AddRotation(CockpitInputHandlerComponent __instance, out MovementInputs? __state)
    {
        __state = null;
        var axes = current;
        if (!ReferenceEquals(cockpit, __instance) || axes == default)
            return;
        var input = (MovementInputs)movement.GetValue(__instance)!;
        __state = input;
        input.Pitch -= axes.Pitch * .04f;
        input.Yaw += axes.Yaw * .04f;
        AddRoll(ref input, axes.Roll);
        movement.SetValue(__instance, input);
    }

    private static void AddRoll(ref MovementInputs input, float roll)
    {
        input.RollRight = Mix(input.RollRight, Math.Max(roll, 0));
        input.RollLeft = Mix(input.RollLeft, Math.Max(-roll, 0));
    }

    private static void RestoreRotation(CockpitInputHandlerComponent __instance, MovementInputs? __state)
    {
        if (__state.HasValue)
            movement.SetValue(__instance, __state.Value);
    }

    public static void Tick() => BoostThrusters.Watchdog();

    public static void Close()
    {
        if (VRageCore.HasValue) BoostThrusters.Queue(null, false, false, false, default);
        TrackerCamera.Close();
        hardware?.Dispose();
        hardware = null;
    }
}














