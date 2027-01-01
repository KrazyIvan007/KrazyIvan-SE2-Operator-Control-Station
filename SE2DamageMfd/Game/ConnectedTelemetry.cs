using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Collections;
using Keen.VRage.Library.Utils;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class ConnectedTelemetry
{
    private const double ScanBudgetMs = 6;
    private const string Unavailable = "N/A";
    private static readonly FieldInfo? ResourceNodes = typeof(ResourceDistributorComponent)
        .GetField("_parentToResourceNode", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? ResourceDefinitions = typeof(ResourceDistributorComponent)
        .GetField("_resources", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly StringId Electricity = StringId.Get("ResourceElectricity");
    private static readonly StringId GasHydrogen = StringId.Get("ResourceHydrogen");
    private static readonly StringId GasOxygen = StringId.Get("ResourceOxygen");

    private sealed record Dock(CubeBlockComponent Local, CubeBlockComponent Remote);
    private readonly record struct Transfer(string Power, string Hydrogen, string Oxygen)
    {
        internal static readonly Transfer Unknown = new(Unavailable, Unavailable, Unavailable);
    }
    private struct NodeFlow
    {
        internal double Power;
        internal double Hydrogen;
        internal double Oxygen;
    }

    internal static ConnectedReport Capture(CubeGridComponent? authoritativeGrid)
    {
        if (authoritativeGrid?.Entity.TryGet<BlockOctreeComponent>() is not { } localBlocks)
            return new("Locked connectors unavailable in this simulation.", []);

        long started = Stopwatch.GetTimestamp();
        var neighbors = new Dictionary<CubeGridComponent, List<Dock>>();
        bool complete = true;
        int inspected = 0;
        foreach (var block in localBlocks.GetAllCubeBlocks())
        {
            if ((++inspected & 63) == 0 && Expired(started))
            {
                complete = false;
                break;
            }
            if (block?.Entity.TryGet<ConnectorComponent>() is not { IsConnected: true, ConnectedEntity: { } remoteEntity }
                || remoteEntity.TryGet<ConnectorComponent>() is not { IsConnected: true, ConnectedEntity: { } localEntity }
                || localEntity != block.Entity
                || remoteEntity.TryGet<CubeBlockComponent>() is not { } docked
                || ReferenceEquals(docked.Grid, authoritativeGrid))
                continue;

            if (!neighbors.TryGetValue(docked.Grid, out var docks))
                neighbors.Add(docked.Grid, docks = []);
            docks.Add(new(block, docked));
        }

        var grids = new List<ConnectedGrid>(neighbors.Count);
        foreach (var (grid, docks) in neighbors)
        {
            var storage = grid.Entity.TryGet<BlockOctreeComponent>();
            var (ownership, used, capacity) = ReadGridSummary(grid, storage, started);
            var flows = complete && docks.Count == 1 && !Expired(started)
                ? ReadTransfer(authoritativeGrid, grid, docks[0], started) : Transfer.Unknown;
            bool? isStatic = grid.Entity.TryGet<GridPhysicsComponent>() is { } physics
                ? physics.GridMotionType == BodyArgs.Motion.Static : null;
            var links = docks.Select(dock => new ConnectedLink(
                $"{CellId(dock.Local)}:{CellId(dock.Remote)}", BlockName(dock.Local), BlockName(dock.Remote),
                flows.Power, flows.Hydrogen, flows.Oxygen)).ToArray();
            int gridId = GridHelper.GetGridId(grid.Data);
            string id = gridId > 0 ? gridId.ToString(CultureInfo.InvariantCulture) : $"session:{grid.DEntity}";
            string label = grid.DisplayName.EvaluateText();
            grids.Add(new(id, string.IsNullOrWhiteSpace(label) ? "Unnamed grid" : label, Extent(storage), isStatic,
                ownership, used, capacity, links, flows.Power, flows.Hydrogen, flows.Oxygen));
        }

        string status = !complete ? "Locked connector scan incomplete."
            : grids.Count == 0 ? "No locked connectors." : "";
        return new(status, grids.OrderBy(grid => grid.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(grid => grid.Id, StringComparer.Ordinal).ToArray());
    }

    private static (string Ownership, double? Used, double? Capacity) ReadGridSummary(
        CubeGridComponent grid, BlockOctreeComponent? storage, long started)
    {
        var directOwner = grid.Entity.TryGet<OwnershipComponent>();
        string? verifiedOwner = directOwner != null && (long)directOwner.Owner != 0 ? DescribeOwner(directOwner) : null;
        if (storage == null) return (verifiedOwner ?? Unavailable, null, null);

        OwnershipComponent? blockOwner = null;
        bool mixedOwnership = false;
        double used = 0, capacity = 0;
        int inspected = 0;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if ((++inspected & 63) == 0 && Expired(started)) return (verifiedOwner ?? Unavailable, null, null);
            if (block == null) continue;

            if (verifiedOwner == null && !mixedOwnership &&
                block.Entity.TryGet<OwnershipComponent>() is { } candidate && (long)candidate.Owner != 0)
            {
                if (blockOwner == null) blockOwner = candidate;
                else if (!blockOwner.Owner.Equals(candidate.Owner)) mixedOwnership = true;
            }

            bool? inTotals = null;
            foreach (var component in block.Entity.Components)
            {
                if (component is not InventoryComponent inventory) continue;
                inTotals ??= Hooks.CountsTowardCargo(Hooks.InventoryKind(block));
                if (!inTotals.Value) break;
                var mass = inventory.Mass;
                double max = (double)mass.Max, current = (double)mass.Current;
                if (max > 0 && double.IsFinite(max) && double.IsFinite(current))
                {
                    used += current;
                    capacity += max;
                }
            }
        }

        var ownership = verifiedOwner ?? (mixedOwnership ? "Mixed block ownership"
            : blockOwner != null ? $"Block owner: {DescribeOwner(blockOwner)}"
            : directOwner != null ? "Unowned" : Unavailable);
        return (ownership, used, capacity);
    }

    private static string DescribeOwner(OwnershipComponent owner)
    {
        var identity = owner.Owner;
        var viewer = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        if (viewer.HasValue && viewer.Value.Equals(identity)) return "You";
        var identities = Sessions.Server?.SessionComponents.TryGet<IdentitiesSessionComponent>();
        if (identities?.IsNPC(identity) == true) return "NPC";
        return $"In-game identity {(long)identity}";
    }

    private static Transfer ReadTransfer(CubeGridComponent local, CubeGridComponent remote, Dock dock, long started)
    {
        if (dock.Local.Entity.TryGet<MechanicalConveyorComponent>() is not { IsConnected: true } localConveyor
            || dock.Remote.Entity.TryGet<MechanicalConveyorComponent>() is not { IsConnected: true } remoteConveyor
            || local.Entity.TryGet<ConveyorSystemComponent>() is not { } localSystem
            || remote.Entity.TryGet<ConveyorSystemComponent>() is not { } remoteSystem)
            return Transfer.Unknown;

        var localGraph = localSystem.ConveyorGraph;
        var remoteGraph = remoteSystem.ConveyorGraph;
        // A unique, verified cross-grid link is a cut. Every resource flowing across it
        // must appear with opposite sign in the two grids' measured ResourceFlow totals.
        // With other links, the engine's per-node flow cannot identify this connector.
        if (localGraph.Links.Count != 1 || remoteGraph.Links.Count != 1
            || !localGraph.TryGetNodeIndex(localConveyor.DEntity, localConveyor.Definition.SubgraphNodeId, out var localNode)
            || !remoteGraph.TryGetNodeIndex(remoteConveyor.DEntity, remoteConveyor.Definition.SubgraphNodeId, out var remoteNode)
            || localGraph.Links[0] != (localNode, remoteNode, remoteSystem)
            || remoteGraph.Links[0] != (remoteNode, localNode, localSystem)
            || !TryReadNodeFlow(local, started, out var ours) || !TryReadNodeFlow(remote, started, out var theirs))
            return Transfer.Unknown;

        return new(Direction(ours.Power, theirs.Power), Direction(ours.Hydrogen, theirs.Hydrogen),
            Direction(ours.Oxygen, theirs.Oxygen));
    }

    private static bool TryReadNodeFlow(CubeGridComponent grid, long started, out NodeFlow total)
    {
        total = default;
        var distributor = grid.Entity.TryGet<ResourceDistributorComponent>();
        if (distributor == null ||
            ResourceNodes?.GetValue(distributor) is not HashSetDictionary<DEntity, DEntity> index)
            return false;

        foreach (var (_, entities) in index)
        {
            foreach (var entity in entities)
            {
                if (Expired(started)) return false;
                var node = new DEntityContext(grid.Entity.Scene, entity);
                if (!node.TryGet<ResourceNode>(out var resource)) return false;
                // The game removes ResourceFlow data from registered nodes when flow is zero.
                if (!node.TryGet<ResourceFlow>(out var flow)) continue;
                double amount = (double)flow.CurrentFlow;
                if (resource.ResourceType == Electricity) total.Power += amount;
                else if (resource.ResourceType == GasHydrogen) total.Hydrogen += amount;
                else if (resource.ResourceType == GasOxygen) total.Oxygen += amount;
            }
        }
        return true;
    }

    internal static GridElectricalPower? ReadAssemblyElectricalPower(CubeGridComponent[] grids,
        HashSet<DEntityContext> batteries, string? unit, HashSet<DEntityContext> electricalBlocks,
        Func<DEntityContext,bool> inAssembly,
        Dictionary<DEntityContext,(double Input,double Output,double MaxIn,double MaxOut,bool Battery)>? consumers = null)
    {
        if (grids.Length == 0) return null;
        var seen = new HashSet<DEntityContext>();
        GridElectricalPower total = new(0, 0, 0, 0, 0, 0, unit);
        long started = Stopwatch.GetTimestamp();
        foreach (var grid in grids)
        {
            var part = ReadElectricalPower(grid, batteries, seen, started, total.Unit, electricalBlocks, inAssembly, consumers);
            if (part == null) return null;
            total = new(total.Generation + part.Generation, total.BatteryDischarge + part.BatteryDischarge,
                total.Demand + part.Demand, total.Served + part.Served, total.Available + part.Available, 0, part.Unit);
        }
        return total with { Spare = Math.Max(0, total.Available - total.Demand) };
    }

    private static GridElectricalPower? ReadElectricalPower(CubeGridComponent grid, HashSet<DEntityContext> batteries,
        HashSet<DEntityContext> seen, long started, string? unit, HashSet<DEntityContext> electricalBlocks,
        Func<DEntityContext,bool> inAssembly,
        Dictionary<DEntityContext,(double Input,double Output,double MaxIn,double MaxOut,bool Battery)>? consumers)
    {
        var distributor = grid.Entity.TryGet<ResourceDistributorComponent>();
        if (distributor == null) return new(0, 0, 0, 0, 0, 0, unit);
        if (ResourceNodes?.GetValue(distributor) is not HashSetDictionary<DEntity, DEntity> index)
            return null;

        double generation = 0, batteryDischarge = 0, demand = 0, served = 0, available = 0;
        bool hasElectricalNodes = false;
        foreach (var (parent, entities) in index)
        {
            // Distributor membership alone must never extend the mechanical assembly across a connector.
            var owner = new DEntityContext(grid.Entity.Scene, parent);
            if (!inAssembly(owner)) continue;
            foreach (var entity in entities)
            {
                if (Expired(started)) return null;
                var node = new DEntityContext(grid.Entity.Scene, entity);
                if (!seen.Add(node)) continue;
                if (!node.TryGet<ResourceNode>(out var resource)) return null;
                if (resource.ResourceType != Electricity) continue;
                electricalBlocks.Add(owner);

                hasElectricalNodes = true;
                bool battery = batteries.Contains(node);
                double amount = node.TryGet<ResourceFlow>(out var flow) ? (double)flow.CurrentFlow : 0;
                double input = Math.Max(0, amount);
                double output = Math.Max(0, -amount);
                // An auto-mode battery can offer both charging and discharging capacity.
                demand += battery ? input : (double)resource.MaxResourcesIn;
                available += (double)resource.MaxResourcesOut;
                served += input;
                if (consumers != null)
                {
                    var prior=consumers.GetValueOrDefault(owner);
                    consumers[owner]=(prior.Input+input,prior.Output+output,prior.MaxIn+(double)resource.MaxResourcesIn,
                        prior.MaxOut+(double)resource.MaxResourcesOut,prior.Battery||battery);
                }
                if (battery) batteryDischarge += output;
                else generation += output;
            }
        }
        if (unit == null && hasElectricalNodes &&
            ResourceDefinitions?.GetValue(distributor) is ResourceTypeDefinitionPostprocessor definitions)
            unit = definitions.GetResource(Electricity)?.FlowRateUnits.ToString();
        return new(generation, batteryDischarge, demand, served, available,
            Math.Max(0, available - demand), unit);
    }

    private static string Direction(double ours, double theirs)
    {
        const double tolerance = .000001;
        if (!double.IsFinite(ours) || !double.IsFinite(theirs) || Math.Abs(ours + theirs) > tolerance)
            return Unavailable;
        return ours > tolerance ? "Pushing to ship" : ours < -tolerance ? "Pulling from ship" : "Idle";
    }

    private static double? Extent(BlockOctreeComponent? storage)
    {
        if (storage?.Boundary is not { } bounds) return null;
        var size = bounds.Max - bounds.Min;
        return size.X >= 0 && size.Y >= 0 && size.Z >= 0
            ? (Math.Max(size.X, Math.Max(size.Y, size.Z)) + 1d) * CubeGridCoords.CELL_SIZE : null;
    }

    private static string BlockName(CubeBlockComponent block)
    {
        var name = block is FunctionalBlockComponent functional ? functional.DisplayName.EvaluateText() : null;
        return string.IsNullOrWhiteSpace(name) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : name;
    }

    private static string CellId(CubeBlockComponent block)
    {
        var cell = block.AABB.Min;
        return FormattableString.Invariant($"{cell.X},{cell.Y},{cell.Z}");
    }

    private static bool Expired(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds > ScanBudgetMs;
}
