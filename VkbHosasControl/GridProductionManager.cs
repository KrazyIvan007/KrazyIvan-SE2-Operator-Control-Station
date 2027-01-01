using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Production;
using ProductionReport = Ocs.Production.Monitor;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly ComboBox productionGrid = new() { MinWidth = 185, DisplayMemberPath = "Name", SelectedValuePath = "Id" };
    private readonly TextBox productionSearch = new() { Width = 185, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel productionPanel = new();
    private readonly WrapPanel containerChoices = new();
    private readonly TextBlock productionInfo = Caption("Sit in a control seat in Single Player or as the Play Test host.");
    private readonly TextBlock productionFeedback = Caption("");
    private readonly TextBlock cargoNote = Caption("");
    private readonly Button startOrders = new() { Content = "Save and Start" }, pauseOrders = new() { Content = "Pause" },
        saveOrders = new() { Content = "Save Paused" };
    private readonly Dictionary<string, CheckBox> machineChecks = new(), containerChecks = new();
    private readonly Dictionary<string, ProductionRow> productionRows = new();
    private readonly StackPanel orderList = new();
    private sealed record ProductionRow(string Name, StackPanel Row, CheckBox Include, TextBlock[] Values,
        TextBox Minimum, TextBox Goal, ComboBox Priority);
    private string? productionScope, productionStructure;
    private Guid? waitingOrder;
    private long orderSent;
    private bool bindingProduction;

    private static TextBlock Caption(string text, bool heading = false) => new()
    {
        Text = text, Foreground = heading ? Brushes.LightSkyBlue : Brushes.White, TextWrapping = TextWrapping.Wrap,
        FontSize = heading ? 15 : 13, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0, heading ? 12 : 4, 8, 4), VerticalAlignment = VerticalAlignment.Center
    };

    private UIElement CreateProduction()
    {
        var root = new StackPanel { Margin = new Thickness(16, 6, 16, 12) };
        var actions = new WrapPanel();
        actions.Children.Add(Caption("Grid"));
        foreach (var control in new Control[] { productionGrid, saveOrders, startOrders, pauseOrders })
        {
            control.Margin = new Thickness(0, 3, 9, 3);
            actions.Children.Add(control);
        }
        root.Children.Add(Caption("Grid Production Manager  ·  Experimental", true));
        root.Children.Add(productionInfo);
        root.Children.Add(productionPanel);
        productionPanel.Children.Add(actions);
        productionPanel.Children.Add(productionFeedback);

        var main = new StackPanel();
        productionPanel.Children.Add(ManagementColumns(main,BuildMachinePanel()));
        main.Children.Add(MachineEditor());
        main.Children.Add(Caption("Cargo stocking targets", true));
        main.Children.Add(cargoNote);
        main.Children.Add(containerChoices);
        var search = new WrapPanel();
        search.Children.Add(Caption("Grid quotas", true));
        search.Children.Add(Caption("Filter items"));
        search.Children.Add(productionSearch);
        main.Children.Add(search);
        main.Children.Add(Caption("Below minimum, refill to target. Checked container targets add together and count toward the grid target. Stock includes dedicated cargo and machine outputs."));
        main.Children.Add(new ScrollViewer { Content = orderList, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight=240 });
        main.Children.Add(CreateManagerDisplays(ProductionDisplay.Page));
        productionPanel.Visibility = Visibility.Collapsed;
        productionGrid.SelectionChanged += (_, _) => { if (!bindingProduction) { productionFeedback.Text = ""; RefreshProduction(); UpdateDisplayControls(); } };
        productionSearch.TextChanged += (_, _) => FilterProduction();
        startOrders.Click += (_, _) => SendProduction(true);
        saveOrders.Click += (_, _) => SendProduction(false);
        pauseOrders.Click += (_, _) => SendProduction(false, true);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void FilterProduction()
    {
        foreach (var row in productionRows.Values)
            row.Row.Visibility = row.Name.Contains(productionSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshProduction()
    {
        var view = cargoView;
        if (view?.Production is not { Count: > 0 } reports)
        {
            productionPanel.Visibility = Visibility.Collapsed;
            productionInfo.Text = gridManagementUnavailable ?? "Sit in a control seat in Single Player or as the Play Test host with the updated plugin.";
            productionScope = productionStructure = null;
            waitingOrder = null;
            return;
        }
        var options = view.Grids.Where(g => reports.ContainsKey(g.Id)).ToArray();
        var scope = $"{view.World}/{view.ProcessId}/{view.Context}";
        if (options.Length == 0) { productionPanel.Visibility = Visibility.Collapsed; return; }
        if (scope != productionScope || !productionGrid.Items.Cast<CargoGrid>().Select(g => (g.Id,g.Name)).SequenceEqual(options.Select(g => (g.Id,g.Name))))
        {
            bindingProduction = true;
            var old = productionGrid.SelectedValue;
            productionGrid.ItemsSource = options;
            if (scope == productionScope) productionGrid.SelectedValue = old;
            if (productionGrid.SelectedIndex < 0) productionGrid.SelectedIndex = 0;
            bindingProduction = false;
            productionScope = scope;
            productionStructure = null;
            productionFeedback.Text = "";
        }
        if (productionGrid.SelectedValue is not int id || !reports.TryGetValue(id, out var report)) return;
        var grid = options.First(g => g.Id == id);
        productionPanel.Visibility = Visibility.Visible;
        productionInfo.Text = (report.Running ? "Running" : "Paused") + "  •  " + report.Status + (report.Access==null ? "" : "  ·  "+report.Access) +
            "  ·  Single Player or Play Test host. Enabled grids resume after loading. Pause keeps queued work.";
        var structure = JsonSerializer.Serialize(new { id, report.Settings, Machines = report.Machines.Select(m => new {m.Id,m.Name,m.Kind,m.Recipes,m.Unlocked}),
            Containers = grid.Containers.Where(c => c.Quotas?.Count > 0).Select(c => new { c.Id,c.Name,c.Quotas }),
            Items = report.Rows.OrderBy(r=>r.Id).Select(r => new {r.Id,r.Craftable}) });
        if (waitingOrder == report.CommandId || waitingOrder != null && Environment.TickCount64 - orderSent > 7000)
        {
            productionFeedback.Text = waitingOrder == report.CommandId ? report.Status : "No confirmation received. Check the running status.";
            waitingOrder = null;
        }
        saveOrders.IsEnabled = startOrders.IsEnabled = productionGrid.IsEnabled = waitingOrder == null;
        pauseOrders.IsEnabled = report.Running || waitingOrder != null;
        cargoNote.Text = !grid.Enabled ? "Cargo sorting is off. Container targets are inactive." :
            grid.Containers.Any(c => c.Quotas?.Count > 0) ? "Select containers to manufacture shortages. Edit their quantities in Grid Cargo Manager." :
            "Use Set Stocking Target in Grid Cargo Manager to add a container here.";
        string Name(string key) => view.Catalog.FirstOrDefault(item => item.Id == key)?.Name ?? key;
        if (structure != productionStructure)
        {
            productionStructure = structure;
            containerChecks.Clear(); productionRows.Clear();
            containerChoices.Children.Clear(); orderList.Children.Clear();
            CheckBox Choice(bool selected, string label) => new() { Content = label, IsChecked = selected,
                Foreground = Brushes.White, Margin = new Thickness(0, 5, 18, 5), VerticalAlignment = VerticalAlignment.Center };
            assignments=(report.Settings.MachineItems ?? []).Where(p=>report.Machines.Any(m=>m.Id==p.Key)).ToDictionary(p=>p.Key,p=>new Dictionary<string,Target>(p.Value));
            BuildMachineRows(report.Machines,report.Settings);
            foreach (var c in grid.Containers.Where(c => c.Quotas?.Count > 0))
            {
                var check = Choice(report.Settings.Containers.Contains(c.Id), c.Name);
                check.Content = new TextBlock { Text = c.Name + "  ·  " +
                    string.Join(", ", c.Quotas!.Select(p => $"{Name(p.Key)} {p.Value:N0}")), MaxWidth = 460,
                    Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
                containerChoices.Children.Add(containerChecks[c.Id] = check);
            }
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (text, width) in new[] { ("Maintain",136),("Stock",54),("Queued",60),("Cargo",50),("Need",50),("Min",63),("Target",63),("Priority",90) })
            {
                var label = Caption(text);
                label.Width = width - 8;
                label.Foreground = Brushes.LightSkyBlue;
                header.Children.Add(label);
            }
            orderList.Children.Add(header);
            foreach (var row in report.Rows.OrderByDescending(r => report.Settings.Items.ContainsKey(r.Id) || r.Cargo > 0).ThenBy(r => Name(r.Id)))
            {
                var target = report.Settings.Items.GetValueOrDefault(row.Id);
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,2,0,2) };
                var name = Name(row.Id) + (row.Craftable ? "" : " (unavailable)");
                var check = Choice(target != null, name);
                check.Content = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Width = 95 };
                check.Width = 118;
                var values = Enumerable.Range(0,4).Select(_ => Caption("")).ToArray();
                for(int i=0;i<4;i++) values[i].Width = new[]{46,52,42,42}[i];
                TextBox Number(int? number, string field)
                {
                    var input = new TextBox { Width = 55, Margin = new Thickness(0,0,8,0), Text = number?.ToString() ?? "",
                        VerticalContentAlignment = VerticalAlignment.Center };
                    System.Windows.Automation.AutomationProperties.SetName(input, name + " " + field);
                    input.TextChanged += (_,_) => check.IsChecked = true;
                    return input;
                }
                var min = Number(target?.Minimum, "minimum");
                var goal = Number(target?.Goal, "target");
                var priority = new ComboBox { Width = 90, ItemsSource = new[] { "Low","Normal","High" }, SelectedIndex = target?.Priority ?? 1 };
                System.Windows.Automation.AutomationProperties.SetName(priority, name + " priority");
                if(!row.Craftable)
                {
                    min.IsEnabled=goal.IsEnabled=priority.IsEnabled=false;
                    check.IsEnabled=target!=null;
                    check.Unchecked+=(_,_)=>check.IsEnabled=false;
                    check.ToolTip="Unavailable for automation. Saved quotas are held until the recipe is available again.";
                }
                line.Children.Add(check);
                foreach (var value in values) line.Children.Add(value);
                line.Children.Add(min);
                line.Children.Add(goal);
                line.Children.Add(priority);
                productionRows[row.Id] = new(name, line, check, values, min, goal, priority);
                orderList.Children.Add(line);
            }
            FilterProduction();
            LoadMachineFields();
        }
        UpdateMachineJobs(report.Machines);
        foreach (var row in report.Rows)
        {
            var fields = productionRows[row.Id].Values;
            fields[0].Text = row.Stock.ToString("0.##");
            fields[1].Text = row.Queued.ToString("0.##");
            fields[2].Text = row.Cargo.ToString("0.##");
            fields[3].Text = row.Needed.ToString("0.##");
            fields[3].Foreground = row.Needed > 0 ? Brushes.Khaki : Brushes.White;
        }
    }

    private void SendProduction(bool run, bool pause = false)
    {
        if (cargoView is not { } view || productionGrid.SelectedValue is not int id ||
            view.Production?.ContainsKey(id) != true || waitingOrder != null && !pause) return;
        Plan? settings = null;
        if (!pause)
        {
            var targets = new Dictionary<string,Target>();
            foreach (var (key,row) in productionRows.Where(p => p.Value.Include.IsChecked == true))
            {
                if (!int.TryParse(row.Minimum.Text, out int min) || !int.TryParse(row.Goal.Text, out int goal) ||
                    min < 1 || goal < min || goal > 1000000)
                { productionFeedback.Text = $"{row.Name} needs a minimum of at least 1 and a target from that minimum to 1,000,000."; return; }
                targets[key] = new(min,goal,row.Priority.SelectedIndex);
            }
            string[] Selected(Dictionary<string, CheckBox> checks) => checks.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToArray();
            settings = new(targets, Selected(machineChecks), Selected(containerChecks),MachineItems:assignments);
            if(!settings.Valid) { productionFeedback.Text="Check quota values and limits (512 grid items, 1,024 machine assignments)."; return; }
            if (run && (settings.Assemblers.Length == 0 || !settings.HasTargets))
            { productionFeedback.Text = "Select a machine and at least one grid, checked machine or cargo target."; return; }
        }
        var file = commandPath.Replace(".control-panel-command.json", ".production-command.json", StringComparison.Ordinal);
        if (file == commandPath) return;
        var request = new Request(view.World,view.ProcessId,view.Context,id,Guid.NewGuid(),settings,run);
        try
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(request));
            File.Move(file + ".tmp", file, true);
            waitingOrder = request.CommandId;
            orderSent = Environment.TickCount64;
            productionFeedback.Text = "Waiting for confirmation…";
            RefreshProduction();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { productionFeedback.Text = e.Message; }
    }
}
