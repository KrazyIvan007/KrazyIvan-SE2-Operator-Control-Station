using System.Text.Json;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

internal sealed class FlightPanelLayout
{
    public string Selected { get; set; } = "Flight";
    internal static readonly string[] Sides=["Top","Bottom","Left","Right"];
    public string TabSide { get; set; } = "Top";
    public bool AlwaysOnTop { get; set; }
    public bool AutoOnFoot { get; set; } = true;
    public string OnFootPanel { get; set; } = "FPS";
    internal FlightPanelTab? FootTarget => Tabs.Find(t=>t.Id==OnFootPanel && t.Visible);
    internal void CheckTarget()
    {
        if (FootTarget!=null) return;
        AutoOnFoot=false;
        OnFootPanel=Tabs.FirstOrDefault(t=>t.Id=="FPS" && t.Visible)?.Id ?? Selected;
    }
    public List<FlightPanelTab> Tabs { get; set; } = [];
    internal FlightPanelTab Current => Tabs.First(t => t.Id == Selected);
    internal FlightPanelLayout Copy() => new() { Selected=Selected, TabSide=TabSide, Tabs=Tabs.Select(t=>t.Copy()).ToList(),
        AutoOnFoot=AutoOnFoot, OnFootPanel=OnFootPanel, AlwaysOnTop=AlwaysOnTop };
    internal static FlightPanelLayout Factory() => new()
    {
        Tabs = [
            new("Flight", ["Flight data","Radar","Autopilot","Systems"], 1),
            new("Bridge", ["3D ship","Flight & controls","Resources & route","Empty"])
            {
                Widths=[1.38,1.62,1,1], Buttons=[[],BridgeKeys(),[],[]]
            },
            new("Docking", ["Flight data","Docking View","Landing Assist","Autopilot"], 1),
            new("Radar", ["Radar","Topo Radar","Landing View","Landing Assist"]),
            new("Mining", ["Mining","Topo Radar","Cargo","Radar"], 1),
            new("Engineering", ["Systems","Damage","Cargo","Connected Grids"], 1),
            new("FPS", ["FPS Radar","Player data","Empty","Empty"], 0),
            // Keep the saved ID and the tile key compatible with 1.6.23.
            new("Toolbar", ["Building","Empty","Empty","Empty"]) { Id="Building" }
        ]
    };

    internal static List<PanelKey> BridgeKeys() =>
    [
        new("ShipThrustersToggle","Thrusters","Thrusters",false),
        new("Dampeners","Dampeners","Dampeners",false),
        new("ToggleSpeedLimit","Speed limiter","Speed limiter",false),
        new("ToggleLandingGear","Landing gear","Landing gear",false),
        new("ToggleGearAutoLock","Gear AutoLock","Docking",false),
        new("Lights","Lights","Lights",false)
    ];

    // The whole dashboard is a single profile preference. Only the migration
    // below reads legacy world/grid keys. They are never written to a layout.
    internal static FlightPanelLayout ReadLegacy(Profile profile)
    {
        if (profile.Data["FlightPanels"] is not JsonObject saved) return Factory();
        static FlightPanelLayout? Decode(JsonNode? node)
        {
            try { return node?.Deserialize<FlightPanelLayout>() is { } value && value.Valid() ? value : null; }
            catch (JsonException) { return null; }
        }
        if (Decode(saved) is { } current) return current;
        if (saved["Layouts"] is not JsonObject old) return Factory();
        var last=saved["LastGrid"]?.ToString() ?? "";
        var choices=old.Select(pair=>(pair.Key, Plan:Decode(pair.Value)))
            .Where(pair=>pair.Plan!=null).OrderBy(pair=>pair.Key==last ? 0 : pair.Key=="" ? 1 : 2).ToArray();
        var plan=choices.FirstOrDefault().Plan?.Copy() ?? Factory();
        if (saved["Selections"] is JsonObject seen &&
            (seen[last] ?? seen[""])?.ToString() is { } selected &&
            plan.Tabs.Any(t=>t.Visible && t.Id==selected)) plan.Selected=selected;

        // Keep distinct edits from other old layouts recoverable under Panels.
        // Do not import untouched presets or expose a list of previous ships.
        var builtins=Factory().Tabs;
        static bool Same(FlightPanelTab a, FlightPanelTab b) =>
            a.Name==b.Name && a.Wide==b.Wide && a.Tiles.SequenceEqual(b.Tiles);
        var known=plan.Tabs.Concat(builtins).ToList();
        foreach (var pair in choices.Skip(1))
            foreach (var tab in pair.Plan!.Tabs)
                if (!known.Any(other=>Same(other,tab)))
                {
                    plan.AppendCopy(tab).Visible=false;
                    known.Add(tab);
                }
        if (!plan.Tabs.Any(t=>t.Id=="FPS"))
        {
            var fps=builtins.Single(t=>t.Id=="FPS");
            fps.Name=plan.Unique(fps.Name);
            plan.Tabs.Add(fps);
        }
        return plan;
    }

    private string Unique(string name)
    {
        string value=name;
        for(int n=2;Tabs.Any(t=>t.Name.Equals(value,StringComparison.OrdinalIgnoreCase));n++)
        {
            string suffix=" "+n;
            value=name[..Math.Min(name.Length,32-suffix.Length)]+suffix;
        }
        return value;
    }

    internal FlightPanelTab AppendCopy(FlightPanelTab original)
    {
        var copy=original.Copy();
        copy.Id=Guid.NewGuid().ToString("N");
        copy.Name=Unique(copy.Name);
        copy.Visible=true;
        Tabs.Add(copy);
        return copy;
    }

    internal bool Valid() => Tabs is { Count: > 0 } && Tabs.All(t=>t != null && t.Valid()) &&
        Tabs.Select(t=>t.Id).Distinct().Count()==Tabs.Count &&
        Tabs.Select(t=>t.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()==Tabs.Count &&
        Tabs.Any(t=>t.Visible && t.Id==Selected);

    internal FlightPanelTab Add(bool duplicate)
    {
        var tab = duplicate ? Current.Copy() : new FlightPanelTab();
        tab.Id = Guid.NewGuid().ToString("N");
        var stem = duplicate ? Current.Name : "Panel";
        int index=1;
        do { tab.Name = $"{stem[..Math.Min(25,stem.Length)]} {index++}"; }
        while (Tabs.Any(t=>t.Name.Equals(tab.Name,StringComparison.OrdinalIgnoreCase)));
        tab.Visible=true;
        Tabs.Add(tab);
        Selected=tab.Id;
        return tab;
    }

    internal void Move(FlightPanelTab tab, int step)
    {
        int i=Tabs.IndexOf(tab), target=i+step;
        if (i<0 || target<0 || target>=Tabs.Count) return;
        Tabs.RemoveAt(i);
        Tabs.Insert(target,tab);
    }

}

internal sealed class FlightPanelTab
{
    internal static string InstrumentName(string key)=>key=="Building" ? "Toolbar" : key;
    internal static readonly string[] Instruments = ["Empty","Flight data","Radar","Topo Radar","Docking View",
        "Landing View","Landing Assist","Autopilot","Systems","Damage","Mining","Cargo","Connected Grids","Combat","OCS tools","FPS Radar","Player data","Button Panel","Building",
        "3D ship","Flight & controls","Resources & route"];
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Visible { get; set; } = true;
    public string[] Tiles { get; set; } = ["Empty","Empty","Empty","Empty"];
    public int Wide { get; set; } = -1;
    // Keep the four storage slots compatible with older libraries. Only occupied
    // slots take up space. Wide is the original single-instrument preference.
    public double[]? Widths { get; set; }
    internal double Weight(int i)=>Widths?[i] ?? (Wide==i ? 1.5 : 1);
    internal void SetWidths(int[] slots, double[] pixels)
    {
        double total=pixels.Sum();
        if (total<=0 || pixels.Any(v=>!double.IsFinite(v) || v<=0)) return;
        double scale=slots.Sum(Weight)/total;
        Widths??=Enumerable.Range(0,Tiles.Length).Select(Weight).ToArray();
        Wide=-1;
        for (int i=0;i<slots.Length;i++) Widths[slots[i]]=pixels[i]*scale;
        double peak=Widths.Max();
        if (peak>4) for(int i=0;i<Widths.Length;i++) Widths[i]/=peak;
    }
    internal void ResetWidths(int wide=-1) { Widths=null; Wide=wide; }
    internal int Pack()
    {
        int count=0;
        for(int i=0;i<Tiles.Length;i++)
            if(Tiles[i]!="Empty")
            {
                if(count!=i) Swap(count,i);
                count++;
            }
        if(Wide>=count) Wide=-1;
        return count;
    }
    internal void Remove(int index)
    {
        for(int i=index;i<Tiles.Length-1;i++) Swap(i,i+1);
        Tiles[^1]="Empty";
        Buttons[^1]=[];
        if(Wide==Tiles.Length-1) Wide=-1;
        if(Widths!=null) Widths[^1]=1;
    }
    public FlightPanelTab() { }
    internal FlightPanelTab(string name, string[] tiles, int wide=-1) =>
        (Id,Name,Tiles,Wide)=(name,name,tiles,wide);
    public List<PanelKey>[] Buttons { get; set; }=[[],[],[],[]];
    internal FlightPanelTab Copy() => new(Name,[..Tiles],Wide) { Id=Id, Visible=Visible, Widths=Widths?.ToArray(),
        Buttons=Buttons.Select(row=>row.ToList()).ToArray() };
    internal bool Valid() => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Name) && Name.Length<=32 &&
        Wide is >= -1 and < 4 && Tiles is {Length:4} && Tiles.All(s=>Instruments.Contains(s)) &&
        (Widths==null || Widths.Length==4 && Widths.All(w=>double.IsFinite(w) && w>0 && w<=16)) &&
        Tiles.Any(s=>s!="Empty") && Buttons is {Length:4} &&
        Buttons.All(row=>row is {Count:<=24} && row.All(key=>key!=null && key.Valid));
    internal void Swap(int a,int b)
    {
        (Tiles[a],Tiles[b])=(Tiles[b],Tiles[a]);
        (Buttons[a],Buttons[b])=(Buttons[b],Buttons[a]);
        if (Widths!=null) (Widths[a],Widths[b])=(Widths[b],Widths[a]);
        if (Wide==a) Wide=b;
        else if (Wide==b) Wide=a;
    }
}
