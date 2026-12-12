using System.Globalization;
using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.Scripting;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Library.Localization;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Detectors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Water;
using Keen.VRage.Library;

using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lights;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Sound;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Toolbar;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared.Visuals.Lights;
using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd.Game;

internal sealed record BlockSetting(string Id, string Label, string Value, string[]? Choices = null,
    double? Minimum = null, double? Maximum = null, int? TextLimit = null);

internal static class ControlPanelSettings
{
    private sealed class ScriptOperation
    {
        internal Task? Pending;
        internal string? Label;
    }

    private static readonly ConditionalWeakTable<InGameScriptingComponent, ScriptOperation> ScriptOperations = new();

    private sealed record Binding(BlockSetting Setting, Action<string> Apply)
    {
        internal bool IsAvailable => Setting.TextLimit.HasValue || Setting.Choices != null ||
            (Setting.Minimum is { } min && Setting.Maximum is { } max &&
             double.IsFinite(min) && double.IsFinite(max) && min <= max);

        internal bool Accepts(string value) => Setting.TextLimit is { } limit ? value.Length <= limit : IsAvailable && (
            Setting.Choices?.Contains(value, StringComparer.Ordinal) ??
            (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
             double.IsFinite(number) && number >= Setting.Minimum && number <= Setting.Maximum));
    }

    internal static BlockSetting[] Capture(FunctionalBlockComponent block) =>
        Bind(block).Where(binding => binding.IsAvailable).Select(binding => binding.Setting).ToArray();

    internal static string? Apply(IEnumerable<FunctionalBlockComponent> blocks, string? id, string? value, string? expected)
    {
        if (id == null || value == null) return "Choose an equipment setting and value.";
        var changes = blocks.Select(block => Bind(block).FirstOrDefault(binding => binding.Setting.Id == id)).ToArray();
        if (changes.Any(change => change == null || !change.Accepts(value)))
            return "The setting or value is unavailable on some selected equipment.";

        if (changes.Any(change => change!.Setting.TextLimit.HasValue && change.Setting.Value != expected))
            return "The text changed in SE2. Reopen the editor to get the current value.";
        foreach (var change in changes) change!.Apply(value);
        return null;
    }

    private static IEnumerable<Binding> Bind(FunctionalBlockComponent block)
    {
        var entity = block.Entity;
        yield return Toggle("hud", "Show on HUD", block.ShowOnHud, value => block.ShowOnHud = value);

        if (entity.TryGet<LcdMultiPanelComponent>() is { } lcd)
        {
            for (int index = 0; index < lcd.SurfaceCount; index++)
            {
                int surface = index;
                var state = lcd.GetSurfaceState(surface);
                string name = lcd.GetSurfaceEffectiveDisplayName(surface);
                string prefix = $"LCD {surface + 1} ({name})";
                yield return Text($"lcd-{surface}-text", prefix + " text", state.Text ?? "", 16384,
                    value => lcd.SetSurfaceText(surface, value));
                yield return Text($"lcd-{surface}-name", prefix + " name", state.DisplayName ?? "", 128,
                    value => lcd.SetSurfaceDisplayName(surface, value));
                yield return EnumChoice($"lcd-{surface}-content", prefix + " content", state.Content,
                    value => lcd.SetSurfaceContent(surface, value));
                yield return EnumChoice($"lcd-{surface}-horizontal", prefix + " horizontal alignment", state.HorizontalAlignment,
                    value => lcd.SetSurfaceHorizontalAlignment(surface, value));
                yield return EnumChoice($"lcd-{surface}-vertical", prefix + " vertical alignment", state.VerticalAlignment,
                    value => lcd.SetSurfaceVerticalAlignment(surface, value));
                yield return EnumChoice($"lcd-{surface}-orientation", prefix + " orientation", state.Orientation,
                    value => lcd.SetSurfaceOrientation(surface, value));
                yield return Toggle($"lcd-{surface}-aspect", prefix + " preserve aspect ratio", state.PreserveAspectRatio,
                    value => lcd.SetSurfacePreserveAspectRatio(surface, value));
            }
        }
        if (entity.TryGet<InGameScriptingComponent>() is { } script)
        {
            var status = ScriptOperations.GetOrCreateValue(script);
            bool busy = status.Pending is { IsCompleted: false };
            string diagnostics = script.CompilationResult.EvaluateText();
            string result = busy ? "Working…" :
                status.Pending is { IsFaulted: true } failed ? failed.Exception?.GetBaseException().Message ?? "Operation failed." :
                !string.IsNullOrWhiteSpace(diagnostics) ? diagnostics : status.Label ?? "Ready";
            if (!busy)
                yield return Text("script-source", "Programmable block script", script.Script, 131072, value => script.Script = value);
            yield return Choice("script-operation", "Programmable block", result, busy ? [] : ["Check", "Run", "Debug", "Stop"], value =>
            {
                status.Label = value + " finished";
                if (value == "Stop")
                {
                    script.Stop();
                    status.Pending = null;
                    status.Label = "Stopped";
                }
                else
                {
                    status.Pending = ExecuteScriptCommand(script, value);
                }
            });
        }
        if (entity.TryGet<DoorServerComponent>() is { } door)
        {
            bool opening = door.DoorState is DoorState.Open or DoorState.Opening;
            yield return Choice("door", "Door", door.DoorState.ToString(), block.Working ? ["Open", "Close"] : [], value =>
            {
                bool open = value == "Open";
                if (open != opening)
                    door.ToggleOpenState(open);
            });
        }

        if (entity.TryGet<LightComponent>() is { } light)
        {
            yield return Number("light-brightness", "Brightness", light.LightBrightness,
                0, light.Definition.MaxLightBrightness, value => light.LightBrightness = value);
            var color = light.LightColor.ToHSV();
            yield return Number("light-hue", "Hue", color.H, 0, 1, value =>
            {
                var current = light.LightColor.ToHSV();
                current.H = value;
                light.LightColor = current.ToLinear();
            });
            yield return Number("light-saturation", "Saturation", color.S, 0, 1, value =>
            {
                var current = light.LightColor.ToHSV();
                current.S = value;
                light.LightColor = current.ToLinear();
            });
            yield return Number("light-value", "Color value", color.V, 0, 1, value =>
            {
                var current = light.LightColor.ToHSV();
                current.V = value;
                light.LightColor = current.ToLinear();
            });
        }
        if (entity.TryGet<ToggleWithLightsServerComponent>() is { } lights)
            yield return Toggle("cockpit-lights", "Follow cockpit lights", lights.CockpitControl,
                value => lights.CockpitControl = value);

        if (entity.TryGet<WheelCornerModuleComponent>() is { } wheel)
        {
            yield return Number("wheel-damping", "Suspension damping", wheel.SuspensionDamping,
                0, 1, wheel.SetSuspensionDamping);
            yield return Number("wheel-stiffness", "Suspension stiffness", wheel.SuspensionStiffness,
                0, 1, wheel.SetSuspensionStiffness);
            if (wheel.Definition.PropulsionController is { } propulsion)
                yield return Number("wheel-acceleration", "Acceleration rate", wheel.TangentialAccelerationRate,
                    0, propulsion.MaxAccelerationRate, value => wheel.TangentialAccelerationRate = value);
        }

        if (entity.TryGet<ThrusterComponent>() is { } thruster)
            yield return Number("thrust-override", "Thrust override (0–1)", thruster.ThrustOverride,
                0, 1, value => thruster.ThrustOverride = value);

        if (entity.TryGet<MagneticBlockComponent>() is { } gear)
        {
            yield return Toggle("gear-autolock", "Auto-lock", gear.AutoLock, value => gear.AutoLock = value);
            if (block.Working)
                yield return Choice("gear-lock", "Landing gear", gear.IsLocked ? "Locked" : "Unlocked",
                    gear.IsLocked ? ["Unlock"] : gear.ReadyToLockEntity != null ? ["Lock"] : [],
                    value => { if (value == "Lock") gear.RequestLock(); else gear.RequestUnlock(); });
        }
        if (entity.TryGet<ConnectorComponent>() is { } connector &&
            entity.TryGet<MechanicalBlockComponent>() is { } mechanical)
            yield return Choice("connector", "Connector", mechanical.IsConnected ? "Connected" : "Disconnected",
                mechanical.IsConnected ? ["Disconnect"] : ["Connect"],
                value => { if (value == "Connect") connector.RequestConnect(); else connector.RequestDisconnect(); });

        if (entity.TryGet<CockpitComponent>() is { } cockpit)
        {
            yield return Toggle("target-gyro", "Target-based gyro", cockpit.TargetBasedGyro, value => cockpit.TargetBasedGyro = value);
            yield return Toggle("stall-warning", "Stall warning", cockpit.StallWarningEnabled, value => cockpit.StallWarningEnabled = value);
        }
        if (entity.TryGet<SilentModeComponent>() is { } sound)
            yield return Toggle("silent", "Silent mode", sound.Silent, value => sound.Silent = value);
        if (entity.TryGet<ItemEjectorComponent>() is { } ejector)
            yield return Toggle("eject", "Eject items", ejector.IsEnabled, value => ejector.IsEnabled = value);
        if (entity.TryGet<FilterComponent>() is { } filter)
        {
            yield return Toggle("filter-directed", "Directed flow", filter.IsDirected, value => filter.IsDirected = value);
            yield return Toggle("filter-whitelist", "Whitelist", filter.IsWhitelist, value => filter.IsWhitelist = value);
            yield return Toggle("filter-drain", "Drain all", filter.DrainAll, value => filter.DrainAll = value);
            yield return Toggle("filter-reverse", "Allow opposite flow", filter.AllowOppositeFlow, value => filter.AllowOppositeFlow = value);
        }
        if (entity.TryGet<AutoItemConverterComponent>() is { } converter)
            yield return Toggle("auto-collect", "Auto-collect items", converter.CollectItems, value => converter.CollectItems = value);
        if (entity.TryGet<WaterPumpingComponent>() is { } pump && entity.TryGet<WaterDumpingComponent>() is { } outlet)
        {
            yield return Choice("pump-mode", "Pump mode", pump.Enabled ? "Absorb" : outlet.Enabled ? "Release" : "Stop",
                ["Absorb", "Release", "Stop"], value =>
                {
                    pump.Enabled = value == "Absorb";
                    outlet.Enabled = value == "Release";
                });
            yield return Number("pump-rate", "Water flow rate", (float)pump.FlowRate, 0,
                (float)pump.MaxFlowRate, value =>
                {
                    pump.FlowRate = (FixedPoint)value;
                    outlet.FlowRate = (FixedPoint)value;
                });
        }
        if (entity.TryGet<GravityGeneratorComponent>() is { } generator)
        {
            const float standardGravity = 9.80665f;
            yield return Number("gravity-strength", "Gravity strength (g)", generator.GravitationalAcceleration / standardGravity,
                generator.Definition.MinGravitationalAcceleration / standardGravity,
                generator.Definition.MaxGravitationalAcceleration / standardGravity,
                value => generator.GravitationalAcceleration = value * standardGravity);
            yield return Number("gravity-range", "Gravity range", generator.AffectDistance,
                0, generator.Definition.MaxAffectDistance, value => generator.AffectDistance = value);
        }
        if (entity.TryGet<SensorComponent>() is { } sensor)
        {
            var max = sensor.Definition.MaxDetectionBoxSize;
            yield return Number("sensor-left", "Detection left", sensor.DetectionBoxLeft, 0, max.X, sensor.SetDetectionBoxLeft);
            yield return Number("sensor-right", "Detection right", sensor.DetectionBoxRight, 0, max.X, sensor.SetDetectionBoxRight);
            yield return Number("sensor-up", "Detection up", sensor.DetectionBoxUp, 0, max.Y, sensor.SetDetectionBoxUp);
            yield return Number("sensor-down", "Detection down", sensor.DetectionBoxDown, 0, max.Y, sensor.SetDetectionBoxDown);
            yield return Number("sensor-forward", "Detection forward", sensor.DetectionBoxForward, 0, max.Z, sensor.SetDetectionBoxForward);
            yield return Number("sensor-backward", "Detection backward", sensor.DetectionBoxBackward, 0, max.Z, sensor.SetDetectionBoxBackward);
            yield return Toggle("sensor-grids", "Detect grids", sensor.DetectsGrids, sensor.SetDetectsGrids);
            yield return Toggle("sensor-objects", "Detect floating objects", sensor.DetectsFloatingObjects, sensor.SetDetectsFloatingObjects);
            yield return Toggle("sensor-players", "Detect players", sensor.DetectsPlayers, sensor.SetDetectsPlayers);
            yield return Toggle("sensor-terrain", "Detect terrain", sensor.DetectsTerrain, sensor.SetDetectsTerrain);
            yield return Toggle("sensor-owner", "Detect grid owner", sensor.DetectsGridOwner, sensor.SetDetectsGridOwner);
            yield return Toggle("sensor-friendly", "Detect friendlies", sensor.DetectsFriendly, sensor.SetDetectsFriendly);
            yield return Toggle("sensor-enemies", "Detect enemies", sensor.DetectsEnemies, sensor.SetDetectsEnemies);
        }
        if (entity.TryGet<PistonComponent>() is { } piston)
        {
            yield return Toggle("piston-lock", "Piston lock", piston.Locked, piston.SetLocked);
            yield return Number("piston-minimum", "Minimum piston extension", piston.LocalDistanceMin,
                piston.DistanceMin, piston.LocalDistanceMax, piston.SetLocalDistanceMin);
            yield return Number("piston-maximum", "Maximum piston extension", piston.LocalDistanceMax,
                piston.LocalDistanceMin, piston.DistanceMax, piston.SetLocalDistanceMax);
        }
        if (entity.TryGet<HingeComponent>() is { } hinge)
        {
            yield return Toggle("hinge-lock", "Hinge / rotor lock", hinge.Locked, hinge.SetLocked);
            yield return Toggle("hinge-limits", "Enable angle limits", hinge.EnableLocalLimits, hinge.SetEnableLocalLimits);
            if (hinge.EnableLocalLimits)
            {
                yield return Number("hinge-minimum", "Minimum angle (rad)", hinge.LocalMinLimit,
                    hinge.MinLimit, hinge.LocalMaxLimit, hinge.SetLocalMinLimit);
                yield return Number("hinge-maximum", "Maximum angle (rad)", hinge.LocalMaxLimit,
                    hinge.LocalMinLimit, hinge.MaxLimit, hinge.SetLocalMaxLimit);
            }
        }
        if (entity.TryGet<TimerBlockServerComponent>() is { } timer)
            yield return Choice("timer", "Timer", timer.Mode.ToString(), ["Start", "Pause", "Reset", "Restart", "Trigger"], value =>
            {
                switch (value)
                {
                    case "Start": timer.Start(resetTimer: false); break;
                    case "Pause": timer.Pause(); break;
                    case "Reset": timer.Reset(); break;
                    case "Restart": timer.Start(resetTimer: true); break;
                    case "Trigger": timer.Trigger(); break;
                }
            });
    }

    private static async Task ExecuteScriptCommand(InGameScriptingComponent script, string action)
    {
        switch (action)
        {
            case "Check": await script.Check(); break;
            case "Run": await script.Run(); break;
            case "Debug": await script.Debug(); break;
        }
    }

    private static Binding Choice(string id, string label, string value, string[] choices, Action<string> apply) =>
        new(new(id, label, value, choices), apply);

    private static Binding Toggle(string id, string label, bool value, Action<bool> apply) =>
        Choice(id, label, value ? "On" : "Off", ["On", "Off"], choice => apply(choice == "On"));

    private static Binding Text(string id, string label, string value, int limit, Action<string> apply) =>
        new(new(id, label, value, TextLimit: limit), apply);

    private static Binding EnumChoice<T>(string id, string label, T value, Action<T> apply) where T : struct, Enum =>
        Choice(id, label, value.ToString(), Enum.GetNames<T>(), choice => apply(Enum.Parse<T>(choice)));

    private static Binding Number(string id, string label, float value, double min, double max, Action<float> apply) =>
        new(new(id, label, value.ToString("G9", CultureInfo.InvariantCulture), Minimum: min, Maximum: max),
            input => apply(float.Parse(input, NumberStyles.Float, CultureInfo.InvariantCulture)));
}
