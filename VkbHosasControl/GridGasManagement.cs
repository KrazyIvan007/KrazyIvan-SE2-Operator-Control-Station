using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Production;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly StackPanel gasPage = new() { Margin = new Thickness(18,6,18,10) };
    private readonly StackPanel gasTanks=new();
    private readonly BlockList gasRows=new();
    private readonly TextBlock gasSelection=Caption("",true);
    private readonly Button gasOn = new() { Content = "Turn On Selected" }, gasOff = new() { Content = "Turn Off Selected" };
    private readonly TextBlock gasSummary = Caption("",true), gasMessage = Caption(""), gasMissing = Caption("");
    private readonly Dictionary<string,TextBlock> gasStates = new(), tankLabels = new();

    private string? gasSeat, gasStructure;

    private UIElement CreateGasManagement()
    {
        gasPage.Children.Add(Caption("O₂ / H₂ Management",true));
        gasPage.Children.Add(Caption("Both gases use the same generators. Switching a generator on or off affects both gases."));
        var tanks=new StackPanel();
        var generators=new StackPanel();
        gasPage.Children.Add(ManagementColumns(tanks,generators));
        tanks.Children.Add(gasSummary);
        tanks.Children.Add(gasTanks);
        tanks.Children.Add(gasMessage);
        tanks.Children.Add(gasSelection);
        tanks.Children.Add(Actions(gasOn,gasOff));
        tanks.Children.Add(CreateManagerDisplays(ProductionDisplay.Gas));
        var tab=new Button {Content="O₂ / H₂ Generators"};
        generators.Children.Add(Actions(tab));
        TabFace(tab,true);
        generators.Children.Add(gasRows.SelectionBar());
        gasRows.SelectionChanged+=(_,_)=>GasActions();
        gasMissing.Foreground=Brushes.Yellow;
        generators.Children.Add(gasMissing);
        generators.Children.Add(gasRows);
        gasOn.Click += (_,_) => SetGeneratorPower(true);
        gasOff.Click += (_,_) => SetGeneratorPower(false);
        gasPage.IsVisibleChanged += (_,_) => { if (gasPage.IsVisible) RefreshGas(); };
        return new ScrollViewer { Content=gasPage, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
    }

    private void GasActions()
    {
        var ids=gasRows.Keys;
        var choices=report?.Items.Where(e=>ids.Contains(e.Id)).ToArray() ?? [];
        gasOn.IsEnabled=gasOff.IsEnabled=live && !OnRemotePage && pending==null && ids.Count>0 &&
            choices.Length==ids.Count && choices.All(e=>e.Enabled.HasValue);
        string state=Common(choices.Select(e=>e.Enabled switch {true=>"On",false=>"Off",_=>"Unavailable"}));
        gasSelection.Text=ids.Count==0 ? "Select generators to manage" : $"{ids.Count} selected   ·   Power {state}";
    }

    private void SetGeneratorPower(bool enabled)
    {
        if (!live || OnRemotePage || report?.Gas is not { } devices || report.SeatId != gasSeat || pending != null) return;
        var ids=gasRows.Keys;
        var selected=devices.Where(d=>d.Kind=="Generator" && ids.Contains(d.Id))
            .Select(d=>d.Id).Distinct().ToArray();
        if (!gasOn.IsEnabled || selected.Length==0 || selected.Length!=ids.Count) return;
        Send("SetEnabled",itemIds:selected,value:enabled.ToString());
        RefreshGas();
    }

    private void RefreshGas()
    {
        var all = live && !OnRemotePage && report is { RemoteToken:null } ? report.Gas : null;
        var equipment = report?.Items.ToDictionary(e=>e.Id) ?? new();
        var devices = (all ?? []).Where(d=>equipment.ContainsKey(d.Id)).ToArray();
        var generators = devices.Where(d=>d.Kind=="Generator").ToArray();
        var tanks=devices.Where(d=>d.Kind is "O2" or "H2").OrderBy(d=>d.Kind).ToArray();
        string? seat=all==null ? null : report!.SeatId;
        var structure=System.Text.Json.JsonSerializer.Serialize(new {seat,Devices=devices.Select(d=>new {d.Id,d.Kind,d.Grid,equipment[d.Id].Name})});
        if (structure!=gasStructure)
        {
            gasStructure=structure; gasSeat=seat;
            gasStates.Clear(); tankLabels.Clear();
            gasRows.Items.Clear(); gasTanks.Children.Clear();
            foreach (var tank in tanks) gasTanks.Children.Add(tankLabels[tank.Id]=Caption(""));
            foreach (var d in generators)
            {
                var e=equipment[d.Id];
                var row=new StackPanel { Margin=new Thickness(0,5,0,6) };
                row.Children.Add(Caption(e.Name,true));
                row.Children.Add(Caption($"Grid {d.Grid}   ·   {e.X}, {e.Y}, {e.Z}   "));
                row.Children.Add(gasStates[d.Id]=Caption(""));
                gasRows.Add(d.Id,row);
            }
        }
        foreach(var d in generators)
        {
            var power=equipment[d.Id].Enabled;
            gasStates[d.Id].Text=power==null ? "No power control" : !power.Value ? "Off" : d.Working ? "On · Working" : "On · Offline";
            gasStates[d.Id].Foreground=power==true && d.Working ? Brushes.LightGreen : Brushes.Khaki;
        }
        string Summary(string key,string label)
        {
            var group=tanks.Where(d=>d.Kind==key).ToArray();
            double total=group.Sum(d=>d.Capacity),stored=group.Sum(d=>d.Stored);
            return total>0 ? $"{label} storage   {stored/total:P0}   ·   {stored:N0} / {total:N0} {group[0].Unit}" : $"No {label} tank readings";
        }
        gasSummary.Text=all==null ? gridManagementUnavailable ?? "Waiting for local grid controls…" :
            Summary("O2","O₂")+"\n"+Summary("H2","H₂");
        foreach(var d in tanks)
            tankLabels[d.Id].Text=$"{d.Kind}   ·   {equipment[d.Id].Name}   ·   Grid {d.Grid}   ·   {d.Stored:N0} / {d.Capacity:N0} {d.Unit}   {equipment[d.Id].Mode}";
        gasMissing.Text=all!=null && generators.Length==0 ? "No O₂ / H₂ Generators on this Grid" : "";
        gasMissing.Visibility=gasMissing.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        gasMessage.Text=pending!=null ? "Waiting for SE2…" : feedback ?? "Select one or more generators on the right.";
        GasActions();
    }
}
