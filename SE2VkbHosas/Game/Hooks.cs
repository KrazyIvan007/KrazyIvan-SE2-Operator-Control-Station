using System.Reflection;
using System.Runtime.InteropServices;
using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.DCS.Accessors;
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
    private static readonly HashSet<string> heldGridPower = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] gridPowerActions = ["Power", "GridPowerOn", "GridPowerOff"];
    private static bool gridPowerArmed;
    private static CockpitInputHandlerComponent? cockpit;
    private static VkbDevices? hardware;
    private static readonly NativeActions nativeActions = new();
    private static readonly PressBindings pressBindings = new();
    private static readonly CustomRun gameMacro = new();
    private static readonly FlightPanelInput? panelInput=FlightPanelInput.Open(Environment.ProcessId,true);
    private static readonly BoostShortcutSignal boostSignal = new();
    private static bool lastActive, lastBackgroundTracker;
    private static HashSet<string> previousPresses = new(StringComparer.OrdinalIgnoreCase);
    private static HosasSettings? settings;
    private static bool armed;
    private static bool boostReady;
    private static readonly LandingThrustLimit landingThrust = new();
    private static readonly GpsFlight gpsFlight = new();
    [ThreadStatic] private static bool injectingRotation;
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
        // Read by Grid Management on the simulation thread, even with all MFDs hidden.
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.FlightActive.1", (Func<bool>)(() => gpsFlight.Active));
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
        panelInput?.Reset();
        gpsFlight.Reseat(observedBlock.GetValue(__instance) as CubeBlockComponent);
        cockpit = __instance;
        nextGridCheck = 0;
        armed = false;
        boostReady = false;
        current = default;
        appliedLandingLimit = 1;
        gridPowerArmed = false;
        landingThrust.Read(null);
        held.Clear();
    }

    private static void Leave(CockpitInputHandlerComponent __instance)
    {
        if (ReferenceEquals(cockpit, __instance))
        {
            panelInput?.Reset();
            gpsFlight.Leave(observedBlock.GetValue(__instance) as CubeBlockComponent,
                () => actions["Dampeners"].Invoke(__instance, [true, ControlActivation.Start]));
            cockpit = null;
            boostSignal.Set(false);
            armed = false;
            boostReady = false;
            current = default;
            held.Clear();
            BoostThrusters.Queue(null, settings?.EnableBoostThrusters == true, false, false, default);
        }
    }

    private static void Poll(IInputProcessor? inputProcessor)
    {
        gpsFlight.RetryReport();
        gpsFlight.PollAnnouncements();
        gpsFlight.Walk();
        var windows = Singleton<VRageCore>.Instance.Engine.FirstOrDefault<IPlatformWindows>();
        if (windows == null || windows.WindowHandle == 0)
        {
            gameMacro.Cancel();
            boostSignal.Set(false);
            BoostThrusters.Queue(null, false, false, false, default);
            return;
        }
        RefreshSettings();
        if (settings == null)
            return;
        hardware ??= new VkbDevices(Log.Write, backgroundDiscovery: true);
        var devices = hardware.Poll(windows.WindowHandle,settings.Devices.Values);
        bool active=windows.Window.IsActive;
        bool flightWasActive = gpsFlight.Active;
        if (PressBindings.ReadInterrupt(settings, devices, static key => (GetAsyncKeyState(key) & 0x8000) != 0,
            active, Environment.TickCount64) is { } interrupt && (gpsFlight.Active || gpsFlight.DeparturePending))
        {
            gpsFlight.Interrupt(interrupt == "StopAutopilot");
            Log.Write($"Autopilot received {interrupt} from game input.");
        }
        bool focused=active && !windows.Window.ShowCursor;
        if (focused && cockpit != null) RefreshVehicleMode(cockpit);
        var seat = cockpit;
        // A click on the other monitor can focus OCS. Only admit that
        // explicit panel action, never background keyboard or stick input.
        string? panel=null;
        if (Sessions.Client==null || active && windows.Window.ShowCursor)
            panelInput?.Reset();
        else panel=panelInput?.Poll(seat!=null,Environment.TickCount64);
        bool seatEnabled = seat != null && observedCockpit.GetValue(seat) is CockpitControllableComponent { IsEnabled: true };
        bool flightSeat = !rover && seatEnabled;
        var seatBlock = seat == null ? null : observedBlock.GetValue(seat) as CubeBlockComponent;
        bool reserveBoost = settings.EnableBoostThrusters && flightSeat && BoostThrusters.ReadyFor(seatBlock);
        boostSignal.Set(reserveBoost);
        bool backgroundTracker=!active && Sessions.Client != null &&
            TrackerCamera.Allowed(settings.TobiiSetup,cockpit != null,rover);
        if (active!=lastActive || backgroundTracker!=lastBackgroundTracker)
        {
            // A held key or a half-completed double tap must not cross focus changes.
            pressBindings.Reset();
            previousPresses.Clear();
            gameMacro.Cancel();
            lastActive=active;
            lastBackgroundTracker=backgroundTracker;
        }
        var triggered=active || backgroundTracker ? pressBindings.Read(settings,devices,
            virtualKey => (GetAsyncKeyState(virtualKey) & 0x8000) != 0,Environment.TickCount64,350,
            active ? null : TrackerCamera.Toggle, reserveBoost, flightWasActive)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (panel!=null) triggered.Add(panel);
        if (settings.CustomActions.Count > 0)
        {
            if (!focused) gameMacro.Cancel();
            else
            {
                long now = Environment.TickCount64;
                foreach (var token in triggered)
                    if (!previousPresses.Contains(token) && settings.CustomActions.TryGetValue(token,out var sequence) &&
                        !sequence.Desktop) gameMacro.Start(sequence,now);
                if (gameMacro.Tick(now) is { } step) triggered.Add(step.Action);
            }
        }
        var edges=triggered.Except(previousPresses,StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        previousPresses=triggered;
        TrackerCamera.Tick(settings,windows.WindowHandle,focused || panel is "TobiiToggle" or "TobiiRecenter",backgroundTracker,cockpit != null,rover,edges);
        var orbit=HatOrbit.Read(settings,devices,focused,cockpit!=null,triggered,panel);
        Main.Run(() => nativeActions.Update(inputProcessor,settings,devices,active,triggered,orbit,focused && cockpit == null,panel));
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

        if (seat == null)
        {
            BoostThrusters.Queue(null, settings.EnableBoostThrusters, false, false, default);
            return;
        }
        var enabled = focused && seatEnabled;
        bool panelSeat=panel!=null && seatEnabled;
        bool readDevices=enabled && (!panelSeat || armed);
        var pressed = readDevices ? new HashSet<string>(triggered,StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        if (panelSeat) pressed.Add(panel!);
        Axes next = default;
        if (enabled || panelSeat)
        {
            float Axis(string axis, string positive, string negative)
                => Math.Clamp((readDevices ? settings!.ReadAxis(axis, devices) : 0) + (pressed.Contains(positive) ? 1 : 0)
                    - (pressed.Contains(negative) ? 1 : 0), -1, 1);

            var forward = Axis("Forward", "MoveForward", "MoveBack");
            next = rover
                ? new Axes(Axis("Steering", "SteerRight", "SteerLeft"), forward, 0, 0, 0, 0)
                : new Axes(Axis("Strafe", "StrafeRight", "StrafeLeft"), forward, Axis("Lift", "LiftUp", "LiftDown"),
                    Axis("Pitch", "PitchUp", "PitchDown"), Axis("Yaw", "YawRight", "YawLeft"), Axis("Roll", "RollRight", "RollLeft"));
            pressed.RemoveWhere(action => action.Equals("Power", StringComparison.OrdinalIgnoreCase) ||
                !actions.ContainsKey(action) && !ShipControls.Labels.ContainsKey(action) &&
                !action.Equals("ToggleSpeedLimit",StringComparison.OrdinalIgnoreCase) && !action.Equals("Boost", StringComparison.OrdinalIgnoreCase));
        }
        // Require centered sticks after seating, focus loss, or a menu. Treat already held switches as the baseline.
        if (!enabled)
        {
            armed = false;
            boostReady = false;
        }
        else if (!armed && !panelSeat && next == default)
        {
            armed = true;
            held.Clear();
            held.UnionWith(pressed);
        }
        if (!armed && !panelSeat)
        {
            next = default;
            pressed.Clear();
        }

        var previous = current;
        current = next;
        float landingLimit = ReadLandingLimit(seat);
        if (previous != current || current != default || landingLimit != appliedLandingLimit ||
            flightSeat && gpsFlight.NeedsUpdate())
            update.Invoke(seat, null);

        var native = (MovementInputs)movement.GetValue(seat)!;
        AddLinear(ref native, current);
        var boostMappings = settings.Buttons.Where(binding => binding.Action.Equals("Boost", StringComparison.OrdinalIgnoreCase));
        bool boostInputAvailable = !boostMappings.Any() ||
            settings.KeyboardBindings.Any(binding => binding.Action.Equals("Boost", StringComparison.OrdinalIgnoreCase)) ||
            boostMappings.Any(binding => settings.FindDevice(binding.Device, devices)?.State != null);
        if (!enabled || !boostInputAvailable) boostReady = false;
        else if (!triggered.Contains("Boost")) boostReady = true;
        bool panelBoost=panel=="Boost" && flightSeat;
        BoostThrusters.Queue(seatBlock,
            settings.EnableBoostThrusters, flightSeat && (boostInputAvailable || panelBoost),
            reserveBoost && (panelBoost || armed && boostReady && pressed.Contains("Boost")), native);

        ApplyGridPower(seat, focused, triggered, panel);
        var ship=ShipControls.Read(pressed,held);
        if (seatBlock!=null && (ship.Engines || ship.Gear || ship.AutoLock))
        {
            long issued=Environment.TickCount64;
            Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
            {
                if (Environment.TickCount64-issued>500 || !ReferenceEquals(cockpit,seat) ||
                    !ReferenceEquals(observedBlock.GetValue(seat),seatBlock) ||
                    observedCockpit.GetValue(seat) is not CockpitControllableComponent { IsEnabled:true }) return;
                try { ShipEquipment.Apply(seatBlock,ship); }
                catch(Exception ex) { Log.Write($"Ship controls unavailable. {ex.Message}"); }
            });
        }
        foreach (var action in pressed.Except(held, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (!ReferenceEquals(cockpit, seat))
                return;
            if (action.Equals("ToggleSpeedLimit",StringComparison.OrdinalIgnoreCase) && seatBlock!=null)
            {
                // Apply one edge on the game update queue. Leaving or changing
                // seats in between must never toggle a different grid.
                Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
                {
                    if (!ReferenceEquals(cockpit,seat) || !ReferenceEquals(observedBlock.GetValue(seat),seatBlock) ||
                        observedCockpit.GetValue(seat) is not CockpitControllableComponent { IsEnabled:true }) return;
                    try
                    {
                        if (seatBlock.Grid.Entity.TryGet<GridSpeedLimitComponent>() is not { } limiter) return;
                        limiter.SpeedLimitEnabled=!limiter.SpeedLimitEnabled;
                        Log.Write($"Cockpit speed limiter enabled = {limiter.SpeedLimitEnabled}.");
                    }
                    catch (Exception ex) { Log.Write($"Speed limiter toggle unavailable. {ex.Message}"); }
                });
                continue;
            }
            if (!actions.TryGetValue(action, out var nativeAction)) continue;
            nativeAction.Invoke(seat, [true, ControlActivation.Start]);
            Log.Write($"Cockpit action: {action}");
        }
        if (!ReferenceEquals(cockpit, seat))
            return;
        held.Clear();
        held.UnionWith(pressed);
    }

    private static void ApplyGridPower(CockpitInputHandlerComponent seat, bool focused, HashSet<string> triggered,string? panel)
    {
        // The cockpit can stop accepting movement when the grid is powered down.
        // Keep the native power action available from the occupied seat.
        if ((!focused && panel is not ("GridPowerOn" or "GridPowerOff" or "Power")) || !ReferenceEquals(cockpit, seat) ||
            observedBlock.GetValue(seat) is not CubeBlockComponent block)
        {
            gridPowerArmed = false;
            heldGridPower.Clear();
            return;
        }

        bool Edge(string action) => (gridPowerArmed || panel==action) && triggered.Contains(action) && !heldGridPower.Contains(action);
        bool on = Edge("GridPowerOn");
        bool off = Edge("GridPowerOff");
        bool toggle = Edge("Power");
        heldGridPower.Clear();
        foreach (string action in gridPowerActions)
            if (triggered.Contains(action)) heldGridPower.Add(action);
        gridPowerArmed = true;

        if (on && off || !on && !off && !toggle) return;
        if ((on || off) && block.Grid.GridIsTurnedOn == on) return;
        actions["Power"].Invoke(seat, [true, ControlActivation.Start]);
        Log.Write($"Cockpit action: {(on ? "GridPowerOn" : off ? "GridPowerOff" : "Power")}");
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
            gameMacro.Cancel();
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
        var input = (MovementInputs)movement.GetValue(__instance)!;
        if (observedCockpit.GetValue(__instance) is CockpitControllableComponent { IsEnabled: true } &&
            observedBlock.GetValue(__instance) is CubeBlockComponent seat)
        {
            bool manual = axes != default && Math.Max(Math.Max(Math.Abs(axes.X), Math.Abs(axes.Y)), Math.Abs(axes.Z)) > .12f ||
                Math.Max(Math.Max(Math.Max(input.Forward, input.Backward), Math.Max(input.Left, input.Right)),
                    Math.Max(input.Up, input.Down)) > .12f;
            if (gpsFlight.Update(seat, manual, rover,
                () => actions["Dampeners"].Invoke(__instance, [true, ControlActivation.Start])) is { } flight)
            {
                __state = input;
                input.Forward = input.Backward = input.Left = input.Right = input.Up = input.Down = 0;
                if (gpsFlight.ControlsRotation)
                    input.Pitch = input.Yaw = input.RollLeft = input.RollRight = 0;
                AddLinear(ref input, new((float)flight.X, (float)flight.Y, (float)flight.Z, 0, 0, 0));
                movement.SetValue(__instance, input);
                return;
            }
        }
        if (axes == default && limit >= 1) return;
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
        if (injectingRotation || !ReferenceEquals(cockpit, __instance) || axes == default && !gpsFlight.Active)
            return;
        var input = (MovementInputs)movement.GetValue(__instance)!;
        var manual = axes.Pitch != 0 || axes.Yaw != 0 || axes.Roll != 0 ||
            input.Pitch != 0 || input.Yaw != 0 || input.RollLeft > 0 || input.RollRight > 0;
        bool guided = gpsFlight.ControlsRotation;
        var turn = gpsFlight.Steering(manual && !guided);
        if (!guided && axes == default && turn == default) return;
        __state = input;
        if (guided)
        {
            // Zero both input sources even when automatic heading is disabled
            // or the ship is already aligned and the guidance command is zero.
            input.Pitch = input.Yaw = input.RollLeft = input.RollRight = 0;
            axes = default;
        }
        input.Pitch -= (axes.Pitch + turn.Pitch) * .04f;
        input.Yaw += (axes.Yaw + turn.Yaw) * .04f;
        AddRoll(ref input, axes.Roll + turn.Roll);
        movement.SetValue(__instance, input);
        injectingRotation = true;
    }

    private static void AddRoll(ref MovementInputs input, float roll)
    {
        input.RollRight = Mix(input.RollRight, Math.Max(roll, 0));
        input.RollLeft = Mix(input.RollLeft, Math.Max(-roll, 0));
    }

    private static void RestoreRotation(CockpitInputHandlerComponent __instance, MovementInputs? __state)
    {
        if (__state.HasValue)
        {
            injectingRotation = false;
            movement.SetValue(__instance, __state.Value);
        }
    }

    public static void Tick() => BoostThrusters.Watchdog();

    public static void Close()
    {
        boostSignal.Dispose();
        if (VRageCore.HasValue) BoostThrusters.Queue(null, false, false, false, default);
        TrackerCamera.Close();
        hardware?.Dispose();
        hardware = null;
    }
}














