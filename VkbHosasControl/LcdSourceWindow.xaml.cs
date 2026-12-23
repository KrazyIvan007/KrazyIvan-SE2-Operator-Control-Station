using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Lcd;

namespace VkbHosasControl;

internal partial class LcdSourceWindow : Window
{
    private LcdDevice[]? devices;
    private readonly List<LcdPick> shown = [];
    private readonly string function;
    private readonly HashSet<LcdPick> picks;
    private readonly bool sample;
    private readonly bool stock;
    private bool updating;
    private string SelectionMode => Mode.SelectedItem as string ?? "All";
    internal LcdScope? Selection { get; private set; }

    internal LcdSourceWindow(LcdLine line, LcdDevice[]? available, bool example, LcdDevice[]? points=null)
    {
        InitializeComponent();
        gps=points;
        function = line.Function;
        stock = function == "Stock target";
        sample = example;
        devices = available?.OrderBy(d => d.Block.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.Block.Cell, StringComparer.Ordinal).ToArray();
        var initial = line.Scope ?? LcdScope.Default(function);
        picks = new(initial.Picks ?? []);
        Heading.Text = LcdScope.Title(function) + "  ·  Choose blocks";
        Title = "OCS-LCDs · " + LcdScope.Title(function);
        CargoType.Visibility = LcdScope.Source(function) == "Cargo" ? Visibility.Visible : Visibility.Collapsed;
        Kind.ItemsSource = LcdScope.CargoKinds;
        Kind.SelectedValue = initial.Kind;
        if (stock) { Height = 680; MinHeight = 590; }
        if (function == "Cargo contents") Separate.Content = "List each block separately";
        Guide.Text = sample ? "Sample readings. Sit on your grid to pick actual blocks. You can prepare a name filter offline." :
            "Readings shown when opened. Live panels update while you’re seated.";
        Mode.ItemsSource = new[] { "All", "Pick blocks", "Name contains", "SE2 group" };
        bool startWithPicks = !sample && line.Scope == null && function is "Working blocks" or "Enabled blocks";
        Mode.SelectedItem = startWithPicks ? "Pick blocks" : initial.Mode;
        var groups = (devices ?? []).SelectMany(d => d.Groups).ToList();
        if (initial.Mode == "SE2 group") groups.Add(initial.Filter);
        Group.ItemsSource = groups.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase);
        if (initial.Mode == "SE2 group")
            Group.SelectedItem = Group.Items.Cast<string>().First(g => string.Equals(g, initial.Filter, StringComparison.OrdinalIgnoreCase));
        else Group.SelectedIndex = 0;
        if (initial.Mode == "Name contains") Filter.Text = initial.Filter;
        Metric.ItemsSource = LcdScope.Metrics(function);
        Metric.SelectedItem = initial.Metric;
        Separate.IsChecked = initial.Separate || startWithPicks;
        GroupOutput.ItemsSource = new[] { "Group summary", "Individual blocks", "Summary + blocks" };
        GroupOutput.SelectedIndex = initial.IncludeSummary ? 2 : initial.Separate ? 1 : 0;
        GroupOutput.SelectionChanged += (_,_) => PreviewReading();
        Stock.Visibility = stock ? Visibility.Visible : Visibility.Collapsed;
        if (stock)
        {
            Item.Text = initial.Item;
            Target.Text = (initial.Target > 0 ? initial.Target : 100).ToString();
            Items.SelectionChanged += (_,_) => { if (Items.SelectedItem is string name) Item.Text = name; };
            Item.TextChanged += (_,_) => PreviewReading();
            Target.TextChanged += (_,_) => PreviewReading();
        }
        Settings(initial.Options);
        Mode.SelectionChanged += (_,_) =>
        {
            if (updating) return;
            if (SelectionMode == "Pick blocks" && function is "Working blocks" or "Enabled blocks")
                Separate.IsChecked = true;
            updating = true;
            Filter.Clear();
            updating = false;
            RefreshRows();
        };
        PickShown.Click += (_,_) => { picks.UnionWith(shown); RefreshRows(); };
        Filter.TextChanged += (_,_) => RefreshRows();
        Group.SelectionChanged += (_,_) => RefreshRows();
        Kind.SelectionChanged += (_,_) => RefreshRows();
        Metric.SelectionChanged += (_,_) => PreviewReading();
        Separate.Click += (_,_) => PreviewReading();
        Clear.Click += (_,_) => { picks.Clear(); RefreshRows(); };
        Accept.Click += (_,_) => { if (Accept.IsEnabled) DialogResult = true; };
        RefreshRows();
    }

    // A new function may be selected before its first telemetry frame arrives.
    // Populate once and keep a stable list while the user is checking rows.
    internal void LoadFirstReading(LcdDevice[]? available)
    {
        if (sample || devices != null || available == null) return;
        devices = available.OrderBy(d => d.Block.Name,StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.Block.Cell,StringComparer.Ordinal).ToArray();
        var current = Group.SelectedItem as string;
        var groups = devices.SelectMany(d=>d.Groups).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (current != null && !groups.Contains(current)) groups.Add(current);
        updating = true;
        Group.ItemsSource = groups;
        Group.SelectedIndex = current == null ? (groups.Count > 0 ? 0 : -1) : groups.IndexOf(current);
        updating = false;
        RefreshRows();
    }

    private LcdScope Draft()
    {
        string filter = SelectionMode switch
        {
            "SE2 group" => Group.SelectedItem as string ?? "",
            "Name contains" => Filter.Text.Trim(),
            _ => ""
        };
        int.TryParse(Target.Text, out int goal);
        string metric = (string)Metric.SelectedItem;
        bool grouped = SelectionMode == "SE2 group" && LcdScope.GroupRows(function,metric);
        return new(SelectionMode, filter, SelectionMode == "Pick blocks" ? picks.ToArray() : null,
            grouped ? GroupOutput.SelectedIndex > 0 : Separate.IsChecked == true && metric != "By type" && !LcdScope.Extreme(metric) && !LcdScope.Exceptions(metric),
            metric, Item.Text.Trim(), goal, Kind.SelectedValue as string ?? "",Options(), grouped && GroupOutput.SelectedIndex == 2);
    }

    private void RefreshRows()
    {
        if (updating) return;
        updating = true;
        bool pick = SelectionMode == "Pick blocks", group = SelectionMode == "SE2 group";
        bool byName = SelectionMode == "Name contains";
        Filter.Visibility = group ? Visibility.Collapsed : Visibility.Visible;
        Group.Visibility = group ? Visibility.Visible : Visibility.Collapsed;
        FilterLabel.Text = group ? "Block group (includes subgroups)" : byName ? "Part of the block name" : "Search list";
        Clear.Visibility = PickShown.Visibility = pick && !sample ? Visibility.Visible : Visibility.Collapsed;
        shown.Clear();
        ListLabel.Text = pick ? "Check the blocks to display. Searching keeps previous picks." :
            group ? "Includes matching blocks in the named group." :
            byName ? "New blocks with matching names join automatically." : "All blocks included. Use Pick blocks to select individual rows.";
        Rows.Children.Clear();
        var scope = Draft();
        foreach (var device in devices ?? [])
        {
            if (!scope.MatchesKind(device)) continue;
            if (function=="Switch property" && device.Fields?.Any(f=>f.Toggle)!=true ||
                function=="Number property" && device.Fields?.Any(f=>f.Numeric)!=true) continue;
            if (group ? !scope.Matches(device) : !device.Block.Name.Contains(Filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var row = new DockPanel { Margin = new Thickness(6,5,7,5) };
            string reading = function is "Stock target" or "Cargo contents" or "Stock quotas" ? "Cargo" : function;
            var read = (function is "Switch property" or "Number property" or "Block to GPS" ? scope with { Mode="All", Picks=null } :
                LcdScope.Default(reading)).Resolve(reading,[device],gps).First();
            var rowValue = read.Value.StartsWith(device.Block.Name+"  ", StringComparison.Ordinal) ? read.Value[(device.Block.Name.Length+2)..] : read.Value;
            var value = new TextBlock { Text = rowValue, MaxWidth=185, TextWrapping=TextWrapping.Wrap, Foreground = (Brush)FindResource("Accent"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8,0,0,0) };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            if (read.Percent is double percent)
            {
                value.MinWidth = 48;
                value.TextAlignment = TextAlignment.Right;
                var track = new Border { Width = 84, Height = 5, CornerRadius = new CornerRadius(2.5),
                    Background = (Brush)FindResource("Line"), Margin = new Thickness(8,0,4,0),
                    Child = new Border { Width = 84 * Math.Clamp(percent,0,100) / 100, HorizontalAlignment = HorizontalAlignment.Left,
                        Background = (Brush)FindResource("Accent"), CornerRadius = new CornerRadius(2.5) } };
                DockPanel.SetDock(track, Dock.Right);
                row.Children.Add(track);
            }
            var label = new StackPanel();
            label.Children.Add(new TextBlock { Text = device.Block.Name, Foreground = (Brush)FindResource("Text"),
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var prefix = device.Kind == "" ? "" : LcdScope.CargoKinds.GetValueOrDefault(device.Kind,device.Kind) + "   ·   ";
            label.Children.Add(new TextBlock { Text = prefix + device.Block.Cell + (device.Groups.Length > 0 ? "   ·   " + string.Join(", ",device.Groups) : ""),
                Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
            if (pick && !sample)
            {
                shown.Add(device.Block);
                var check = new CheckBox { Content = label, IsChecked = picks.Contains(device.Block) };
                System.Windows.Automation.AutomationProperties.SetName(check, device.Block.Name+" "+device.Block.Cell);
                check.Click += (_,_) =>
                {
                    if (check.IsChecked == true) picks.Add(device.Block);
                    else picks.Remove(device.Block);
                    PreviewReading();
                };
                row.Children.Add(check);
            }
            else row.Children.Add(label);
            Rows.Children.Add(row);
        }
        if (Rows.Children.Count == 0)
            Rows.Children.Add(new TextBlock { Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap,
                Text = devices == null ? "Waiting for grid readings…" : "No matching blocks." });
        updating = false;
        PreviewReading();
    }

    private void PreviewReading()
    {
        var scope = Draft();
        bool grouped = scope.Mode == "SE2 group";
        bool canSummarize = LcdScope.GroupRows(function,scope.Metric);
        GroupOptions.Visibility = grouped && canSummarize ? Visibility.Visible : Visibility.Collapsed;
        Separate.Visibility = !grouped && canSummarize
            ? Visibility.Visible : Visibility.Collapsed;
        int matches = devices?.Count(scope.Matches) ?? 0;
        if (stock)
        {
            var available = (devices ?? []).Where(scope.Matches).SelectMany(d => d.Items ?? []).Select(i => i.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (!Items.Items.Cast<string>().SequenceEqual(available)) Items.ItemsSource = available;
        }
        Clear.IsEnabled = picks.Count > 0;
        int total = picks.Union(shown).Count();
        PickShown.IsEnabled = total > picks.Count && total <= LcdScope.MaxPicks;
        PickShown.ToolTip = total > LcdScope.MaxPicks
            ? "Narrow the search first. A selection supports up to 64 blocks."
            : "Add visible blocks and keep previous picks.";
        Count.Text = scope.Mode == "Pick blocks" && !sample
            ? $"{picks.Count} selected  ·  {shown.Count} shown"
            : $"{matches} {(matches == 1 ? "block" : "blocks")}" + (sample ? "  ·  Sample" : "");
        Hint.Text = optionsHint!="" ? optionsHint : stock ? "Uses item amounts in cargo inventories. Each separate row gets its own target. Bars and alerts track percent stocked." :
            function == "Item capacity" ? "Estimated from mass per unit. Slot limits can reduce capacity. Use single-item holds. Empty or mixed inventories have no estimate." :
            function == "Mechanisms" ? "Piston travel and hinge or rotor angle. Choose Details to include lock, motion and attachment state." :
            function == "Cargo contents" ? "Lists item quantities in the chosen inventories. Bars and alerts use the cargo mass percentage." :
            scope.Metric == "Room left" ? "Shows unused capacity. Bars and alerts track the percentage still free." :
            LcdScope.PositiveState(function) is string state ? $"Bars and alerts track the percentage {state.ToLowerInvariant()}." +
                (LcdScope.Exceptions(scope.Metric) ? " Lists only exceptions." : " Use individual rows to identify each block.") :
            function == "Free cargo" ? "Bars and alerts track free mass as a percentage of total capacity." :
            scope.Metric == "Time to full or empty" ? "Estimate at the current net rate. Unsupported units show Time N/A." :
            scope.Metric == "Net flow" ? "Positive means filling, negative means draining. Bars and alerts track stored percent." :
            scope.Mode == "Pick blocks" ? "Picks match the exact name and grid position. For reusable setups, use a name filter or an SE2 group." :
            scope.Separate ? "Bars and alert thresholds apply to each block separately." :
            LcdScope.Extreme(scope.Metric) ? "Shows the block name and percentage. The reading follows whichever block needs attention." :
            "Combined percentages use total contents and total capacity.";
        if (grouped && canSummarize && function == "Battery" && scope.Metric == "Percent")
            Hint.Text = "Average charge counts each battery equally. Summary + blocks also lists every battery by name.";
        if (grouped && !canSummarize) Hint.Text = "This reading has a fixed list or identifies specific blocks. The group name is included.";
        string? issue = scope.Mode switch
        {
            "Pick blocks" when sample => "Sit on your grid to pick blocks.",
            "Pick blocks" when devices == null => "Waiting for grid readings…",
            "Pick blocks" when picks.Count == 0 => "Pick at least one block.",
            "Pick blocks" when picks.Count > LcdScope.MaxPicks => $"Pick up to {LcdScope.MaxPicks} blocks, or use a group.",
            "Pick blocks" when devices?.Any(d => picks.Contains(d.Block) && !scope.MatchesKind(d)) == true
                => "Some picks are outside this storage type. Choose All cargo or Clear Selection.",
            "Pick blocks" when matches != picks.Count || devices!.Where(scope.Matches).Select(d => d.Block).Distinct().Count() != picks.Count
                => "Missing or ambiguous blocks. Click Clear Selection and pick them again.",
            "Name contains" when scope.Filter.Length == 0 => "Enter part of a block name.",
            "SE2 group" when scope.Filter.Length == 0 => "No SE2 groups found for these blocks.",
            _ when stock && (scope.Item.Length == 0 || scope.Target is <= 0 or > 1000000000)
                => "Choose or type an item and enter a target of 1 to 1,000,000,000.",
            _ when !scope.Valid(function) && function=="Stock quotas" => "Enter up to 24 distinct targets, one per line, e.g. Ice = 500.",
            _ when !scope.Valid(function) => "Check the report fields and block selection.",
            _ => null
        };
        // The original Drills summary only counted collection. Keep the richer running
        // status when the user explicitly chooses it, including for all drills.
        Selection = scope == LcdScope.Default(function) && function is not ("Stock quotas" or "Drills" or "Generation" or "Power used") ? null : scope;
        Accept.IsEnabled = issue == null;
        Result.Foreground = issue == null ? (Brush)FindResource("Accent") : Brushes.Gold;
        Result.Text = issue ?? string.Join("   ·   ", scope.Resolve(function,devices,gps).Take(3).Select(r =>
            r.Details is { Length: > 0 } details ? r.Value + "  " + string.Join(", ",details.Take(3)) + (details.Length > 3 ? " …" : "") : r.Value))
            + (scope.Separate && matches > 3 ? $"   + {matches-3} more" : "");
    }
}
