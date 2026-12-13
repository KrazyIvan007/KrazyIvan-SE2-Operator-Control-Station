using System.Globalization;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class RadioTelemetry
{
    private readonly record struct Broadcast(CubeBlockComponent Block, Vector3D Position, double RangeSquared);

    internal static RadioReport? Capture(CubeGridComponent? serverGrid, CubeBlockComponent cockpit)
    {
        if (serverGrid == null || Sessions.Server is not { } server)
            return null;

        var ownShip = serverGrid.GetAllGridsInShip().ToHashSet();
        ownShip.Add(serverGrid.Entity);
        var receivers = new List<Broadcast>();
        var broadcasters = new List<Broadcast>();
        foreach (var entity in server.GetEntitiesOfType<AntennaComponent>())
        {
            if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                entity.TryGet<AntennaComponent>() is not { } antenna ||
                antenna.Data.Has<DisabledTag>() ||
                entity.TryGet<FunctionalBlockComponent>() is { Working: false })
                continue;

            var range = antenna.Definition.MaxBroadcastRange;
            if (!float.IsFinite(range) || range <= 0)
                continue;

            var broadcast = new Broadcast(block, entity.Data.GetWorldTransform().Position, (double)range * range);
            if (ownShip.Contains(block.Grid.Entity))
                receivers.Add(broadcast);
            else if (antenna.Definition.HUDMarker != null)
                broadcasters.Add(broadcast);
        }

        if (receivers.Count == 0)
            return new RadioReport(false, []);

        var cockpitTransform = cockpit.Entity.Data.GetWorldTransform();
        var inverse = Quaternion.Inverse(cockpitTransform.Orientation);
        var contacts = new List<RadioContact>();
        foreach (var broadcast in broadcasters)
        {
            // A broadcast must reach the receiver, and the source must also lie within
            // that same receiving antenna's radius.
            if (!receivers.Exists(receiver => (receiver.Position - broadcast.Position).LengthSquared()
                <= Math.Min(receiver.RangeSquared, broadcast.RangeSquared)))
                continue;

            var grid = broadcast.Block.Grid;
            var gridId = GridHelper.GetGridId(grid.Data);
            if (gridId < 0)
                continue;

            var cell = broadcast.Block.AABB.Min;
            var id = string.Create(CultureInfo.InvariantCulture, $"{gridId}/{cell.X},{cell.Y},{cell.Z}");
            var name = grid.DisplayName.EvaluateText();
            var delta = broadcast.Position - cockpitTransform.Position;
            var distance = delta.Length();
            if (!double.IsFinite(distance))
                continue;

            var local = Vector3D.Transform(delta, inverse);
            contacts.Add(new RadioContact(id, name, broadcast.Position.X, broadcast.Position.Y,
                broadcast.Position.Z, distance, local.X, local.Z, local.Y,
                grid.Entity.TryGet<GridPhysicsComponent>() is { } physics && physics.GridMotionType == BodyArgs.Motion.Static));
        }

        return new RadioReport(true, contacts.OrderBy(contact => contact.DistanceMeters)
            .ThenBy(contact => contact.Id, StringComparer.Ordinal).ToArray());
    }
}

internal sealed record RadioContact(string Id, string Name, double X, double Y, double Z,
    double DistanceMeters, double RadarX, double RadarY, double RadarZ, bool Static = false);
internal sealed record RadioReport(bool AntennaEnabled, RadioContact[] Contacts);
