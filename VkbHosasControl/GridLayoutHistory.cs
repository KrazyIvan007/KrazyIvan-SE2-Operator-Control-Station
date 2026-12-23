using System.Text.Json;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

internal sealed record LayoutRevision(GridPlan Plan, DateTimeOffset? Recorded, bool Saved)
{
    public string Label
    {
        get
        {
            var time=Recorded?.ToLocalTime().ToString("G") ?? "Earlier";
            var action=Plan.Template?"Template":Saved?"Saved":"Applied";
            return $"{time}   ·   {action}   ·   {(Plan.Name.Length==0?"Untitled":Plan.Name)}   ·   {Plan.Length:0.##} × {Plan.Width:0.##} m";
        }
    }
}

// Applied snapshots are separate from named projects. They can survive a restart
// without an Apply overwriting a saved design.
internal sealed class GridLayoutHistory
{
    internal const string Key="GridLayoutHistory";
    internal const int Limit=10;
    private readonly Action<LayoutRevision[]>? persist;
    internal LayoutRevision[] Entries {get;private set;}

    internal GridLayoutHistory(GridPlan[] projects,JsonNode? node=null,Action<LayoutRevision[]>? write=null)
    {
        persist=write;
        var found=new List<LayoutRevision>();
        if(node is JsonArray stored)
        {
            foreach(var row in stored)
            {
                try
                {
                    if(row?.Deserialize<LayoutRevision>() is { Plan:{LayoutSet:true,Blocks:not null,Name:not null} } item)
                        found.Add(item);
                }
                catch(JsonException) { /* Skip only the unreadable revision. */ }
                if(found.Count==Limit)break;
            }
        }
        // Older profiles append saved projects in write order, without timestamps.
        if(node==null)
            found.AddRange(projects.Reverse().Where(p=>p.LayoutSet).Take(Limit).Select(p=>new LayoutRevision(p,null,true)));
        Entries=found.ToArray();
    }

    private static bool Same(GridPlan a,GridPlan b)=>
        a with {Blocks=b.Blocks,Moves=b.Moves,LayoutBlocks=b.LayoutBlocks,WallLines=b.WallLines,WalkLines=b.WalkLines,
            FloorSections=b.FloorSections,RoofSections=b.RoofSections}==b &&
        a.Blocks.SequenceEqual(b.Blocks) && Equal(a.Moves,b.Moves) && Equal(a.LayoutBlocks,b.LayoutBlocks) &&
        Equal(a.WallLines,b.WallLines) && Equal(a.WalkLines,b.WalkLines) &&
        Equal(a.FloorSections,b.FloorSections) && Equal(a.RoofSections,b.RoofSections);

    private static bool Equal<T>(T[]? a,T[]? b)=>a==b || a!=null && b!=null && a.SequenceEqual(b);

    internal string Record(GridPlan plan,bool saved)
    {
        if(!plan.LayoutSet)return "";
        var match=Entries.FirstOrDefault(r=>Same(r.Plan,plan));
        var current=new LayoutRevision(plan,DateTimeOffset.UtcNow,saved || match?.Saved==true);
        Entries=[current,..Entries.Where(r=>r!=match).Take(Limit-1)];
        try { persist?.Invoke(Entries);return ""; }
        catch(Exception ex) { return " Recent Layouts could not be saved to this profile. "+ex.Message; }
    }
}
