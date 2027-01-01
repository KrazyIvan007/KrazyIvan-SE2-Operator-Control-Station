using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ocs.Toolbars;

namespace VkbHosasControl;

// Only stable panel IDs and preferences belong in a profile. Instrument
// definitions live once in the Windows user's shared OCS library.
internal sealed record FlightPanelPreferences(List<string> Panels,string Selected,bool AutoOnFoot,string OnFootPanel,string TabSide="Top",
    int StandardRevision=0,bool AlwaysOnTop=false)
{
    // Older saves only stored the visible tabs. Mark decisions made after each
    // standard addition so removing a newly supplied tab stays permanent.
    internal const int CurrentRevision=2;
    internal static FlightPanelPreferences From(FlightPanelLayout source) =>
        new(source.Tabs.Where(t=>t.Visible).Select(t=>t.Id).ToList(),source.Selected,source.AutoOnFoot,source.OnFootPanel,
            source.TabSide,CurrentRevision,source.AlwaysOnTop);
}

internal sealed record NamedFlightLayout(string Name,List<string> Panels,string Selected,string TabSide="Top",int StandardRevision=0);

internal sealed class FlightCatalog
{
    public List<FlightPanelTab> Designs { get; set; }=[];
    public List<NamedFlightLayout> Layouts { get; set; }=[];

    internal FlightPanelLayout Designer()
    {
        var workspace=FlightPanelLayout.Factory();
        // Preserve earlier custom names and IDs when a new standard screen arrives.
        foreach(var tab in workspace.Tabs)
        {
            string name=tab.Name;
            for(int i=1;Designs.Any(t=>FlightPanelLibrary.Same(t.Name,tab.Name));i++)
                tab.Name=i==1 ? $"{name} (OCS)" : $"{name} (OCS {i})";
        }
        workspace.Tabs.AddRange(Designs.Select(t=>t.Copy()));
        return workspace;
    }

    internal FlightPanelLayout Resolve(FlightPanelPreferences preferences)
    {
        var available=Designer().Tabs.ToDictionary(t=>t.Id);
        var plan=new FlightPanelLayout {AutoOnFoot=preferences.AutoOnFoot,OnFootPanel=preferences.OnFootPanel,
            AlwaysOnTop=preferences.AlwaysOnTop};
        if (FlightPanelLayout.Sides.Contains(preferences.TabSide)) plan.TabSide=preferences.TabSide;
        foreach (var id in preferences.Panels.Distinct())
            if (!string.IsNullOrEmpty(id) && available.TryGetValue(id,out var tab)) plan.Tabs.Add(tab);
        if (plan.Tabs.Count==0) plan.Tabs=FlightPanelLayout.Factory().Tabs;
        else if (preferences.StandardRevision<1 && !plan.Tabs.Any(t=>t.Id=="Building"))
            plan.Tabs.Add(available["Building"]);
        if (preferences.StandardRevision<2 && !plan.Tabs.Any(t=>t.Id=="Bridge"))
        {
            int flight=plan.Tabs.FindIndex(t=>t.Id=="Flight");
            plan.Tabs.Insert(flight<0 ? plan.Tabs.Count : flight+1,available["Bridge"]);
        }
        plan.Selected=plan.Tabs.Any(t=>t.Id==preferences.Selected) ? preferences.Selected : plan.Tabs[0].Id;
        plan.CheckTarget();
        return plan;
    }
}

internal sealed class FlightPanelLibrary(string root)
{
    private readonly string path=Path.Combine(root,"flight-panel-layouts.json");
    internal static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal FlightCatalog Read()
    {
        if (!File.Exists(path)) return new();
        var saved=ToolbarFiles.Read<FlightCatalog>(path);
        if (saved.Designs==null || saved.Layouts==null ||
            saved.Designs.Any(t=>t==null || !t.Valid() || !Guid.TryParseExact(t.Id,"N",out _) || !t.Visible) ||
            saved.Layouts.Any(t=>t==null || string.IsNullOrWhiteSpace(t.Name) || t.Panels is not {Count:>0} ||
                !t.Panels.Contains(t.Selected) || t.Panels.Any(string.IsNullOrWhiteSpace)) ||
            saved.Layouts.DistinctBy(t=>t.Name,StringComparer.OrdinalIgnoreCase).Count()!=saved.Layouts.Count ||
            !saved.Designer().Valid())
            throw new InvalidDataException("Check flight-panel-layouts.json. The library was left untouched.");
        return saved;
    }

    private void Write(FlightCatalog data)
    {
        Directory.CreateDirectory(root);
        ToolbarFiles.Write(path,data);
    }

    internal FlightPanelLayout Open(Profile profile)
    {
        var catalog=Read();
        if (profile.Data["FlightPanels"] is not JsonObject saved) return FlightPanelLayout.Factory();
        if (saved["Panels"] is JsonArray)
        {
            var prefs=saved.Deserialize<FlightPanelPreferences>();
            if (prefs?.Panels is not { Count:>0 }) throw new InvalidDataException("No saved panels.");
            return catalog.Resolve(prefs);
        }

        // Import 1.6.20 edits once, preserving custom screens without carrying
        // world, grid, seat or device information into the common library.
        var legacy=FlightPanelLayout.ReadLegacy(profile);
        var builtins=FlightPanelLayout.Factory().Tabs;
        bool changed=false;
        foreach (var tab in legacy.Tabs)
        {
            static bool Equivalent(FlightPanelTab a,FlightPanelTab b) =>
                a.Wide==b.Wide && a.Tiles.SequenceEqual(b.Tiles);
            if (builtins.Any(t=>t.Id==tab.Id && t.Name==tab.Name && Equivalent(t,tab))) continue;
            var entry=catalog.Designs.Find(t=>t.Id==tab.Id && Equivalent(t,tab) && t.Name==tab.Name);
            if (entry==null)
            {
                var workspace=catalog.Designer();
                entry=workspace.AppendCopy(tab);
                // Older layouts could customize a standard panel in place.
                entry.Id=LegacyId(tab);
                var found=catalog.Designs.Find(t=>t.Id==entry.Id);
                if (found!=null) entry=found;
                else { catalog.Designs.Add(entry); changed=true; }
            }
            if (legacy.Selected==tab.Id) legacy.Selected=entry.Id;
            if (legacy.OnFootPanel==tab.Id) legacy.OnFootPanel=entry.Id;
            tab.Id=entry.Id;
        }
        if (changed) Write(catalog);
        return catalog.Resolve(FlightPanelPreferences.From(legacy) with { StandardRevision=0 });
    }

    private static string LegacyId(FlightPanelTab tab)
    {
        byte[] key=JsonSerializer.SerializeToUtf8Bytes(new {tab.Name,tab.Tiles,tab.Wide});
        return new Guid(System.Security.Cryptography.SHA256.HashData(key).AsSpan(0,16)).ToString("N");
    }

    internal void SaveDesign(FlightPanelTab tab)
    {
        var data=Read();
        if (!tab.Valid() || !tab.Visible || !Guid.TryParseExact(tab.Id,"N",out _))
            throw new InvalidDataException("Invalid design.");
        if (data.Designer().Tabs.Any(t=>t.Id!=tab.Id && Same(t.Name,tab.Name)))
            throw new InvalidOperationException("This name is in use.");
        int i=data.Designs.FindIndex(t=>t.Id==tab.Id);
        if (i<0) data.Designs.Add(tab.Copy());
        else data.Designs[i]=tab.Copy();
        Write(data);
    }

    internal void SaveLayout(string name,FlightPanelLayout layout,bool replace=false)
    {
        name=name.Trim();
        if (name.Length is <1 or >60 || name.Any(char.IsControl) || !layout.Valid())
            throw new InvalidDataException("Invalid layout or name.");
        var data=Read();
        if (!replace && data.Layouts.Any(t=>Same(t.Name,name))) throw new InvalidOperationException("Name in use.");
        data.Layouts.RemoveAll(t=>Same(t.Name,name));
        data.Layouts.Insert(0,new(name,FlightPanelPreferences.From(layout).Panels,layout.Selected,layout.TabSide,
            FlightPanelPreferences.CurrentRevision));
        Write(data);
    }
}
