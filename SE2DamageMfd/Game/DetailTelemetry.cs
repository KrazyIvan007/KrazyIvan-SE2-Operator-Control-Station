using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.GameSystems.ProjectileSystems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.Game2.Simulation.WorldObjects.Tools.Voxels;
using Keen.Game2.Simulation.WorldObjects.Weapons;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

[FeatureDeclarations]
internal static class DetailTelemetry
{
    private const double StandardGravity = 9.80665;
    private const double ScanBudgetMilliseconds = 8;
    private static readonly FieldInfo? WeaponDefinition = PrivateField<ProjectileWeaponBaseComponent>("_definition");
    private static readonly FieldInfo? WeaponInventory = PrivateField<ProjectileWeaponComponent>("_inventory");
    private static readonly FieldInfo? AmmoDefinitions = PrivateField<ProjectileWeaponBaseComponent>("_ammoDefinitions");
    private static readonly FieldInfo? HingeDefinitionField = PrivateField<HingeComponent>("_definition");
    private static readonly FieldInfo? PistonDefinitionField = PrivateField<PistonComponent>("_definition");
    private static readonly ConditionalWeakTable<DrillComponent, Pulse> RecentCollection = new();
    private static readonly ConditionalWeakTable<ProjectileWeaponBaseComponent, Pulse> RecentFire = new();
    private static readonly Dictionary<string, double> MechanicalPositions = new(StringComparer.Ordinal);
    private static SupplySample? _battery;
    private static SupplySample? _fuel;
    private static CubeGridComponent? _previousGrid;
    private static Feature? _collectionHook;
    private static Feature? _fireHook;

    [ThreadStatic]
    private static DrillComponent? _drill;

    private sealed class Pulse
    {
        internal long LastTick;
        internal long LastAttempt;
    }

    private sealed record SupplySample(double Amount, double Capacity, long Timestamp, double? DrainPerSecond);

    public static void Declare()
    {
        _collectionHook = Feature.Define("Observed drill inventory collection", feature =>
        {
            feature.Prefix(typeof(DrillComponent), "Drill", typeof(DetailTelemetry), nameof(BeginDrill), args: [typeof(bool)]);
            feature.Postfix(typeof(DrillComponent), "Drill", typeof(DetailTelemetry), nameof(EndDrill), args: [typeof(bool)]);
            feature.Postfix(typeof(InventoryComponent), nameof(InventoryComponent.AddItemByDef), typeof(DetailTelemetry),
                nameof(ObserveOre), args: [typeof(ItemDefinition), typeof(int?), typeof(FixedPoint), typeof(bool)]);
        });
        _fireHook = Feature.Define("Observed shots fired", feature =>
            feature.Postfix(typeof(ProjectileWeaponBaseComponent), "ShotFired", typeof(DetailTelemetry), nameof(ObserveFire)));
    }

    private static void BeginDrill(DrillComponent __instance, out DrillComponent? __state)
    {
        __state = _drill;
        _drill = __instance;
    }

    private static void EndDrill(DrillComponent? __state) => _drill = __state;

    private static void ObserveOre(InventoryComponent __instance, FixedPoint __result)
    {
        if (_drill is not { } drill || !ReferenceEquals(drill.Entity, __instance.Entity)) return;
        var pulse = RecentCollection.GetValue(drill, static _ => new Pulse());
        long now = Environment.TickCount64;
        Volatile.Write(ref pulse.LastAttempt, now);
        if ((double)__result > 0)
            Volatile.Write(ref pulse.LastTick, now);
    }

    private static void ObserveFire(ProjectileWeaponBaseComponent __instance) =>
        Volatile.Write(ref RecentFire.GetValue(__instance, static _ => new Pulse()).LastTick, Environment.TickCount64);

    internal static DetailReport Capture(
        CubeGridComponent grid, BlockOctreeComponent? serverBlocks,
        double battery, double batteryMax, double hydrogen, double hydrogenMax,
        double? altitudeAgl = null, bool systemsRequested = true, bool combatRequested = true, bool miningRequested = true,
        LcdBlockReadings? lcdBlocks = null)
    {
        if (!ReferenceEquals(grid, _previousGrid))
        {
            _previousGrid = grid;
            _battery = _fuel = null;
            MechanicalPositions.Clear();
        }

        long now = Environment.TickCount64;
        var simulationGrid = serverBlocks?.Entity.TryGet<CubeGridComponent>();
        var physicsGrid = simulationGrid ?? grid;
        var flight = systemsRequested ? ReadFlight(physicsGrid, altitudeAgl) : new(null, null, null, null, "");
        var batteryState = systemsRequested ? ReadSupply(ref _battery, battery, batteryMax, now) : new(null, "");
        var hydrogenState = systemsRequested ? ReadSupply(ref _fuel, hydrogen, hydrogenMax, now) : new(null, "");
        var mechanisms = new List<MechanismDetail>();
        var weapons = new List<WeaponDetail>();
        var drills = new List<DrillDetail>();
        var storage = serverBlocks ?? grid.Entity.TryGet<BlockOctreeComponent>();
        string? status = storage == null ? "Waiting for active grid" : null;
        if (storage != null)
        {
            long started = Stopwatch.GetTimestamp();
            foreach (var block in storage.GetAllCubeBlocks())
            {
                if (OverBudget(started))
                {
                    status = "Some blocks unavailable · scan budget";
                    lcdBlocks?.IncompleteDetailScan();
                    break;
                }
                if (block is null) continue;

                var entity = block.Entity;
                var cell = block.AABB.Min;
                string id = $"{cell.X},{cell.Y},{cell.Z}";
                if (systemsRequested && entity.TryGet<MagneticBlockComponent>() is { } magnetic)
                {
                    string name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
                    mechanisms.Add(new(id, name, "Landing Gear", "", $"{PowerState(block)} · {(magnetic.IsLocked ? "Locked" : magnetic.ReadyToLockEntity != null ? "Ready to lock" : "Unlocked")}"));
                }
                if (systemsRequested && entity.TryGet<MechanicalBlockComponent>() is { } mechanical)
                {
                    string name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
                    if (ReadMechanism(block, mechanical, id, name) is { } detail)
                    {
                        mechanisms.Add(detail);
                        if (serverBlocks != null) lcdBlocks?.Mechanism(block, detail);
                    }
                }
                if (combatRequested && entity.TryGet<ProjectileWeaponBaseComponent>() is { } weapon)
                {
                    string name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
                    weapons.Add(ReadWeapon(weapon, id, name, physicsGrid, simulationGrid != null, now, started));
                }
                if (miningRequested && entity.TryGet<DrillComponent>() is { } drill)
                {
                    string name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
                    string action = drill.CurrentAction.ToString();
                    bool running = action != "None";
                    bool? collecting = !running || !drill.IsDrillingVoxels || action == "Secondary"
                        ? false : CollectionState(drill, now);
                    drills.Add(new(name, id, running, collecting));
                    if (serverBlocks != null)
                        lcdBlocks?.Status("Drills", block, true, collecting == true ? "Collecting" : running ? "Running" : "Idle");
                }
            }
        }
        return new(flight, batteryState, hydrogenState, mechanisms.ToArray(), weapons.ToArray(), drills.ToArray(), status);
    }

    private static bool? CollectionState(DrillComponent drill, long now)
    {
        if (_collectionHook?.On != true || !RecentCollection.TryGetValue(drill, out var pulse)) return null;
        long success = Volatile.Read(ref pulse.LastTick);
        if (success > 0 && now - success <= 2300) return true;
        long attempt = Volatile.Read(ref pulse.LastAttempt);
        return attempt > 0 && now - attempt <= 2300 ? false : null;
    }

    private static MechanismDetail? ReadMechanism(CubeBlockComponent block, MechanicalBlockComponent component, string id, string name)
    {
        string power = PowerState(block);
        string attached = component.IsConnected ? "Attached" : "Detached";
        switch (component)
        {
            case ConnectorComponent:
                return new(id, name, "Connectors", "", $"{power} · {(component.IsConnected ? "Locked" : "Unlocked")}");
            case PistonComponent piston:
                var travel = PistonDefinitionField?.GetValue(piston) is PistonDefinition definition
                    ? $" / {definition.DistanceMax:0.00} m" : "";
                return new(id, name, "Pistons", $"{piston.CurrentPosition:0.00} m{travel}",
                    $"{power} · {(piston.Locked ? "Locked" : "Unlocked")} · {Motion(id + "P", piston.CurrentPosition)} · {attached}");
            case HingeComponent hinge:
                string category = HingeDefinitionField?.GetValue(hinge) is HingeDefinition { WrapAngle: true } ? "Rotors" : "Hinges";
                double? angle = hinge.Data.TryGet<HingeComponent.HingeData>(out var data) ? data.CurrentAngle * 180 / Math.PI : null;
                return new(id, name, category, angle.HasValue ? $"{angle:0.0}°" : "N/A",
                    $"{power} · {(hinge.Locked ? "Locked" : "Unlocked")} · {Motion(id + "H", angle)} · {attached}");
            default:
                return null;
        }
    }

    private static string PowerState(CubeBlockComponent block) =>
        block.Entity.TryGet<PowerableBlockComponent>() is { } powerable
            ? powerable.Enabled ? "On" : "Off" : "Power N/A";

    private static string Motion(string id, double? value)
    {
        if (value is not double finite || !double.IsFinite(finite))
        {
            MechanicalPositions.Remove(id);
            return "Motion N/A";
        }
        bool hasPrevious = MechanicalPositions.TryGetValue(id, out var previous);
        MechanicalPositions[id] = finite;
        return !hasPrevious ? "Motion N/A" : Math.Abs(finite - previous) > .001 ? "Moving" : "Stopped";
    }

    private static WeaponDetail ReadWeapon(
        ProjectileWeaponBaseComponent weapon, string id, string name,
        CubeGridComponent grid, bool authoritative, long now, long started)
    {
        bool recentlyFired = RecentFire.TryGetValue(weapon, out var pulse) && now - Volatile.Read(ref pulse.LastTick) <= 1600;
        bool hasData = weapon.Data.TryGet<ProjectileWeaponBaseComponent.ProjectileWeaponData>(out var data);
        double? loaded = hasData && !data.HasUnlimitedAmmo ? Math.Max(0, data.Ammo) : null;
        bool? firing = _fireHook?.On == true ? recentlyFired : hasData ? weapon.IsShooting && loaded is > 0 : null;
        if (!authoritative || weapon is not ProjectileWeaponComponent || !hasData || data.HasUnlimitedAmmo ||
            WeaponDefinition?.GetValue(weapon) is not ProjectileWeaponBaseDefinition definition ||
            AmmoDefinitions?.GetValue(weapon) is not AmmoDefinitionsConfiguration config ||
            WeaponInventory?.GetValue(weapon) is not InventoryComponent own)
            return new(name, id, loaded, null, null, firing);

        double reserve = 0, cargo = 0;
        bool capacityKnown = true;
        bool cargoKnown = true;
        foreach (var ammo in definition.AmmoTypes)
        {
            if (OverBudget(started))
                return new(name, id, loaded, null, null, firing);
            if (!config.AmmoTypes.TryGetValue(ammo, out var ammoDefinition))
            {
                capacityKnown = false;
                continue;
            }
            reserve += RoundCount(own, ammo, ammoDefinition.Capacity);
            if (own.ConveyorSystem == null) continue;
            foreach (var inventory in ConveyorSystemComponent.IterateReachableInventories(
                own, ammo, followEdgeDirection: false, mustContainTheItem: true))
            {
                if (OverBudget(started))
                {
                    cargoKnown = false;
                    break;
                }
                if (!ReferenceEquals(inventory, own) &&
                    ReferenceEquals(inventory.Entity.TryGet<CubeBlockComponent>()?.Grid, grid))
                    cargo += RoundCount(inventory, ammo, ammoDefinition.Capacity);
            }
        }
        return new(name, id, loaded, capacityKnown ? reserve : null, capacityKnown && cargoKnown ? cargo : null, firing);
    }

    private static double RoundCount(InventoryComponent inventory, ItemDefinition ammo, int capacity) =>
        (double)inventory.CountItem(ammo) * capacity;

    private static FlightDetail ReadFlight(CubeGridComponent grid, double? agl)
    {
        var context = grid.Data;
        var transform = context.GetWorldTransform();
        var inverse = Quaternion.Inverse(transform.Orientation);
        Vector3D? gravityWorld = context.TryGet<GravityEffectData>(out var gravityData)
            ? new Vector3D(gravityData.GravitySum)
            : null;
        var gravity = gravityWorld is { } g ? Vector3D.Transform(g, inverse) : (Vector3D?)null;
        double? localG = gravity?.Length() / StandardGravity;
        double? mass = context.TryGet<RigidBodyMassProperties>(out var massData) &&
            massData.Mass > 0 && float.IsFinite(massData.Mass) ? massData.Mass : null;

        if (!mass.HasValue || gravity is not { } localGravity || !context.TryGet<MaxThrustData>(out var thrust) ||
            grid.Entity.TryGet<GridPhysicsComponent>() is not { } physics ||
            physics.GridMotionType != BodyArgs.Motion.Dynamic)
            return new(mass, localG, null, null, "N/A");

        var velocity = context.TryGet<RigidBodyData>(out var body)
            ? Vector3D.Transform(new Vector3D(body.LinearVelocity), inverse)
            : (Vector3D?)null;
        var min = ToMagnitudes(thrust.Braking.Negative) / mass.Value;
        var max = ToMagnitudes(thrust.Braking.Positive) / mass.Value;
        var minLift = ToMagnitudes(thrust.Regular.Negative) / mass.Value;
        var maxLift = ToMagnitudes(thrust.Regular.Positive) / mass.Value;
        double? stop = null;
        if (velocity is { } v)
        {
            double speed = v.Length();
            if (speed < .05) stop = 0;
            else if (DirectionalBrake(-v / speed, localGravity, min, max) is > .0001 and var decel)
                stop = speed * speed / (2 * decel);
        }

        double strength = localGravity.Length();
        if (strength < .001) return new(mass, localG, stop, null, "No gravity");

        var up = -localGravity / strength;
        double ratio = Math.Min(HoldRatio(localGravity.X, minLift.X, maxLift.X),
            Math.Min(HoldRatio(localGravity.Y, minLift.Y, maxLift.Y), HoldRatio(localGravity.Z, minLift.Z, maxLift.Z)));
        double? margin = double.IsFinite(ratio) ? (ratio - 1) * 100 : null;
        string status = ratio >= 1 ? "Mass OK" : "Insufficient Lift";
        if (ratio < 1 && agl is > 0 && velocity is { } descent)
        {
            double downwardSpeed = -Vector3D.Dot(descent, up);
            // This is an optimistic projection. A crash warning is warranted only if even
            // maximum vertical braking at the current attitude cannot arrest the descent.
            double upAcceleration = Vector3D.Dot(up,
                new Vector3D(up.X >= 0 ? maxLift.X : -minLift.X, up.Y >= 0 ? maxLift.Y : -minLift.Y,
                    up.Z >= 0 ? maxLift.Z : -minLift.Z)) - strength;
            if (downwardSpeed > .5 && (upAcceleration > .0001
                ? downwardSpeed * downwardSpeed / (2 * upAcceleration) >= agl.Value
                : agl.Value / downwardSpeed < 5))
                status = "WARNING: Thrust Capacity Exceeded, Crash Imminent";
        }
        return new(mass, localG, stop, margin, status);
    }

    private static Vector3D ToMagnitudes(Vector3 value) => new(Math.Abs(value.X), Math.Abs(value.Y), Math.Abs(value.Z));

    private static double HoldRatio(double gravity, double negative, double positive) =>
        gravity < -.0001 ? positive / -gravity : gravity > .0001 ? negative / gravity : double.PositiveInfinity;

    private static double DirectionalBrake(Vector3D direction, Vector3D gravity, Vector3D negative, Vector3D positive)
    {
        double min = 0, max = double.PositiveInfinity;
        if (!Intersect(direction.X, gravity.X, negative.X, positive.X, ref min, ref max) ||
            !Intersect(direction.Y, gravity.Y, negative.Y, positive.Y, ref min, ref max) ||
            !Intersect(direction.Z, gravity.Z, negative.Z, positive.Z, ref min, ref max))
            return 0;
        return max >= min && double.IsFinite(max) ? max : 0;

        static bool Intersect(double axis, double acceleration, double negative, double positive, ref double min, ref double max)
        {
            if (Math.Abs(axis) < .000001) return acceleration >= -positive && acceleration <= negative;
            double a = (acceleration - negative) / axis, b = (acceleration + positive) / axis;
            min = Math.Max(min, Math.Min(a, b));
            max = Math.Min(max, Math.Max(a, b));
            return max >= min;
        }
    }

    private static ResourceEndurance ReadSupply(ref SupplySample? previous, double amount, double capacity, long now)
    {
        if (!double.IsFinite(amount) || !double.IsFinite(capacity) || capacity <= 0)
        {
            previous = null;
            return new(null, "N/A");
        }
        double? drain = null;
        if (previous is { } before && before.Capacity == capacity)
        {
            double elapsed = (now - before.Timestamp) / 1000.0;
            if (elapsed is > 0 and <= 8)
            {
                double observed = (before.Amount - amount) / elapsed;
                drain = before.DrainPerSecond is double historic ? .3 * observed + .7 * historic : observed;
            }
        }
        previous = new(amount, capacity, now, drain);
        if (amount <= 0) return new(0, "Empty");
        if (drain is not double rate) return new(null, "Measuring");
        double tolerance = Math.Max(.000001, capacity / 1_000_000);
        if (rate < -tolerance) return new(null, "Charging");
        if (rate <= tolerance) return new(null, "Stable");
        return new(amount / rate, "Draining");
    }

    private static FieldInfo? PrivateField<T>(string field) =>
        typeof(T).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);

    private static bool OverBudget(long timestamp) => Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds > ScanBudgetMilliseconds;
}





