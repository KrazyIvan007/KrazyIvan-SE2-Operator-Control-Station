using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Sound;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Damage;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2VkbHosas.Game;

// These optional hooks fail separately from the cockpit input feature.
[FeatureDeclarations]
internal static class FlightGuard
{
    private static Feature guidance = null!;
    private static Feature walkingTurn = null!;
    internal static bool CanRotate => walkingTurn?.On == true;
    private static Feature attack = null!;
    internal static bool CanGlide => guidance?.On == true;
#if SE2_PLAYTEST
    internal static bool CanWalk => false;
#else
    internal static bool CanWalk => CanGlide;
#endif
    internal static bool CanAlert => attack?.On == true;
    internal sealed record Watch(Entity Grid, Entity ClientGrid)
    {
        internal int Incoming;
    }
    internal static Watch? Monitored;
    private sealed record Order(DEntity Grid, EntityData<ActiveThrustData> Scene, Vector3 Axes, long At,
        Vector3 Rate, Vector3D Position, Vector3D CruiseVelocity, bool Seated);
    private static Order? order;
    [ThreadStatic] private static Order? scope;
    [ThreadStatic] private static Vector3D target;
    private static long glides;
    internal static long Glides => Interlocked.Read(ref glides);
    private static long lastApplied;
    private static Order? verifiedTurn;
    internal static void Clear()
    {
        Volatile.Write(ref order, null);
        Volatile.Write(ref verifiedTurn, null);
    }
    internal static void Begin() { Clear(); Interlocked.Exchange(ref lastApplied, Environment.TickCount64); }
    internal static bool Alive => Environment.TickCount64 - Interlocked.Read(ref lastApplied) < 1000;
    internal static void Move(CubeGridComponent grid, Vector3 axes, Vector3 rate = default,
        Vector3D cruiseVelocity = default) =>
        Volatile.Write(ref order, new(grid.Entity.DEntity, grid.Data, axes, Environment.TickCount64,
            rate, rate == default ? default : grid.Data.GetWorldTransform().Position, cruiseVelocity, false));

    // A seated pilot always uses normal cockpit input. This order can only
    // release idle-axis braking, never supply thrust or rotation.
    internal static void Glide(CubeGridComponent grid, Vector3D cruiseVelocity) =>
        Volatile.Write(ref order, new(grid.Entity.DEntity, grid.Data, default, Environment.TickCount64,
            default, default, cruiseVelocity, true));

    internal static void EndGlide()
    {
        if (Volatile.Read(ref order) is { Seated: true } previous)
            Interlocked.CompareExchange(ref order, null, previous);
    }

    public static void Declare()
    {
        guidance = Feature.Define("Autopilot cruise control", f =>
        {
            f.Prefix(typeof(ThrustComponent), "ComputeThrust", typeof(FlightGuard), nameof(Enter));
            f.Postfix(typeof(ThrustComponent), "ComputeThrust", typeof(FlightGuard), nameof(Exit));
            f.Prefix(typeof(ThrustComponent), "ComputeInputThrust", typeof(FlightGuard), nameof(Input));
            f.Postfix(typeof(ThrustComponent), "ComputeInertiaDampening", typeof(FlightGuard), nameof(Dampen));
        });
#if !SE2_PLAYTEST
        walkingTurn = Feature.Define("Autopilot aboard ship leveling", f =>
            f.Prefix(typeof(GridGyroscopesComponent), "ComputeTorqueAngular", typeof(FlightGuard), nameof(Turn)));
#endif
        attack = Feature.Define("Autopilot ship hit alert", f =>
        {
            f.Postfix(typeof(GridHitReceiverComponent), "HitBlock", typeof(FlightGuard), nameof(Blast));
            f.Postfix(typeof(GridHitReceiverComponent), "ReceiveExplosionHit", typeof(FlightGuard), nameof(Blast));
        });
    }

    private static void Blast(GridHitReceiverComponent __instance)
    {
        if (Volatile.Read(ref Monitored) is { } watch &&
            (watch.Grid == __instance.Entity || watch.ClientGrid == __instance.Entity))
            Interlocked.Exchange(ref watch.Incoming, 1);
    }

    // Only affect the matching simulation job. Never write character input,
    // ControlData, thruster overrides, or persistent state to the save.
    private static void Enter(DEntity __0, ref WorldTransform __3, ref ControlData __5, Optional<DampeningData> __7,
        Optional<RelativeDampeningData> __8, EntityData<ActiveThrustData> __10)
    {
        scope = null;
        if (Volatile.Read(ref order) is not { } command || command.Grid != __0) return;
        if (!command.Scene.Equals(__10)) return;
        if (command.Rate != default) Volatile.Write(ref verifiedTurn, null);
        if (!__7.HasValue || __8.HasValue || __5.Movement.LengthSquared() > (command.Seated ? .12f * .12f : .000001f) ||
            !FlightPlan.Fresh(Environment.TickCount64 - command.At)) return;
        target = command.CruiseVelocity == default ? default :
            Vector3D.Transform(command.CruiseVelocity, Quaternion.Inverse(__3.Orientation));
        scope = command;
        if (command.Rate != default && __5.Rotation.LengthSquared() < .000001f)
            Volatile.Write(ref verifiedTurn, command);
    }

    // This job takes a copy of angular control data. Only use the rate after
    // the matching server thrust job verified idle controls and the same scene.
    private static void Turn(DEntity __0, WorldTransform __1, ref AngularControlData __2)
    {
        if (Volatile.Read(ref verifiedTurn) is not { } verified || verified.Grid != __0 ||
            Volatile.Read(ref order) is not { } current || current.Grid != __0 || current.Rate == default ||
            !verified.Scene.Equals(current.Scene) || !FlightPlan.Fresh(Environment.TickCount64 - verified.At) ||
            !FlightPlan.Fresh(Environment.TickCount64 - current.At) ||
            (__1.Position - current.Position).LengthSquared() > 4 || __2.TargetAngularVelocity.LengthSquared() > .000001f)
            return;
        __2.TargetAngularVelocity = current.Rate;
    }
    private static void Exit() => scope = null;

    private static void Input(ref Vector3 __1)
    {
        // The speed limiter can call ComputeInertiaDampening again inside
        // ComputeInputThrust. Only the initial idle brake may be changed.
        var command = scope;
        scope = null;
        if (command is not { Seated: false } || !ReferenceEquals(command, Volatile.Read(ref order))) return;
        __1 = command.Axes;
        Interlocked.Exchange(ref lastApplied, Environment.TickCount64);
    }

    private static void Dampen(Vector3 __1, ref Vector3 __result)
    {
        if (scope is not { } command || !ReferenceEquals(command, Volatile.Read(ref order))) return;
        if (target != default)
        {
            var original = __result;
            __result = FlightGuidance.CruiseDamping(original, target, __1);
            if (__result != original) Interlocked.Increment(ref glides);
            target = default;
        }
        if (command.Seated) return;
        var axes = command.Axes;
        // Preserve the native gravity compensation and idle-axis dampeners.
        if (Math.Abs(axes.X) > FlightGuidance.IdleInput) __result.X = 0;
        if (Math.Abs(axes.Y) > FlightGuidance.IdleInput) __result.Y = 0;
        if (Math.Abs(axes.Z) > FlightGuidance.IdleInput) __result.Z = 0;
    }
}

internal sealed partial class GpsFlight
{
    private Entity? pilot;
    private CubeBlockComponent? walkingSeat;
    private long nextHitAlert;
    private bool allowWalk, arrivalPending, faultSent;
    private Command? flight;
    private string? notice;

    private static Entity? LocalCharacter()
    {
        var controller = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        if (controller != null)
            foreach (var item in controller.IterateControllables())
                if (item.Entity.TryGet<CharacterComponent>() != null) return item.Entity;
        return null;
    }

    private static bool Live(Entity entity) => entity.Scene?.IsEntityAlive(entity.DEntity) == true;
    private bool SameShip(CubeBlockComponent seat) =>
        Sessions.Client is { } client && Sessions.Server is { } server && simulationGrid is { } grid &&
        Live(seat.Entity) && Live(seat.Grid.Entity) && Live(grid.Entity) &&
        seat.Entity.Scene == client.Scene && grid.Entity.Scene == server.Scene &&
        GridHelper.GetGridId(grid.Data) == GridHelper.GetGridId(seat.Grid.Data) && SeatKey(seat) == seatId;

    private bool Aboard(CubeBlockComponent seat)
    {
        if (pilot == null || !Live(pilot) || LocalCharacter() != pilot ||
            pilot.TryGet<CharacterLifeComponent>()?.IsAlive == false ||
            seat.Grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return false;
        if (pilot.TryGet<SeatableComponent>()?.CurrentSeat is { } occupied)
            return occupied.Entity == seat.Entity || occupied.Parent == seat.Entity;
        var transform = seat.Grid.Data.GetWorldTransform();
        var local = Vector3D.Transform(pilot.Data.GetWorldTransform().Position - transform.Position,
            Quaternion.Inverse(transform.Orientation));
        if (!double.IsFinite(local.LengthSquared())) return false;
        // Require an actual nearby block of this ship, not its bounding box.
        var radius = new Vector3(2.5f);
        using var blocks = Keen.VRage.Library.Memory.Buffer.Inline4<CubeBlockComponent>("OCS pilot proximity");
        storage.GetCubeBlocks(CubeGridCoords.LocalToGrid(new BoundingBox((Vector3)local - radius, (Vector3)local + radius)), blocks);
        foreach (var block in blocks)
        {
            var box = CubeGridCoords.GridToLocal(block.AABB);
            var closest = Vector3D.Min(Vector3D.Max(local, (Vector3D)box.Min), (Vector3D)box.Max);
            if (FlightPlan.InReach((local - closest).LengthSquared())) return true;
        }
        return false;
    }

    internal void Reseat(CubeBlockComponent? seat)
    {
        FlightGuard.Clear();
        if (walkingSeat == null) return;
        if (seat != walkingSeat || pilot != LocalCharacter() || !SameShip(walkingSeat))
            Abort("Pilot or control seat changed");
        walkingSeat = null;
        nextScan = 0;
    }

    internal void Walk()
    {
        if (walkingSeat is not { } seat) return;
        try
        {
            if (!SameShip(seat)) { Abort("Original ship unavailable"); return; }
            if (!DampenersOn(seat) || !FlightGuard.CanWalk)
            {
                Abort("Walking control lost · Check dampeners");
                return;
            }
            if (Flying && (!Aboard(seat) || !FlightGuard.Alive))
            {
                FlightGuard.Clear();
                Hold(seat, Environment.TickCount64, () => { }, FlightGuard.Alive
                    ? "Pilot separated · Braking" : "Thrust response lost · Braking", allowRecovery: false);
            }
            var direction = Update(seat, false, false, () => { });
            if (Flying && direction is { } axes && simulationGrid != null)
                FlightGuard.Move(simulationGrid, (Vector3)axes, walkRate, cruiseVelocity);
            else if (braking && recover && walkRate != default && simulationGrid != null)
                FlightGuard.Move(simulationGrid, Vector3.Zero, walkRate);
            else FlightGuard.Clear();
            if (!Active) walkingSeat = null;
        }
        catch (Exception ex)
        {
            FlightGuard.Clear();
            Log.Write($"Walking flight stopped: {ex.Message}");
            Abort("Pilot or navigation check failed · Braking");
        }
    }

    private void Abort(string reason)
    {
        FlightGuard.Clear();
        if (Flying) Interrupted();
        ResetFlight();
        Report(reason, force: true);
    }

    private void ResetFlight()
    {
        cruise = default;
        EndRecovery();
        recoveryResult = "";
        FlightGuard.Clear();
        Volatile.Write(ref FlightGuard.Monitored, null);
        flight = null;
        walkingSeat = null;
        pilot = null;
        destination = waypoint = null;
        escaping = braking = cancelling = allowWalk = arrivalPending = false;
        surface = null;
        gridApproach = null;
    }

    private void Interrupted()
    {
        if (faultSent) return;
        faultSent = true;
        arrivalPending = false;
        Play(flight?.Interrupted);
    }

    private void WatchHits(long now)
    {
        if (Volatile.Read(ref FlightGuard.Monitored) is not { } watch ||
            Interlocked.Exchange(ref watch.Incoming, 0) == 0 || now < nextHitAlert) return;
        nextHitAlert = now + 15000;
        Play(flight?.Attack);
    }

    private void Play(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (!soundBlocks.TryGetValue(id, out var block) || simulationGrid is not { } grid)
        {
            notice = "Assigned sound block missing";
            return;
        }
        // Resolve from this flight's verified grid, never a name match or another
        // player's current seat. A missing or busy speaker must not affect braking.
        Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
        {
            try
            {
                if (Sessions.Server?.Scene != grid.Entity.Scene || !Live(grid.Entity) || !Live(block.Entity) ||
                    block.Grid != grid || !MayUse(block) || block is not FunctionalBlockComponent { Working: true } ||
                    block.Entity.TryGet<SoundBlockServerComponent>() is not { } speaker ||
                    speaker.IsPlaying || speaker.Looping || speaker.Sounds.Count == 0)
                {
                    Log.Write($"Autopilot sound {id} unavailable or busy.");
                    return;
                }
                speaker.RequestPlay();
            }
            catch (Exception ex) { Log.Write($"Autopilot sound skipped: {ex.Message}"); }
        });
    }
}
