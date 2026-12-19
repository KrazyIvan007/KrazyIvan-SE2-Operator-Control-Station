using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;

namespace SE2DamageMfd.Game;

internal static class MechanicalGridScope
{
    internal static CubeGridComponent[] Collect(CubeGridComponent root, Func<CubeGridComponent, bool>? allowed = null)
    {
        var grids = new List<CubeGridComponent> { root };
        var visited = new HashSet<CubeGridComponent> { root };
        for (int index = 0; index < grids.Count; index++)
        {
            if (grids[index].Entity.TryGet<BlockOctreeComponent>() is not { } storage) continue;
            foreach (var block in storage.GetAllCubeBlocks())
            {
                if (Neighbor(block) is { } grid && visited.Add(grid) && (allowed == null || allowed(grid)))
                    grids.Add(grid);
            }
        }
        return grids.ToArray();
    }

    internal static CubeGridComponent? Neighbor(CubeBlockComponent? block)
    {
        if (block?.Entity is not { } entity) return null;
        MechanicalBlockComponent? joint = entity.TryGet<ToppedMechanicalBlockComponent>();
        joint ??= entity.TryGet<MechanicalTopComponent>();
        if (joint is not { IsConnected: true, ConnectedEntity: { } remote } ||
            remote.TryGet<MechanicalBlockComponent>() is not { IsConnected: true } peer ||
            peer.ConnectedEntity != entity || !ReferenceEquals(remote.Scene, entity.Scene))
            return null;
        return remote.TryGet<CubeBlockComponent>()?.Grid;
    }
}
