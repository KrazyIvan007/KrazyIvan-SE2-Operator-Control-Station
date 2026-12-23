using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VkbHosasControl;


internal sealed record BuildTotals(Dictionary<string, decimal> Components, Dictionary<string, decimal> Ore,
    HashSet<string> Unknown, decimal Power);

// Read the player's installed definitions on demand. No game content is shipped in OCS.
internal sealed class ProjectCatalog
{
    internal sealed record Block(string Id, string Name, string Group, Dictionary<string,decimal>? Required,
        Dictionary<string,decimal>? Optional,bool RecoveryOnly=false)
    {
        public string Label=>RecoveryOnly?Name+" · Recovery only":Name;
    }
    // Recipe deltas often omit ingredients. Only explicit restrictions identify
    // recovery-only equipment. No inference from an incomplete bill of materials.
    internal static bool RecoveryOnly(JsonElement definition)=>
        definition.TryGetProperty("RecoveryOnly",out var recovery) && recovery.ValueKind==JsonValueKind.True ||
        definition.TryGetProperty("SalvageOnly",out var salvage) && salvage.ValueKind==JsonValueKind.True ||
        definition.TryGetProperty("Buildable",out var buildable) && buildable.ValueKind==JsonValueKind.False;
    internal bool Locked(string id)=>id.StartsWith("recovery/",StringComparison.OrdinalIgnoreCase) ||
        Blocks.TryGetValue(id,out var block) && block.RecoveryOnly;
    internal GridPlan ApplyRestrictions(GridPlan plan)
    {
        PlanBlock Apply(PlanBlock b)=>Locked(b.Id)?b with {SpaceOnly=true}:b;
        return plan with {Blocks=plan.Blocks.Select(Apply).ToArray(), LayoutBlocks=plan.LayoutBlocks?.Select(Apply).ToArray()};
    }
    internal Dictionary<string, Block> Blocks {get;private set;} = new();
    private readonly Dictionary<string,(string Name,decimal? OreMass)> items = new();
    private readonly Dictionary<string,(decimal Yield,Dictionary<string,decimal> Inputs)> production = new();
    private static readonly Lazy<Task<ProjectCatalog>> cached = new(() => Task.Run(Read));
    internal static Task<ProjectCatalog> Current => cached.Value;
    internal bool Live {get;private set;}
    internal ProjectCatalog ForSession()
    {
        try
        {
            string folder=Path.Combine(Path.GetTempPath(),"SE2OperatorControlStation");
            string data=Path.Combine(folder,"project-recipes.json"),status=Path.Combine(folder,"telemetry.json");
            if(!File.Exists(data)||!File.Exists(status)||new FileInfo(data).Length>4000000)return this;
            using var json=JsonDocument.Parse(File.ReadAllBytes(status));
            var root=json.RootElement;
            if((DateTimeOffset.UtcNow-root.GetProperty("CapturedUtc").GetDateTimeOffset()).TotalSeconds>5)return this;
            var live=JsonSerializer.Deserialize<ProjectCosts>(File.ReadAllBytes(data));
            if(live==null||live.ProcessId!=root.GetProperty("ProcessId").GetInt32()||
               !Guid.TryParse(root.GetProperty("Frame").GetProperty("WorldId").GetString(),out var id)||live.World!=id)return this;
            var copy=(ProjectCatalog)MemberwiseClone();
            copy.Blocks=new(Blocks);
            foreach(var (key,value) in live.Items)
                if(Blocks.TryGetValue(key,out var b) && value.Required.Count>0 && value.Required.Concat(value.Optional).All(x=>x.Value is >0 and <=100000000))
                    copy.Blocks[key]=b with {Required=value.Required,Optional=value.Optional};
            copy.Live=true;
            return copy;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return this;}
    }
    private static string Words(string name) => Regex.Replace(name.Replace('_',' '), @"(?<=[a-z])(?=[A-Z])"," ").Trim();
    private static string Title(string file)
    {
        string name = Regex.Replace(Path.GetFileNameWithoutExtension(file), @"_?(?:CubeBlock|Block)?Recipe.*$","",RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"(?:_StructuralCubeBlockDefinition|_BlockDefinition|_cube)$","",RegexOptions.IgnoreCase);
        return Words(Regex.Replace(name,@"_?(\d+)$",m => " " + (decimal.Parse(m.Groups[1].Value)/100m).ToString("0.##") + " m"));
    }

    private static Dictionary<string,decimal>? Parts(JsonElement value, string key)
    {
        Dictionary<string,decimal> result = new();
        if (!value.TryGetProperty(key,out var list)) return result;
        // A delta without the complete parent recipe cannot be priced reliably.
        if (list.ValueKind==JsonValueKind.Object && list.TryGetProperty("Keys",out var keys) &&
            list.TryGetProperty("Changed",out var changes) && changes.ValueKind==JsonValueKind.Array &&
            keys.ValueKind==JsonValueKind.Array && keys.GetArrayLength()==changes.GetArrayLength() &&
            changes.EnumerateArray().Select(e=>e.GetProperty("Index").GetInt32()).Order().SequenceEqual(Enumerable.Range(0,keys.GetArrayLength())))
            list=changes;
        if (list.ValueKind != JsonValueKind.Array) return null;
        foreach (var pair in list.EnumerateArray())
        {
            var part = pair.GetProperty("Value");
            var item = part.GetProperty("Item").GetString()!;
            if (!part.TryGetProperty("Amount",out var qty)) return null;
            decimal amount = qty.GetDecimal();
            if (amount <= 0) return null;
            result[item] = result.GetValueOrDefault(item) + amount;
        }
        return result;
    }

    private static ProjectCatalog Read()
    {
        var catalog = new ProjectCatalog();
        var restricted=new Dictionary<string,Block>();
        string root = Path.Combine(Directory.GetParent(Installation.GameFolder())!.FullName,"GameData","Vanilla","Content");
        foreach (var area in new[] {"Blocks","Components","Items","Armors"})
        {
            string folder = Path.Combine(root,area);
            if (!Directory.Exists(folder)) continue;
            foreach (var path in Directory.EnumerateFiles(folder,"*.def",SearchOption.AllDirectories))
            {
                var file=Path.GetFileName(path);
                if (area is "Blocks" or "Armors" && !file.Contains("Recipe",StringComparison.OrdinalIgnoreCase) &&
                    !file.EndsWith("BlockDefinition.def",StringComparison.OrdinalIgnoreCase))continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    string type = doc.RootElement.GetProperty("$Type").GetString()!.Split('.').Last();
                    var value = doc.RootElement.GetProperty("$Value");
                    if (!value.TryGetProperty("Guid",out var idField) || idField.GetString() is not string id) continue;
                    if(area is "Blocks" or "Armors" && RecoveryOnly(value))
                    {
                        string key=type=="CubeBlockRecipeDefinitionObjectBuilder"?id:
                            value.TryGetProperty("Recipe",out var recipe) && recipe.ValueKind==JsonValueKind.String?
                            recipe.GetString()!:"recovery/"+id;
                        restricted[key]=new(key,Title(path),"Recovery only",null,null,true);
                        continue;
                    }
                    if (type == "CubeBlockRecipeDefinitionObjectBuilder")
                    {
                        string label = Title(path);
                        if (label.Length == 0 || label.Contains("Placeholder") || path.Contains(" - Copy.")) continue;
                        string group = area == "Armors" ? "Armor" : Words(Path.GetRelativePath(folder,path).Split(Path.DirectorySeparatorChar)[0]);
                        catalog.Blocks[id] = new(id,label,group,Parts(value,"CriticalItems"),Parts(value,"OptionalItems"));
                    }
                    else if (type == "ItemRecipeDefinitionObjectBuilder" && Parts(value,"Inputs") is { Count: > 0 } inputs &&
                        Parts(value,"Outputs") is { Count: 1 } outputs)
                    {
                        var output = outputs.First();
                        catalog.production.TryAdd(output.Key,(output.Value,inputs));
                    }
                    else if (value.TryGetProperty("DisplayName",out var title) && title.ValueKind==JsonValueKind.String &&
                        title.GetString() is { Length: > 0 } raw)
                    {
                        bool ore = area == "Items" && raw.StartsWith("Ore",StringComparison.Ordinal);
                        catalog.items[id] = (Words(Regex.Replace(raw,"^(Component|Ore)","")),ore ? value.TryGetProperty("MassPerUnit",out var mass) ? mass.GetDecimal() : 0 : null);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                    or KeyNotFoundException or FormatException or OverflowException or ArgumentException) { /* unrelated or newer definition */ }
            }
        }
        foreach(var (key,block) in restricted)
            catalog.Blocks[key]=catalog.Blocks.TryGetValue(key,out var existing)?existing with {RecoveryOnly=true}:block;
        return catalog;
    }

    internal static (decimal Length,decimal Width,decimal Height) Size(GridPlan plan)
    {
        var layout=new GridFloorPlan(plan,true);
        return (layout.NeedX/2m,layout.NeedZ/2m,layout.NeedY/2m);
    }

    internal BuildTotals Estimate(GridPlan plan,GridFloorPlan? layout=null)
    {
        if(plan.Blocks.Any(b=>!b.Reserved && Locked(b.Id))){plan=ApplyRestrictions(plan);layout=null;}
        var build=plan.Blocks.Where(b=>!b.Reserved);
        var totals = new BuildTotals(new(),new(),new(),build.Sum(x => x.Count*x.Watts));
        Dictionary<string,decimal> required = new(), surplus = new();
        layout??=new(plan);
        if(layout.LightCount>int.MaxValue || layout.HeavyCount>int.MaxValue)totals.Unknown.Add("oversize hull");
        foreach (var line in build.Concat(layout.Structure()))
        {
            if (!Blocks.TryGetValue(line.Id,out var block) || block.Required is not { Count: > 0 } ||
                plan.IncludeOptional && block.Optional == null) { totals.Unknown.Add(line.Name); continue; }
            foreach (var (item,qty) in block.Required.Concat(plan.IncludeOptional ? block.Optional! : []))
                required[item] = required.GetValueOrDefault(item) + qty*line.Count;
        }
        string Name(string id) => items.TryGetValue(id,out var info) ? info.Name : "Item " + id[..Math.Min(id.Length,8)];
        HashSet<string> chain = new();
        void Expand(string id, decimal count)
        {
            string name = Name(id);
            if (items.TryGetValue(id,out var item) && item.OreMass is decimal kg)
            {
                string label=name+(kg>0?" kg":" units");
                totals.Ore[label] = totals.Ore.GetValueOrDefault(label)+(kg>0?kg:1)*count;
                return;
            }
            if (!production.TryGetValue(id,out var recipe) || chain.Count > 16 || !chain.Add(id))
            { totals.Unknown.Add(name); return; }
            decimal need = count - surplus.GetValueOrDefault(id);
            decimal batches = Math.Max(0,decimal.Ceiling(need/recipe.Yield));
            surplus[id] = batches*recipe.Yield - need;
            if (batches > 0) foreach (var (input,qty) in recipe.Inputs) Expand(input,batches*qty);
            chain.Remove(id);
        }
        foreach (var (item,amount) in required)
        {
            totals.Components[Name(item)] = totals.Components.GetValueOrDefault(Name(item)) + amount;
            Expand(item,amount);
        }
        return totals;
    }
}
