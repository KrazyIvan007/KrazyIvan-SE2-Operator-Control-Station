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
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class LandingTelemetry
{
    private const double Range = 100;
    private const double MaxScanMilliseconds = 5;
    private static readonly Regex ParkingLabel = new(@"\bParking Connector\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private sealed record Port(ConnectorComponent Connector, string Name, WorldTransform Pivot, bool Parking,
        MechanicalBlockCounterpartDetectionComponent? Detector);
    private const BindingFlags InstanceMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? ActiveConnection =
        typeof(MechanicalBlockCounterpartAlignmentComponent).GetField("_currentConnection", InstanceMembers);
    private static readonly PropertyInfo? ActiveCounterpart = ActiveConnection == null ? null :
        Nullable.GetUnderlyingType(ActiveConnection.FieldType)?.GetProperty("Counterpart", InstanceMembers);

    internal static LandingReport? Capture(BlockOctreeComponent? storage, CubeBlockComponent seat)
    {
        if (Sessions.Server is not { } server || storage?.Entity.TryGet<CubeGridComponent>() is not { } ownGrid)
            return null;

        long started = Stopwatch.GetTimestamp();
        var local = new List<Port>();
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if (Expired(started)) return new(null, null, false);
            if (block?.Entity.TryGet<ConnectorComponent>() is not { } connector) continue;
            var label = block is FunctionalBlockComponent functional ? functional.DisplayName.EvaluateText() : null;
            label = string.IsNullOrWhiteSpace(label) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : label;
            local.Add(new(connector, label, connector.WorldSpacePivotTransform, ParkingLabel.IsMatch(label),
                block.Entity.TryGet<MechanicalBlockCounterpartDetectionComponent>()));
        }
        if (local.Count == 0) return new(null, null, true);

        var view = seat.Entity.Data.GetWorldTransform().Orientation;
        LandingPair? nearest = null, parking = null;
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
            Consider(port, remote.WorldSpacePivotTransform, ready, connector.IsConnected, precisionReady: precisionReady);
        }

        foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Expired(started)) return new(nearest, parking, false);
            if (entity == ownGrid.Entity || entity.TryGet<BlockOctreeComponent>() is not { } other) continue;
            if (entity.Data.TryGet<BoundingBoxData>(out var bounds))
            {
                var box = bounds.BoundingBox;
                var center = WorldTransform.Transform((Vector3D)box.Center, entity.Data.GetWorldTransform());
                var radius = ((Vector3D)box.Max - (Vector3D)box.Min).Length() / 2;
                var reach = Range + radius;
                if (!local.Any(port => (port.Pivot.Position - center).LengthSquared() <= reach * reach)) continue;
            }

            foreach (var block in other.GetAllCubeBlocks())
            {
                if (Expired(started)) return new(nearest, parking, false);
                if (block?.Entity.TryGet<ConnectorComponent>() is not { } remote) continue;
                var target = remote.WorldSpacePivotTransform;
                foreach (var port in local)
                    Consider(port, target, false, false, remote);
            }
        }
        return new(nearest, parking, true);

        void Consider(Port port, WorldTransform target, bool ready, bool locked,
            ConnectorComponent? approachTarget = null, bool? precisionReady = null)
        {
            var delta = target.Position - port.Pivot.Position;
            var length2 = delta.LengthSquared();
            if (!double.IsFinite(length2) || length2 > Range * Range) return;
            if (approachTarget != null)
            {
                locked = port.Connector.IsConnected && port.Connector.ConnectedEntity == approachTarget.Entity;
                if (!locked && !port.Connector.CanConnectTo(approachTarget)) return;
                ready = !locked && port.Detector == null && port.Connector.IsAlignedWellEnoughToConnectWith(approachTarget);
            }
            var pair = Measure(port.Name, port.Pivot.Orientation, target.Orientation, view, delta, Math.Sqrt(length2), ready, locked)
                with { PrecisionReady = precisionReady };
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
