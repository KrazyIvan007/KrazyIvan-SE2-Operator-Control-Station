using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.Progression;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Extensions;
using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Library.Localization;
using Ocs.Production;
using SE2Core;
using ProductionReport = Ocs.Production.Monitor;

namespace SE2DamageMfd.Game;

internal static partial class CargoManager
{
    private sealed record Unlocks(string Status,HashSet<Guid>? Machines,HashSet<string>? Products);
    private static Unlocks ProductionUnlocks()
    {
        var client=Sessions.Client;
        var players=client?.SessionComponents.TryGet<ClientPlayersSessionComponent>();
        if(client==null || players==null || (long)players.LocalPlayerIdentity==0 ||
            client.SessionComponents.AsInterface<IGameMode>() is not { } mode)
            return new("Waiting for player",[],[]);
        var identity=players.LocalPlayerIdentity;
        if(mode.IsCreative(identity)) return new("Creative",null,null);
        if(client.SessionComponents.TryGet<ProgressionSessionComponent>() is not { } progression)
            return new("Waiting for progression",[],[]);
        if(!progression.IsProgressionEnabled(identity)) return new("Progression off",null,null);

        var machines=new HashSet<Guid>();
        var parts=new HashSet<string>();
        var dependencies=new List<(string,string[])>();
        foreach(var prefab in progression.GetUnlockedBlocks(identity))
        {
            var block=prefab.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>();
            if(block==null || !progression.IsBlockUnlocked(prefab,identity)) continue;
            if(!block.Items.IsDefaultOrEmpty)
                foreach(var entry in block.Items) parts.Add(ItemId(entry.Item));
            if(QuotaPlanner.MachineKind(block.BlockKind?.Guid)==null ||
                prefab.TryGetDefinition<ItemConverterComponent,ItemConverterDefinition>() is not { } converter) continue;
            machines.Add(block.Guid);
            foreach(var category in converter.RecipeDefinitions)
            foreach(var group in category.Value)
            foreach(var recipe in group.Recipes)
                foreach(var output in recipe.Outputs)
                    dependencies.Add((ItemId(output.Item),recipe.Inputs.Select(i=>ItemId(i.Item)).ToArray()));
        }
        return new("Unlocked parts and ingredients",machines,ProductionAccess.Ingredients(parts,dependencies));
    }

    private sealed class Runtime
    {
        internal bool Running;
        internal long Next;
        internal Guid Command;
        internal string Status = "Ready";
        internal readonly HashSet<string> Filling = [];
        internal ProductionReport? Snapshot;
    }
    private static readonly Dictionary<int, Runtime> production = [];
    private static WeakReference<object>? productionSession;
    private static Guid lastProductionRequest;
    private static long nextProduction;
    private static uint productionCursor;

    // One bounded production pass per tick, including grids without an occupied seat.
    private static void RunProduction()
    {
        if (Sessions.Server is not { IsUnloading: false } server) return;
        if (productionSession == null || !productionSession.TryGetTarget(out var previous) || !ReferenceEquals(previous, server))
        {
            production.Clear();
            productionSession = new(server);
            nextProduction = 0;
            foreach (var (gridId, rule) in rules)
            {
                if (rule.Production is not { CanResume: true } plan) continue;
                var restored = new Runtime { Running = true, Status = "Resuming…" };
                restored.Filling.UnionWith((rule.Refilling ?? []).Where(k=>plan.Items.ContainsKey(k) || plan.Assigned.Any(a=>a.Machine+"|"+a.Key==k)));
                production[gridId] = restored;
            }
        }
        if (Environment.TickCount64 < nextProduction) return;
        nextProduction = Environment.TickCount64 + 1000;
        var active = production.Where(p => p.Value.Running && Environment.TickCount64 >= p.Value.Next).ToArray();
        if (active.Length == 0) return;
        var (id, state) = active[productionCursor++ % active.Length];
        state.Next = Environment.TickCount64 + 4000;
        try
        {
            foreach (var entity in Sessions.Server.GetEntitiesOfType<CubeGridComponent>())
            {
                if (entity.TryGet<CubeGridComponent>() is not { } grid || GridHelper.GetGridId(grid.Data) != id) continue;
                if (!CanEditGrid(grid)) break;
                state.Snapshot = ScanProduction(grid, id, state, Containers(grid), true);
                return;
            }
            state.Status = "Waiting for grid or permission";
            state.Snapshot = null;
        }
        catch (Exception e)
        {
            state.Snapshot = null;
            state.Next = Environment.TickCount64 + 10000;
            state.Status = "Scan unavailable • retrying";
            Log.Write("Production retry: " + e.Message);
        }
    }

    private static Dictionary<int, ProductionReport> ReadProduction(CubeGridComponent[] grids, Container[] containers,
        string path, string context)
    {
        var reports = new Dictionary<int, ProductionReport>();
        if (!writable || Sessions.Server == null) return reports;
        Request? command = null;
        try
        {
            var file = new FileInfo(path);
            if (file.Exists && file.Length <= 262144 && (DateTime.UtcNow - file.LastWriteTimeUtc).TotalSeconds is >= 0 and < 5)
                command = JsonSerializer.Deserialize<Request>(File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        foreach (var grid in grids)
        {
            int id = GridHelper.GetGridId(grid.Data);
            if (!production.TryGetValue(id, out var state)) production[id] = state = new();
            try
            {
                var local = containers.Where(c => c.Grid == id).ToArray();
                if (command != null && command.World == world && command.ProcessId == Environment.ProcessId &&
                    command.Context == context && command.Grid == id && command.CommandId != Guid.Empty &&
                    command.CommandId != state.Command && command.CommandId != lastProductionRequest && CanEditGrid(grid))
                {
                    lastProductionRequest = state.Command = command.CommandId;
                    state.Snapshot = null;
                    var old = rules.GetValueOrDefault(id) ?? new GridRules(false, new());
                    if (command.Settings is { } plan)
                    {
                        var current = ScanProduction(grid, id, state, local, false);
                        if (!plan.Valid || !ProductionAccess.Accepts(plan,current) || plan.Keys.Any(key => !catalog!.Any(item => item.Id == key)) ||
                            (plan.MachineItems ?? []).Keys.Concat(plan.Assemblers).Any(key => !current.Machines.Any(m => m.Id == key)) ||
                            plan.Containers.Any(key => !local.Any(c => c.Id == key) ||
                                rules.GetValueOrDefault(id)?.Containers.GetValueOrDefault(key)?.Quotas?.Count is not > 0) ||
                            command.Run && (plan.Assemblers.Length == 0 || !plan.HasTargets))
                            state.Status = "Settings unchanged • check targets, containers and machines";
                        else
                        {
                            SaveRules(id, old with { Production = plan with { Enabled = command.Run }, Refilling = null });
                            state.Filling.Clear();
                            state.Running = command.Run;
                            state.Status = command.Run ? "Starting…" : "Settings saved";
                        }
                    }
                    else if (!command.Run)
                    {
                        state.Running = false;
                        state.Filling.Clear();
                        if (old.Production is { } prior)
                            SaveRules(id, old with { Production = prior with { Enabled = false }, Refilling = null });
                        state.Status = "Existing queues unchanged";
                    }
                }
                if (state.Snapshot == null || (!state.Running && Environment.TickCount64 >= state.Next))
                {
                    state.Snapshot = ScanProduction(grid, id, state, local, false);
                    state.Next = Environment.TickCount64 + 2000;
                }
                reports[id] = state.Snapshot;
            }
            catch (Exception e)
            {
                state.Running = false;
                state.Status = "Paused locally • save failed or unavailable. Check settings before reloading.";
                state.Next = Environment.TickCount64 + 5000;
                state.Snapshot = reports[id] = new(rules.GetValueOrDefault(id)?.Production ?? Plan.Empty, false, [], [], state.Status, state.Command);
                Log.Write("Production settings: " + e.Message);
            }
        }
        return reports;
    }

    private static ProductionReport ScanProduction(CubeGridComponent grid, int id, Runtime state, Container[] local, bool submit)
    {
        var config = rules.GetValueOrDefault(id);
        var plan = config?.Production ?? Plan.Empty;
        if (!plan.Valid) throw new InvalidDataException("Invalid production settings");
        var unlocks=ProductionUnlocks();
        var stock = new Dictionary<string, decimal>();
        var queued = new Dictionary<string, decimal>();
        var cargo = QuotaPlanner.CargoDemand(config?.Enabled == true, plan,
            local.Select(c => (c.Id, config?.Containers.GetValueOrDefault(c.Id)?.Quotas)));
        var recipes = new HashSet<string>();
        var machines = new List<Machine>();
        var idle = new Dictionary<string, List<(ItemConverterComponent Device, ItemRecipeDefinition Recipe, decimal Yield, int Index)>>();
        var counted = new HashSet<InventoryComponent>();
        static string Job(ItemRecipeDefinition recipe, int times) =>
                $"{Math.Max(1,times)} × {recipe.DisplayName.EvaluateText()}";
        void Count(InventoryComponent inventory)
        {
            if (!counted.Add(inventory)) return;
            foreach (var stack in inventory.Items)
            {
                string key = ItemId(stack.Definition);
                stock[key] = stock.GetValueOrDefault(key) + (decimal)(double)stack.Amount;
            }
        }
        void Pending(ItemRecipeDefinition recipe, int times)
        {
            foreach (var output in recipe.Outputs)
            {
                var key = ItemId(output.Item);
                queued[key] = queued.GetValueOrDefault(key) + (decimal)(double)output.Amount * Math.Max(1, times);
            }
        }
        foreach (var c in local) Count(c.Inventory);

        var blocks = grid.Entity.TryGet<BlockOctreeComponent>() ?? throw new InvalidOperationException("Grid unavailable");
        foreach (var block in blocks.GetAllCubeBlocks())
        {
            if (block is not FunctionalBlockComponent f || QuotaPlanner.MachineKind(block.Definition.BlockKind?.Guid) is not { } kind ||
                block.Entity.TryGet<ItemConverterComponent>() is not { } device || device is AutoItemConverterComponent) continue;
            var pos = block.AABB.Min;
            string machine = $"{pos.X},{pos.Y},{pos.Z}/{block.Definition.Guid:N}";
            Count(device.OutputInventory);
            bool busy = device.Crafting;
            var jobs = new List<string>();
            if (device.Data.TryGet<ItemConverterComponent.ConversionQueueItem>(out var active))
            {
                Pending(active.Recipe.Value, active.Times);
                jobs.Add("Current  " + Job(active.Recipe.Value, active.Times));
                busy = true;
            }
            if (device.Data.TryGet<ItemConverterComponent.ConversionQueueData>(out var queue))
                foreach (var job in queue.ConversionQueue)
                {
                    Pending(job.Recipe.Value, job.Times);
                    jobs.Add("Queued  " + Job(job.Recipe.Value, job.Times));
                    busy = true;
                }
            bool allowed = CanEditOwner(block.Entity.TryGet<OwnershipComponent>());
            machines.Add(new(machine, f.DisplayName.EvaluateText(), !allowed ? "Restricted" :
                !f.Working ? "Offline" : busy ? "Busy" : "Idle", kind, string.Join("  ·  ",jobs)));
            var supported=new HashSet<string>();
            if(unlocks.Machines!=null && !unlocks.Machines.Contains(block.Definition.Guid))
            {
                machines[^1]=machines[^1] with { State="Locked",Recipes=[],Unlocked=false };
                continue;
            }
            bool usable = allowed && f.Working && !busy && plan.Assemblers.Contains(machine);
            foreach (var category in device.Definition.RecipeDefinitions)
            foreach (var group in category.Value)
            foreach (var recipe in group.Recipes)
            foreach (var output in recipe.Outputs)
            {
                var amount = (decimal)(double)output.Amount;
                if (amount <= 0) continue;
                string key = ItemId(output.Item);
                if(unlocks.Products!=null && !unlocks.Products.Contains(key)) continue;
                recipes.Add(key);
                supported.Add(key);
                if (usable)
                {
                    if (!idle.TryGetValue(key,out var jobsForItem)) idle[key]=jobsForItem=[];
                    jobsForItem.Add((device,recipe,amount,machines.Count-1));
                }
            }
            machines[^1]=machines[^1] with { Recipes=supported.ToArray() };
        }

        var assigned = plan.Assigned.ToLookup(a=>a.Key);
        var limits = new Dictionary<(string Item,string Machine),decimal>();
        var rows = recipes.Union(plan.Keys).Union(cargo.Keys).Select(key =>
        {
            decimal have = stock.GetValueOrDefault(key), pending = queued.GetValueOrDefault(key);
            decimal reserved = cargo.GetValueOrDefault(key);
            decimal Demand(string token, Target? target, decimal reserve)
            {
                if (submit && target != null)
                {
                    if (have + pending < target.Minimum) state.Filling.Add(token);
                    if (have + pending >= target.Goal) state.Filling.Remove(token);
                }
                return QuotaPlanner.Shortage(target,have,pending,reserve,state.Filling.Contains(token));
            }
            decimal shared=Demand(key,plan.Items.GetValueOrDefault(key),reserved);
            limits[(key,"")]=shared;
            decimal need=shared;
            foreach(var (machine,_,target) in assigned[key])
            {
                decimal extra=Demand(machine+"|"+key,target,0);
                limits[(key,machine)]=Math.Max(extra,shared);
                need=Math.Max(need,extra);
            }
            return new Balance(key,have,pending,reserved,need,recipes.Contains(key));
        }).ToArray();
        if (submit)
        {
            // Persist the refill latch across reloads even after the first batch reached the minimum.
            if (config != null && !state.Filling.SetEquals(config.Refilling ?? []))
                SaveRules(id, config with { Refilling = state.Filling.ToArray() });
            state.Status = rows.Any(row => row.Needed > 0 && row.Craftable) ? "Waiting for an idle compatible machine" :
                rows.Any(row => row.Needed > 0) ? "No compatible recipe for remaining shortages" :
                !plan.Keys.Any() && cargo.Count == 0 ? "No active container targets" : "Targets covered";
            foreach (var row in QuotaPlanner.Orders(rows, plan))
            {
                if (!idle.TryGetValue(row.Id,out var choices)) continue;
                decimal Limit(int index)=>limits.GetValueOrDefault((row.Id,machines[index].Id),limits[(row.Id,"")]);
                var job=choices.MaxBy(c=>Limit(c.Index));
                if (Limit(job.Index)<=0) continue;
                int count = QuotaPlanner.Batches(Limit(job.Index), job.Yield);
                if (!job.Device.TryEnqueueRecipe(job.Recipe, count)) { state.Status = "Machine declined order"; continue; }
                machines[job.Index] = machines[job.Index] with { State = "Busy", Work = "Queued  " + Job(job.Recipe, count) };
                foreach(var output in job.Recipe.Outputs)
                {
                    var key=ItemId(output.Item);
                    int index=Array.FindIndex(rows,r=>r.Id==key);
                    if(index<0) continue;
                    var before=rows[index];
                    decimal added=count*(decimal)(double)output.Amount;
                    rows[index]=before with { Queued=before.Queued+added, Needed=Math.Max(0,before.Needed-added) };
                }
                state.Status = $"Queued {count} × {job.Recipe.DisplayName.EvaluateText()}";
                break;
            }
        }
        return new(plan, state.Running, machines.ToArray(), rows, state.Status, state.Command,unlocks.Status);
    }

    internal static (bool Running, string[][] Lines)? ReadProductionDisplay(BlockOctreeComponent storage)
    {
        if (!writable || Sessions.Server == null || world == Guid.Empty ||
            storage.Entity.TryGet<CubeGridComponent>() is not { } grid || !CanEditGrid(grid)) return null;
        int id = GridHelper.GetGridId(grid.Data);
        if (id < 0) return null;
        EnsureCatalog();
        if (!production.TryGetValue(id, out var state)) production[id] = state = new();
        if (state.Snapshot == null || (!state.Running && Environment.TickCount64 >= state.Next))
        {
            state.Snapshot = ScanProduction(grid, id, state, Containers(grid), false);
            state.Next = Environment.TickCount64 + 2000;
        }
        string Name(string key) => catalog!.FirstOrDefault(item => item.Id == key)?.Name ?? "Unknown item";
        return (state.Running, ProductionDisplay.Sections(state.Snapshot, Name, rules.GetValueOrDefault(id)?.Enabled == true));
    }

    private static void SaveRules(int id, GridRules replacement)
    {
        var updated = new Dictionary<int, GridRules>(rules) { [id] = replacement };
        var file = RulesFile(world);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(updated));
        File.Move(file + ".tmp", file, overwrite: true);
        rules = updated;
    }
}

