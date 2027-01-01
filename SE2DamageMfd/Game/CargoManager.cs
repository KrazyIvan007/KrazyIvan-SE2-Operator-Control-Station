using System.Diagnostics;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Inventories;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace SE2DamageMfd.Game;

[FeatureDeclarations]
internal static partial class CargoManager
{
    private static readonly Guid CargoContainerKind = new("39699122-1fe4-4ed4-a9e2-9f2797067398");
    private static readonly HashSet<Guid> DedicatedCargoDefinitions =
    [
        new("8ced36e2-2819-4ad7-a01d-5cbb65308368"),
        new("9bc551c6-54eb-4064-84b6-62ed87018dec"),
        new("080a80fc-435e-46d7-89c0-8c4b38113f28")
    ];
    private sealed record Rule(string[] Categories, string[] Items, bool PlayerManaged = false, bool Dump = false, bool All = false,
        Dictionary<string, decimal>? Quotas = null);
    private sealed record GridRules(bool Enabled, Dictionary<string, Rule> Containers, Ocs.Production.Plan? Production = null, string[]? Refilling = null);
    private sealed record Edit(Guid World, int ProcessId, string CommandId, string Context, int Grid, string? Container,
        bool? Enabled, string[]? Categories, string[]? Items, string? Name, bool PlayerManaged = false, bool Dump = false,
        bool All = false, Dictionary<string, decimal>? Quotas = null);
    private sealed record Container(int Grid, string Id, string Name, InventoryComponent Inventory, FunctionalBlockComponent Block);
    // Persist indexes only. Re-discover live blocks and check ownership, routes and stock on every pass.
    private sealed class SortCursor
    {
        internal int Root, Remaining, PushStack, Source, PullStack;
        internal bool Pulling, FoundRule, HasPeer, NeedsMove, Rejected, Incomplete;
        private (bool Pull, int Source, int Index)? retry;

        // A route or stock count can straddle the deadline. Give that stack a fresh slice,
        // but do not let one consistently expensive route starve all the later stacks.
        internal void RetryStack()
        {
            var current = (Pulling, Source, Pulling ? PullStack : PushStack);
            if (retry == current)
            {
                Incomplete = true;
                retry = null;
                return;
            }
            retry = current;
            if (Pulling) PullStack--;
            else PushStack--;
        }

        internal void Next(int count)
        {
            Root = (Root + 1) % count;
            Remaining--;
            PushStack = Source = PullStack = 0;
            Pulling = false;
            retry = null;
        }
    }
    private sealed class SortDiscovery(CubeGridComponent root, int id)
    {
        private readonly HashSet<CubeGridComponent> seen = [root];
        private readonly Queue<CubeGridComponent> peers = new([root]);
        private readonly List<CubeGridComponent> neighbors = [];
        private readonly HashSet<CubeGridComponent> pendingNeighbors = [];
        private readonly List<Container> pending = [];
        private CubeGridComponent? current;
        private OwnershipComponent? owner;
        private int blockIndex;
        private int blockCount;
        private int acceptedGrids;
        private int committedContainers;
        private int committedNeighbors;
        internal int Id { get; } = id;
        internal List<Container> Containers { get; } = [];
        internal List<Container> RootContainers { get; } = [];
        internal Dictionary<InventoryComponent, Container> ByInventory { get; } = [];
        internal Dictionary<int, OwnershipComponent?> Owners { get; } = [];

        internal bool Advance(long started)
        {
            while (!OutOfTime(started))
            {
                if (current == null)
                {
                    if (acceptedGrids == 32 || !peers.TryDequeue(out current)) return true;
                    blockIndex = 0;
                    blockCount = -1;
                    committedContainers = committedNeighbors = 0;
                }
                if (!ReferenceEquals(current.Entity.Scene, Sessions.Server?.Scene) ||
                    current.Entity.TryGet<BlockOctreeComponent>() is not { } storage)
                {
                    current = null;
                    continue;
                }
                var blocks = storage.GetAllCubeBlocks();
                if (committedContainers == 0 && committedNeighbors == 0 &&
                    (blockCount != storage.CubeBlockCount || blockIndex > blocks.Length))
                {
                    blockIndex = 0;
                    blockCount = storage.CubeBlockCount;
                    owner = current.Entity.TryGet<OwnershipComponent>();
                    pending.Clear();
                    neighbors.Clear();
                    pendingNeighbors.Clear();
                }
                int gridId = GridHelper.GetGridId(current.Data);
                while (committedContainers == 0 && committedNeighbors == 0 &&
                    blockIndex < blocks.Length && !OutOfTime(started))
                {
                    var block = blocks[blockIndex++];
                    if (block == null) continue;
                    if (owner == null || (long)owner.Owner == 0)
                        owner = block.Entity.TryGet<OwnershipComponent>();
                    if (gridId >= 0)
                        foreach (var storageContainer in InventoriesOf(block, gridId))
                            pending.Add(storageContainer);
                    var neighbor = MechanicalGridScope.Neighbor(block);
                    if (neighbor == null && block.Entity.TryGet<ConnectorComponent>() is { IsConnected: true, ConnectedEntity: { } remote })
                        neighbor = remote.TryGet<CubeBlockComponent>()?.Grid;
                    if (neighbor is { } peer && !seen.Contains(peer) && pendingNeighbors.Add(peer))
                        neighbors.Add(peer);
                }
                if (committedContainers == 0 && committedNeighbors == 0 && blockIndex < blocks.Length) return false;
                if (gridId >= 0 && CanEditOwner(owner))
                {
                    while (committedContainers < pending.Count && !OutOfTime(started))
                    {
                        var container = pending[committedContainers++];
                        if (!ByInventory.TryAdd(container.Inventory, container)) continue;
                        Containers.Add(container);
                        if (gridId == Id) RootContainers.Add(container);
                    }
                    if (committedContainers < pending.Count) return false;
                    while (committedNeighbors < neighbors.Count && !OutOfTime(started))
                    {
                        var peer = neighbors[committedNeighbors++];
                        if (seen.Add(peer)) peers.Enqueue(peer);
                    }
                    if (committedNeighbors < neighbors.Count) return false;
                    Owners[gridId] = owner;
                    acceptedGrids++;
                }
                current = null;
            }
            return false;
        }
    }
    private static Dictionary<int, GridRules> rules = new();
    private static Guid world;
    private static CargoSortItem[]? catalog;
    private static SortDiscovery? sortDiscovery;
    private static string[] catalogCategories = [];
    private static string? lastEdit, status;
    private static int cursor;
    private static readonly Dictionary<int, SortCursor> ContainerCursors = new();
    private static readonly Dictionary<int, string> sortReports = new();
    private static bool writable;
    private static Feature? playerProtection;
    private static HashSet<InventoryComponent> protectedInventories = new();

    public static void Declare()
    {
        playerProtection = Feature.Define("Player-managed cargo conveyor protection", feature =>
        {
            var arguments = new[] { typeof(InventoryComponent), typeof(ItemDefinition) };
            feature.Postfix(typeof(InventorySystemComponent), "CanPullFrom", typeof(CargoManager), nameof(ProtectAutomaticTransfer), args: arguments);
            feature.Postfix(typeof(InventorySystemComponent), "CanPushTo", typeof(CargoManager), nameof(ProtectAutomaticTransfer), args: arguments);
        });
    }

    private static void ProtectAutomaticTransfer(InventoryComponent inventory, ref bool __result)
    {
        if (__result && Volatile.Read(ref protectedInventories).Contains(inventory)) __result = false;
    }

    private static string RulesFile(Guid id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "SE2OCS", "CargoRules", id.ToString("N") + ".json");

    internal static void Tick(Guid id)
    {
        if (Sessions.Server == null || id == Guid.Empty)
        {
            if (world != Guid.Empty) Volatile.Write(ref protectedInventories, new());
            production.Clear();
            productionSession = null;
            world = Guid.Empty;
            sortDiscovery = null;
            return;
        }
        if (world != id)
        {
            production.Clear();
            productionSession = null;
            world = id;
            Volatile.Write(ref protectedInventories, new());
            rules = new();
            ContainerCursors.Clear();
            sortReports.Clear();
            sortDiscovery = null;
            lastEdit = status = null;
            writable = true;
            try
            {
                var file = RulesFile(id);
                if (File.Exists(file)) rules = JsonSerializer.Deserialize<Dictionary<int, GridRules>>(File.ReadAllText(file)) ?? new();
                if (rules.Values.Any(grid => grid?.Containers == null || grid.Containers.Values.Any(rule => rule?.Categories == null || rule.Items == null)))
                { writable = false; status = "Cargo rule file is incomplete. Sorting is paused."; return; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            { writable = false; status = "Cargo rules could not be loaded. Sorting is paused."; }
        }

        if (!writable) return;
        RunProduction();
        RefreshProtection();
        var active = rules.Where(pair => pair.Value.Enabled && pair.Value.Containers.Values.Any(IsSorted)).Select(pair => pair.Key).ToArray();
        if (active.Length == 0) { sortDiscovery = null; return; }
        var started = Stopwatch.GetTimestamp();
        if (sortDiscovery != null && !active.Contains(sortDiscovery.Id)) sortDiscovery = null;
        if (sortDiscovery == null)
        {
            int chosen = active[(int)((uint)cursor++ % (uint)active.Length)];
            foreach (var entity in Sessions.Server.GetEntitiesOfType<CubeGridComponent>())
            {
                if (OutOfTime(started)) return;
                if (entity.TryGet<CubeGridComponent>() is not { } grid || GridHelper.GetGridId(grid.Data) != chosen) continue;
                sortDiscovery = new(grid, chosen);
                break;
            }
        }
        // Let expensive discovery finish without starving transfers of their entire time slice.
        if (sortDiscovery is not { } pass || !pass.Advance(started) ||
            Stopwatch.GetElapsedTime(started).TotalMilliseconds >= SortBudgetMs / 2) return;
        sortDiscovery = null;
        Sort(pass, started);
    }

    private const double SortBudgetMs = 8;
    private static bool OutOfTime(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds >= SortBudgetMs;

    private static void RefreshProtection()
    {
        var protectedGrids = rules.Where(pair => pair.Value.Containers.Values.Any(rule => rule.PlayerManaged))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Containers);
        if (protectedGrids.Count == 0 && Volatile.Read(ref protectedInventories).Count == 0) return;
        var inventories = new HashSet<InventoryComponent>();
        if (protectedGrids.Count > 0 && Sessions.Server is { } server)
            foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
                if (entity.TryGet<CubeGridComponent>() is { } grid && protectedGrids.TryGetValue(GridHelper.GetGridId(grid.Data), out var configured))
                    foreach (var container in Containers(grid))
                        if (configured.GetValueOrDefault(container.Id)?.PlayerManaged == true) inventories.Add(container.Inventory);
        Volatile.Write(ref protectedInventories, inventories);
    }

    internal static CargoManagerReport? Capture(CubeGridComponent[] assembly, string? context, string telemetry)
    {
        if (world == Guid.Empty || assembly.Length == 0 || context == null || !CanEditGrid(assembly[0])) return null;
        var grids = assembly.Where(grid => GridHelper.GetGridId(grid.Data) >= 0 && CanEditGrid(grid)).ToArray();
        EnsureCatalog();
        var inventories = grids.SelectMany(Containers).ToArray();
        ApplyAssignments(telemetry, context, grids, inventories);
        ApplyEdit(telemetry + ".cargo-command.json", context, grids, inventories);
        var result = grids.Select(grid =>
        {
            int id = GridHelper.GetGridId(grid.Data);
            var configured = writable ? rules.GetValueOrDefault(id) : null;
            return new CargoSortGrid(id, grid.DisplayName.EvaluateText(), configured?.Enabled == true,
                inventories.Where(container => container.Grid == id).Select(container =>
                {
                    var rule = configured?.Containers.GetValueOrDefault(container.Id);
                    bool connected = HasConveyor(container.Inventory);
                    var name = container.Block.DisplayName.EvaluateText();
                    return new CargoSortContainer(container.Id, string.IsNullOrWhiteSpace(name) ? container.Name : name,
                        connected, rule?.Categories ?? [], rule?.Items ?? [], rule?.PlayerManaged == true, rule?.Dump == true, IsAll(rule),
                        rule?.Quotas);
                }).ToArray());
        }).ToArray();
        return new(world, Environment.ProcessId, context, result, catalog!, lastEdit, status,
            ReadProduction(grids, inventories, telemetry + ".production-command.json", context),
            grids.Select(grid => GridHelper.GetGridId(grid.Data)).Distinct().Where(sortReports.ContainsKey)
                .ToDictionary(id => id, id => sortReports[id]));
    }

    private static void EnsureCatalog()
    {
        if (catalog != null) return;
        catalog = DefinitionManager.Instance.GetDefinitionsOfType<ItemDefinition>()
            .Select(item => new CargoSortItem(ItemId(item), item.DisplayName.EvaluateText(), Category(item)))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        catalogCategories = catalog.Select(item => item.Category).Distinct().ToArray();
    }

    private static void ApplyAssignments(string telemetry, string context, CubeGridComponent[] grids, Container[] containers)
    {
        string folder = Path.Combine(Path.GetDirectoryName(telemetry)!, "cargo-assignments",
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!Directory.Exists(folder)) return;
        foreach (string file in Directory.EnumerateFiles(folder, "*.json").Take(8))
        {
            string claimed = file + ".processing";
            try
            {
                File.Move(file, claimed, overwrite: true);
                ApplyEdit(claimed, context, grids, containers);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                try { File.Delete(claimed); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static bool CanEditGrid(CubeGridComponent grid)
    {
        var owner = grid.Entity.TryGet<OwnershipComponent>();
        if (owner == null || (long)owner.Owner == 0)
        {
            if (grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return false;
            foreach (var block in storage.GetAllCubeBlocks())
            {
                owner = block?.Entity.TryGet<OwnershipComponent>();
                if (owner != null && (long)owner.Owner != 0) break;
            }
        }
        return CanEditOwner(owner);
    }

    private static bool CanEditOwner(OwnershipComponent? ownership)
    {
        var identity = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        if (!identity.HasValue || (long)identity.Value == 0) return false;
        var owner = ownership?.Owner;
        return !owner.HasValue || (long)owner.Value == 0 || owner.Value.Equals(identity.Value) ||
            Sessions.Server?.SessionComponents.TryGet<FactionsSessionComponent>()?.InSameFaction(identity.Value, owner.Value) == true;
    }


    private static Container[] Containers(CubeGridComponent grid)
    {
        var result = new List<Container>();
        if (grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) return [];
        int gridId = GridHelper.GetGridId(grid.Data);
        if (gridId < 0) return [];
        foreach (var block in storage.GetAllCubeBlocks())
            foreach (var container in InventoriesOf(block, gridId))
                result.Add(container);
        return result.ToArray();
    }

    private static IEnumerable<Container> InventoriesOf(CubeBlockComponent? block, int gridId)
    {
        if (block is not FunctionalBlockComponent functional ||
            !IsDedicatedCargoDefinition(block.Definition.Guid, block.Definition.BlockKind?.Guid)) yield break;
        var entity = block.Entity;
        if (entity.TryGet<ConnectorComponent>() != null || entity.TryGet<CockpitComponent>() != null ||
            entity.TryGet<ItemToResourceConverterComponent>() != null || entity.TryGet<ResourceContainerComponent>() != null)
            yield break;
        int index = 0;
        foreach (var component in entity.Components)
        {
            if (component is not InventoryComponent inventory) continue;
            var pos = block.AABB.Min;
            string key = $"{pos.X},{pos.Y},{pos.Z}/{block.Definition.Guid:N}/{index++}";
            var label = functional.DisplayName.EvaluateText();
            yield return new(gridId, key, string.IsNullOrWhiteSpace(label) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : label, inventory, functional);
        }
    }

    internal static bool IsDedicatedCargoDefinition(Guid definition, Guid? kind) =>
        kind == CargoContainerKind || DedicatedCargoDefinitions.Contains(definition);

    private static bool HasConveyor(InventoryComponent inventory)
    {
        if (inventory.ConveyorSystem is not { } system) return false;
        int node = ConveyorSystemComponent.GetNodeIdByInventory(inventory);
        return node >= 0 && (system.ConveyorGraph.GetNodeEdgeCount(node) > 0 ||
            system.ConveyorGraph.TryGetLinkedConveyorSystem(node) != null);
    }

    private static bool Reachable(InventoryComponent source, InventoryComponent target, ItemDefinition item, bool forward, long started)
    {
        foreach (var reachable in ConveyorSystemComponent.IterateReachableInventories(source, item, forward, false))
        {
            if (OutOfTime(started)) return false;
            if (ReferenceEquals(reachable, target)) return true;
        }
        return false;
    }

    private static string ItemId(ItemDefinition item) => item.Guid.ToString("N");
    internal static IEnumerable<Ocs.Lcd.LcdStock> StockTargets(CubeBlockComponent block,int index,Guid worldId)
    {
        if(worldId!=world || world==Guid.Empty) yield break;
        var pos=block.AABB.Min;
        string key=$"{pos.X},{pos.Y},{pos.Z}/{block.Definition.Guid:N}/{index}";
        if(rules.GetValueOrDefault(GridHelper.GetGridId(block.Grid.Data))?.Containers.GetValueOrDefault(key)?.Quotas is not { Count:>0 } goals) yield break;
        EnsureCatalog();
        foreach(var item in catalog!)
            if(goals.TryGetValue(item.Id,out decimal target) && target>0) yield return new(item.Name,0,item.Category,(double)target);
    }

    internal static string Category(ItemDefinition item)
    {
        var key = item.DisplayName.TextId.ToString();
        if (key.Contains("Bottle", StringComparison.OrdinalIgnoreCase)) return "Bottles";
        if (item.Type != ItemTypes.Item) return item.Type.ToString();
        if (key.Contains("Ammo", StringComparison.OrdinalIgnoreCase) || key.Contains("Magazine", StringComparison.OrdinalIgnoreCase)) return "Ammo";
        if (key.Contains("Weapon", StringComparison.OrdinalIgnoreCase) || key.Contains("Rifle", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("Pistol", StringComparison.OrdinalIgnoreCase) || key.Contains("Launcher", StringComparison.OrdinalIgnoreCase)) return "Weapons";
        return item.Type.ToString();
    }

    private static bool IsAll(Rule? rule)
    {
        if (rule == null || rule.PlayerManaged || rule.Dump) return false;
        if (rule.All) return true;
        if (rule.Categories.Length == 0) return false;
        EnsureCatalog();
        return catalogCategories.Length > 0 && rule.Categories.Length >= catalogCategories.Length &&
            catalogCategories.All(rule.Categories.Contains);
    }

    private static bool IsSorted(Rule rule) => !rule.PlayerManaged && !IsAll(rule);

    private static int Match(Rule? rule, ItemDefinition item) => rule == null || IsAll(rule) ? 0 :
        rule.Items.Contains(ItemId(item)) ? 2 : rule.Categories.Contains(Category(item)) ? 1 : -1;

    private static double? AmountOf(Dictionary<(InventoryComponent, ItemDefinition), double> amounts,
        InventoryComponent inventory, ItemDefinition item, long started)
    {
        if (amounts.TryGetValue((inventory, item), out var cached)) return cached;
        double amount = 0;
        foreach (var stack in inventory.Items)
        {
            if (OutOfTime(started)) return null;
            if (stack.Definition == item) amount += (double)stack.Amount;
        }
        amounts[(inventory, item)] = amount;
        return amount;
    }

    private static double? Quota(Rule? rule, ItemDefinition item) =>
        rule?.Quotas?.TryGetValue(ItemId(item), out var quota) == true ? (double)quota : null;

    // A finite target can draw from equally specific ordinary storage. Without a target,
    // equal rules must never trade stacks back and forth. Keep exact item assignments ahead of categories.
    private static bool CanPull(int match, int sourceMatch, double? targetQuota, double? sourceQuota) =>
        match > 0 && (match > sourceMatch || (targetQuota.HasValue && (match == sourceMatch || sourceQuota.HasValue)));

    private static double AllowedByQuota(double amount, double? quota, double stored) =>
        quota.HasValue ? Math.Min(amount, Math.Max(0, quota.Value - stored)) : amount;

    private static FixedPoint ReceiveAmount(Dictionary<(InventoryComponent, ItemDefinition), double> amounts,
        FixedPoint amount, InventoryComponent inventory, ItemDefinition item, Rule? rule, long started)
    {
        var quota = Quota(rule, item);
        if (!quota.HasValue) return amount;
        return AmountOf(amounts, inventory, item, started) is { } stored
            ? (FixedPoint)AllowedByQuota((double)amount, quota, stored) : default;
    }

    private static void Sort(SortDiscovery discovery, long started)
    {
        // A successful transfer ends this pass, so totals can be reused while choosing a route.
        var amounts = new Dictionary<(InventoryComponent, ItemDefinition), double>();
        int gridId = discovery.Id;
        var candidates = discovery.RootContainers;
        if (!ContainerCursors.TryGetValue(gridId, out var progress))
            ContainerCursors[gridId] = progress = new();
        if (candidates.Count == 0)
        {
            ContainerCursors.Remove(gridId);
            sortReports[gridId] = "No accessible cargo containers found.";
            return;
        }
        if (progress.Remaining <= 0)
        {
            progress.Remaining = candidates.Count;
            progress.FoundRule = progress.HasPeer = progress.NeedsMove = progress.Rejected = progress.Incomplete = false;
        }
        while (progress.Remaining > 0)
        {
            if (Expired()) return;
            var container = candidates[progress.Root % candidates.Count];
            if (!Available(container) || Find(container) is not { } rule || !IsSorted(rule))
            {
                progress.Next(candidates.Count);
                continue;
            }
            progress.FoundRule = true;
            var stored = container.Inventory.Items;
            while (!progress.Pulling && progress.PushStack < stored.Length)
            {
                if (Expired()) return;
                int stackIndex = progress.PushStack++;
                var stack = stored[stackIndex];
                if (Match(rule, stack.Definition) >= 0) continue;
                progress.NeedsMove = true;
                List<Container> fallbacks = [];
                foreach (var peer in ConveyorSystemComponent.IterateReachableInventories(container.Inventory, stack.Definition, true, false))
                {
                    if (Expired()) { progress.RetryStack(); return; }
                    if (!discovery.ByInventory.TryGetValue(peer, out var target) || target == container || !Available(target)) continue;
                    var targetRule = Find(target);
                    int match = Match(targetRule, stack.Definition);
                    if (match > 0)
                    {
                        var amount = ReceiveAmount(amounts, stack.Amount, peer, stack.Definition, targetRule, started);
                        if (Expired()) { progress.RetryStack(); return; }
                        if ((double)amount > 0 && Transfer(container, target, stackIndex, amount)) return;
                    }
                    var targetAssignment = rules.GetValueOrDefault(target.Grid)?.Containers.GetValueOrDefault(target.Id);
                    if (match == 0 && (target.Grid == gridId || rule.Dump || IsAll(targetAssignment)) && targetAssignment?.Dump != true)
                        fallbacks.Add(target);
                }
                foreach (var target in fallbacks)
                {
                    if (Expired()) { progress.RetryStack(); return; }
                    if (Transfer(container, target, stackIndex, stack.Amount)) return;
                }
            }

            progress.Pulling = true;
            while (progress.Source < discovery.Containers.Count)
            {
                if (Expired()) return;
                var source = discovery.Containers[progress.Source];
                if (source != container && Available(source))
                {
                    progress.HasPeer = true;
                    var sourceRule = Find(source);
                    var stacks = source.Inventory.Items;
                    while (progress.PullStack < stacks.Length)
                    {
                        if (Expired()) return;
                        int stackIndex = progress.PullStack++;
                        var stack = stacks[stackIndex];
                        int match = Match(rule, stack.Definition);
                        if (match <= 0) continue;
                        int sourceMatch = Match(sourceRule, stack.Definition);
                        var sourceQuota = Quota(sourceRule, stack.Definition);
                        if (!CanPull(match, sourceMatch, Quota(rule, stack.Definition), sourceQuota)) continue;
                        var available = stack.Amount;
                        if (sourceQuota.HasValue)
                        {
                            if (AmountOf(amounts, source.Inventory, stack.Definition, started) is not { } sourceStored)
                            { progress.RetryStack(); return; }
                            available = (FixedPoint)Math.Min((double)stack.Amount, Math.Max(0, sourceStored - sourceQuota.Value));
                        }
                        var amount = ReceiveAmount(amounts, available, container.Inventory, stack.Definition, rule, started);
                        if (Expired()) { progress.RetryStack(); return; }
                        if ((double)amount <= 0) continue;
                        progress.NeedsMove = true;
                        if (!Reachable(container.Inventory, source.Inventory, stack.Definition, false, started))
                        {
                            if (Expired()) { progress.RetryStack(); return; }
                            continue;
                        }
                        if (Transfer(source, container, stackIndex, amount)) return;
                    }
                }
                progress.Source++;
                progress.PullStack = 0;
            }
            progress.Next(candidates.Count);
        }
        sortReports[gridId] = !progress.FoundRule ? "No active rule on a connected container. Check the assignments and conveyors." :
            !progress.HasPeer ? "No second eligible cargo container. Check connections and Player Managed settings." :
            progress.Rejected ? "SE2 declined the transfer. Check free space and inventory restrictions." :
            progress.Incomplete ? "A conveyor or stock check took too long. Retrying on the next scan." :
            progress.NeedsMove ? "No usable destination found. Check conveyor paths, filters and stocking targets." :
            "No items need moving under the current rules.";

        bool Transfer(Container source, Container target, int stackIndex, FixedPoint amount)
        {
            if ((double)source.Inventory.TransferByIdx(target.Inventory, stackIndex, null, amount, true) <= 0)
            {
                progress.Rejected = true;
                return false;
            }
            sortReports[gridId] = $"Moved cargo from {source.Name} to {target.Name}.";
            progress.Next(candidates.Count);
            progress.Remaining = 0;
            return true;
        }
        bool Expired() => OutOfTime(started);
        bool Available(Container c) => ReferenceEquals(c.Block.Entity.Scene, Sessions.Server?.Scene) &&
            c.Inventory.ConveyorSystem != null && GridHelper.GetGridId(c.Block.Grid.Data) == c.Grid &&
            discovery.Owners.TryGetValue(c.Grid, out var owner) &&
            CanEditOwner(c.Block.Grid.Entity.TryGet<OwnershipComponent>() is { } currentOwner && (long)currentOwner.Owner != 0
                ? currentOwner : owner) &&
            rules.GetValueOrDefault(c.Grid)?.Containers.GetValueOrDefault(c.Id)?.PlayerManaged != true;
        static Rule? Find(Container c) => rules.GetValueOrDefault(c.Grid) is { Enabled: true } configured
            ? configured.Containers.GetValueOrDefault(c.Id) : null;
    }

    private static void ApplyEdit(string path, string context, CubeGridComponent[] grids, Container[] containers)
    {
        try
        {
            if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromSeconds(5)) return;
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (input.Length > 262144 || JsonSerializer.Deserialize<Edit>(input) is not { } edit || edit.CommandId == lastEdit) return;
            lastEdit = edit.CommandId;
            if (!writable || edit.ProcessId != Environment.ProcessId || edit.World != world || edit.Context != context ||
                !grids.Any(g => GridHelper.GetGridId(g.Data) == edit.Grid && CanEditGrid(g)))
            { status = "Cargo rule change rejected. Reopen the grid and try again."; return; }
            if (edit.Name is { } name)
            {
                var container = containers.FirstOrDefault(c => c.Grid == edit.Grid && c.Id == edit.Container);
                name = name.Trim();
                if (container == null || name.Length is 0 or > 128) { status = "Enter a container name of 1–128 characters."; return; }
                container.Block.DisplayName = new LocalizableText(name);
                status = "Cargo container renamed.";
                return;
            }
            var previous = rules.GetValueOrDefault(edit.Grid);
            var replacement = new GridRules(edit.Enabled ?? previous?.Enabled ?? false,
                previous == null ? new() : new(previous.Containers), previous?.Production, previous?.Refilling);
            if (edit.Enabled == null)
            {
                if (edit.Container is not { } key || !containers.Any(c => c.Grid == edit.Grid && c.Id == key) || catalog == null)
                { status = "Cargo container unavailable."; return; }
                var categories = catalog.Select(item => item.Category).ToHashSet(StringComparer.Ordinal);
                var ids = catalog.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
                if (edit.PlayerManaged && playerProtection?.On != true)
                { status = "The game’s automatic conveyor protection is unavailable."; return; }
                var rule = edit.PlayerManaged || edit.Dump || edit.All ? new Rule([], [], edit.PlayerManaged,
                    edit.Dump && !edit.PlayerManaged, edit.All && !edit.PlayerManaged && !edit.Dump) :
                    new Rule((edit.Categories ?? []).Where(categories.Contains).Distinct().ToArray(),
                        (edit.Items ?? []).Where(ids.Contains).Distinct().ToArray());
                if (!rule.PlayerManaged && !rule.Dump && !IsAll(rule))
                {
                    var eligible = catalog.Where(item => rule.Categories.Contains(item.Category) || rule.Items.Contains(item.Id))
                        .Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
                    var targets = edit.Quotas ?? previous?.Containers.GetValueOrDefault(key)?.Quotas;
                    if (targets?.Values.Any(value => value is < 0 or > 1_000_000_000) == true)
                    { status = "Cargo quotas must be between 0 and 1,000,000,000."; return; }
                    var quotas = targets?.Where(pair => eligible.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
                    if (quotas?.Count > 0) rule = rule with { Quotas = quotas };
                }
                if (!rule.PlayerManaged && !rule.Dump && !rule.All && rule.Categories.Length + rule.Items.Length == 0) replacement.Containers.Remove(key);
                else replacement.Containers[key] = rule;
            }
            SaveRules(edit.Grid, replacement);
            ContainerCursors.Remove(edit.Grid);
            sortReports.Remove(edit.Grid);
            sortDiscovery = null;
            RefreshProtection();
            status = edit.Enabled is bool enabled ? enabled ? "Cargo sorting enabled." : "Cargo sorting disabled." : "Container assignments saved.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { status = "Could not save cargo rules. " + e.Message; }
    }
}
