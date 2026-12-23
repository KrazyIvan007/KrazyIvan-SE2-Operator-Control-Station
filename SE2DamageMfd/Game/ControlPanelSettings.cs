using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.Scripting;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Library.Localization;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.Respawn;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Detectors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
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
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Tools;
using Keen.Game2.Simulation.WorldObjects.Tools.Voxels;
using Keen.Game2.Simulation.WorldObjects.Weapons;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Weapons;
using Keen.Game2.Simulation.WorldObjects.Shared.Visuals.Lights;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Utils;
using Keen.VRage.Library.Utils.Assets;
using Keen.VRage.Voxels.Components;

namespace SE2DamageMfd.Game;

internal sealed record BlockSetting(string Id, string Label, string Value, string[]? Choices = null,
    double? Minimum = null, double? Maximum = null, int? TextLimit = null,
    Dictionary<string, string>? ChoiceLabels = null, int? SurfaceWidth = null, int? SurfaceHeight = null,
    bool SupportsLocalImages = false);

internal static class ControlPanelSettings
{
    private sealed class ScriptOperation
    {
        internal Task? Pending;
        internal string? Label;
    }

    private static readonly ConditionalWeakTable<InGameScriptingComponent, ScriptOperation> ScriptOperations = new();
    private static readonly FieldInfo? OreDetectorDefinition =
        typeof(OreDetectorComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? PistonDefinitionField =
        typeof(PistonComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? HingeDefinitionField =
        typeof(HingeComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? TimerDefinitionField =
        typeof(TimerBlockServerComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);
    internal static readonly FieldInfo? SoundDefinitionField =
        typeof(SoundBlockServerComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? WarheadCountdownField =
        typeof(TimerExplosiveBlockComponent).GetField("_resetCountdownTime", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? AutoTargetingDefinitionField =
        typeof(AutoTargetingComponent).GetField("_definition", BindingFlags.Instance | BindingFlags.NonPublic);

    private sealed record Binding(BlockSetting Setting, Action<string> Apply, Func<string, bool>? Validate = null)
    {
        internal bool IsAvailable => Setting.TextLimit.HasValue || Setting.Choices != null ||
            (Setting.Minimum is { } min && Setting.Maximum is { } max &&
             double.IsFinite(min) && double.IsFinite(max) && min <= max);

        internal bool Accepts(string value) => Setting.TextLimit is { } limit ?
            value.Length <= limit && (Validate?.Invoke(value) ?? true) : IsAvailable && (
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

        if (entity.TryGet<DrillComponent>() is { } drill)
        {
            string mode = drill.CurrentAction switch
            {
                DrillComponent.ToolAction.Primary => "Mine",
                DrillComponent.ToolAction.Secondary => "Dig",
                _ => "Off"
            };
            yield return Choice("drill-mode", "Drill mode", mode, ["Off", "Mine", "Dig"], value =>
            {
                switch (value)
                {
                    case "Mine":
                        drill.TrySetPrimaryAction(true, false);
                        break;
                    case "Dig":
                        drill.TrySetSecondaryAction(true, false);
                        break;
                    case "Off":
                        drill.TrySetPrimaryAction(false, false);
                        drill.TrySetSecondaryAction(false, false);
                        break;
                }
            });
        }
        if (entity.TryGet<IntegrityToolComponent>() is { } integrityTool)
            yield return Toggle("integrity-tool-active", "Tool active", integrityTool.IsSoftActive,
                value => integrityTool.TrySetActivation(value, false));
        if (entity.TryGet<ProjectileWeaponComponent>() is { } weapon)
        {
            if (entity.TryGet<AutoTargetingComponent>() == null)
                yield return Toggle("weapon-shoot", "Continuous shooting", weapon.ConstantShooting, weapon.SetConstantShooting);
            if (weapon.Data.TryGet<ProjectileWeaponBaseComponent.ProjectileWeaponData>(out var weaponData) &&
                !weaponData.HasUnlimitedAmmo && !weapon.IsReloading)
                yield return Choice("weapon-reload", "Ammunition", "", ["Reload"], _ => weapon.RequestReload());
        }
        if (entity.TryGet<AutoTargetingComponent>() is { } turret &&
            AutoTargetingDefinitionField?.GetValue(turret) is AutoTargetingDefinition targeting)
        {
            var categories = targeting.TargetableCategories.ToDictionary(category => category.Guid.ToString("N"));
            if (categories.Count > 0)
            {
                var labels = categories.ToDictionary(pair => pair.Key, pair => pair.Value.Name.EvaluateText());
                labels.Add("default", "Default");
                yield return CatalogChoice("turret-target-category", "Turret target category",
                    turret.TargetCategory?.Guid.ToString("N") ?? "default", labels,
                    key => turret.TargetCategory = categories.GetValueOrDefault(key));
            }
        }

        if (entity.TryGet<OreDetectorBlockServerComponent>() is { Detector: { } detector } ore)
        {
            var definition = OreDetectorDefinition?.GetValue(detector) as OreDetectorComponentDefinition;
            if (definition != null)
                yield return Number("ore-radius", "Ore detection radius (m)", detector.Range, 0,
                    definition.Range, detector.UpdateRange);
            yield return Toggle("ore-filter", "Ore filter selector", detector.Filter, value => detector.Filter = value);
            if (detector.Filter && definition != null)
            {
                var processor = DefinitionManager.Instance.GetPostProcessor<VoxelMaterialGameDefinitionPostProcessor>();
                var ores = definition.DetectableOreMaterials.Select(processor.Get)
                    .Where(material => material?.YieldType != null)
                    .GroupBy(material => material.YieldType.Guid)
                    .Select(group => (Item: group.First().YieldType,
                        Variants: group.SelectMany(material => material.VoxelMaterialDefinition).Distinct().ToArray()))
                    .ToArray();
                int included = ores.Count(material => !material.Variants.Any(detector.BlackListedMaterials.Contains));
                foreach (var (item, variants) in ores)
                {
                    bool detected = !variants.Any(detector.BlackListedMaterials.Contains);
                    yield return Choice($"ore-material-{item.Guid:N}", $"Detect {item.DisplayName.EvaluateText()}",
                        detected ? "On" : "Off", detected && included <= 1 ? ["On"] : ["On", "Off"], choice =>
                        {
                            foreach (var variant in variants)
                            {
                                if (choice == "On") detector.BlackListedMaterials.Remove(variant);
                                else if (!detector.BlackListedMaterials.Contains(variant)) detector.BlackListedMaterials.Add(variant);
                            }
                        });
                }
            }
            yield return Toggle("ore-broadcast", "Broadcast with antenna", ore.Broadcast, value => ore.Broadcast = value);
        }
        if (entity.TryGet<AntennaComponent>() is { } antenna)
        {
            yield return Text("antenna-message", "Custom message", antenna.CustomMessage.RawText ?? "", 1024,
                value => antenna.CustomMessage = new LocalizableText(value));
            yield return Toggle("antenna-broadcast-message", "Broadcast custom message", antenna.BroadcastCustomMessage,
                value => antenna.BroadcastCustomMessage = value);
        }
        if (entity.TryGet<RespawnPointComponent>() is { } respawn)
            yield return Text("respawn-name", "Respawn point name", respawn.DisplayNameOverride.RawText ?? "", 128,
                value => respawn.DisplayNameOverride = new LocalizableText(value));

        if (entity.TryGet<LcdMultiPanelComponent>() is { } lcd)
        {
            for (int index = 0; index < lcd.SurfaceCount; index++)
            {
                int surface = index;
                var state = lcd.GetSurfaceState(surface);
                string name = lcd.GetSurfaceEffectiveDisplayName(surface);
                string prefix = $"LCD {surface + 1} ({name})";
                var text = Text($"lcd-{surface}-text", prefix + " text", state.Text ?? "", 16384,
                    value => lcd.SetSurfaceText(surface, value));
                var resolution = lcd.Definition.Surfaces[surface].Resolution;
                yield return text with
                {
                    Setting = text.Setting with { SurfaceWidth = (int)resolution.X, SurfaceHeight = (int)resolution.Y,
                        SupportsLocalImages = NativeLcdImages.SupportsLocalImages }
                };
                yield return Text($"lcd-{surface}-name", prefix + " name", state.DisplayName ?? "", 128,
                    value => lcd.SetSurfaceDisplayName(surface, value));
                yield return EnumChoice($"lcd-{surface}-content", prefix + " content", state.Content,
                    value => lcd.SetSurfaceContent(surface, value));
                yield return Number($"lcd-{surface}-font-size", prefix + " font size", state.FontSize, 0.01f, 100,
                    value => lcd.SetSurfaceFontSize(surface, value));
                yield return Number($"lcd-{surface}-padding", prefix + " padding", state.Padding, 0, 100,
                    value => lcd.SetSurfacePadding(surface, value));
                yield return Number($"lcd-{surface}-image-interval", prefix + " image interval (s)", state.ImageIntervalSeconds, 0, 3600,
                    value => lcd.SetSurfaceImageInterval(surface, value));
                yield return EnumChoice($"lcd-{surface}-horizontal", prefix + " horizontal alignment", state.HorizontalAlignment,
                    value => lcd.SetSurfaceHorizontalAlignment(surface, value));
                yield return EnumChoice($"lcd-{surface}-vertical", prefix + " vertical alignment", state.VerticalAlignment,
                    value => lcd.SetSurfaceVerticalAlignment(surface, value));
                yield return EnumChoice($"lcd-{surface}-orientation", prefix + " orientation", state.Orientation,
                    value => lcd.SetSurfaceOrientation(surface, value));
                yield return Toggle($"lcd-{surface}-aspect", prefix + " preserve aspect ratio", state.PreserveAspectRatio,
                    value => lcd.SetSurfacePreserveAspectRatio(surface, value));
                yield return ColorText($"lcd-{surface}-background", prefix + " background color (#RRGGBB)",
                    state.BackgroundColor, color => lcd.SetSurfaceBackgroundColor(surface, color));
                yield return ColorText($"lcd-{surface}-text-color", prefix + " text color (#RRGGBB)",
                    state.TextColor, color => lcd.SetSurfaceTextColor(surface, color));
                foreach (var option in BindLcdCatalog(lcd, surface, state, prefix))
                    yield return option;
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
            if (block.Grid.Entity.TryGet<GridSpeedLimitComponent>() is { } speedLimit)
                yield return Toggle("grid-speed-limit", "Speed limit", speedLimit.SpeedLimitEnabled,
                    value => speedLimit.SpeedLimitEnabled = value);
        }
        if (entity.TryGet<SilentModeComponent>() is { } sound)
            yield return Toggle("silent", "Silent mode", sound.Silent, value => sound.Silent = value);
        if (entity.TryGet<SoundBlockServerComponent>() is { } speaker)
        {
            yield return Number("sound-volume", "Volume (%)", speaker.Volume * 100, 0, 100,
                value => speaker.Volume = value / 100);
            yield return Toggle("sound-repeat", "Looping", speaker.Looping, value => speaker.Looping = value);
            if (speaker.Looping)
                yield return PreciseNumber("sound-loop-delay", "Loop delay (s)", speaker.LoopDelay.TotalSeconds, 0, 3600,
                    value => speaker.LoopDelay = TimeSpan.FromSeconds(value));
            yield return Toggle("sound-random", "Random playback", speaker.Random, value => speaker.Random = value);
            bool local = LocalAudio.Assigned(block), playing = speaker.IsPlaying || LocalAudio.Playing(block);
            if (speaker.Sounds.Count > 0 || playing || local)
                yield return Choice("sound-playback", "Playback", playing ? "Playing" : "Stopped",
                    playing ? ["Stop"] : ["Play"], value =>
                    {
                        if ((local || LocalAudio.Playing(block)) && !speaker.IsPlaying) LocalAudio.Set(block, value == "Play");
                        else if (value == "Play") speaker.RequestPlay();
                        else speaker.RequestStop();
                    });
            if (SoundDefinitionField?.GetValue(speaker) is SoundBlockDefinition definition)
            {
                var sounds = definition.AvailableEvents.DistinctBy(entry => entry.AudioEvent).ToArray();
                var chosen = sounds.Where(entry => speaker.Sounds.Contains(entry.AudioEvent)).ToArray();
                var available = sounds.Where(entry => !speaker.Sounds.Contains(entry.AudioEvent)).ToArray();
                if (available.Length > 0)
                    yield return CatalogChoice("sound-add", "Add sound", $"{speaker.Sounds.Count} selected",
                        available.ToDictionary(entry => entry.AudioEvent.ToString(), entry => entry.DisplayName.EvaluateText()),
                        value => speaker.Sounds.Add(available.First(entry => entry.AudioEvent.ToString() == value).AudioEvent));
                if (chosen.Length > 0)
                {
                    yield return CatalogChoice("sound-remove", "Remove sound",
                        string.Join(", ", chosen.Select(entry => entry.DisplayName.EvaluateText())),
                        chosen.ToDictionary(entry => entry.AudioEvent.ToString(), entry => entry.DisplayName.EvaluateText()),
                        value =>
                        {
                            var audio = chosen.First(entry => entry.AudioEvent.ToString() == value).AudioEvent;
                            speaker.StopIfPlaying(audio);
                            speaker.Sounds.Remove(audio);
                        });
                    yield return Choice("sound-clear", "Sound playlist", $"{speaker.Sounds.Count} selected", ["Clear playlist"],
                        _ => speaker.ClearState());
                }
            }
        }
        if (entity.TryGet<ItemEjectorComponent>() is { } ejector)
            yield return Toggle("eject", "Eject items", ejector.IsEnabled, value => ejector.IsEnabled = value);
        if (entity.TryGet<FilterComponent>() is { } filter)
        {
            yield return Toggle("filter-directed", "Directed flow", filter.IsDirected, value => filter.IsDirected = value);
            yield return Toggle("filter-whitelist", "Whitelist", filter.IsWhitelist, value => filter.IsWhitelist = value);
            yield return Toggle("filter-drain", "Drain all", filter.DrainAll, value => filter.DrainAll = value);
            yield return Toggle("filter-reverse", "Allow opposite flow", filter.AllowOppositeFlow, value => filter.AllowOppositeFlow = value);
            foreach (var option in BindSorterItems(filter))
                yield return option;
        }
        if (entity.TryGet<ResourceContainerComponent>() is { } storage && (double)storage.MaxChargeValue > 0)
        {
            var amount = (double)storage.CurrentChargeValue;
            var capacity = (double)storage.MaxChargeValue;
            var flow = (double)storage.CurrentChargeFlowRate;
            yield return Readout("resource-stored", "Stored resource",
                $"{amount:N2} / {capacity:N2} {storage.ResourceType.StorageUnits} ({amount / capacity:P0})");
            yield return Readout("resource-flow", "Storage flow", flow switch
            {
                > 0 => $"Filling at {flow:N2} {storage.ResourceType.FlowRateUnits}",
                < 0 => $"Draining at {-flow:N2} {storage.ResourceType.FlowRateUnits}",
                _ => "Idle"
            });
        }
        if (entity.TryGet<WindTurbineComponent>() is { } turbine &&
            turbine.Data.TryGet<WindTurbineComponent.WindTurbineDynamicData>(out var wind))
        {
            yield return Readout("wind-clearance", "Clearance effectiveness", wind.ClearanceMultiplier.ToString("P0"));
            yield return Readout("wind-density", "Air density effectiveness", wind.AirDensityScaled.ToString("P0"));
            yield return Readout("wind-weather", "Wind effectiveness", wind.WeatherMultiplier.ToString("P0"));
            if (turbine.Data.TryGet<WindTurbineComponent.WindTurbinePlacementData>(out var placement))
            {
                yield return Readout("wind-height", "Ground height effectiveness", placement.GroundDistanceScaled.ToString("P0"));
                var total = placement.GroundDistanceScaled * wind.WeatherMultiplier * wind.ClearanceMultiplier * wind.AirDensityScaled;
                yield return Readout("wind-efficiency", "Total effectiveness", total.ToString("P0"));
            }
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
            if (generator.Definition.SupportedGravityShapes.Length > 1)
                yield return Choice("gravity-shape", "Gravity shape", generator.GravityShape.ToString(),
                    generator.Definition.SupportedGravityShapes.Select(shape => shape.ToString()).ToArray(),
                    value => generator.GravityShape = Enum.Parse<Keen.VRage.Core.Game.GameSystems.Gravity.GravityShapeType>(value));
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
            if (PistonDefinitionField?.GetValue(piston) is PistonDefinition definition)
            {
                yield return Number("piston-velocity", "Piston velocity (m/s)", piston.Velocity,
                    definition.VelocityMin, definition.VelocityMax, piston.SetVelocity);
                yield return Number("piston-direct-velocity", "Piston direct control velocity (m/s)", piston.DirectControlVelocity,
                    definition.VelocityMin, definition.VelocityMax, piston.SetDirectControlVelocity);
                yield return Number("piston-force", "Piston force", piston.Force, 0, definition.ForceMax, piston.SetForce);
            }
            yield return Number("piston-motor-tau", "Piston motor response (tau)", piston.MotorTau, 0, 1.5f, piston.SetMotorTau);
            yield return Number("piston-motor-damping", "Piston motor damping", piston.MotorDamping, 0, 1.5f, piston.SetMotorDamping);
            yield return Number("piston-motor-constant-recovery", "Piston constant recovery velocity",
                piston.MotorConstantRecoveryVelocity, 0, 1.5f, piston.SetMotorConstantRecoveryVelocity);
            yield return Number("piston-motor-proportional-recovery", "Piston proportional recovery velocity",
                piston.MotorProportionalRecoveryVelocity, 0, 1, piston.SetMotorProportionalRecoveryVelocity);
            yield return Toggle("piston-lock", "Piston lock", piston.Locked, piston.SetLocked);
            yield return Number("piston-minimum", "Minimum piston extension", piston.LocalDistanceMin,
                piston.DistanceMin, piston.LocalDistanceMax, piston.SetLocalDistanceMin);
            yield return Number("piston-maximum", "Maximum piston extension", piston.LocalDistanceMax,
                piston.LocalDistanceMin, piston.DistanceMax, piston.SetLocalDistanceMax);
        }
        if (entity.TryGet<HingeComponent>() is { } hinge)
        {
            if (HingeDefinitionField?.GetValue(hinge) is HingeDefinition definition)
            {
                yield return Number("hinge-velocity", "Hinge / rotor velocity (rad/s)", hinge.Velocity,
                    definition.VelocityMin, definition.VelocityMax, hinge.SetVelocity);
                yield return Number("hinge-direct-velocity", "Hinge / rotor direct control velocity (rad/s)",
                    hinge.DirectControlVelocity, definition.VelocityMin, definition.VelocityMax, hinge.SetDirectControlVelocity);
                yield return Number("hinge-force", "Hinge / rotor force", hinge.Force, 0, definition.ForceMax, hinge.SetForce);
                if (definition.SupportsVerticalOffset)
                    yield return Number("hinge-offset", "Rotor displacement", hinge.VerticalOffset,
                        definition.VerticalOffsetMin, definition.VerticalOffsetMax, hinge.SetVerticalOffset);
            }
            yield return Number("hinge-motor-tau", "Hinge / rotor motor response (tau)", hinge.MotorTau, 0, 1.5f, hinge.SetMotorTau);
            yield return Number("hinge-motor-damping", "Hinge / rotor motor damping", hinge.MotorDamping, 0, 1.5f, hinge.SetMotorDamping);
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
        if (entity.TryGet<ToppedMechanicalBlockComponent>() is { } mechanicalTop)
            yield return Choice("mechanical-top", "Mechanical head", mechanicalTop.IsConnected ? "Attached" : "Detached",
                mechanicalTop.IsConnected ? ["Detach"] : ["Attach", "Spawn head"], value =>
                {
                    if (value == "Detach") mechanicalTop.RequestDetachTop();
                    else if (value == "Attach") mechanicalTop.RequestAttachTop();
                    else mechanicalTop.RequestSpawnTop();
                });
        if (entity.TryGet<TimerBlockServerComponent>() is { } timer)
        {
            if (TimerDefinitionField?.GetValue(timer) is TimerBlockDefinition definition)
                yield return PreciseNumber("timer-duration", "Timer duration (s)", timer.Duration.TotalSeconds,
                    definition.DurationMin.TotalSeconds, definition.DurationMax.TotalSeconds,
                    value => timer.Duration = TimeSpan.FromSeconds(value));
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
        if (entity.TryGet<TimerExplosiveBlockComponent>() is { } warhead)
        {
            yield return Toggle("warhead-armed", "Armed", warhead.Armed,
                armed => { if (armed) warhead.Arm(); else warhead.Disarm(); });
            if (WarheadCountdownField?.GetValue(warhead) is TimeSpan duration)
                yield return PreciseNumber("warhead-delay", "Countdown duration (s)", duration.TotalSeconds,
                    1, 3600, seconds => warhead.SetNewCountdownTime(TimeSpan.FromSeconds(seconds)));
            if (warhead.Armed || warhead.CountdownActive)
                yield return Choice("warhead-countdown", "Countdown", warhead.CountdownActive ? "Running" : "Stopped",
                    warhead.CountdownActive ? ["Stop"] : ["Start"],
                    action => { if (action == "Stop") warhead.StopCountdown(); else warhead.StartCountdown(); });
        }
    }

    private static IEnumerable<Binding> BindSorterItems(FilterComponent filter)
    {
        var selected = filter.FilteredItems ?? [];
        var items = DefinitionManager.Instance.GetDefinitionsOfType<ItemDefinition>()
            .Concat(selected).DistinctBy(item => item.Guid)
            .ToDictionary(item => item.Guid.ToString("N"));
        Dictionary<string, string> Catalog(IEnumerable<ItemDefinition> definitions) => definitions
            .Select(item => (Id: item.Guid.ToString("N"), Name: item.DisplayName.EvaluateText()))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(item => item.Id, item => item.Name, StringComparer.Ordinal);

        yield return Readout("filter-item-count", "Conveyor filter", $"{selected.Count} items selected");
        var additions = Catalog(items.Values.Where(item => !selected.Contains(item)));
        if (additions.Count > 0)
            yield return CatalogChoice("filter-item-add", "Add filter item", "", additions, key => Update(items[key], true));
        var removals = Catalog(selected);
        if (removals.Count > 0)
            yield return CatalogChoice("filter-item-remove", "Remove filter item", "", removals, key => Update(items[key], false));

        void Update(ItemDefinition item, bool add)
        {
            var updated = new HashSet<ItemDefinition>(filter.FilteredItems ?? []);
            if (add) updated.Add(item);
            else updated.Remove(item);
            filter.SetNewFilter(updated, filter.IsWhitelist);
        }
    }

    private static IEnumerable<Binding> BindLcdCatalog(LcdMultiPanelComponent lcd, int surface,
        LcdPanelSurfaceState state, string prefix)
    {
        if (!DefinitionManager.Instance.TryGetConfiguration<LcdCoreConfiguration>(out var configuration)) yield break;
        var fonts = configuration.Fonts.Distinct().ToDictionary(font => ResourceId(font));
        if (fonts.Count > 0)
        {
            string selected = ResourceId(state.Font);
            yield return CatalogChoice($"lcd-{surface}-font", prefix + " font", fonts.ContainsKey(selected) ? selected : "Default",
                fonts.ToDictionary(pair => pair.Key, pair => AssetName(pair.Value)),
                choice => lcd.SetSurfaceFont(surface, fonts[choice]));
        }

        var images = configuration.Images.Distinct().ToDictionary(image => ResourceId(image));
        var assigned = state.Images ?? [];
        if (images.Count > 0)
            yield return CatalogChoice($"lcd-{surface}-image-add", prefix + " add image", $"{assigned.Length} in rotation",
                images.ToDictionary(pair => pair.Key, pair => AssetName(pair.Value)),
                choice => lcd.SetSurfaceImages(surface, [.. (lcd.GetSurfaceState(surface).Images ?? []), images[choice]]));
        if (assigned.Length > 0)
        {
            var slots = assigned.Select((image, index) => (Id: $"{index}/{ResourceId(image)}", Label: $"{index + 1}. {AssetName(image)}"))
                .ToDictionary(slot => slot.Id, slot => slot.Label);
            yield return CatalogChoice($"lcd-{surface}-image-remove", prefix + " remove image", $"{assigned.Length} in rotation",
                slots, choice =>
                {
                    int index = int.Parse(choice.AsSpan(0, choice.IndexOf('/')), CultureInfo.InvariantCulture);
                    var current = lcd.GetSurfaceState(surface).Images ?? [];
                    if (index < current.Length && choice == $"{index}/{ResourceId(current[index])}")
                        lcd.SetSurfaceImages(surface, current.Where((_, position) => position != index).ToArray());
                });
        }
    }

    private static string ResourceId(IResourceHandle handle) => handle.Key.ToString("X32");

    private static string AssetName<T>(ResourceHandle<T> handle) where T : class, IAsset =>
        handle.TryGetFileHandle(out var file) ? Path.GetFileNameWithoutExtension(file.Path) : handle.ToString();

    private static Binding ColorText(string id, string label, ColorSRGB value, Action<ColorSRGB> apply) =>
        new(new(id, label, $"#{value.R:X2}{value.G:X2}{value.B:X2}", TextLimit: 7), input =>
        {
            uint rgb = uint.Parse(input.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            apply(new ColorSRGB((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, value.A));
        }, input => input.Length == 7 && input[0] == '#' &&
            uint.TryParse(input.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _));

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

    private static Binding Readout(string id, string label, string value) =>
        Choice(id, label, value, [], _ => { });

    private static Binding CatalogChoice(string id, string label, string value,
        Dictionary<string, string> choices, Action<string> apply) =>
        new(new(id, label, value, choices.Keys.ToArray(), ChoiceLabels: choices), apply);

    private static Binding Toggle(string id, string label, bool value, Action<bool> apply) =>
        Choice(id, label, value ? "On" : "Off", ["On", "Off"], choice => apply(choice == "On"));

    private static Binding Text(string id, string label, string value, int limit, Action<string> apply) =>
        new(new(id, label, value, TextLimit: limit), apply);

    private static Binding EnumChoice<T>(string id, string label, T value, Action<T> apply) where T : struct, Enum =>
        Choice(id, label, value.ToString(), Enum.GetNames<T>(), choice => apply(Enum.Parse<T>(choice)));

    private static Binding Number(string id, string label, float value, double min, double max, Action<float> apply) =>
        new(new(id, label, value.ToString("G9", CultureInfo.InvariantCulture), Minimum: min, Maximum: max),
            input => apply(float.Parse(input, NumberStyles.Float, CultureInfo.InvariantCulture)));

    private static Binding PreciseNumber(string id, string label, double value, double min, double max, Action<double> apply) =>
        new(new(id, label, value.ToString("R", CultureInfo.InvariantCulture), Minimum: min, Maximum: max),
            input => apply(double.Parse(input, NumberStyles.Float, CultureInfo.InvariantCulture)));
}

