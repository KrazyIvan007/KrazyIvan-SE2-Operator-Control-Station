using System.Windows;
using System.Windows.Controls;
using Ocs.Production;

namespace VkbHosasControl;
internal sealed partial class GridControlPanelWindow
{
    private Dictionary<string,Dictionary<string,Target>> assignments=new();
    private readonly TextBlock machineHeading=Caption("",true), machineHint=Caption("");
    private readonly ComboBox machineItem=new(){Width=178,DisplayMemberPath="Value",SelectedValuePath="Key"};
    private readonly TextBox machineMin=new(){Width=62}, machineGoal=new(){Width=62};
    private readonly ComboBox machinePriority=new(){Width=94,ItemsSource=new[]{"Low","Normal","High","Mixed"}};
    private readonly Button assignTarget=new(){Content="Apply to Selected"}, removeTarget=new(){Content="Remove Quota"};
    private readonly StackPanel machineFields=new();

    private UIElement MachineEditor()
    {
        var panel=new StackPanel();
        panel.Children.Add(machineHeading);
        panel.Children.Add(machineFields);
        var line=new WrapPanel();
        void Field(string name,Control input)
        {
            var field=new StackPanel{Margin=new Thickness(0,0,8,4)};
            field.Children.Add(Caption(name));
            System.Windows.Automation.AutomationProperties.SetName(input,name);
            input.Height=32;
            field.Children.Add(input);
            line.Children.Add(field);
        }
        Field("Machine quota",machineItem);
        Field("Min",machineMin);
        Field("Target",machineGoal);
        Field("Priority",machinePriority);
        machineFields.Children.Add(line);
        machineFields.Children.Add(Actions(assignTarget,removeTarget));
        panel.Children.Add(machineHint);
        machineItem.SelectionChanged+=(_,_)=>ReadMachineItem();
        assignTarget.Click+=(_,_)=>EditMachineItem(false);
        removeTarget.Click+=(_,_)=>EditMachineItem(true);
        return panel;
    }

    private void LoadMachineFields()
    {
        var ids=machineChoices.Keys;
        machineFields.Visibility=ids.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        machineHeading.Text=ids.Count==0 ? "Machine quotas" : $"{selectedMachineType} quotas   ·   {ids.Count} selected";
        machineHint.Text="Select rows to edit quotas. Check machines to enable automation.";
        if(ids.Count==0)return;
        var prior=machineItem.SelectedValue as string;
        var machines=currentMachines.Where(m=>ids.Contains(m.Id)).ToArray();
        bool Has(string key)=>ids.Any(id=>assignments.GetValueOrDefault(id)?.ContainsKey(key)==true);
        var options=productionRows.Where(p=>Has(p.Key) || machines.All(m=>m.Recipes==null || m.Recipes.Contains(p.Key)))
            .OrderByDescending(p=>Has(p.Key)).ThenBy(p=>p.Value.Name)
            .Select(p=>new KeyValuePair<string,string>(p.Key,(Has(p.Key) ? "• " : "")+p.Value.Name)).ToArray();
        machineItem.ItemsSource=options;
        machineItem.SelectedValue=prior;
        if(machineItem.SelectedIndex<0 && options.Length>0) machineItem.SelectedIndex=0;
        ReadMachineItem();
    }

    private void ReadMachineItem()
    {
        string? key=machineItem.SelectedValue as string;
        var ids=machineChoices.Keys;
        var targets=ids.Select(id=>key==null ? null : assignments.GetValueOrDefault(id)?.GetValueOrDefault(key)).ToArray();
        machineMin.Text=Common(targets.Select(t=>t?.Minimum.ToString() ?? ""));
        machineGoal.Text=Common(targets.Select(t=>t?.Goal.ToString() ?? ""));
        machinePriority.SelectedIndex=targets.Select(t=>t?.Priority).Distinct().Count()>1 ? 3 : targets.FirstOrDefault()?.Priority ?? 1;
        removeTarget.IsEnabled=targets.Any(t=>t!=null);
        assignTarget.IsEnabled=key!=null && ids.Count>0 && currentMachines.Where(m=>ids.Contains(m.Id)).All(m=>m.Recipes==null || m.Recipes.Contains(key));
        machineHint.Text=assignTarget.IsEnabled ? "Shared grid stock. Mixed fields stay unchanged. Apply, then save the plan." : "No compatible recipe for this selection.";
    }

    private void EditMachineItem(bool remove)
    {
        if(machineItem.SelectedValue is not string key || (!remove && !assignTarget.IsEnabled)) return;
        var changes=new Dictionary<string,Target>();
        int Read(TextBox input,int? old)=>input.Text=="Mixed" ? old ?? 0 : int.TryParse(input.Text,out var n) ? n : 0;
        var ids=machineChoices.Keys;
        if(!remove) foreach(var id in ids)
        {
            var old=assignments.GetValueOrDefault(id)?.GetValueOrDefault(key);
            int min=Read(machineMin,old?.Minimum),goal=Read(machineGoal,old?.Goal);
            int priority=machinePriority.SelectedIndex==3 ? old?.Priority ?? 1 : machinePriority.SelectedIndex;
            if(min<1 || goal<min || goal>1000000 || priority<0)
            {
                machineHint.Text="Enter a minimum and target for every selected machine. Target must be at least the minimum and at most 1,000,000.";
                return;
            }
            changes[id]=new(min,goal,priority);
        }
        foreach(var id in ids)
        {
            if(!assignments.TryGetValue(id,out var items)) assignments[id]=items=new();
            if(remove) items.Remove(key); else items[key]=changes[id];
            if(items.Count==0) assignments.Remove(id);
        }
        LoadMachineFields();
        machineHint.Text=$"Draft updated for {ids.Count} selected. Save to apply. Only checked machines run.";
    }
}
