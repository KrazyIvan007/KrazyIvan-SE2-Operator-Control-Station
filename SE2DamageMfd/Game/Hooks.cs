using Keen.VRage.DCS.Components;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Simulation.GameSystems.Colonization;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Voxels.Components;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Tools.Voxels;
using Keen.Game2.Simulation.WorldObjects.Weapons;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Core;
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
        var occupiedSeat = ReadOccupiedSeat();
        var cockpit = occupiedSeat ?? (pilot == null ? null : _observedBlock.GetValue(pilot) as CubeBlockComponent);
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

        var save = Sessions.Client?.SessionComponents.TryGet<GameSaveInfoSessionComponent>() ??
            Sessions.Server?.SessionComponents.TryGet<GameSaveInfoSessionComponent>();
        var worldId = save?.PersistentID ?? Guid.Empty;
        Frame frame = (grid == null ? Tracker.Empty("Enter a cockpit") : ReadGrid(grid, cockpit!, worldId, ReferenceEquals(cockpit, occupiedSeat))) with
        {
            WorldId = worldId == Guid.Empty ? null : worldId.ToString("N"),
            Gps = GpsTelemetry.Capture(worldId, Telemetry, cockpit?.Entity.Data.GetWorldTransform())
        };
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

    private static CubeBlockComponent? ReadOccupiedSeat()
    {
        var controller = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        if (controller == null) return null;
        foreach (var controllable in controller.IterateControllables())
        {
            var seat = controllable.Entity.TryGet<SeatableComponent>()?.CurrentSeat;
            var block = seat?.Entity.TryGet<CubeBlockComponent>() ?? seat?.Parent?.TryGet<CubeBlockComponent>();
            if (block != null) return block;
        }
        return null;
    }

    private static Frame ReadGrid(CubeGridComponent grid, CubeBlockComponent cockpit, Guid worldId, bool seatOccupied)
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

        var cargo = ReadCargo(grid, out var systems, out var serverBlocks, out var energy);
        var locked = ContactTelemetry.LockedTarget(grid);
        var radar = ReadRadar(grid, cockpit, locked, out var target);
        var details = DetailTelemetry.Capture(grid, serverBlocks, energy.Battery, energy.BatteryMax,
            energy.Hydrogen, energy.HydrogenMax, radar?.AltitudeAgl);
        int id = GridHelper.GetGridId(grid.Data);
        string? gridId = worldId != Guid.Empty && id >= 0 ? $"{worldId:N}/{id}" : null;
        var cell = cockpit.AABB.Min;
        string? seatId = gridId == null ? null : $"{gridId}/{cell.X},{cell.Y},{cell.Z}";
        return Tracker.Update(grid.DisplayName.ToString(), samples, thrust, cargo, radar, systems.Concat(ContactTelemetry.FlightStatus(grid, serverBlocks, cockpit)).ToArray()) with
        {
            Details = details, GridId = gridId, SeatId = seatId, Target = target, TargetTelemetryAvailable = ContactTelemetry.TargetAvailable(grid),
            Connected = ConnectedTelemetry.Capture(serverBlocks?.Entity.TryGet<CubeGridComponent>()),
            ControlPanel = ControlPanelTelemetry.Capture(seatOccupied ? serverBlocks?.Entity.TryGet<CubeGridComponent>() : null, gridId, seatId, Telemetry),
            Radio = RadioTelemetry.Capture(serverBlocks?.Entity.TryGet<CubeGridComponent>(), cockpit),
            Boost = Tracker.WithBoostSilhouette(samples, BoostDisplayTelemetry.Read(Telemetry, id)),
            Seat = cockpit.Definition.LocalizableBlockTypeDisplayName.EvaluateText()
        };
    }

    private static CargoReport ReadCargo(CubeGridComponent grid, out SystemStatus[] systems,
        out BlockOctreeComponent? serverBlocks, out (double Battery, double BatteryMax, double Hydrogen, double HydrogenMax) energy)
    {
        systems = [new("Local systems", "Unavailable", null)];
        serverBlocks = null;
        energy = default;
        var server = Sessions.Server;
        if (server == null)
            return new("Waiting for local simulation", 0, 0, []);

        var started = Stopwatch.GetTimestamp();
        var position = grid.Data.GetWorldTransform().Position;
        var name = grid.DisplayName.ToString();
        CubeGridComponent? matching = null;
        int gridId = GridHelper.GetGridId(grid.Data);
        double closest = 25;
        foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return new("Cargo scan exceeds time budget", 0, 0, []);
            if (entity.TryGet<CubeGridComponent>() is not { } candidate)
                continue;
            if (gridId >= 0)
            {
                if (GridHelper.GetGridId(candidate.Data) != gridId) continue;
                matching = candidate;
                break;
            }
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

        serverBlocks = storage;
        started = Stopwatch.GetTimestamp();
        var containers = new List<ContainerReport>();
        var ore = new Dictionary<ItemDefinition, double>();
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
            string? kind = null;
            bool classified = false;
            bool inTotals = false;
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
                    if (store.ResourceType.Guid == electrical && IsBattery(block))
                    {
                        battery += (double)store.CurrentChargeValue;
                        batteryMax += (double)store.MaxChargeValue;
                    }
                    if (store.ResourceType.Guid == hydrogen && IsHydrogenTank(block))
                    {
                        fuel += (double)store.CurrentChargeValue;
                        fuelMax += (double)store.MaxChargeValue;
                    }
                }
                if (component is not InventoryComponent inventory)
                    continue;
                if (!classified)
                {
                    kind = InventoryKind(block);
                    inTotals = CountsTowardCargo(kind);
                    classified = true;
                }
                if (kind == null) continue;
                var mass = inventory.Mass;
                double max = (double)mass.Max;
                double current = (double)mass.Current;
                if (max <= 0 || !double.IsFinite(max) || !double.IsFinite(current))
                    continue;

                if (inTotals)
                {
                    used += current;
                    capacity += max;
                }
                var items = new List<CargoItem>();
                foreach (var item in inventory.Items)
                {
                    if ((items.Count & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                        return new("Cargo scan exceeds time budget", 0, 0, []);
                    var definition = item.Definition;
                    var amount = (double)item.Amount;
                    items.Add(new(definition.DisplayName.EvaluateText(), amount));
                    if (definition.Type == ItemTypes.Ore)
                        ore[definition] = ore.GetValueOrDefault(definition) + amount * (double)definition.MassPerUnit;
                }
                var cell = block.AABB.Min;
                containers.Add(new(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText(),
                    $"{cell.X}, {cell.Y}, {cell.Z} / {++inventoryIndex}", current, max, items.ToArray(), kind, inTotals));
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

        energy = (battery, batteryMax, fuel, fuelMax);
        systems =
        [
            Stored("Battery", battery, batteryMax),
            Stored("Hydrogen", fuel, fuelMax),
            Working("Thrusters", workingThrusters, thrusters),
            Working("Lights", workingLights, lights),
            new("Doors", doors == 0 ? "None fitted" : $"{openDoors} open / {doors - openDoors - movingDoors} closed / {movingDoors} moving", null)
        ];
        var oreTotals = ore.Select(pair => new CargoItem(pair.Key.DisplayName.EvaluateText(), pair.Value))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new(containers.Count == 0 ? "No item inventories on this grid" : "", used, capacity,
            containers.ToArray(), Ore: oreTotals);
    }

    private static string DefinitionKey(CubeBlockComponent block) => string.Concat(
        (block.Definition.BlockKind?.Name.ToString() + block.Definition.LocalizableBlockTypeDisplayName.ToString() +
         block.Entity.DebugName).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static bool IsBattery(CubeBlockComponent block) => DefinitionKey(block).Contains("battery");

    private static bool IsHydrogenTank(CubeBlockComponent block) => DefinitionKey(block).Contains("hydrogentank");

    internal static bool CountsTowardCargo(string? kind) => kind is "Cargo" or "Drills" or "Connectors" or "Ejectors";

    internal static string? InventoryKind(CubeBlockComponent block)
    {
        string key = DefinitionKey(block);
        if (key.Contains("battery") || key.Contains("engine") || key.Contains("reactor") ||
            key.Contains("hydrogentank") || key.Contains("oxygentank") || key.Contains("rotor") ||
            key.Contains("hinge") || key.Contains("piston"))
            return null;
        if (block.Entity.TryGet<DrillComponent>() != null) return "Drills";
        if (block.Entity.TryGet<ConnectorComponent>() != null) return key.Contains("ejector") ? "Ejectors" : "Connectors";
        if (block.Entity.TryGet<ItemEjectorComponent>() != null) return "Ejectors";
        if (block.Entity.TryGet<ProjectileWeaponBaseComponent>() != null) return "Weapons";
        if (key.Contains("locker") || key.Contains("trunk") || key.Contains("chest") || key.Contains("seat") ||
            key.Contains("cockpit") || key.Contains("barrel") || key.Contains("crate"))
            return "Personal";
        return key.Contains("cargocontainer") ? "Cargo" : "Other";
    }

    private static SystemStatus Stored(string name, double current, double max)
    {
        double? percent = max > 0 && double.IsFinite(current / max) ? 100 * current / max : null;
        return new(name, percent.HasValue ? $"{percent:F0}%" : "None fitted", percent);
    }

    private static SystemStatus Working(string name, int working, int total) =>
        new(name, total == 0 ? "None fitted" : $"{working} / {total} working", null);

    private static RadarReport? ReadRadar(CubeGridComponent grid, CubeBlockComponent cockpit, Keen.VRage.DCS.Components.Entity? locked, out TargetReport? target)
    {
        const double range = 5000;
        target = null;
        var client = Sessions.Client;
        if (client == null)
            return null;

        var player = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        var relations = Sessions.Server?.SessionComponents.TryGet<RelationsSessionComponent>();
        var factions = Sessions.Server?.SessionComponents.TryGet<FactionsSessionComponent>();
        var transform = cockpit.Entity.Data.GetWorldTransform();
        var inverse = Quaternion.Inverse(transform.Orientation);
        var shipForward = grid.Entity.Data.GetWorldTransform().Orientation.GetForward();
        var cameraEntity = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?
            .LocalPlayerController.CameraSystem.RenderCameraEntity;
        var view = ReadRenderedView(cameraEntity);
        var ownShip = grid.GetAllGridsInShip().ToHashSet();
        ownShip.Add(grid.Entity);
        var physics = client.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        var crosshairCandidates = new List<ScanCandidate>();
        var forwardCandidates = new List<ScanCandidate>();
        var directCrosshair = view is { } cameraRay
            ? DirectScan(physics, ownShip, cameraRay.Position, cameraRay.Direction, range)
            : null;
        var directForward = DirectScan(physics, ownShip, transform.Position, shipForward, range);
        var contacts = new List<(double Distance, RadarContact Contact)>();
        TargetReport? lockedData = null;
        if (locked != null)
        {
            double targetDistance = (locked.Data.GetWorldTransform().Position - transform.Position).Length();
            if (double.IsFinite(targetDistance))
                lockedData = ContactTelemetry.Describe(locked, targetDistance, Stopwatch.GetTimestamp(), 2);
        }
        target = lockedData;
        var started = Stopwatch.GetTimestamp();

        foreach (var entity in RadarCandidates(client.GetEntitiesOfType<CubeGridComponent>(), locked))
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4 || contacts.Count == 160)
                break;
            bool lockedHere = ReferenceEquals(entity, locked);
            if (entity == grid.Entity || (!lockedHere && ownShip.Contains(entity)))
                continue;
            var entityTransform = entity.Data.GetWorldTransform();
            var delta = entityTransform.Position - transform.Position;
            double distance = delta.LengthSquared();
            if (!double.IsFinite(distance) || distance > range * range)
                continue;

            if (!ownShip.Contains(entity) && distance > 0 && (directForward == null || directCrosshair == null))
            {
                var center = entity.Data.TryGet<BoundingBoxData>(out var bounds)
                    ? WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, entityTransform)
                    : entityTransform.Position;
                if (directForward == null)
                    Consider(forwardCandidates, entity, center, transform.Position, shipForward);
                if (directCrosshair == null && view is { } rendered)
                    Consider(crosshairCandidates, entity, center, rendered.Position, rendered.Direction);
            }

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
            var details = lockedHere && lockedData != null ? lockedData :
                ContactTelemetry.Describe(entity, Math.Sqrt(distance), started, 3.5);
            contacts.Add((distance, new(local.X / range, local.Z / range, local.Y / range, relation,
                Name: details.Name, LengthMeters: details.LengthMeters, Static: details.Static,
                LockedTarget: lockedHere, HasSeatedPlayer: details.HasSeatedPlayer, PlayerNames: details.PlayerNames)));
        }

        var gridContacts = contacts.OrderByDescending(contact => contact.Contact.LockedTarget).ThenBy(contact => contact.Distance).Take(64).Select(contact => contact.Contact);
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
        var (altitude, inGravity, planet) = ReadAltitude(grid, transform.Position);
        var sector = client.SessionComponents.TryGet<SectorsSessionComponent>()?.TryGetSectorAt(transform.Position);
        var crosshair = directCrosshair ?? (view is { } renderedView
            ? VisibleScan(crosshairCandidates, physics, ownShip, renderedView.Position) : null);
        var forward = directForward ?? VisibleScan(forwardCandidates, physics, ownShip, transform.Position);
        return new(range, new(transform.Position.X, transform.Position.Y, transform.Position.Z),
            gridContacts.Concat(nearestOre).ToArray(), altitude, inGravity, Sector: sector?.Name, Planet: planet, PlanetKnown: planet != null || inGravity == false,
            CombatScan: new(view != null, DescribeScan(crosshair), DescribeScan(forward)),
            Right: Axis(transform.Orientation.GetRight()), Backward: Axis(-transform.Orientation.GetForward()),
            Up: Axis(transform.Orientation.GetUp()));
    }

    private static WorldPosition Axis(Vector3D direction) => new(direction.X, direction.Y, direction.Z);

    private readonly record struct ScanCandidate(Entity Entity, Vector3D Position, double Angle, double Distance);
    private readonly record struct ScanRayHit(Entity? Grid, double Fraction);

    private static (Vector3D Position, Vector3D Direction)? ReadRenderedView(Entity? cameraEntity)
    {
        if (cameraEntity?.TryGet<CameraComponent>() is not { } camera)
            return null;

        // UpdateRenderSettingsInternal includes the render-only head-tracking transform.
        var world = MatrixD.Invert(camera.ViewProjectionMatrix * MatrixD.Invert((MatrixD)camera.ProjectionMatrix));
        double forwardLength = world.Forward.Length();
        if (double.IsFinite(world.Translation.LengthSquared()) && double.IsFinite(forwardLength) && forwardLength > 0)
            return (world.Translation, world.Forward / forwardLength);

        var fallback = cameraEntity.Data.GetWorldTransform();
        return (fallback.Position, fallback.Orientation.GetForward());
    }

    private static ScanResult? DescribeScan(ScanCandidate? match) =>
        match is { } best ? new(best.Angle, ContactTelemetry.Describe(best.Entity, best.Distance, Stopwatch.GetTimestamp(), 1)) : null;

    private static void Consider(List<ScanCandidate> candidates, Entity entity, Vector3D center, Vector3D origin, Vector3D direction)
    {
        var delta = center - origin;
        var distance = delta.Length();
        var cosine = Vector3D.Dot(delta, direction) / (distance * direction.Length());
        var minimumCosine = Math.Cos(22.5 * Math.PI / 180);
        if (!double.IsFinite(cosine) || cosine < minimumCosine)
            return;

        var angle = Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI;
        candidates.Add(new(entity, center, angle, distance));
    }

    private static ScanCandidate? DirectScan(IPhysics? physics, HashSet<Entity> ownShip,
        Vector3D origin, Vector3D direction, double range)
    {
        if (physics == null || FirstExternalRayHit(physics, ownShip, origin, direction * range) is not { Grid: { } grid } hit)
            return null;
        return new(grid, origin + direction * (hit.Fraction * range), 0, hit.Fraction * range);
    }

    private static ScanCandidate? VisibleScan(List<ScanCandidate> candidates, IPhysics? physics, HashSet<Entity> ownShip, Vector3D origin)
    {
        var started = Stopwatch.GetTimestamp();
        foreach (var candidate in candidates.OrderBy(contact => contact.Angle).ThenBy(contact => contact.Distance))
        {
            if (physics == null)
                return candidate;
            var hit = FirstExternalRayHit(physics, ownShip, origin, candidate.Position - origin);
            if (hit == null || ReferenceEquals(hit.Value.Grid, candidate.Entity))
                return candidate;
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2)
                break;
        }
        return null;
    }

    private static ScanRayHit? FirstExternalRayHit(IPhysics physics, HashSet<Entity> ownShip, Vector3D origin, Vector3D segment)
    {
        if (!double.IsFinite(origin.LengthSquared()) || !double.IsFinite(segment.LengthSquared()) || segment.LengthSquared() == 0)
            return null;

        if (Sessions.Client is not { } client) return null;
        var args = RayCastArgs.CreateFromTo(origin, origin + segment);
        using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("Combat target scan");
        physics.CastRay(hits, in args, CollisionPreset.Bodies);
        ScanRayHit? nearest = null;
        foreach (var hit in hits)
        {
            if (hit.Fraction < 0 || hit.Fraction > 1 || !double.IsFinite(hit.Fraction) ||
                (nearest is { } previous && hit.Fraction >= previous.Fraction))
                continue;

            var entity = Entity.TryGetFromDataEntity((Scene: client.Scene, Entity: hit.Body));
            var grid = entity?.TryGet<CubeGridComponent>()?.Entity ?? entity?.TryGet<CubeBlockComponent>()?.Grid.Entity;
            if (grid != null && ownShip.Contains(grid))
                continue;
            nearest = new(grid, hit.Fraction);
        }
        return nearest;
    }

    private static IEnumerable<Keen.VRage.DCS.Components.Entity> RadarCandidates(
        IEnumerable<Keen.VRage.DCS.Components.Entity> entities, Keen.VRage.DCS.Components.Entity? locked)
    {
        if (locked != null) yield return locked;
        foreach (var entity in entities)
            if (!ReferenceEquals(entity, locked)) yield return entity;
    }

    private static (double? Altitude, bool? InGravity, string? Planet) ReadAltitude(CubeGridComponent grid, Vector3D position)
    {
        Vector3D? gravity = grid.Data.TryGet<GravityEffectData>(out var effect)
            ? new Vector3D(effect.GravitySum)
            : Sessions.Server?.SessionComponents.TryGet<GravitySessionComponent>() is { } gravitySystem
                ? new Vector3D(gravitySystem.GetGravityAtPoint(grid.DEntity, position).GravitySum) : null;
        if (gravity == null) return (null, null, null);
        double strength = gravity.Value.Length();
        if (!double.IsFinite(strength)) return (null, null, null);
        if (strength < .01) return (null, false, null);
        var client = Sessions.Client;
        if (client == null) return (null, true, null);
        var down = gravity.Value / strength;
        VoxelPlanetComponent? nearest = null;
        double closest = double.PositiveInfinity;
        var started = Stopwatch.GetTimestamp();
        foreach (var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2) break;
            if (entity.TryGet<VoxelPlanetComponent>() is not { } planet) continue;
            var delta = planet.Data.GetWorldTransform().Position - position;
            double distance = delta.Length();
            if (distance <= 0 || Vector3D.Dot(delta / distance, down) < .985 || distance > planet.MaxAltimeterRadius)
                continue;
            double surfaceDistance = Math.Abs(distance - planet.Radius);
            if (surfaceDistance >= closest) continue;
            closest = surfaceDistance;
            nearest = planet;
        }
        if (nearest == null) return (null, true, null);
        var planetTransform = nearest.Data.GetWorldTransform();
        var local = (Vector3)Vector3D.Transform(position - planetTransform.Position, Quaternion.Inverse(planetTransform.Orientation));
        if (!nearest.QuerySurfacePosition(local, out Vector3 terrain, lod: 1, pinned: false)) return (null, true, nearest.Name);
        var localDown = Vector3D.Transform(down, Quaternion.Inverse(planetTransform.Orientation));
        double height = Vector3D.Dot(new Vector3D(terrain - local), localDown);
        return (double.IsFinite(height) && height >= 0 ? height : null, true, nearest.Name);
    }
}
