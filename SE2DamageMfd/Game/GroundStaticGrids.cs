using System.Diagnostics;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record GroundStaticPoint(double X, double Y, double Elevation);
internal sealed record GroundStaticShape(GroundStaticPoint[] Corners, GroundStaticPoint[] Connectors);

internal sealed class GroundStaticGrids
{
    private const double ConnectorRange = 500;
    private sealed record Structure(WorldTransform Transform, Vector3D Min, Vector3D Max, Vector3D[] Corners,
        Vector3D[] Connectors);
    private readonly Dictionary<int, Structure> structures = [];
    private long nextScan;

    internal void Reset()
    {
        structures.Clear();
        nextScan = 0;
    }

    internal GroundStaticShape[] Capture(Vector3D ship, Vector3D center, double range, int ownGridId,
        Func<Vector3D, GroundStaticPoint> project)
    {
        long now = Environment.TickCount64;
        if (now >= nextScan)
        {
            nextScan = now + 1500;
            structures.Clear();
            var session = Sessions.Server ?? Sessions.Client;
            var started = Stopwatch.GetTimestamp();
            if (session != null)
                foreach (var entity in session.GetEntitiesOfType<CubeGridComponent>())
                {
                    if (structures.Count >= 32 || Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2) break;
                    int id = GridHelper.GetGridId(entity.Data);
                    if (id == ownGridId ||
                        entity.TryGet<GridPhysicsComponent>()?.GridMotionType != BodyArgs.Motion.Static ||
                        ReadStructure(entity.TryGet<CubeGridComponent>()) is not { } station) continue;
                    var connectors = new List<Vector3D>();
                    bool near = DistanceSquared(ship, station.Transform, station.Min, station.Max) <= 600 * 600;
                    structures[id] = station;
                    if (entity.TryGet<BlockOctreeComponent>() is { } storage)
                    {
                        foreach (var block in storage.GetAllCubeBlocks())
                        {
                            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2) break;
                            if (block?.Entity.TryGet<ConnectorComponent>() is not { } connector) continue;
                            if (near && connectors.Count < 32)
                                connectors.Add(connector.WorldSpacePivotTransform.Position);
                            if (structures.Count >= 32 ||
                                connector is not { IsConnected: true, ConnectedEntity: { } remote } ||
                                remote.TryGet<ConnectorComponent>() is not { IsConnected: true, ConnectedEntity: { } local } ||
                                local != block.Entity || remote.TryGet<CubeBlockComponent>() is not { } docked)
                                continue;
                            int dockedId = GridHelper.GetGridId(docked.Grid.Data);
                            if (dockedId != ownGridId && !structures.ContainsKey(dockedId) &&
                                ReadStructure(docked.Grid) is { } shipShape)
                                structures.Add(dockedId, shipShape);
                        }
                    }
                    structures[id] = station with { Connectors = connectors.ToArray() };
                }
        }
        return structures.Values.Select(grid =>
        {
            var corners = grid.Corners.Select(project).ToArray();
            if (corners.All(p => p.X < -1) || corners.All(p => p.X > 1) ||
                corners.All(p => p.Y < -1) || corners.All(p => p.Y > 1)) return null;
            var markers = DistanceSquared(ship, grid.Transform, grid.Min, grid.Max) <= ConnectorRange * ConnectorRange
                ? grid.Connectors.Select(project).Where(p => Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1).ToArray() : [];
            return new GroundStaticShape(corners, markers);
        }).OfType<GroundStaticShape>().ToArray();

        Structure? ReadStructure(CubeGridComponent? grid)
        {
            if (grid == null || !grid.Entity.Data.TryGet<BoundingBoxData>(out var bounds)) return null;
            var world = grid.Entity.Data.GetWorldTransform();
            var min = (Vector3D)bounds.BoundingBox.Min;
            var max = (Vector3D)bounds.BoundingBox.Max;
            if (DistanceSquared(center, world, min, max) > 3 * range * range) return null;
            var corners = new Vector3D[8];
            for (int i = 0; i < corners.Length; i++)
                corners[i] = WorldTransform.Transform(new Vector3D(
                    (i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y,
                    (i & 4) == 0 ? min.Z : max.Z), world);
            return new(world, min, max, corners, []);
        }
    }

    private static double DistanceSquared(Vector3D point, WorldTransform transform, Vector3D min, Vector3D max)
    {
        var local = Vector3D.Transform(point - transform.Position, Quaternion.Inverse(transform.Orientation));
        var nearest = new Vector3D(Math.Clamp(local.X, min.X, max.X),
            Math.Clamp(local.Y, min.Y, max.Y), Math.Clamp(local.Z, min.Z, max.Z));
        return (local - nearest).LengthSquared();
    }
}
