using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Ocs.Lcd;

namespace SE2DamageMfd.Game;

// Collected inside the existing bounded cargo / resource pass. Never export a partial sample.
internal sealed partial class LcdBlockReadings
{
    private readonly Dictionary<string, Dictionary<Entity, LcdDevice>> sources = new();
    private readonly Dictionary<Entity, HashSet<string>> groups = new();
    private readonly HashSet<CubeGridComponent> visited = new();
    internal bool Complete { get; set; }
    internal bool Editor { get; }
    internal bool AllInventories { get; }
    internal bool EstimateItems => sources.ContainsKey("Item capacity");
    internal string[] Mirrors { get; }
    internal bool GpsDistance { get; }
    internal Dictionary<DEntityContext,(double Input,double Output,double MaxIn,double MaxOut,bool Battery)>? Consumers { get; private set; }
    private readonly bool stock;
    private double inventoryMass, inventoryMax;
    private bool unbounded;
    private LcdReading? topPower;
    private LcdBlockReadings(HashSet<string> pages)
    {
        requested=pages;
        Prepare(pages);
        Editor = pages.Contains("LCD Editor");
        stock = pages.Contains("LCD Stock");
        Mirrors = pages.Where(p => p.StartsWith(LcdLayout.MirrorPrefix, StringComparison.Ordinal) &&
            p.Length <= LcdLayout.MirrorPrefix.Length + 128).Select(p => p[LcdLayout.MirrorPrefix.Length..]).ToArray();
        AllInventories = pages.Contains("LCD All inventories");
        GpsDistance = pages.Contains("LCD GPS distance");
        if (pages.Contains("LCD Top consumers")) Consumers = new();
        foreach (var page in pages)
            if (page.StartsWith("LCD:", StringComparison.Ordinal) && LcdScope.Source(page[4..]) == page[4..])
                sources[page[4..]] = new();
    }
    internal static LcdBlockReadings? Create(HashSet<string>? pages) =>
        pages?.Any(p => p.StartsWith("LCD:", StringComparison.Ordinal) ||
            p.StartsWith(LcdLayout.MirrorPrefix, StringComparison.Ordinal) ||
            p is "LCD All inventories" or "LCD Top consumers" or "LCD GPS distance") == true ? new(pages) : null;

    private static string Clean(string name) => string.Concat(name.Where(c => !char.IsControl(c))).Trim();
    private void IndexGroup(GridGroup group, string[] ancestors)
    {
        string[] names = [.. ancestors, Clean(group.DisplayName)];
        foreach (var entity in group.Blocks)
        {
            if (!groups.TryGetValue(entity, out var set)) groups[entity] = set = new(StringComparer.OrdinalIgnoreCase);
            set.UnionWith(names);
        }
        foreach (var child in group.SubGroups) IndexGroup(child, names);
    }

    private LcdDevice? Find(string type, CubeBlockComponent block, bool root)
    {
        if (!sources.TryGetValue(type, out var index)) return null;
        if (index.TryGetValue(block.Entity, out var existing)) return existing;
#if SE2_PLAYTEST
        if (!CockpitStreams.MayPublish(block)) return null;
#endif
        if (visited.Add(block.Grid) && block.Grid.Entity.TryGet<CubeGridGroupsComponent>() is { } tree)
            foreach (var group in tree.RootGroups) IndexGroup(group, []);
        var functional = block.Entity.TryGet<FunctionalBlockComponent>();
        string name = Clean(functional?.DisplayName.EvaluateText() ?? "");
        if (name.Length == 0) name = Clean(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText());
        var min = block.AABB.Min;
        string cell = $"{min.X},{min.Y},{min.Z}";
        if (!root) cell = Clean(block.Grid.DisplayName.EvaluateText()) + " / " + cell;
        return new(new(name, cell), groups.GetValueOrDefault(block.Entity)?.ToArray() ?? [], 0, 0);
    }

    internal void Store(string type, CubeBlockComponent block, bool root, ResourceContainerComponent store)
    {
        if (Find(type, block, root) is not { } row) return;
        sources[type][block.Entity] = row with
        {
            Used = row.Used + (double)store.CurrentChargeValue, Capacity = row.Capacity + (double)store.MaxChargeValue,
            Flow = row.Flow + (double)store.CurrentChargeFlowRate, Unit = store.ResourceType.StorageUnits.ToString(),
            RateUnit = store.ResourceType.FlowRateUnits.ToString()
        };
    }

    internal void Status(string type, CubeBlockComponent block, bool root, string state)
    {
        if (Find(type, block, root) is { } row) sources[type][block.Entity] = row with { State = state };
    }

    internal void Cargo(CubeBlockComponent block, string kind, double used, double max, Keen.Game2.Simulation.WorldObjects.Items.InventoryComponent inventory, int index, Guid worldId)
    {
        if (Find("Cargo", block, true) is not { } row) return;
        List<LcdStock>? contents=null;
        if(stock)
        {
            contents=[.. row.Items??[]];
            foreach(var i in inventory.Items)
                contents.Add(new(Clean(i.Definition.DisplayName.EvaluateText()),(double)i.Amount,CargoManager.Category(i.Definition)));
            if(requested.Contains("LCD quotas")) contents.AddRange(CargoManager.StockTargets(block,index,worldId));
        }
        sources["Cargo"][block.Entity] = row with
        {
            Used = row.Used + used, Capacity = row.Capacity + max, Unit = "kg", Kind = kind,
            Items = contents?.ToArray()
        };
    }

    internal void Equipment(CubeBlockComponent block, bool root)
    {
        Collect(block,root);
        if (sources.ContainsKey("Seat occupancy") && block.Entity.TryGet<SeatComponent>() is { } seat)
            Status("Seat occupancy", block, root, seat.Pilot != null ? "Occupied" : "Empty");
        if (sources.ContainsKey("Enabled blocks") && block.Entity.TryGet<PowerableBlockComponent>() is { } power)
            Status("Enabled blocks", block, root, power.Enabled ? "Enabled" : "Disabled");
        if (sources.ContainsKey("Working blocks") && block is FunctionalBlockComponent functional)
            Status("Working blocks", block, root, functional.Working ? "Working" : "Offline");
        if (sources.ContainsKey("Production") && block.Entity.TryGet<ItemConverterComponent>() is { } converter)
            Status("Production", block, root, converter.Crafting ? "Producing" : "Idle");
#if SE2_PLAYTEST
        if (Consumers != null && CockpitStreams.MayPublish(block)) allowed.Add(block.Data);
#endif
    }

#if SE2_PLAYTEST
    private readonly HashSet<DEntityContext> allowed = new();
#endif
    internal void ItemCapacity(CubeBlockComponent block, Keen.Game2.Simulation.WorldObjects.Items.InventoryComponent inventory)
    {
        const string type = "Item capacity";
        if (Find(type, block, true) is not { } row) return;
        var index = sources[type];
        if (index.ContainsKey(block.Entity))
        {
            index[block.Entity] = row with { Capacity = 0, State = "Multiple inventories",Items=null };
            return;
        }
        row=row with {Items=Estimates(inventory)};
        double count = 0;
        string? name = null;
        Keen.Game2.Simulation.WorldObjects.Items.ItemDefinition? definition = null;
        foreach (var item in inventory.Items)
        {
            if (definition != null && item.Definition != definition)
            {
                index[block.Entity] = row with { State = "Mixed items" };
                return;
            }
            definition = item.Definition;
            name ??= Clean(definition.DisplayName.EvaluateText());
            count += (double)item.Amount;
        }
        if(definition==null && inventory.StaticWhitelistedItems.Count==1)
        {
            foreach(var allowedItem in inventory.StaticWhitelistedItems) definition=allowedItem;
            name=definition==null?null:Clean(definition.DisplayName.EvaluateText());
        }
        double estimate=definition==null?0:EstimatedMax(inventory,definition,count);
        index[block.Entity] = name != null && estimate >= count && estimate > 0 && double.IsFinite(estimate)
            ? row with { Unit = name, Used = count, Capacity = estimate }
            : row with { State = name == null ? "Empty · unknown item" : "Capacity unavailable" };
    }

    internal void Inventory(CubeBlockComponent block, double used, double max)
    {
#if SE2_PLAYTEST
        if (!CockpitStreams.MayPublish(block)) return;
#endif
        if (!double.IsFinite(used) || used < 0 || max <= 0 || !double.IsFinite(max))
        {
            if (used != 0) unbounded = true;
            return;
        }
        inventoryMass += used;
        inventoryMax += max;
    }

    internal void SetPowerLeaders(IEnumerable<(string Name, double Value)> inputs, string? unit)
    {
        var rows = inputs.Select(p => $"{Clean(p.Name)}  {p.Value:0.##} {LcdScope.Unit(unit)}".TrimEnd()).ToArray();
        topPower = new(rows.Length == 0 ? "No measured load" : rows.Length.ToString(), Details: rows);
    }

    internal bool CanShowLoad(DEntityContext key) =>
#if SE2_PLAYTEST
        allowed.Contains(key);
#else
        true;
#endif

    internal void Mechanism(CubeBlockComponent block, MechanismDetail detail)
    {
        if (detail.Value.Length > 0 && Find("Mechanisms", block, true) is { } device)
            sources["Mechanisms"][block.Entity] = device with { Unit = detail.Value, State = detail.State };
    }

    internal void IncompleteDetailScan()
    {
        sources.Remove("Drills");
        sources.Remove("Mechanisms");
    }

    internal void Attach(Dictionary<string,LcdReading> values)
    {
        if (!Complete) return;
        if (AllInventories && !unbounded && inventoryMax > 0)
            values["All inventories"] = LcdLayout.RatioValue(inventoryMass, inventoryMax) with
                { Value = $"{inventoryMass:0.#} / {inventoryMax:0.#} kg" };
        if (topPower != null) values["Top consumers"] = topPower;
        foreach (var (key,value) in extra) values[key]=value;
        if(Wants("Count by type")) values["Count by type"]=new("",Devices:types.Values.ToArray());
        foreach (var (name, devices) in sources)
            if(name!="Count by type")
            values[name] = (values.GetValueOrDefault(name) ?? new("N/A")) with { Devices = devices.Values.ToArray() };
    }
}
