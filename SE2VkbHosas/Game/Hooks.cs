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
    private static bool boostStarted;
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
                ("ExitSeat", "InteractionActivated"), ("Boost", "HandleBoost"), ("Target", "TargetGrid")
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
        current = default;
        boostStarted = false;
        held.Clear();
    }

    private static void Leave(CockpitInputHandlerComponent __instance)
    {
        if (ReferenceEquals(cockpit, __instance))
        {
            cockpit = null;
            armed = false;
            current = default;
            boostStarted = false;
            held.Clear();
        }
    }

    private static void Poll(IInputProcessor? inputProcessor)
    {
        var windows = Singleton<VRageCore>.Instance.Engine.FirstOrDefault<IPlatformWindows>();
        if (windows == null || windows.WindowHandle == 0)
            return;
        RefreshSettings();
        if (settings == null)
            return;
        hardware ??= new VkbDevices(Log.Write);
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
        Main.Run(() => nativeActions.Update(inputProcessor,settings,devices,windows.Window.IsActive,triggered,orbit));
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
            return;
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
            pressed.RemoveWhere(action => !actions.ContainsKey(action));
        }
        // Require centered sticks after seating, focus loss, or a menu. Treat already held switches as the baseline.
        if (!enabled)
            armed = false;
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
        if (previous != current || current != default)
            update.Invoke(seat, null);

        if (boostStarted && !pressed.Contains("Boost"))
        {
            boostStarted = false;
            actions["Boost"].Invoke(seat, [false, enabled ? ControlActivation.End : ControlActivation.Cancel]);
        }
        foreach (var action in pressed.Except(held, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (!ReferenceEquals(cockpit, seat))
                return;
            actions[action].Invoke(seat, [true, ControlActivation.Start]);
            if (action.Equals("Boost", StringComparison.OrdinalIgnoreCase))
                boostStarted = true;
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
            nextGridCheck = 0;
            Log.Write($"Loaded HOSAS bindings from {SettingsPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Write($"Could not load HOSAS bindings: {ex.Message}");
        }
    }

    private static float Mix(float original, float additional) => Math.Clamp(original + additional, 0f, 1f);

    private static void AddTranslation(CockpitInputHandlerComponent __instance,
        out MovementInputs? __state)
    {
        __state = null;
        var axes = current;
        if (!ReferenceEquals(cockpit, __instance) || axes == default)
            return;
        var input = (MovementInputs)movement.GetValue(__instance)!;
        __state = input;
        input.Forward = Mix(input.Forward, Math.Max(axes.Y, 0));
        input.Backward = Mix(input.Backward, Math.Max(-axes.Y, 0));
        input.Right = Mix(input.Right, Math.Max(axes.X, 0));
        input.Left = Mix(input.Left, Math.Max(-axes.X, 0));
        input.Up = Mix(input.Up, Math.Max(axes.Z, 0));
        input.Down = Mix(input.Down, Math.Max(-axes.Z, 0));
        movement.SetValue(__instance, input);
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

    public static void Tick() { }

    public static void Close()
    {
        TrackerCamera.Close();
        hardware?.Dispose();
        hardware = null;
    }
}














