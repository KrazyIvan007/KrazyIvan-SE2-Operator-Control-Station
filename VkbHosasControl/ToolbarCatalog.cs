using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ocs.Toolbars;

namespace VkbHosasControl;

internal sealed record ToolbarChoice(string Category, ToolbarSlot Slot, string? Icon = null)
{
    public override string ToString() => Slot.Label;
}

// Only portable toolbar definition IDs are stored. Discover the installed G screen
// independently of player saves, and let SE2 recheck availability at apply time.
internal static class ToolbarCatalog
{
    internal static readonly Lazy<Task<ToolbarChoice[]>> Installed = new(() => Task.Run(() =>
    {
        var root = Path.GetFullPath(Path.Combine(Installation.GameFolder(),"..","GameData","Vanilla","Content"));
        return Read(root);
    }));

    private static string Field(JsonElement element,string key) =>
        element.ValueKind==JsonValueKind.Object && element.TryGetProperty(key,out var field) && field.ValueKind==JsonValueKind.String
            ? field.GetString() ?? "" : "";

    private static string Readable(string name) =>
        Regex.Replace(name.Replace('_',' '),@"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])"," ").Trim();

    private static JsonElement Load(string path)=>Load(path,out _);
    private static JsonElement Load(string path,out string type)
    {
        type="";
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 2_000_000) return default;
            using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
            type=Field(doc.RootElement,"$Type").Split('.').Last();
            return doc.RootElement.TryGetProperty("$Value",out var value) ? value.Clone() : default;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return default; }
    }

    internal static ToolbarChoice[] Read(string root)
    {
        var result = new List<ToolbarChoice>();
        var kinds = new Dictionary<Guid,string>();
        var groupKinds = new Dictionary<Guid,List<Guid>>();
        var drawings = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var art = new Dictionary<Guid,string>();
        var definitions = new List<string>();
        var tiles=new List<string>();
        foreach(var section in new[]{"Armors","Blocks","CharacterTools","Items","UI/Screens/GScreen","UI/HUD/Tools"})
        {
            string folder=Path.Combine(root,section);
            if(!Directory.Exists(folder)) continue;
            foreach(var path in Directory.EnumerateFiles(folder,"*",new EnumerationOptions{ RecurseSubdirectories=true,IgnoreInaccessible=true }))
            {
                var file=Path.GetFileNameWithoutExtension(path);
                if((section=="UI/Screens/GScreen" || section=="CharacterTools" && file.EndsWith("ToolTileDefinition") &&
                    !file.StartsWith("Debug",StringComparison.OrdinalIgnoreCase)) && path.EndsWith(".def",StringComparison.OrdinalIgnoreCase))
                    tiles.Add(path);
                if(path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
                    drawings.TryAdd(Regex.Replace(file,@"_?Icon(_200)?$","",RegexOptions.IgnoreCase),path);
                if (section is "Blocks" or "Armors" && path.EndsWith("BlockDefinition.def",StringComparison.OrdinalIgnoreCase))
                    definitions.Add(path);
            }
        }

        foreach(var file in tiles)
        {
            var v=Load(file,out var type);
            if(!Guid.TryParse(Field(v,"Guid"),out var id)) continue;
            string name=Field(v,"Name");
            string label=Readable(name);
            if(label.Length is 0 or >256) continue;
            void Add(string category,string kind,Guid key)
            {
                var slot=new ToolbarSlot(kind,[key],null,label);
                if(!slot.Valid) return;
                string resource=Regex.Replace(name,"^(Tool|Consumable|Weapon)","").Replace("Group","Multi") switch
                {
                    "GrinderMulti"=>"GrinderlMulti","PaintTool"=>"PaintGun","Rifle"=>"RifleIronSight",
                    "AreaWelderMk1"=>"AreaWelder",
                    var keyName=>keyName
                };
                result.Add(new(category,slot,drawings.GetValueOrDefault(resource)));
            }
            if(type=="BlockKindDefinitionObjectBuilder")
            {
                Add("Blocks","Kind",id);
                kinds[id]=label;
                if(v.TryGetProperty("BlockGroups",out var groups) && groups.ValueKind==JsonValueKind.Array)
                    foreach(var g in groups.EnumerateArray())
                        if(Guid.TryParse(Field(g,"Value"),out var group))
                        {
                            if(!groupKinds.TryGetValue(group,out var members)) groupKinds[group]=members=[];
                            members.Add(id);
                        }
            }
            else if(type=="BlockGroupDefinitionObjectBuilder") Add("Groups","Group",id);
            else if(type=="ToolTileDefinitionObjectBuilder" && Guid.TryParse(Field(v,"ToolPrefab"),out var prefab)) Add("Tools","Tool",prefab);
            else if(type=="MultiToolTileDefinitionObjectBuilder") Add("Tools","MultiTool",id);
            else if(type=="ConsumableTileDefinitionObjectBuilder" && Guid.TryParse(Field(v,"Consumable"),out var item)) Add("Consumables","Consumable",item);
        }

        foreach(var path in definitions)
        {
            var v=Load(path);
            if(!Guid.TryParse(Field(v,"BlockKind"),out var kind) || !kinds.TryGetValue(kind,out var label) ||
                !v.TryGetProperty("UIData",out var ui) || Field(ui,"Icon").Length==0) continue;
            // A variant is an entity composite ID, never a recipe, UI asset or block component GUID.
            var file=Path.GetFileName(path);
            int split=file.LastIndexOf('_');
            if(split<1) continue;
            var stem=file[..split];
            var binding=Load(Path.Combine(Path.GetDirectoryName(path)!,stem+".def"));
            if(!Guid.TryParse(Field(binding,"ServerComposite"),out var variant) || variant==Guid.Empty) continue;
            var icon=drawings.GetValueOrDefault(stem) ?? drawings.GetValueOrDefault(Field(ui,"Name"));
            if(icon!=null) art.TryAdd(kind,icon);
            string variantName=Readable(stem);
            string title=variantName.StartsWith(label,StringComparison.OrdinalIgnoreCase) ? variantName : $"{label}  ·  {variantName}";
            if(title.Length<=256) result.Add(new("Variants",new("Kind",[kind],variant,title),icon));
        }
        foreach(var (group,ids) in groupKinds)
            if(ids.Select(id=>art.GetValueOrDefault(id)).FirstOrDefault(p=>p!=null) is { } icon) art.TryAdd(group,icon);
        if(drawings.TryGetValue("FreeHands",out var hand)) result.Add(new("Reserved",ToolbarDraft.Keep,hand));
        return result.Select(c=>c.Slot.Variant==null && art.TryGetValue(c.Slot.Definitions.FirstOrDefault(),out var icon) ? c with {Icon=icon} : c)
            .DistinctBy(c=>(c.Slot.Kind,c.Slot.Definitions.FirstOrDefault(),c.Slot.Variant))
            .OrderBy(c=>c.Slot.Label,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
