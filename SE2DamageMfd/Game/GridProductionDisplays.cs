using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Ocs.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using SE2Core;
using ProductionDisplay = Ocs.Production.ProductionDisplay;

namespace SE2DamageMfd.Game;

internal static partial class CockpitStreams
{
    private static string ProductionKey(string grid) =>
#if SE2_PLAYTEST
        "production/pt/" + grid;
#else
        "production/sp/" + grid;
#endif
    private static Guid migratedWorld;
    private static long nextProductionDisplay;

    private static bool OtherGridStream(string grid, string surface) =>
        saved!.Any(pair => pair.Key != ProductionKey(grid) && pair.Value.ContainsKey(surface) &&
            (pair.Key.Contains("/" + grid + "/", StringComparison.Ordinal) ||
             pair.Key.EndsWith("/" + grid, StringComparison.Ordinal)));

    // Preserve existing LCDs and their original contents when upgrading from seat-scoped streams.
    private static void MigrateProductionDisplays(Guid world)
    {
        if (migratedWorld == world) return;
        var next = new Dictionary<string, Dictionary<string, Assignment>>(saved!);
        bool changed = false;
        foreach (var (key, entries) in saved!)
        {
            var parts = key.Split('/');
#if SE2_PLAYTEST
            if (parts.Length != 5 || parts[0] != "playtest") continue;
#else
            if (parts.Length != 4) continue;
#endif
            if (parts[^3] != world.ToString("N") || !int.TryParse(parts[^2], out int id) || id < 0) continue;
            string destination = ProductionKey($"{world:N}/{id}");
            foreach (var (screen, assignment) in entries)
            {
                if (assignment.Page != ProductionDisplay.Page || assignment.Notes != null || assignment.Layout != null) continue;
                var links = new Dictionary<string,Assignment>(next.GetValueOrDefault(destination) ?? []);
                links.TryAdd(screen, assignment);
                next[destination] = links;
                var remaining = new Dictionary<string,Assignment>(next[key]);
                remaining.Remove(screen);
                if (remaining.Count == 0) next.Remove(key);
                else next[key] = remaining;
                changed = true;
            }
        }
        if (changed) { SaveStreams(next); saved = next; }
        migratedWorld = world;
    }

    private static string[][] ManagerLines(PowerStorage data,string page)
    {
        var lines=new List<string[]>();
        void Storage(string label,ResourceStorage store)
        {
            lines.Add(store.Capacity>0
                ? [$"{label}  {store.Stored/store.Capacity:P0}",$"{store.Stored:N1} / {store.Capacity:N1} {store.StorageUnit}",
                    $"In {store.Inflow:N1}   Out {store.Outflow:N1} {store.FlowUnit}"]
                : [label+"  No storage"]);
        }
        if(page==ProductionDisplay.Gas)
        {
            Storage("Oxygen",data.Oxygen);
            Storage("Hydrogen",data.Hydrogen);
        }
        else
        {
            if(data.Electricity is { } e)
            {
                lines.Add([$"Generation {e.Generation:N1} {e.Unit}",$"Demand {e.Demand:N1} {e.Unit}",$"Spare {e.Spare:N1} {e.Unit}"]);
                foreach(var group in (data.Sources ?? []).Where(s=>s.Kind!="Batteries").GroupBy(s=>s.Kind))
                    lines.Add([$"{group.Key}  {group.Sum(s=>s.Output):N1} {e.Unit}"]);
            }
            else lines.Add(["Power readings unavailable"]);
            Storage("Batteries",data.Battery);
        }
        return lines.ToArray();
    }

    internal static void RefreshProductionDisplays(Guid world)
    {
        long now = Environment.TickCount64;
        if (world == Guid.Empty || Sessions.Server is not { IsUnloading:false } server ||
            now < nextProductionDisplay || NativeLcdImages.Identifying) return;
        nextProductionDisplay = now + 1000;
        saved ??= Load();
        MigrateProductionDisplays(world);
        string prefix = ProductionKey($"{world:N}/");
        if (!saved.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))) return;
        var readings=new Dictionary<int,PowerStorage?>();
        var reports = new Dictionary<(int,string),(bool Running, string[][] Lines)?>();
        foreach (var entity in server.GetEntitiesOfType<LcdMultiPanelComponent>())
        {
            if (entity.TryGet<CubeBlockComponent>() is not { } block ||
                entity.TryGet<LcdMultiPanelComponent>() is not { } lcd) continue;
            int gridId = GridHelper.GetGridId(block.Grid.Data);
            if (!saved.TryGetValue(prefix + gridId, out var links)) continue;
            for (int i = 0; i < lcd.SurfaceCount; i++)
            {
                string surface = SurfaceId(block,i);
                if (links.GetValueOrDefault(surface)?.Page is not { } page || !ProductionDisplay.Managed(page) ||
                    OtherGridStream($"{world:N}/{gridId}", surface)) continue;
                try
                {
#if SE2_PLAYTEST
                    if (!MayPublish(block)) continue;
#endif
                    if (!reports.TryGetValue((gridId,page), out var report))
                    {
                        if (block.Grid.Entity.TryGet<BlockOctreeComponent>() is not { } storage) continue;
                        if(page==ProductionDisplay.Page) report=CargoManager.ReadProductionDisplay(storage);
                        else if(storage.Entity.TryGet<CubeGridComponent>() is { } grid && CargoManager.CanEditGrid(grid))
                        {
                            if(!readings.TryGetValue(gridId,out var reading))
                                readings[gridId]=reading=Hooks.ReadManagerStorage(storage,grid,world);
                            if(reading!=null) report=(true,ManagerLines(reading,page));
                        }
                        reports[(gridId,page)]=report;
                    }
                    if (report is not { } data) continue;
                    var panel = lcd.GetSurfaceState(i);
                    var res = lcd.Definition.Surfaces[i].Resolution;
                    bool swap = (int)panel.Orientation is 1 or 3;
                    int width = (int)((swap ? res.Y : res.X) - 2 * panel.Padding);
                    int height = (int)((swap ? res.X : res.Y) - 2 * panel.Padding);
                    if(page==ProductionDisplay.Page)
                    {
                        int font=Math.Clamp(Math.Min(width/56,height/25),8,36);
                        var table=ProductionDisplay.QuotaPage(data.Lines,(int)(width/(.84*font)),
                            (int)(height/(2.6*font))-1,now/1000);
                        WriteLayout(new(surface,"",false,lcd,i,ControlPanelTelemetry.GetItemId(entity)),
                            ProductionDisplay.QuotaLayout(table,font),new());
                        continue;
                    }
                    int size = Math.Clamp(Math.Min(width / 24, height / 17), 8, 36);
                    var lines = ProductionDisplay.Paginate(data.Lines, data.Running, (int)(width / (.86 * size)),
                        (int)(height / (2.6 * size)) - 1, now / 1000,page);
                    var board = new LcdLayout(page,
                        lines.Select(text => new LcdLine("Text", text)).ToArray(), FontSize:size);
                    WriteLayout(new(surface, "", false, lcd, i, ControlPanelTelemetry.GetItemId(entity)), board, new());
                }
                catch (Exception ex) { Log.Write("Grid production LCD: " + ex.Message); }
            }
        }
    }
}
