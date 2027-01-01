using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Production;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly BlockList machineChoices = new();
    private readonly Dictionary<string,Button> machineTypes = new();
    private readonly Dictionary<string,(StackPanel Line, TextBlock State, TextBlock Work)> machineLines = new();
    private readonly Button checkMachines = new() { Content = "Check All" };
    private readonly Button uncheckMachines = new() { Content = "Uncheck All" };
    private readonly TextBlock machineSummary = Caption("");
    private readonly TextBlock noMachines = Caption("");
    private string selectedMachineType = "";
    private Machine[] currentMachines = [];
    private bool bulkSelection;

    private static Grid ManagementColumns(UIElement main, UIElement rail)
    {
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(2,GridUnitType.Star) });
        var column = new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) };
        layout.ColumnDefinitions.Add(column);
        layout.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        var border = new Border { Child=rail, Padding=new Thickness(10), Margin=new Thickness(12,8,0,0),
            Background=Panel, BorderBrush=new SolidColorBrush(Color.FromRgb(42,75,96)), BorderThickness=new Thickness(1),
            VerticalAlignment=VerticalAlignment.Top, CornerRadius=new CornerRadius(4) };
        Grid.SetColumn(border,1);
        layout.Children.Add(main);
        layout.Children.Add(border);
        layout.SizeChanged += (_,e) =>
        {
            bool narrow=e.NewSize.Width<790;
            column.Width=new GridLength(narrow ? 0 : 1,GridUnitType.Star);
            Grid.SetColumn(border,narrow ? 0 : 1);
            Grid.SetRow(border,narrow ? 1 : 0);
            border.Margin=new Thickness(narrow ? 0 : 12,8,0,0);
        };
        return layout;
    }

    private UIElement BuildMachinePanel()
    {
        var body = new StackPanel();
        body.Children.Add(Caption("Production machines",true));
        var types = new StackPanel{Orientation=Orientation.Horizontal};
        foreach (var kind in QuotaPlanner.Kinds.Values)
        {
            var button = new Button { Content = kind, Margin = new Thickness(0,2,6,2), Padding = new Thickness(10,6,10,6) };
            button.Click += (_,_) => ShowMachineType(kind);
            machineTypes.Add(kind,button);
            types.Children.Add(button);
        }
        body.Children.Add(EquipmentTabs(types));
        body.Children.Add(Actions(checkMachines,uncheckMachines));
        body.Children.Add(machineChoices.SelectionBar());
        machineChoices.SelectionChanged+=(_,_)=>LoadMachineFields();
        checkMachines.Click += (_,_) => SelectMachines(true);
        uncheckMachines.Click += (_,_) => SelectMachines(false);
        body.Children.Add(machineSummary);
        body.Children.Add(noMachines);
        body.Children.Add(machineChoices);
        return body;
    }

    private void BuildMachineRows(Machine[] machines, Plan settings)
    {
        currentMachines = machines;
        machineLines.Clear();
        machineChecks.Clear();
        machineChoices.Items.Clear();
        foreach (var m in machines.OrderBy(m => m.Name).ThenBy(m => m.Id))
        {
            var line = new StackPanel { Margin=new Thickness(0,4,0,6) };
            var check = new CheckBox { IsChecked = settings.Assemblers.Contains(m.Id), HorizontalAlignment=HorizontalAlignment.Left,
                Content = null, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Include this machine in automatic production after saving." };
            var title = new DockPanel();
            check.Margin=new Thickness(0,8,8,0);
            check.VerticalAlignment=VerticalAlignment.Center;
            title.Children.Add(check);
            title.Children.Add(Caption(string.IsNullOrWhiteSpace(m.Name) ? m.Kind : m.Name,true));
            System.Windows.Automation.AutomationProperties.SetName(check, m.Kind + " " + m.Name + " " + m.Id.Split('/')[0]);
            check.Checked += (_,_) => MachineSummary();
            check.Unchecked += (_,_) => MachineSummary();
            var location = Caption(m.Id.Split('/')[0]);
            location.Width = 110;
            location.Foreground = Brushes.LightSteelBlue;
            var state = Caption("");
            state.Width = 82;
            var work = Caption("");
            work.MaxWidth = 390;
            line.Children.Add(title);
            var detail = new WrapPanel { Margin=new Thickness(20,0,0,0) };
            detail.Children.Add(location);
            detail.Children.Add(state);
            line.Children.Add(detail);
            work.MaxWidth=270;
            work.Margin=new Thickness(20,0,0,3);
            line.Children.Add(work);
            
            machineChecks.Add(m.Id,check);
            machineLines.Add(m.Id,(line,state,work));
        }
        ShowMachineType(machineTypes.ContainsKey(selectedMachineType) ? selectedMachineType :
            machines.FirstOrDefault(m => settings.Assemblers.Contains(m.Id))?.Kind ?? machines.FirstOrDefault()?.Kind ?? "Assembler");
    }

    private static string MachinePlural(string kind) => kind == "Refinery" ? "Refineries" : kind + "s";

    private void ShowMachineType(string kind)
    {
        selectedMachineType = kind;
        foreach (var (label,button) in machineTypes)
        {
            TabFace(button,label==kind);
            button.Content = $"{MachinePlural(label)} ({currentMachines.Count(m => m.Kind == label)})";
        }
        machineChoices.Items.Clear();
        foreach(var m in currentMachines.Where(m=>m.Kind==kind).OrderBy(m=>m.Name).ThenBy(m=>m.Id))
            machineChoices.Add(m.Id,machineLines[m.Id].Line);
        LoadMachineFields();
        noMachines.Foreground = Brushes.Yellow;
        noMachines.Text = $"No {MachinePlural(kind)} on this Grid";
        noMachines.Visibility = currentMachines.Any(m => m.Kind == kind) ? Visibility.Collapsed : Visibility.Visible;
        MachineSummary();
    }

    private void SelectMachines(bool include)
    {
        bulkSelection = true;
        foreach (var m in currentMachines.Where(m => m.Kind == selectedMachineType))
            if (!include || m.Unlocked && m.State!="Restricted" && machineChecks[m.Id].IsEnabled) machineChecks[m.Id].IsChecked = include;
        bulkSelection = false;
        MachineSummary();
    }

    private void MachineSummary()
    {
        if (bulkSelection) return;
        var visible = currentMachines.Where(m => m.Kind == selectedMachineType).Select(m => machineChecks[m.Id]).ToArray();
        int count = visible.Count(c => c.IsChecked == true);
        machineSummary.Text = $"{count} of {visible.Length} checked   ·   {machineChecks.Values.Count(c => c.IsChecked == true)} across all types   ·   Save to apply";
        checkMachines.IsEnabled = visible.Any(c => c.IsEnabled && c.IsChecked != true);
        uncheckMachines.IsEnabled = count > 0;
    }

    private void UpdateMachineJobs(Machine[] machines)
    {
        currentMachines = machines;
        foreach (var m in machines)
        {
            var fields = machineLines[m.Id];
            fields.State.Text = m.State;
            fields.State.Foreground = m.State switch { "Busy" => Brushes.LightGreen, "Idle" => Brushes.LightSkyBlue, _ => Brushes.Khaki };
            fields.Work.Text = string.IsNullOrWhiteSpace(m.Work) ? "No work queued" : m.Work;
            machineChecks[m.Id].IsEnabled = (m.Unlocked && m.State != "Restricted") || machineChecks[m.Id].IsChecked == true;
        }
        MachineSummary();
    }
}
