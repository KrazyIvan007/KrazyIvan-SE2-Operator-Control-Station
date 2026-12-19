using System.Diagnostics;
using System.Reflection;
using Keen.Game2.Client.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;

namespace SE2DamageMfd.Game;

internal static class ContactTelemetry
{
    private static readonly FieldInfo? ClientLock = typeof(TargetingGridClientComponent)
        .GetField("_lockedEntity", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo? ClientLockEntity = ClientLock?.FieldType.GetProperty("Entity");

    internal static bool TargetAvailable(CubeGridComponent grid) => ClientLockEntity != null && grid.Entity.TryGet<TargetingGridClientComponent>() != null;

    internal static Entity? LockedTarget(CubeGridComponent grid)
    {
        if (grid.Entity.TryGet<TargetingGridClientComponent>() is not { } targeting) return null;
        var reference = ClientLock?.GetValue(targeting);
        return reference == null ? null : ClientLockEntity?.GetValue(reference) as Entity;
    }

    internal static TargetReport Describe(Entity entity, double distanceMeters, long seatScanStart, double budgetMs)
    {
        var contactGrid = entity.TryGet<CubeGridComponent>();
        var blocks = entity.TryGet<BlockOctreeComponent>();
        double? length = null;
        if (blocks != null)
        {
            var bounds = blocks.Boundary;
            var size = bounds.Max - bounds.Min;
            if (size.X >= 0 && size.Y >= 0 && size.Z >= 0)
                length = (Math.Max(size.X, Math.Max(size.Y, size.Z)) + 1d) * CubeGridCoords.CELL_SIZE;
        }
        bool? isStatic = entity.TryGet<GridPhysicsComponent>() is { } physics
            ? physics.GridMotionType == BodyArgs.Motion.Static : null;
        double? speed = isStatic == true ? 0 : entity.Data.TryGet<RigidBodyData>(out var body)
            ? new Vector3D(body.LinearVelocity).Length() : null;
        bool hasPlayer = false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (blocks != null && Stopwatch.GetElapsedTime(seatScanStart).TotalMilliseconds < budgetMs)
        {
            int index = 0;
            foreach (var block in blocks.GetAllCubeBlocks())
            {
                if ((++index & 63) == 0 && Stopwatch.GetElapsedTime(seatScanStart).TotalMilliseconds >= budgetMs) break;
                if (block?.Entity.TryGet<SeatComponent>()?.Pilot is not { } pilot ||
                    pilot.TryGet<PlayerCharacterNameProviderComponent>() is not { } player) continue;
                hasPlayer = true;
                var name = player.DisplayName.EvaluateText();
                if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
            }
        }
        return new(contactGrid?.DisplayName.EvaluateText(), length, isStatic, distanceMeters,
            speed is double value && double.IsFinite(value) ? value : null, hasPlayer, names.Order().ToArray());
    }

    internal static IEnumerable<SystemStatus> FlightStatus(CubeGridComponent grid, BlockOctreeComponent? serverBlocks,
        CubeBlockComponent seat)
    {
        var blocks = serverBlocks ?? grid.Entity.TryGet<BlockOctreeComponent>();
        int antennas = 0, enabled = 0;
        if (blocks != null)
            foreach (var block in blocks.GetAllCubeBlocks())
            {
                if (block?.Entity.TryGet<AntennaComponent>() is not { } antenna) continue;
                antennas++;
                if (!antenna.Data.Has<DisabledTag>()) enabled++;
            }

        yield return new("Grid antennas", blocks == null ? "N/A" : antennas == 0 ? "None fitted" :
            enabled == 0 ? "Off" : $"On ({enabled})", null);
        var suit = seat.Entity.TryGet<SeatComponent>()?.Pilot?.TryGet<AntennaComponent>();
        yield return new("Suit antenna", suit == null ? "N/A" : suit.Data.Has<DisabledTag>() ? "Off" : "On", null);
        string dampeners = grid.Data.Has<RelativeDampeningClientData>() || grid.Data.Has<RelativeDampeningData>()
            ? "Relative" : grid.Data.Has<DampeningData>() ? "On" : "Off";
        yield return new("Dampeners", dampeners, null);
    }
}
