namespace Ocs.Production;

internal sealed record Target(int Minimum, int Goal, int Priority);
internal sealed record Plan(Dictionary<string, Target> Items, string[] Assemblers, string[] Containers, bool Enabled = false,
    Dictionary<string,Dictionary<string,Target>>? MachineItems = null)
{
    internal IEnumerable<(string Machine,string Key,Target Value)> Assigned =>
        (MachineItems ?? []).Where(p=>Assemblers.Contains(p.Key))
        .SelectMany(p=>p.Value.Select(t=>(p.Key,t.Key,t.Value)));
    internal bool HasTargets => Items.Count + Containers.Length > 0 || Assigned.Any();
    internal IEnumerable<string> Keys => Items.Keys.Union(Assigned.Select(a=>a.Key));
    internal Target? DisplayTarget(string key) => Assigned.Where(a=>a.Key==key).Select(a=>a.Value)
        .Append(Items.GetValueOrDefault(key)).OrderByDescending(t=>t?.Goal).FirstOrDefault();
    internal bool CanResume => Enabled && Valid && Assemblers.Length > 0 && HasTargets;
    internal static Plan Empty => new(new(), [], []);
    internal bool Valid => Items is { Count: <= 512 } && Assemblers is { Length: <= 512 } &&
        Containers is { Length: <= 512 } && (MachineItems == null || MachineItems.Count <= 512 && MachineItems.All(p=>p.Value != null) && MachineItems.Sum(p=>p.Value.Count)<=1024) &&
        Items.Concat((MachineItems ?? []).Values.SelectMany(v=>v)).All(p => Guid.TryParseExact(p.Key, "N", out _) &&
            p.Value is { Minimum: > 0, Goal: <= 1000000, Priority: >= 0 and <= 2 } && p.Value.Minimum <= p.Value.Goal);
}
internal sealed record Request(Guid World, int ProcessId, string Context, int Grid, Guid CommandId, Plan? Settings, bool Run);
internal sealed record PowerSource(string Id, string Kind, string Name, int Grid, double Output, double Input, double Maximum,
    double Stored = 0, double Capacity = 0);
internal sealed record GasBlock(string Id, string Kind, int Grid, bool Working, double Stored = 0, double Capacity = 0, string Unit = "");
internal sealed record Machine(string Id, string Name, string State, string Kind = "Assembler", string Work = "", string[]? Recipes = null, bool Unlocked = true);
internal sealed record Balance(string Id, decimal Stock, decimal Queued, decimal Cargo, decimal Needed, bool Craftable);
internal sealed record Monitor(Plan Settings, bool Running, Machine[] Machines, Balance[] Rows, string Status, Guid CommandId, string? Access = null);

internal static class ProductionAccess
{
    internal static HashSet<string> Ingredients(IEnumerable<string> parts, IEnumerable<(string Product,string[] Inputs)> recipes)
    {
        var dependencies=recipes.ToLookup(r=>r.Product,r=>r.Inputs);
        var allowed=parts.ToHashSet();
        var queue=new Queue<string>(allowed);
        while(queue.TryDequeue(out var key))
            foreach(var inputs in dependencies[key])
                foreach(var input in inputs)
                    if(allowed.Add(input)) queue.Enqueue(input);
        return allowed;
    }

    // Existing locked entries may be kept or removed, never added or modified.
    internal static bool Accepts(Plan plan, Monitor current)
    {
        var previous=current.Settings;
        var machines=current.Machines.ToDictionary(m=>m.Id);
        var products=current.Rows.Where(r=>r.Craftable).Select(r=>r.Id).ToHashSet();
        if(plan.Assemblers.Any(id=>!machines.TryGetValue(id,out var m) ||
            !m.Unlocked && !previous.Assemblers.Contains(id))) return false;
        if(plan.Items.Any(p=>!products.Contains(p.Key) && previous.Items.GetValueOrDefault(p.Key)!=p.Value)) return false;
        foreach(var (id,targets) in plan.MachineItems ?? [])
        {
            if(!machines.TryGetValue(id,out var m)) return false;
            foreach(var (key,value) in targets)
                if((!m.Unlocked || m.Recipes?.Contains(key)!=true) &&
                    previous.MachineItems?.GetValueOrDefault(id)?.GetValueOrDefault(key)!=value) return false;
        }
        return true;
    }
}

internal static class QuotaPlanner
{
    internal static Dictionary<string,decimal> CargoDemand(bool sorting, Plan plan,
        IEnumerable<(string Id, Dictionary<string,decimal>? Quotas)> containers)
    {
        var demand = new Dictionary<string,decimal>();
        if (!sorting) return demand;
        foreach (var (id, targets) in containers)
        {
            if (targets == null || !plan.Containers.Contains(id)) continue;
            foreach (var (key, amount) in targets)
                if (amount > 0) demand[key] = demand.GetValueOrDefault(key) + amount;
        }
        return demand;
    }

    internal static readonly IReadOnlyDictionary<Guid,string> Kinds = new Dictionary<Guid,string>
    {
        [new("781de383-e433-417d-a0f7-7880072f3263")] = "Smelter",
        [new("a35d3e9c-a93b-4d95-b711-357ca1c66beb")] = "Assembler",
        [new("7487a403-543f-445f-b9d6-d06d8ed27a47")] = "Refinery",
        [new("99eb6da8-d60a-405e-b618-c665c868b3a5")] = "Fabricator",
        [new("dc3b0fbc-fc22-45fd-b950-2233a38eea47")] = "Gearforge"
    };
    internal static string? MachineKind(Guid? kind) => kind.HasValue ? Kinds.GetValueOrDefault(kind.Value) : null;

    // Cargo targets reserve parts of grid stock. Only the larger requirement needs production.
    internal static decimal Shortage(Target? target, decimal stock, decimal queued, decimal cargo, bool refilling)
    {
        decimal effective = stock + queued;
        decimal goal = target != null && (refilling || effective < target.Minimum) ? target.Goal : 0;
        return Math.Max(0, Math.Max(goal, cargo) - effective);
    }

    internal static int Batches(decimal shortage, decimal yield) =>
        shortage <= 0 || yield <= 0 ? 0 : (int)Math.Min(50, Math.Ceiling(shortage / yield));

    internal static IEnumerable<Balance> Orders(IEnumerable<Balance> rows, Plan plan) =>
        rows.Where(row => row.Needed > 0 && row.Craftable)
            .OrderByDescending(row => plan.DisplayTarget(row.Id)?.Priority ?? 1)
            .ThenBy(row => row.Id, StringComparer.Ordinal);
}

// The LCD reads only committed settings and simulation totals, never desktop drafts.
internal static class ProductionDisplay
{
    internal const string Page = "Grid Production", Power = "Grid Power", Gas = "Grid O2/H2";
    internal static bool Managed(string? page) => page is Page or Power or Gas;
    internal const string Legend="P=Priority, S=Stock, Q=Queued, M=Min, T=Target, C=Cargo, N=Need";
    internal const string Priorities="High/Med/Low Priority (H/M/L)";
    internal const string Columns="P │ S │ Q │ M │ T │ C │ N";

    internal static string[][] Sections(Monitor report, Func<string,string> name, bool sorting)
    {
        var plan=report.Settings;
        var active=plan.Assemblers.ToHashSet();
        int busy=report.Machines.Count(m=>active.Contains(m.Id) && m.State=="Busy");
        static string Clean(string value)=>string.Concat(value.Select(c=>char.IsControl(c) ? ' ' : c)).Trim();
        string status=!report.Running ? "Paused" : report.Status switch
        {
            "Filling shortages" => "Filling Shortages",
            _ when report.Status.StartsWith("Queued ") => "Filling Shortages",
            _=>Clean(report.Status)
        };
        if(!sorting && plan.Containers.Length>0) status+=" (cargo paused)";
        var sections=new List<string[]>{new[]{status,busy.ToString()}};
        foreach(var item in report.Rows.Select(r=>(Row:r,Target:plan.DisplayTarget(r.Id)))
            .Where(p=>p.Target!=null || p.Row.Cargo>0)
            .OrderByDescending(p=>p.Row.Needed>0).ThenByDescending(p=>p.Target?.Priority ?? 1)
            .ThenBy(p=>name(p.Row.Id)))
        {
            var row=item.Row;
            var target=item.Target;
            string priority=target?.Priority switch {2=>"H",0=>"L",_=>"M"};
            static string Number(decimal n)=>n.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
            sections.Add([Clean(name(row.Id)),priority,Number(row.Stock),Number(row.Queued),
                target?.Minimum.ToString() ?? "-",target?.Goal.ToString() ?? "-",Number(row.Cargo),Number(row.Needed)]);
        }
        return sections.ToArray();
    }

    internal static string[] QuotaPage(string[][] sections,int width,int height,long seconds)
    {
        width=Math.Clamp(width,32,80);
        var legend=new List<string>();
        foreach(var term in Legend.Split(", "))
        {
            if(legend.Count==0 || legend[^1].Length+2+term.Length>width) legend.Add(term);
            else legend[^1]+=", "+term;
        }
        int capacity=Math.Max(1,Math.Min(24,height)-6-legend.Count);
        int pages=Math.Max(1,(sections.Length-1+capacity-1)/capacity);
        int index=(int)(seconds/7%pages);
        var header=Columns.Split(" │ ");
        // Use the entire report so that columns don't move when the page turns.
        var widths=header.Select((_,i)=>i==0 ? 1 : 5).ToArray();
        foreach(var row in sections.Skip(1))
            for(int i=0;i<widths.Length;i++) widths[i]=Math.Max(widths[i],row[i+1].Length);
        int available=width-widths.Sum();
        if(available<28)
        {
            for(int i=1;i<widths.Length;i++) widths[i]=sections.Skip(1).Select(r=>r[i+1].Length).DefaultIfEmpty(1).Max();
            available=width-widths.Sum();
        }
        string separator=available>=28 ? " │ " : "│";
        int first=Math.Clamp(available-7*separator.Length,4,Math.Max(15,width/3));
        static string Fit(string value,int limit)
        {
            if(value.Length<=limit) return value;
            int end=limit-1;
            if(char.IsHighSurrogate(value[end-1])) end--;
            return value[..end]+"…";
        }
        string Row(string name,string[] fields,bool item=false)
        {
            int divider=first+separator.IndexOf('│');
            string label=Fit(name,first);
            string prefix=item && divider-label.Length>=2
                ? (label+" ").PadRight(divider,'─')+"┤"+separator[(separator.IndexOf('│')+1)..]
                : label.PadRight(first)+separator;
            return prefix+string.Join(separator,fields.Select((field,i)=>field.PadLeft((widths[i]+field.Length)/2).PadRight(widths[i]))).TrimEnd();
        }
        string Pair(string label,string value)=>label+" "+Fit(value,width-label.Length-1);
        var lines=new List<string>{"Auto Production",Pair("Status:",sections[0][0]),Pair("Machines Busy:",sections[0][1])};
        lines.Add(Priorities);
        lines.AddRange(legend);
        string headings=Row("Item",header);
        lines.Add(headings);
        int tableWidth=first+7*separator.Length+widths.Sum();
        lines.Add(new string(headings.PadRight(tableWidth).Select(c=>c=='│' ? '┼' : '─').ToArray()));
        foreach(var row in sections.Skip(1+index*capacity).Take(capacity)) lines.Add(Row(row[0],row[1..],true));
        if(sections.Length==1) lines.Add("No active quotas");
        if(pages>1) lines[0]+=$"  {index+1}/{pages}";
        return lines.ToArray();
    }

    internal static Ocs.Lcd.LcdLayout QuotaLayout(string[] lines,int size)
    {
        int start=Array.FindIndex(lines,4,line=>line.StartsWith("Item",StringComparison.Ordinal));
        int legendWidth=lines[3..start].Max(line=>line.Length);
        var rows=lines.Select((line,i)=>i==0 ? new Ocs.Lcd.LcdLine("Centered text",line,"Heading","#FFFF00") :
            i>=3 && i<start
                ? new Ocs.Lcd.LcdLine("Centered text",line){CenterGroupWidth=legendWidth}
                // SE2 paints a grey background behind Markdown code. Use digit-width spaces
                // to keep numeric cells from collapsing under normal paragraph rendering.
                : new Ocs.Lcd.LcdLine("Text",i>=start && line.Contains('│') ? line.Replace(' ','\u2007') : line)).ToArray();
        return new(Page,rows,Ink:"#FFFFFF",FontSize:size);
    }

    internal static string[] Paginate(string[][] sections, bool running, int columns, int capacity, long seconds,string page=Page)
    {
        // Short surfaces need a smaller page. Keep the running state visible as totals rotate.
        columns = Math.Clamp(columns, 8, 80);
        capacity = Math.Clamp(capacity, 1, 22);
        var sheets = new List<List<string>> { new() };
        foreach (var section in sections)
        {
            var wrapped = new List<string>();
            foreach (var source in section)
            {
                string line = source;
                while (line.Length > columns)
                {
                    int cut = line.LastIndexOf(' ', columns);
                    if (cut < columns / 2) cut = columns;
                    if (char.IsHighSurrogate(line[cut - 1])) cut--;
                    wrapped.Add(line[..cut].TrimEnd());
                    line = line[cut..].TrimStart();
                }
                if (line.Length > 0) wrapped.Add(line);
            }
            // Keep each item with its numbers. On short screens repeat its heading on continuation pages.
            if (sheets[^1].Count > 0 && sheets[^1].Count + wrapped.Count > capacity) sheets.Add(new());
            foreach (string line in wrapped)
            {
                if (sheets[^1].Count == capacity)
                {
                    sheets.Add(new());
                    if (capacity > 1) sheets[^1].Add(wrapped[0]);
                }
                sheets[^1].Add(line);
            }
        }
        int pages = sheets.Count;
        int index = (int)(seconds / 7 % pages);
        string state = running ? "RUN" : "PAUSED";
        string title = columns >= 25 ? "PRODUCTION  " : "";
        return [(page==Power ? "POWER" : page==Gas ? "O2 / H2" : title + state) + (pages > 1 ? $"  {index + 1}/{pages}" : ""),
            ..sheets[index]];
    }
}
