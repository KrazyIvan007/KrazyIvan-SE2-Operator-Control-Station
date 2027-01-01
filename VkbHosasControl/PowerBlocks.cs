using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Production;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private static readonly string[] PowerTypes = ["Batteries","Engines","Solar Panels","Reactors","Wind Turbines","Other Sources"];
    private readonly StackPanel powerPage=new();
    private readonly BlockList sourceRows=new();
    private readonly TextBlock sourceSelection=Caption("",true);
    private readonly Dictionary<string,Button> powerTypes=new();
    private readonly Dictionary<string,TextBlock> powerDetails=new();
    private readonly Dictionary<string,(TextBlock Value,ProgressBar Bar)> sourceBars=new();
    private readonly TextBlock electricalOverview=Caption(""), batteryOverview=Caption(""), powerNotice=Caption(""), noSources=Caption("");
    private readonly Button powerOn=new(){Content="Turn On Selected"}, powerOff=new(){Content="Turn Off Selected"};
    private readonly WrapPanel batteryActions=new();
    private string powerType="Batteries";
    private string? powerStructure;


    private UIElement CreatePowerManagement()
    {
        var left = new StackPanel();
        left.Children.Add(Caption("Power Management",true));
        left.Children.Add(Caption("Seated grid and mechanical subgrids"));
        left.Children.Add(electricalOverview);
        left.Children.Add(Caption("Generation by source",true));
        foreach (var kind in PowerTypes.Skip(1))
        {
            var value=Caption("");
            var bar=new ProgressBar { Minimum=0,Maximum=100,Height=6, Margin=new Thickness(0,0,16,8),
                Background=new SolidColorBrush(Color.FromRgb(37,61,76)),Foreground=Brushes.Turquoise };
            sourceBars[kind]=(value,bar);
            left.Children.Add(value);
            left.Children.Add(bar);
        }
        left.Children.Add(Caption("Battery reserves",true));
        left.Children.Add(batteryOverview);
        left.Children.Add(new Expander { Header="Storage, endurance and grid details",Foreground=Brushes.White,Content=powerPane,
            Margin=new Thickness(0,10,0,0) });
        var rail=new StackPanel();
        rail.Children.Add(Caption("Power blocks",true));
        var categories=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var name in PowerTypes)
        {
            var button = new Button { Margin=new Thickness(0,2,5,3), Padding=new Thickness(9,5,9,5) };
            button.Click+=(_,_)=>{powerType=name; RefreshPowerBlocks();};
            categories.Children.Add(button);
            powerTypes[name]=button;
        }
        rail.Children.Add(EquipmentTabs(categories));
        rail.Children.Add(sourceRows.SelectionBar());
        sourceRows.SelectionChanged+=(_,_)=>PowerActions();
        left.Children.Add(sourceSelection);
        left.Children.Add(Actions(powerOn,powerOff));
        Button Mode(string mode)
        {
            var choice=new Button { Content=mode };
            choice.Click+=(_,_)=>ChangePower("SetMode",mode);
            return choice;
        }
        foreach(var mode in new[]{"Charge","Auto","Discharge"})
        {
            var b=Mode(mode); TabFace(b); batteryActions.Children.Add(b);
        }
        left.Children.Add(batteryActions);
        left.Children.Add(powerNotice);
        left.Children.Add(CreateManagerDisplays(ProductionDisplay.Power));
        powerOn.Click+=(_,_)=>ChangePower("SetEnabled","True");
        powerOff.Click+=(_,_)=>ChangePower("SetEnabled","False");
        noSources.Foreground=Brushes.Yellow;

        rail.Children.Add(noSources);
        rail.Children.Add(sourceRows);
        powerPage.Children.Add(ManagementColumns(left,rail));
        powerPage.Margin=new Thickness(16,6,16,12);
        powerPage.IsVisibleChanged+=(_,_)=>{if(powerPage.IsVisible) RefreshPowerBlocks();};
        return new ScrollViewer {Content=powerPage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }

    private void SelectPower(bool selected)
    {
        if(selected) sourceRows.SelectAll(); else sourceRows.UnselectAll();
    }

    private Equipment[] PowerSelection()
    {
        if(!live || OnRemotePage || pending!=null || report==null || report.RemoteToken!=null ||
            report.GridId!=powerPane.GridKey || powerPane.Latest?.Sources is not { } sources) return [];
        var keys=sourceRows.Keys;
        var ids=sources.Where(s=>s.Kind==powerType && keys.Contains(s.Id))
            .Select(s=>s.Id).ToHashSet();
        return report.Items.Where(e=>ids.Contains(e.Id)).ToArray();
    }

    private void PowerActions()
    {

        var selected=PowerSelection();
        bool have=selected.Length>0;
        powerOn.IsEnabled=powerOff.IsEnabled=have && selected.All(e=>e.Enabled.HasValue);
        batteryActions.Visibility=powerType=="Batteries" ? Visibility.Visible : Visibility.Collapsed;
        batteryActions.IsEnabled=have && selected.All(e=>e.Mode!=null);
        string mode=Common(selected.Select(e=>e.Mode));
        string state=Common(selected.Select(e=>e.Enabled switch { true=>"On",false=>"Off",_=>"Unavailable" }));
        sourceSelection.Text=have ? $"{selected.Length} selected   ·   Power {state}" + (powerType=="Batteries" ? $"   ·   Mode {mode}" : "") : $"Select {powerType.ToLowerInvariant()} to manage";
        foreach(Button b in batteryActions.Children) TabFace(b,Equals(b.Content,mode));
    }

    private void ChangePower(string action,string value)
    {
        var targets=PowerSelection();
        if(targets.Length==0 || action=="SetMode" && (powerType!="Batteries" || targets.Any(e=>e.Mode==null)) ||
            action=="SetEnabled" && targets.Any(e=>!e.Enabled.HasValue))return;
        Send(action,itemIds:targets.Select(e=>e.Id).ToArray(),value:value);
        RefreshPowerBlocks();
    }

    private void RefreshPowerBlocks()
    {
        var snapshot=live && !OnRemotePage ? powerPane.Latest : null;
        var power=snapshot?.Electricity;
        string unit=power?.Unit ?? "flow units";
        var sources=snapshot?.Sources ?? [];
        bool ready=report!=null && report.GridId==powerPane.GridKey && report.RemoteToken==null;
        var blocks=ready ? report!.Items.ToDictionary(e=>e.Id) : new Dictionary<string,Equipment>();
        electricalOverview.Text=power==null ? gridManagementUnavailable ?? "Waiting for electricity readings…" :
            $"Generation  {power.Generation:N2} {unit}     ·     Battery discharge  {power.BatteryDischarge:N2} {unit}\n"+
            $"Total supply  {power.Generation+power.BatteryDischarge:N2} {unit}     ·     Demand  {power.Demand:N2} {unit}\n"+
            $"Available  {power.Available:N2} {unit}     ·     Spare capacity  {power.Spare:N2} {unit}";
        electricalOverview.FontSize=15;
        electricalOverview.LineHeight=26;
        foreach(var (kind,button) in powerTypes)
        {
            var group=sources.Where(s=>s.Kind==kind).ToArray();
            button.Content=$"{kind} ({group.Length})";
            TabFace(button,kind==powerType);
            if(!sourceBars.TryGetValue(kind,out var row))continue;
            double output=group.Sum(s=>s.Output);
            if(kind=="Other Sources" && power!=null)
                output=Math.Max(output,power.Generation-sources.Where(s=>s.Kind!="Batteries" && s.Kind!="Other Sources").Sum(s=>s.Output));
            double share=power is {Generation:>0} ? output/power.Generation : 0;
            row.Value.Text=power==null ? kind+"   —" : $"{kind}    {output:N2} {unit}    ·    {share:P1}";
            row.Bar.Value=share*100;
        }
        batteryOverview.Text=snapshot?.Battery is {Capacity:>0} b
            ? $"{b.Stored:N1} / {b.Capacity:N1} {b.StorageUnit}   ·   {b.Stored/b.Capacity:P0}\nCharging  {b.Inflow:N2}   ·   Discharging  {b.Outflow:N2} {b.FlowUnit}"
            : "No battery readings";
        var list=sources.Where(s=>s.Kind==powerType).OrderBy(s=>s.Name).ThenBy(s=>s.Id).ToArray();
        var structure=System.Text.Json.JsonSerializer.Serialize(new {powerType,report?.SeatId,Rows=list.Select(s=>new{s.Id,s.Name,s.Grid})});
        if(structure!=powerStructure)
        {
            powerStructure=structure;
            powerDetails.Clear(); sourceRows.Items.Clear();
            foreach(var s in list)
            {
                var row=new StackPanel();
                row.Children.Add(Caption(s.Name,true));
                sourceRows.Add(s.Id,row);
                var detail=Caption("");
                detail.Foreground=Brushes.LightSteelBlue;
                row.Children.Add(powerDetails[s.Id]=detail);
            }
        }
        foreach(var s in list)
        {
            var item=blocks.GetValueOrDefault(s.Id);
            string mode=item?.Mode!=null ? $"  ·  {item.Mode}" : "";
            string status=item?.Enabled switch {true=>"On",false=>"Off",_=>"—"};
            string reading=power==null ? "Output unavailable" : $"Output {s.Output:N2} / {s.Maximum:N2} {unit}";
            if(s.Capacity>0)reading=$"{s.Stored/s.Capacity:P0} stored  ·  "+(power==null ? "Flow unavailable" : $"In {s.Input:N1} / Out {s.Output:N1} {unit}");
            powerDetails[s.Id].Text=$"Grid {s.Grid}  ·  {status}{mode}\n{reading}";
        }
        noSources.Text=ready && snapshot?.Sources!=null && list.Length==0 ? $"No {powerType} on this Grid" : "";
        powerNotice.Text=pending!=null ? "Waiting for SE2…" : feedback ?? (ready ? "Changes apply to selected blocks only." : "Waiting for local grid controls…");
        PowerActions();
    }
}
