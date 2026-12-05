using System.Diagnostics;
using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class BoostThrusters
{
    private const string GroupName = "Boost Thrusters";
    private const float InputThreshold = 0.05f;
    private const float BrakeThreshold = 0.25f;
    private const int SearchIntervalMs = 250;
    private const int PublishIntervalMs = 350;

    private sealed record Original(PowerableBlockComponent Block, ThrusterComponent Thruster, bool Enabled, float Override);
    private sealed record Reading(int X, int Y, int Z, string Direction, bool Engaged, float? Percent, float MaxThrust);
    private sealed record Request(CubeBlockComponent? Seat, bool Configured, bool Connected,
        bool Held, bool SpaceBrake, Vector3 Direction, long At);

    private static readonly Dictionary<Entity, Original> reserve = [];
    private static readonly string path = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "boost.json");
    private static Feature feature = null!;
    private static Request? latest;
    private static CubeGridComponent? pilotGrid;
    private static CubeGridComponent? serverGrid;
    private static CubeGridComponent? forcedDampening;
    private static long nextSearch;
    private static long nextPublish;
    private static bool groupFound;
    private static int queued;
    private static int publishing;

    public static void Declare() => feature = Feature.Define("Reserved Boost Thrusters", _ => { });

    internal static void Queue(CubeBlockComponent? seat, bool configured, bool connected, bool held, bool spaceBrake,
        MovementInputs input)
    {
        var movement = new Vector3(input.Right - input.Left, input.Up - input.Down, input.Backward - input.Forward);
        if (seat?.Entity.Data.TryGet<RelativeTransform>(out var transform) == true)
            movement = transform.Orientation * movement;
        else
            held = false;
        Volatile.Write(ref latest, new(seat, configured, connected, held, spaceBrake, movement, Environment.TickCount64));
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(ApplyLatest);
    }

    private static void ApplyLatest()
    {
        Volatile.Write(ref queued, 0);
        if (Volatile.Read(ref latest) is not { } request) return;
        feature?.Run(() =>
        {
            try { Apply(request); }
            catch
            {
                Restore();
                throw;
            }
        });
    }

    internal static void Watchdog()
    {
        if (Volatile.Read(ref latest) is { } request && Environment.TickCount64 - request.At <= 750 &&
            Sessions.Server != null && Sessions.Client != null) return;
        if (pilotGrid != null || reserve.Count != 0) Restore();
    }

    private static void Apply(Request request)
    {
        var clientGrid = request.Seat?.Grid;
        int gridId = clientGrid == null ? -1 : GridHelper.GetGridId(clientGrid.Data);
        var localServer = Sessions.Server;
        if (!request.Configured || !request.Connected || clientGrid == null || localServer == null || gridId < 0)
        {
            Restore();
            Publish(gridId, configured: request.Configured, false, false, false, []);
            return;
        }

        if (!ReferenceEquals(clientGrid, pilotGrid))
        {
            Restore();
            pilotGrid = clientGrid;
        }

        var now = Environment.TickCount64;
        if (now >= nextSearch)
        {
            nextSearch = now + SearchIntervalMs;
            if (serverGrid == null || !Alive(serverGrid.Entity))
            {
                serverGrid = null;
                var started = Stopwatch.GetTimestamp();
                foreach (var entity in localServer.GetEntitiesOfType<CubeGridComponent>())
                {
                    if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2) break;
                    if (entity.TryGet<CubeGridComponent>() is not { } candidate || GridHelper.GetGridId(candidate.Data) != gridId)
                        continue;
                    serverGrid = candidate;
                    break;
                }
            }
            if (IsDynamic(serverGrid)) UpdateGroup(serverGrid!);
        }

        if (!IsDynamic(serverGrid))
        {
            RestoreReserves();
            groupFound = false;
            Publish(gridId, true, false, false, false, []);
            return;
        }

        var grid = serverGrid!;
        var direction = request.Direction;
        var centered = Math.Abs(direction.X) <= InputThreshold && Math.Abs(direction.Y) <= InputThreshold &&
            Math.Abs(direction.Z) <= InputThreshold;
        bool braking = request.Held && request.SpaceBrake && centered && reserve.Values.Any(value => value.Block.Functional);
        Vector3 brakeDirection = Vector3.Zero;
        if (braking && grid.Data.TryGet<RigidBodyData>(out var rigidBody))
        {
            var velocity = rigidBody.LinearVelocity;
            if (grid.Data.TryGet<RelativeDampeningData>(out var relative) &&
                Entity.TryGetFromDataEntity((grid.Entity.Scene, relative.Target)) is { } targetEntity && targetEntity.Data.TryGet<RigidBodyData>(out var target))
                velocity -= target.LinearVelocity;
            brakeDirection = -(Quaternion.Inverse(grid.Data.GetWorldTransform().Orientation) * velocity);
        }

        if (braking)
        {
            if (!grid.Data.Has<DampeningData>())
            {
                grid.Data.ToggleDampeners(clearRelativeDampeners: false);
                forcedDampening = grid;
            }
        }
        else RestoreDampening();

        bool active = false;
        bool shouldPublish = now >= nextPublish;
        List<Reading>? readings = shouldPublish ? [] : null;
        foreach (var original in reserve.Values)
        {
            var block = original.Block;
            if (!Alive(block.Entity)) continue;
            var thruster = original.Thruster;
            var thrustDirection = block.BlockOrientation.TransformDirection(thruster.Definition.ThrustDirection);
            var facing = Base6Directions.Directions[(int)thrustDirection];
            bool functional = block.Functional;
            bool boost = request.Held && !centered && functional && Vector3.Dot(direction, facing) > InputThreshold;
            bool brake = braking && functional && Vector3.Dot(brakeDirection, facing) > BrakeThreshold;
            // Reserve thrusters in brake mode join the game's native damping. Native overrides
            // suppress inertia damping on that axis, so a brake must not use an override.
            thruster.ThrustOverride = boost ? 1f : 0f;
            block.Enabled = boost || brake;
            bool engaged = (boost || brake) && block.Working && thruster.Data.Has<IsThrusting>() &&
                thruster.Data.TryGet<ThrustData>(out var thrust) && thrust.MaxThrustPower > 0;
            active |= engaged;
            if (readings != null)
            {
                var cell = block.AABB.Min;
                // SE2 publishes actual thrust as an on/off flag. A compatible boost has a
                // verifiable 100% override, but damping output is not a per-nozzle percentage.
                readings.Add(new(cell.X, cell.Y, cell.Z, thrustDirection.ToString(), engaged,
                    engaged ? boost ? 100f : null : 0f, thruster.Definition.ThrustPower));
            }
        }
        if (readings != null) Publish(gridId, true, groupFound, active, braking, readings);
    }

    private static bool Alive(Entity entity) => entity.Scene?.IsEntityAlive(entity.DEntity) == true;

    private static bool IsDynamic(CubeGridComponent? grid) => grid is not null && Alive(grid.Entity) &&
        grid.Entity.TryGet<GridPhysicsComponent>() is { GridMotionType: BodyArgs.Motion.Dynamic };

    private static void UpdateGroup(CubeGridComponent grid)
    {
        var matches = new Dictionary<Entity, Original>();
        groupFound = false;
        if (grid.Entity.TryGet<CubeGridGroupsComponent>() is { } membership)
            foreach (var group in membership.RootGroups)
                Find(group);

        foreach (var (entity, old) in reserve)
            if (!matches.ContainsKey(entity)) Restore(old);

        reserve.Clear();
        foreach (var (entity, original) in matches) reserve.Add(entity, original);

        void Find(GridGroup group)
        {
            if (string.Equals(group.DisplayName, GroupName, StringComparison.Ordinal))
            {
                groupFound = true;
                Include(group);
                return;
            }
            foreach (var child in group.SubGroups) Find(child);
        }

        void Include(GridGroup group)
        {
            foreach (var entity in group.Blocks)
                if (entity.TryGet<PowerableBlockComponent>() is { } block && ReferenceEquals(block.Grid, grid) &&
                    entity.TryGet<ThrusterComponent>() is { } thruster)
                    matches.TryAdd(entity, reserve.TryGetValue(entity, out var existing)
                        ? existing : new(block, thruster, block.Enabled, thruster.ThrustOverride));
            foreach (var child in group.SubGroups) Include(child);
        }
    }

    private static void RestoreDampening()
    {
        if (forcedDampening is { } grid)
        {
            forcedDampening = null;
            if (Alive(grid.Entity) && grid.Data.Has<DampeningData>()) grid.Data.ToggleDampeners(clearRelativeDampeners: false);
        }
    }

    private static void RestoreReserves()
    {
        RestoreDampening();
        foreach (var original in reserve.Values) Restore(original);
        reserve.Clear();
    }

    private static void Restore(Original original)
    {
        if (!Alive(original.Block.Entity)) return;
        original.Thruster.ThrustOverride = original.Override;
        original.Block.Enabled = original.Enabled;
    }

    private static void Restore()
    {
        RestoreReserves();
        pilotGrid = serverGrid = null;
        groupFound = false;
        nextSearch = 0;
    }

    private static void Publish(int gridId, bool configured, bool found, bool active, bool braking, List<Reading> thrusters)
    {
        var now = Environment.TickCount64;
        if (now < nextPublish || Interlocked.CompareExchange(ref publishing, 1, 0) != 0) return;
        nextPublish = now + PublishIntervalMs;
        var captured = DateTimeOffset.UtcNow;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + $".{Environment.ProcessId}.tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(new
                {
                    ProcessId = Environment.ProcessId, CapturedUtc = captured, GridId = gridId,
                    Configured = configured, GroupFound = found, Active = active, Braking = braking, Thrusters = thrusters
                }));
                File.Move(temp, path, overwrite: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { Volatile.Write(ref publishing, 0); }
        });
    }
}
