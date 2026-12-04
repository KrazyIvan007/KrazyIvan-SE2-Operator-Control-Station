using Keen.Game2.Client.WorldObjects.Voxels;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Relations;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Shared.Visuals.Lights;
using Keen.VRage.Library.Mathematics;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using SE2Core;

namespace SE2DamageMfd.Game;

[FeatureDeclarations]
internal static class Hooks
{
    private static FieldInfo _observedBlock = null!;
    private static Feature _main = null!;
    private static CockpitInputHandlerComponent? _pilot;
    private static CubeGridComponent? _grid;
    private static readonly DamageTracker Tracker = new();
    private static readonly string Telemetry = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "telemetry.json");
    private static int _publishing;

    public static void Declare()
    {
        _main = Feature.Define("Flight MFD telemetry", feature =>
        {
            _observedBlock = feature.NeedField(typeof(CockpitInputHandlerComponent), "_observedBlock")!;
            feature.Postfix(typeof(CockpitInputHandlerComponent), "Activate", typeof(Hooks), nameof(Enter));
            feature.Postfix(typeof(CockpitInputHandlerComponent), "Deactivate", typeof(Hooks), nameof(Leave));
        });
    }

    private static void Enter(CockpitInputHandlerComponent __instance) => Volatile.Write(ref _pilot, __instance);

    private static void Leave(CockpitInputHandlerComponent __instance) =>
        Interlocked.CompareExchange(ref _pilot, null, __instance);

    public static void Tick() => _main?.Run(Update);

    private static void Update()
    {
        var pilot = Volatile.Read(ref _pilot);
        var cockpit = pilot == null ? null : _observedBlock.GetValue(pilot) as CubeBlockComponent;
        var grid = cockpit?.Grid;
        if (!ReferenceEquals(grid, _grid) && grid != null)
        {
            Tracker.Clear();
            _grid = grid;
            Log.Write("MFD attached to cockpit grid.");
        }
        if (grid == null && Sessions.Client == null && _grid != null)
        {
            _grid = null;
            Tracker.Clear();
        }

        Frame frame = grid == null ? Tracker.Empty("Enter a cockpit") : ReadGrid(grid, cockpit!);
        if (Interlocked.Exchange(ref _publishing, 1) != 0)
            return;

        _ = Task.Run(() =>
        {
            string staging = Telemetry + "." + Environment.ProcessId + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Telemetry)!);
                File.WriteAllText(staging, JsonSerializer.Serialize(new { ProcessId = Environment.ProcessId, CapturedUtc = DateTimeOffset.UtcNow, Frame = frame }));
                File.Move(staging, Telemetry, overwrite: true);
            }
            catch (IOException) { } // The display may have the previous frame open briefly.
            catch (Exception ex) { Log.Write($"MFD telemetry output: {ex.Message}"); }
            finally { Volatile.Write(ref _publishing, 0); }
        });
    }

    private static Frame ReadGrid(CubeGridComponent grid, CubeBlockComponent cockpit)
    {
        var blocks = grid.Entity.TryGet<BlockOctreeComponent>();
        if (blocks == null)
            return Tracker.Empty("Waiting for grid");

        var samples = new List<BlockSample>();
        var started = Stopwatch.GetTimestamp();
        var span = blocks.GetAllCubeBlocks();
        for (int i = 0; i < span.Length; i++)
        {
            if ((i & 63) == 0 && (i >= 10000 || Stopwatch.GetElapsedTime(started).TotalMilliseconds > 5))
                return Tracker.Empty("Grid exceeds scan budget");
            if (span[i] is not { } block)
                continue;

            var box = block.AABB;
            string? name = block.HealthIntegrity < .995f ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : null;
            samples.Add(new BlockSample(new CellBox(box.Min.X, box.Min.Y, box.Min.Z,
                box.Max.X, box.Max.Y, box.Max.Z), block.HealthIntegrity, name));
        }

        float[]? thrust = null;
        if (grid.Data.TryGet<MaxThrustData>(out var data))
        {
            var positive = data.Regular.Positive;
            var negative = data.Regular.Negative;
            thrust = [positive.X, Math.Abs(negative.X), positive.Y, Math.Abs(negative.Y), positive.Z, Math.Abs(negative.Z)];
        }

        var cargo = ReadCargo(grid, out var systems);
        return Tracker.Update(grid.DisplayName.ToString(), samples, thrust, cargo, ReadRadar(grid, cockpit), systems);
    }

    private static CargoReport ReadCargo(CubeGridComponent grid, out SystemStatus[] systems)
    {
        systems = [new("Local systems", "Unavailable", null)];
        var server = Sessions.Server;
        if (server == null)
            return new("Waiting for local simulation", 0, 0, []);

        var started = Stopwatch.GetTimestamp();
        var position = grid.Data.GetWorldTransform().Position;
        var name = grid.DisplayName.ToString();
        CubeGridComponent? matching = null;
        double closest = 25;
        foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return new("Cargo scan exceeds time budget", 0, 0, []);
            if (entity.TryGet<CubeGridComponent>() is not { } candidate)
                continue;
            var distance = (candidate.Data.GetWorldTransform().Position - position).LengthSquared();
            if (distance < closest && candidate.DisplayName.ToString() == name)
            {
                matching = candidate;
                closest = distance;
            }
        }

        var storage = matching?.Entity.TryGet<BlockOctreeComponent>();
        if (storage == null)
            return new("Waiting for the matching ship on the local simulation", 0, 0, []);

        var containers = new List<ContainerReport>();
        double used = 0, capacity = 0;
        double battery = 0, batteryMax = 0, fuel = 0, fuelMax = 0;
        int thrusters = 0, workingThrusters = 0, lights = 0, workingLights = 0;
        int doors = 0, openDoors = 0, movingDoors = 0;
        var electrical = Guid.Parse("bcded093-f5c0-4997-af3a-a6fbd853ad66");
        var hydrogen = Guid.Parse("a0e12811-7f81-4735-aef4-b74ef0c2d395");
        int blockIndex = 0;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if ((++blockIndex & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return new("Cargo scan exceeds time budget", 0, 0, []);
            if (block == null)
                continue;

            bool thruster = false, light = false;
            bool working = block is FunctionalBlockComponent { Working: true };
            int inventoryIndex = 0;
            foreach (var component in block.Entity.Components)
            {
                if (component is ThrusterComponent)
                    thruster = true;
                if (component is LightComponent)
                    light = true;
                if (component is DoorComponent door)
                {
                    doors++;
                    switch (door.DoorState.ToString())
                    {
                        case "Open": openDoors++; break;
                        case "Opening":
                        case "Closing": movingDoors++; break;
                    }
                }
                if (component is ResourceContainerComponent store)
                {
                    if (store.ResourceType.Guid == electrical)
                    {
                        battery += (double)store.CurrentChargeValue;
                        batteryMax += (double)store.MaxChargeValue;
                    }
                    if (store.ResourceType.Guid == hydrogen)
                    {
                        fuel += (double)store.CurrentChargeValue;
                        fuelMax += (double)store.MaxChargeValue;
                    }
                }
                if (component is not InventoryComponent inventory)
                    continue;
                var mass = inventory.Mass;
                double max = (double)mass.Max;
                double current = (double)mass.Current;
                if (max <= 0 || !double.IsFinite(max) || !double.IsFinite(current))
                    continue;

                used += current;
                capacity += max;
                var items = new List<CargoItem>();
                foreach (var item in inventory.Items)
                {
                    if ((items.Count & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                        return new("Cargo scan exceeds time budget", 0, 0, []);
                    items.Add(new(item.Definition.DisplayName.EvaluateText(), (double)item.Amount));
                }
                var cell = block.AABB.Min;
                containers.Add(new(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText(),
                    $"{cell.X}, {cell.Y}, {cell.Z} / {++inventoryIndex}", current, max, items.ToArray()));
            }
            if (thruster)
            {
                thrusters++;
                if (working) workingThrusters++;
            }
            if (light)
            {
                lights++;
                if (working) workingLights++;
            }
        }

        systems =
        [
            Stored("Battery", battery, batteryMax),
            Stored("Hydrogen", fuel, fuelMax),
            Working("Thrusters", workingThrusters, thrusters),
            Working("Lights", workingLights, lights),
            new("Doors", doors == 0 ? "None fitted" : $"{openDoors} open / {doors - openDoors - movingDoors} closed / {movingDoors} moving", null)
        ];
        return new(containers.Count == 0 ? "No item inventories on this grid" : "", used, capacity, containers.ToArray());
    }

    private static SystemStatus Stored(string name, double current, double max)
    {
        double? percent = max > 0 && double.IsFinite(current / max) ? 100 * current / max : null;
        return new(name, percent.HasValue ? $"{percent:F0}%" : "None fitted", percent);
    }

    private static SystemStatus Working(string name, int working, int total) =>
        new(name, total == 0 ? "None fitted" : $"{working} / {total} working", null);

    private static RadarReport? ReadRadar(CubeGridComponent grid, CubeBlockComponent cockpit)
    {
        const double range = 5000;
        var client = Sessions.Client;
        if (client == null)
            return null;

        var player = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        var relations = Sessions.Server?.SessionComponents.TryGet<RelationsSessionComponent>();
        var factions = Sessions.Server?.SessionComponents.TryGet<FactionsSessionComponent>();
        var transform = cockpit.Entity.Data.GetWorldTransform();
        var inverse = Quaternion.Inverse(transform.Orientation);
        var ownShip = grid.GetAllGridsInShip().Take(128).ToHashSet();
        var contacts = new List<(double Distance, RadarContact Contact)>();
        var started = Stopwatch.GetTimestamp();

        foreach (var entity in client.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4 || contacts.Count == 160)
                break;
            if (entity == grid.Entity || ownShip.Contains(entity))
                continue;
            var delta = entity.Data.GetWorldTransform().Position - transform.Position;
            double distance = delta.LengthSquared();
            if (distance > range * range)
                continue;

            var owner = entity.Components.OfType<OwnershipComponent>().FirstOrDefault();
            if (owner == null && entity.TryGet<BlockOctreeComponent>() is { } storage)
            {
                int inspected = 0;
                foreach (var block in storage.GetAllCubeBlocks())
                {
                    if (++inspected > 32)
                        break;
                    if (block == null)
                        continue;
                    owner = block.Entity.Components.OfType<OwnershipComponent>().FirstOrDefault();
                    if (owner != null && (long)owner.Owner != 0)
                        break;
                }
            }

            string relation = "Neutral";
            if (player.HasValue && (long)player.Value != 0 && owner != null && (long)owner.Owner != 0)
            {
                if (player.Value.Equals(owner.Owner) || factions?.InSameFaction(player.Value, owner.Owner) == true)
                    relation = "Friendly";
                else if (relations?.GetRelationFromOwners(player.Value, owner.Owner) == RelationState.Hostile)
                    relation = "Hostile";
            }

            var local = Vector3D.Transform(delta, inverse);
            contacts.Add((distance, new(local.X / range, local.Z / range, local.Y / range, relation)));
        }

        var gridContacts = contacts.OrderBy(contact => contact.Distance).Take(64).Select(contact => contact.Contact);
        var oreContacts = new List<(double Distance, RadarContact Contact)>();
        var seenDeposits = new HashSet<Vector3D>();
        started = Stopwatch.GetTimestamp();
        foreach (var entity in client.GetEntitiesOfType<OreDetectorLocalHUDComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3 || oreContacts.Count >= 160) break;
            if (entity.TryGet<OreDetectorLocalHUDComponent>() is not { } detector) continue;
            foreach (var marker in detector.Markers)
            {
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3 || oreContacts.Count >= 160) break;
                var delta = marker.Position - transform.Position;
                double distance = delta.LengthSquared();
                if (distance > range * range || !seenDeposits.Add(marker.Position)) continue;
                var local = Vector3D.Transform(delta, inverse);
                oreContacts.Add((distance, new(local.X / range, local.Z / range, local.Y / range, "", "Ore")));
            }
        }
        var nearestOre = oreContacts.OrderBy(contact => contact.Distance).Take(64).Select(contact => contact.Contact);
        return new(range, new(transform.Position.X, transform.Position.Y, transform.Position.Z),
            gridContacts.Concat(nearestOre).ToArray());
    }
}
