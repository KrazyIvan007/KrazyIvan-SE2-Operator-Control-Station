using System.Diagnostics;
using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core;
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
    private const float DirectionEpsilon = 0.0001f;
    private const int SearchIntervalMs = 250;
    private const int PublishIntervalMs = 350;

    private sealed record Original(PowerableBlockComponent Block, ThrusterComponent Thruster, bool Enabled, float Override)
    {
        public bool? ManualPower { get; set; }
        public ulong NextChangeFrame { get; set; }
    }
    private sealed record Reading(int X, int Y, int Z, string Direction, bool Engaged, float? Percent, float MaxThrust);
    private sealed record Request(CubeBlockComponent? Seat, bool Configured, bool Connected,
        bool Held, Vector3 Direction, long At);

    private static readonly Dictionary<Entity, Original> reserve = [];
    private static readonly Dictionary<Entity, Original> restoring = [];
    private static readonly string path = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "boost.json");
    private static Feature feature = null!;
    private static Request? latest;
    private static CubeGridComponent? pilotGrid;
    private static CubeGridComponent? serverGrid;
    private static long nextSearch;
    private static long nextPublish;
    private static bool groupFound;
    private static volatile CubeBlockComponent? readySeat;
    internal static bool ReadyFor(CubeBlockComponent? seat) => seat != null && ReferenceEquals(readySeat, seat);
    private static int queued;
    private static int publishing;

    public static void Declare() => feature = Feature.Define("Reserved Boost Thrusters", _ => { });

    internal static void Queue(CubeBlockComponent? seat, bool configured, bool connected, bool held,
        MovementInputs input)
    {
        var movement = new Vector3(input.Right - input.Left, input.Up - input.Down, input.Backward - input.Forward);
        if (seat?.Entity.Data.TryGet<RelativeTransform>(out var transform) == true)
            movement = transform.Orientation * movement;
        else
            held = false;
        Volatile.Write(ref latest, new(seat, configured, connected, held, movement, Environment.TickCount64));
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
        AdvanceRestorations();
        if (Volatile.Read(ref latest) is { } request && Environment.TickCount64 - request.At <= 750 &&
            Sessions.Server != null && Sessions.Client != null) return;
        if (pilotGrid != null || reserve.Count != 0) Restore();
    }

    private static void Apply(Request request)
    {
        AdvanceRestorations();
        var clientGrid = request.Seat?.Grid;
        int gridId = clientGrid == null ? -1 : GridHelper.GetGridId(clientGrid.Data);
        var localServer = Sessions.Server;
        if (!request.Configured || !request.Connected || clientGrid == null || localServer == null || gridId < 0)
        {
            Restore();
            Publish(gridId, configured: request.Configured, false, false, []);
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
            readySeat = null;
            RestoreReserves();
            groupFound = false;
            Publish(gridId, true, false, false, []);
            return;
        }

        // Reserve the input before asking for translation, not after thrust begins.
        readySeat = reserve.Count > 0 ? request.Seat : null;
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
            float projected = Vector3.Dot(request.Direction, facing);
            float amount = request.Held && original.ManualPower!=false && block.Functional && projected > DirectionEpsilon
                ? Math.Clamp(projected, 0f, 1f)
                : 0f;
            ApplyState(original, enabled: amount > 0f, amount);
            bool engaged = amount > 0f && block.Working && thruster.ThrustOverride > 0f && thruster.Data.Has<IsThrusting>() &&
                thruster.Data.TryGet<ThrustData>(out var thrust) && thrust.MaxThrustPower > 0;
            active |= engaged;
            if (readings != null)
            {
                var cell = block.AABB.Min;
                readings.Add(new(cell.X, cell.Y, cell.Z, thrustDirection.ToString(), engaged,
                    engaged ? thruster.ThrustOverride * 100f : 0f, thruster.Definition.ThrustPower));
            }
        }
        if (readings != null) Publish(gridId, true, groupFound, active, readings);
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
            if (!matches.ContainsKey(entity)) restoring[entity] = old;
        AdvanceRestorations();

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
                if (!restoring.ContainsKey(entity) && entity.TryGet<PowerableBlockComponent>() is { } block && ReferenceEquals(block.Grid, grid) &&
                    entity.TryGet<ThrusterComponent>() is { } thruster)
                    matches.TryAdd(entity, reserve.TryGetValue(entity, out var existing)
                        ? existing : new(block, thruster, block.Enabled, thruster.ThrustOverride));
            foreach (var child in group.SubGroups) Include(child);
        }
    }

    // A reserved motor is normally off while idle. Count its armed state, not
    // its instantaneous output, and honor a manual OFF even when Boost is held.
    internal static bool ManualEnabled(PowerableBlockComponent block)=>
        reserve.TryGetValue(block.Entity,out var item) ? item.ManualPower!=false :
        restoring.TryGetValue(block.Entity,out var old) ? old.ManualPower ?? old.Enabled : block.Enabled;

    internal static void SetManualPower(PowerableBlockComponent block,bool enabled)
    {
        if (reserve.TryGetValue(block.Entity,out var item))
        {
            item.ManualPower=enabled;
            if (!enabled) ApplyState(item,false,0);
        }
        else if (restoring.TryGetValue(block.Entity,out var old)) old.ManualPower=enabled;
        else if (block.Enabled!=enabled) block.Enabled=enabled;
    }

    private static void RestoreReserves()
    {
        foreach (var (entity, original) in reserve) restoring[entity] = original;
        reserve.Clear();
        AdvanceRestorations();
    }

    private static void AdvanceRestorations()
    {
        if (restoring.Count == 0) return;
        foreach (var (entity, original) in restoring)
            if (!Alive(entity) || ApplyState(original, original.ManualPower ?? original.Enabled, original.Override))
                restoring.Remove(entity);
    }

    private static bool ApplyState(Original reserve, bool enabled, float amount)
    {
        var block = reserve.Block;
        var thruster = reserve.Thruster;
        if (block.Enabled == enabled && thruster.ThrustOverride == amount) return true;

        // SE2 shares a per-thruster contribution between its override and working-state jobs.
        // Let the collector process one kind of change before issuing the other.
        ulong frame = Singleton<VRageCore>.Instance.FrameCounter;
        if (frame < reserve.NextChangeFrame) return false;

        if (block.Enabled != enabled)
        {
            if (thruster.ThrustOverride != 0f)
                thruster.ThrustOverride = 0f;
            else
                block.Enabled = enabled;
        }
        else
            thruster.ThrustOverride = amount;
        reserve.NextChangeFrame = frame + 1;
        return block.Enabled == enabled && thruster.ThrustOverride == amount;
    }

    private static void Restore()
    {
        readySeat = null;
        RestoreReserves();
        pilotGrid = serverGrid = null;
        groupFound = false;
        nextSearch = 0;
    }

    private static void Publish(int gridId, bool configured, bool found, bool active, List<Reading> thrusters)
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
                    Configured = configured, GroupFound = found, Active = active, Thrusters = thrusters
                }));
                File.Move(temp, path, overwrite: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { Volatile.Write(ref publishing, 0); }
        });
    }
}
