using System.Globalization;

namespace Ocs.Lcd;
internal sealed partial record LcdScope
{
    internal static bool FixedRows(string f) => f is "Build integrity" or "Block details" or "Number property" or "Switch property"
        or "Block position" or "Block to GPS" or "Count by type" or "Top consumers";
    private bool ValidOptions(string function)
    {
        var o=Options ?? new();
        if (o.Limit is <1 or >24 || o.Match==null || o.Category==null || o.Match!="" && !Safe(o.Match) ||
            o.Category!="" && !Safe(o.Category) || !Safe(o.On) || !Safe(o.Off)) return false;
        if (function is "Number property" or "Switch property" or "Block to GPS" && !Safe(o.Match)) return false;
        if(function=="Block to GPS" && o.Match.StartsWith("GPS:",StringComparison.OrdinalIgnoreCase) && ParsePoint(o.Match)==null) return false;
        if (function!="Stock quotas") return o.Goals==null;
        return o.Goals is null || o.Goals is { Length:>0 and <=24 } list &&
            list.All(g=>g!=null && Safe(g.Name) && g.Amount is >0 and <=1000000000 && g.Category=="") &&
            list.Select(g=>g.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Length;
    }
    private static LcdDevice? ParsePoint(string text)
    {
        var parts=text.Split(':');
        if(parts.Length<5 || !parts[0].Equals("GPS",StringComparison.OrdinalIgnoreCase) || parts[1].Length==0) return null;
        static bool Read(string s,out double value)=>double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out value)
            && double.IsFinite(value) && Math.Abs(value)<=1e15;
        return Read(parts[2],out double x) && Read(parts[3],out double y) && Read(parts[4],out double z)
            ? new(new(parts[1],""),[],0,0,X:x,Y:y,Z:z):null;
    }

    private bool InCategory(LcdStock i)=>string.IsNullOrEmpty(Options?.Category) || string.Equals(Options.Category,i.Category,StringComparison.OrdinalIgnoreCase);
    private IEnumerable<LcdReading> Report(string function,LcdDevice[] selected,LcdDevice[]? points)
    {
        var o=Options ?? new();
        if (function=="Top consumers")
        {
            var top=selected.Where(d=>d.Used>0).OrderByDescending(d=>d.Used).Take(o.Limit).ToArray();
            if (top.Length==0) yield return new("No measured load");
            foreach(var d in top) yield return new($"{d.Block.Name}  {Number(d.Used)} {Unit(d.Unit)}");
            yield break;
        }
        if (function=="Build integrity")
        {
            bool any=false;
            foreach(var d in selected.Where(d=>Metric switch {
                "Damaged only"=>d.Used<.99999, "Incomplete only"=>d.Capacity<.99999,
                "Damaged or incomplete"=>Math.Min(d.Used,d.Capacity)<.99999, _=>true }))
            {
                any=true;
                yield return new($"{d.Block.Name} ({d.Block.Cell})  {d.Used*100:0.#}% health · {d.Capacity*100:0.#}% built",
                    100*(Metric=="Incomplete only"?d.Capacity:d.Used));
            }
            if (!any) yield return new("No matching damage or construction",100);
            yield break;
        }
        if (function=="Count by type")
        {
            foreach(var group in selected.GroupBy(b=>b.Kind).OrderByDescending(g=>g.Sum(b=>b.Used)))
                yield return new($"{group.Key}  {Number(group.Sum(d=>d.Used))}");
            yield break;
        }
        if (function is "Switch property" or "Number property" or "Block details")
        {
            bool any=false;
            foreach (var d in selected)
            foreach (var f in d.Fields ?? [])
            {
                if (function=="Block details" ? !f.Name.Contains(o.Match,StringComparison.OrdinalIgnoreCase) :
                    !string.Equals(f.Id,o.Match,StringComparison.OrdinalIgnoreCase) ||
                    !(function=="Switch property" ? f.Toggle : f.Numeric)) continue;
                string value=f.Toggle ? f.Value=="On" ? o.On : o.Off : f.Value;
                yield return new($"{d.Block.Name} · {f.Name}  {value}",f.Toggle?f.Value=="On"?100:0:null);
                any=true;
            }
            if (!any) yield return new("No matching readable setting");
            yield break;
        }
        if (function is "Block position" or "Block to GPS")
        {
            LcdDevice[]? matches=ParsePoint(o.Match) is { } pasted?[pasted]:points?.Where(p=>string.Equals(p.Block.Name,o.Match,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            foreach(var d in selected)
            {
                if(function=="Block position")
                    yield return new(Metric=="GPS" ? FormattableString.Invariant($"GPS:{d.Block.Name.Replace(':',' ')}:{d.X:0.##}:{d.Y:0.##}:{d.Z:0.##}:") :
                        $"{d.Block.Name}  {d.X:0.##}, {d.Y:0.##}, {d.Z:0.##} m");
                else if(matches is [var gps])
                {
                    double dx=d.X-gps.X,dy=d.Y-gps.Y,dz=d.Z-gps.Z;
                    yield return new($"{d.Block.Name} → {gps.Block.Name}  {Math.Sqrt(dx*dx+dy*dy+dz*dz):0.#} m");
                }
                else { yield return new(matches?.Length>1?"Duplicate GPS name":"Check visible GPS"); yield break; }
            }
            yield break;
        }
        IEnumerable<LcdDevice[]> sets=Separate ? selected.Select(d=>new[]{d}) :
            Metric=="By type" ? selected.GroupBy(d=>d.Kind).Select(g=>g.ToArray()) : [selected];
        foreach (var set in sets)
        {
            string prefix=Separate?set[0].Block.Name+"  ":Metric=="By type"?set[0].Kind+"  ":"";
            if (function=="Stock quotas")
            {
                if(set.Any(d=>d.Items==null)) { yield return new(prefix+"Stock unavailable",Warning:true); continue; }
                var items=set.SelectMany(d=>d.Items!).ToLookup(i=>i.Name,StringComparer.OrdinalIgnoreCase);
                var goals=o.Goals??items.Where(g=>g.Any(i=>i.Goal>0)).Select(g=>new LcdStock(g.Key,g.Sum(i=>i.Goal))).ToArray();
                if (goals.Length==0) { yield return new(prefix+"Set item targets or cargo quotas"); continue; }
                bool any=false;
                string last="";
                foreach (var target in goals.OrderBy(t=>Metric=="Shortage by category"?items[t.Name].FirstOrDefault()?.Category:""))
                {
                    double n=items[target.Name].Sum(i=>i.Amount);
                    if (Metric!="Stock / target" && n>=target.Amount) continue;
                    string category=items[target.Name].FirstOrDefault()?.Category??"Other";
                    if (Metric=="Shortage by category" && category!=last) { last=category; yield return new("— "+last+" —"); }
                    string value=Metric=="Stock / target"?Number(n)+" / "+Number(target.Amount):Number(target.Amount-n)+" short";
                    yield return new(prefix+target.Name+"  "+value,100*n/target.Amount);
                    any=true;
                }
                if(!any) yield return new(prefix+"All targets met",100);
                continue;
            }
            if (function=="Item capacity")
            {
                var found=set.Select(d=>d.Items?.FirstOrDefault(i=>i.Name.Equals(o.Match,StringComparison.OrdinalIgnoreCase))).ToArray();
                if(found.Any(i=>i==null)) { yield return new(prefix+"No estimate for "+o.Match); continue; }
                double count=found.Sum(i=>i!.Amount),max=found.Sum(i=>i!.Goal);
                yield return LcdLayout.RatioValue(count,max) with { Value=prefix+$"{o.Match}  {Number(count)} / ~{Number(max)}" };
                continue;
            }
            var chosen=set.Where(d=>function=="Generation"?d.State!="Battery":!Metric.StartsWith("Battery")||d.State=="Battery").ToArray();
            if (chosen.Length==0) { if(!Separate) yield return new("No matching power blocks"); continue; }
            double load=chosen.Sum(d=>d.Used), output=chosen.Sum(d=>d.Out);
            double maxIn=chosen.Sum(d=>d.Capacity),maxOut=chosen.Sum(d=>d.MaxOut);
            string unit=Unit(chosen[0].Unit);
            bool supply=function=="Generation" || Metric=="Battery output";
            string text=Metric is "Input and output" or "By type" ? $"In {Number(load)} / Out {Number(output)}" :
                Number(Metric=="Maximum input"?maxIn:Metric=="Maximum output"?maxOut:supply?output:load);
            yield return LcdLayout.RatioValue(supply?output:load,supply?maxOut:maxIn) with {Value=prefix+text+" "+unit};
        }
    }
}
