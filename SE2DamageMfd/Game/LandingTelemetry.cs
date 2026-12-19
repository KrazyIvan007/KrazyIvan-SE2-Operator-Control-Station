using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class LandingTelemetry
{
    private const double Range = 100;
    private const double MaxScanMilliseconds = 5;
    private static readonly Regex ParkingLabel = new(@"\bParking Connector\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private sealed record Port(ConnectorComponent Connector, string Id, string Name, WorldTransform Pivot, bool Parking,
        MechanicalBlockCounterpartDetectionComponent? Detector);
    private const BindingFlags InstanceMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? ActiveConnection =
        typeof(MechanicalBlockCounterpartAlignmentComponent).GetField("_currentConnection", InstanceMembers);
    private static readonly PropertyInfo? ActiveCounterpart = ActiveConnection == null ? null :
        Nullable.GetUnderlyingType(ActiveConnection.FieldType)?.GetProperty("Counterpart", InstanceMembers);

    internal readonly record struct DockingPivots(Vector3D Ship, Vector3D Target, CubeGridComponent TargetGrid)
    {
        internal bool InRange(double range) => range > 0 && (Ship - Target).LengthSquared() <= range * range;
    }

    // Pair discovery is relatively expensive. Read just the two live pivots between
    // scans so both the distance test and the rings follow moving/rotating vehicles.
    internal sealed record DockingLink(ConnectorComponent Local, ConnectorComponent Remote)
    {
        internal DockingPivots? Read()
        {
            if (Local.Entity?.TryGet<ConnectorComponent>() != Local ||
                Remote.Entity?.TryGet<ConnectorComponent>() != Remote ||
                Local.Entity.TryGet<CubeBlockComponent>()?.Grid is not { } own ||
                Remote.Entity.TryGet<CubeBlockComponent>()?.Grid is not { } other || own == other)
                return null;
            return new(Local.WorldSpacePivotTransform.Position, Remote.WorldSpacePivotTransform.Position, other);
        }
    }

    internal static LandingReport? Capture(BlockOctreeComponent? storage, CubeBlockComponent seat,
        string? selectedId = null, double range = Range, bool trackDocking = false)
    {
        var simulation = Sessions.Server;
#if SE2_PLAYTEST
        // A joining pilot has no local server. Read only connectors replicated
        // to this client and keep the scan anchored to the occupied grid.
        if (simulation == null)
        {
            simulation = Sessions.Client;
            storage = seat.Grid.Entity.TryGet<BlockOctreeComponent>();
        }
#endif
        if (simulation == null || storage?.Entity.TryGet<CubeGridComponent>() is not { } ownGrid)
            return null;

        long started = Stopwatch.GetTimestamp();
        var local = new List<Port>();
        // Query SE2's connector index directly. An approach to a large station must
        // not walk all of its armor and equipment on every motion sample.
        var others = new List<ConnectorComponent>();
        foreach (var entity in simulation.GetEntitiesOfType<ConnectorComponent>())
        {
            if (Expired(started)) return new(null, null, false);
            if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                entity.TryGet<ConnectorComponent>() is not { } connector) continue;
            if (block.Grid != ownGrid)
            {
                others.Add(connector);
                continue;
            }
            var label = block is FunctionalBlockComponent functional ? functional.DisplayName.EvaluateText() : null;
            label = string.IsNullOrWhiteSpace(label) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : label;
            var cell = block.AABB.Min;
            local.Add(new(connector, $"{cell.X},{cell.Y},{cell.Z}", label, connector.WorldSpacePivotTransform, ParkingLabel.IsMatch(label),
                block.Entity.TryGet<MechanicalBlockCounterpartDetectionComponent>()));
        }
        var connectors = local.Select(port => new LandingConnector(port.Id, port.Name)).ToArray();
        if (!string.IsNullOrEmpty(selectedId)) local.RemoveAll(port => port.Id != selectedId);

        var view = seat.Entity.Data.GetWorldTransform().Orientation;
        LandingPair? nearest = null, parking = null;
        LandingReport Report(bool complete) => new(nearest, parking, complete, connectors, selectedId,
            string.IsNullOrEmpty(selectedId) ? null : nearest);
        if (local.Count == 0) return Report(true);
        // Read the game's selected counterpart before spending the rest of the budget on approach targets.
        foreach (var port in local)
        {
            var connector = port.Connector;
            var alignment = connector.Entity.TryGet<MechanicalBlockCounterpartAlignmentComponent>();
            var parkingTarget = FindParkingTarget(alignment);
            var remote = connector.IsConnected
                ? connector.ConnectedEntity?.TryGet<ConnectorComponent>()
                : parkingTarget ?? port.Detector?.TryGetCounterpart() as ConnectorComponent;
            if (remote == null || remote.Entity.TryGet<CubeBlockComponent>()?.Grid == ownGrid ||
                local.Any(candidate => candidate.Connector.Entity == remote.Entity)) continue;
            var status = alignment?.CurrentStatus ?? MechanicalBlockCounterpartAlignmentComponent.Status.Idle;
            bool parkOffered = parkingTarget != null && alignment is IParkingBrake { CanPark: true };
            bool blue = connector.Entity.TryGet<PowerableBlockComponent>() is
                { Functional: true, Supplied: true, Enabled: true } &&
                IndicatorIsLockable(status, counterpartDetected: true);
            bool ready = !connector.IsConnected && (parkOffered || blue);
            bool? precisionReady = ready ? connector.IsAlignedWellEnoughToConnectWith(remote) : null;
            Consider(port, remote.WorldSpacePivotTransform, ready, connector.IsConnected,
                precisionReady: precisionReady, remote: remote);
        }

        foreach (var remote in others)
        {
            if (Expired(started)) return Report(false);
            var target = remote.WorldSpacePivotTransform;
            foreach (var port in local) Consider(port, target, false, false, remote);
        }
        return Report(true);

        void Consider(Port port, WorldTransform target, bool ready, bool locked,
            ConnectorComponent? approachTarget = null, bool? precisionReady = null, ConnectorComponent? remote = null)
        {
            var delta = target.Position - port.Pivot.Position;
            var length2 = delta.LengthSquared();
            if (!double.IsFinite(length2) || length2 > range * range) return;
            if (approachTarget != null)
            {
                locked = port.Connector.IsConnected && port.Connector.ConnectedEntity == approachTarget.Entity;
                if (!locked && !port.Connector.CanConnectTo(approachTarget)) return;
                ready = !locked && port.Detector == null && port.Connector.IsAlignedWellEnoughToConnectWith(approachTarget);
            }
            var pair = Measure(port.Name, port.Pivot.Orientation, target.Orientation, view, delta, Math.Sqrt(length2), ready, locked)
                with { PrecisionReady = precisionReady };
            if (trackDocking && (remote ?? approachTarget) is { } counterpart &&
                (Preferred(pair, nearest) || (port.Parking && Preferred(pair, parking))))
                pair = pair with { Link = new(port.Connector, counterpart) };
            if (Preferred(pair, nearest)) nearest = pair;
            if (port.Parking && Preferred(pair, parking)) parking = pair;
        }
    }

    private static ConnectorComponent? FindParkingTarget(MechanicalBlockCounterpartAlignmentComponent? alignment)
    {
        // The native parking action uses the active pair even when the proximity detector returns a different candidate.
        if (alignment == null || ActiveConnection?.GetValue(alignment) is not { } connection ||
            ActiveCounterpart?.GetValue(connection) is not MechanicalBlockCounterpartAlignmentComponent counterpart)
            return null;
        return counterpart.Entity.TryGet<ConnectorComponent>();
    }

    internal static bool IndicatorIsLockable(MechanicalBlockCounterpartAlignmentComponent.Status status,
        bool counterpartDetected)
    {
        const MechanicalBlockCounterpartAlignmentComponent.Status inProgress =
            MechanicalBlockCounterpartAlignmentComponent.Status.Paired | MechanicalBlockCounterpartAlignmentComponent.Status.Aligning;
        return (status & MechanicalBlockCounterpartAlignmentComponent.Status.ReadyToConnect) != 0 ||
            ((status & inProgress) == 0 && counterpartDetected);
    }

    private static bool Expired(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds > MaxScanMilliseconds;

    private static bool Preferred(LandingPair pair, LandingPair? current) => current == null ||
        Rank(pair) > Rank(current) || Rank(pair) == Rank(current) && pair.Distance < current.Distance;

    private static int Rank(LandingPair pair) => pair.Locked ? 2 : pair.Ready ? 1 : 0;

    internal static LandingPair Measure(string name, Quaternion local, Quaternion target, Quaternion view,
        Vector3D delta, double distance, bool ready, bool locked)
    {
        Vector3 forward = local.GetForward();
        Vector3 viewUp = view.GetUp();
        Vector3 up = viewUp - forward * Vector3.Dot(viewUp, forward);
        if (up.LengthSquared() < .01f)
        {
            Vector3 viewRight = view.GetRight();
            up = Vector3.Cross(viewRight, forward);
        }
        up = Vector3.Normalize(up);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));

        // Standard SE2 connectors constrain the facing directions. Twist about their shared axis is free.
        Vector3 desired = -target.GetForward();
        Vector3 axis = Vector3.Cross(forward, desired);
        float alignment = Math.Clamp(Vector3.Dot(forward, desired), -1, 1);
        float sine = axis.Length();
        Vector3 turn = sine > .00001f
            ? axis * (float)(Degrees(Math.Atan2(sine, alignment)) / sine)
            : alignment < 0 ? up * 180 : Vector3.Zero;
        double pitch = Vector3.Dot(turn, view.GetRight());
        double yaw = -Vector3.Dot(turn, view.GetUp());
        double roll = Vector3.Dot(turn, view.GetForward());
        Vector3 targetRight = -target.GetRight();
        Vector3 targetUp = target.GetUp();
        return new(name, distance, Vector3D.Dot(right, delta), Vector3D.Dot(up, delta), Vector3D.Dot(forward, delta),
            pitch, yaw, roll, ready, locked)
        {
            Face = new(Vector3.Dot(targetRight, right), Vector3.Dot(targetRight, up), Vector3.Dot(targetRight, forward),
                Vector3.Dot(targetUp, right), Vector3.Dot(targetUp, up), Vector3.Dot(targetUp, forward))
        };
    }

    private static double Degrees(double radians) => radians * (180 / Math.PI);
}
