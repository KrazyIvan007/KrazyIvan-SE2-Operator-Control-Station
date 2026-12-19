using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void ControlPanelClick(object sender, RoutedEventArgs e) => mfd?.OpenControlPanel(this);
}

internal sealed partial class MfdCoordinator
{
    private GridControlPanelWindow? controlPanel;
    internal GridManagementView GridView { get; private set; } = new();

    internal void RestoreGridView(GridManagementView? view)
    {
        GridView = view ?? new();
        controlPanel?.RestoreView(GridView);
    }

    internal void OpenControlPanel(Window owner)
    {
        if (controlPanel is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var window = new GridControlPanelWindow(telemetryPath + ".control-panel-command.json", GridView, () => Changed?.Invoke())
        {
            Owner = owner
        };
        controlPanel = window;
        window.RemoteDemandChanged += WriteMotionOptions;
        window.Closed += (_, _) =>
        {
            window.RemoteDemandChanged -= WriteMotionOptions;
            controlPanel = null;
            WriteMotionOptions();
        };
        if (owner is MainWindow main) main.TrackWorkspaceWindow(MainWindow.GridPlacement, window);
        window.Show();
        var (frame, status) = ReadTelemetry();
        window.Refresh(frame, status, connectedTelemetryProcess);
    }
}

internal sealed class GridManagementView
{
    public string Search { get; set; } = "";
    public string[] Filters { get; set; } = [];
    public Dictionary<string, GridControlView> ControlViews { get; set; } = new(StringComparer.Ordinal);
    public int Tab { get; set; }
    public Dictionary<string, HashSet<string>> Expanded { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, HashSet<string>> Hidden { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, bool>> SearchExpansion { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, CargoManagementView> Cargo { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class GridControlView
{
    public string Search { get; set; } = "";
    public string[] Filters { get; set; } = [];
}

internal sealed class CargoManagementView
{
    public int? Grid { get; set; }
    public string? Container { get; set; }
    public HashSet<string> ExpandedCategories { get; set; } = new(StringComparer.Ordinal);
}

internal sealed partial class GridControlPanelWindow : Window
{
    private sealed record Equipment(string Id, string Name, string Type, string? IconPath,
        bool? Enabled = null, string? Mode = null, int? X = null, int? Z = null, BlockSetting[]? Settings = null, ToolbarSlot[]? Toolbars = null);
    private sealed record BlockSetting(string Id, string Label, string Value, string[]? Choices,
        double? Minimum, double? Maximum, int? TextLimit, Dictionary<string, string>? ChoiceLabels = null,
        int? SurfaceWidth = null, int? SurfaceHeight = null, bool SupportsLocalImages = false);
    private sealed record ToolbarSlot(int Toolbar, int Page, int Slot, string Label);
    private sealed record ToolbarAction(string Id, string Label, string Capability);
    private sealed record ToolbarTarget(string Id, string Label, bool IsGroup, Equipment[] Items);
    private sealed record EquipmentGroup(string Id, string Name, string[] ItemIds, string? ParentId);
    private sealed record Footprint(int MinX, int MinZ, int MaxX, int MaxZ);
    private sealed record Report(string GridId, string SeatId, Equipment[] Items, EquipmentGroup[] Groups,
        string? LastCommandId, string? LastCommandError, Footprint[]? Footprint = null, ToolbarAction[]? ToolbarActions = null,
        string? RemoteToken = null);

    private static readonly Brush Shell = (Brush)Application.Current.FindResource("Shell");
    private static readonly Brush Panel = (Brush)Application.Current.FindResource("Panel");
    private static readonly Brush Line = (Brush)Application.Current.FindResource("Line");
    private static readonly Brush Text = (Brush)Application.Current.FindResource("Text");
    private static readonly Brush Muted = (Brush)Application.Current.FindResource("Muted");

    private readonly string commandPath;
    private GridManagementView view;
    private GridControlView controlView = new();
    private string? controlViewGrid;
    private readonly Action viewChanged;
    private bool restoringView;
    private readonly Dictionary<string, ImageSource?> icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListBox groups = new() { SelectionMode = SelectionMode.Extended };
    private readonly Dictionary<string, CheckBox> filters = new();
    private readonly StackPanel controls = new();
    private bool updatingFilters;
    private static readonly (string Label, string[] Terms)[] Categories =
    [
        ("Power", ["battery", "reactor", "solar", "wind turbine", "generator", "capacitor", "hydrogen engine"]),
        ("Thrusters", ["thruster"]), ("Wheels", ["wheel", "suspension"]), ("Doors", ["door", "hangar gate"]),
        ("Lights", ["light", "lamp", "spotlight", "neon"]), ("Weapons", ["weapon", "turret", "launcher", "gatling", "cannon"]),
        ("Landing gear", ["landing gear", "magnetic plate"]), ("Conveyors", ["conveyor", "sorter", "connector"]),
        ("Production", ["refinery", "assembler", "fabricator", "gearforge"]), ("Storage", ["cargo", "tank"]),
        ("Flight controls", ["cockpit", "seat", "gyro", "remote control"]), ("Other", [])
    ];

    private readonly TextBox search = new() { MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox equipment = new() { SelectionMode = SelectionMode.Extended };
    private readonly TextBlock gridLabel = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly TextBlock status = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Button renameGroup;
    private readonly Button ungroup;
    private readonly Button renameItem;
    private readonly Button bulkRename;
    private readonly Button createGroup;
    private readonly Button addItems;
    private readonly Button removeItems;
    private Report? report;
    private bool live;
    private bool rebuilding;
    private string? treeKey;
    private bool showingEquipment;
    private (string Id, long Since, string Grid, string Seat)? pending;
    private string? feedback;
    private string connection = "Waiting for Space Engineers 2";
    private string? gridManagementUnavailable;

    internal GridControlPanelWindow(string commandPath, GridManagementView view, Action viewChanged)
    {
        this.commandPath = commandPath;
        this.view = view;
        this.viewChanged = viewChanged;
        Title = "SE2OCS Grid Management";
        Width = 1360;
        Height = 780;
        MinWidth = 640;
        MinHeight = 360;
        Background = Shell;
        Foreground = Text;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel { Margin = new Thickness(16) };
        var tabs = managementTabs = BuildGridManagementTabs(layout);
        lcdImages.Loaded += (_, _) => BindLcdLibrary();
        lcdImages.PrepareRequested += PrepareLibraryImage;
        lcdLogic.Connect(remoteBase + ".cockpit-command.json");
        lcdLogic.Loaded += (_, _) => RefreshLcdLogic();
        lcdVideos.Loaded += (_, _) => RefreshLcdVideos();
        var gridWorkspace = new DockPanel();
        DockPanel.SetDock(gridLabel, Dock.Top);
        gridLabel.Margin = new Thickness(18, 12, 18, 6);
        gridWorkspace.Children.Add(gridLabel);
        gridWorkspace.Children.Add(tabs);
        Content = gridWorkspace;

        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        heading.Children.Add(BuildRemoteSelector());
        var searchRow = new DockPanel { Margin = new Thickness(0, 8, 0, 6) };
        var clearSearch = ActionButton("Clear Search", () =>
        {
            search.Clear();
            search.Focus();
        });
        clearSearch.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(clearSearch, Dock.Left);
        searchRow.Children.Add(clearSearch);
        var searchLabel = new Label { Content = "_Search", Target = search, Foreground = Text,
            Padding = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(searchLabel, Dock.Left);
        searchRow.Children.Add(searchLabel);
        search.ToolTip = "Search by group name, component name, or component type.";
        searchRow.Children.Add(search);
        heading.Children.Add(searchRow);
        var filterRow = BuildControlSidebar();
        tabs.Tag = filterRow;
        foreach (string label in new[] { "All", "Groups" }.Concat(Categories.Select(category => category.Label)))
        {
            var filter = new CheckBox
            {
                Content = label, Foreground = Text, IsChecked = label == "All",
                Margin = new Thickness(4, 0, 0, 8)
            };
            filters.Add(label, filter);
            filter.Checked += (_, _) => ChangeFilter(label);
            filter.Unchecked += (_, _) => ChangeFilter(label);
            filterRow.Children.Add(filter);
        }
        var reset = ActionButton("Reset View to Default", ResetView);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 0, 0, 8);
        filterRow.Children.Add(reset);
        heading.Children.Add(status);
        layout.Children.Add(heading);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        layout.Children.Add(columns);

        renameGroup = ActionButton("Rename group", RenameSelectedGroup);
        ungroup = ActionButton("Ungroup", UngroupSelected);
        renameItem = ActionButton("Rename component", RenameSelectedItem);
        bulkRename = ActionButton("Bulk rename", BulkRenameSelected);
        createGroup = ActionButton("Create group", CreateGroup);
        addItems = ActionButton("Move to selected group", () => ChangeMembership("AddItems"));
        removeItems = ActionButton("Remove from selected group", () => ChangeMembership("RemoveItems"));

        columns.Children.Add(Section("Groups", groups, renameGroup, ungroup));
        var equipmentSection = Section("Grid equipment", equipment, renameItem, bulkRename, createGroup, addItems, removeItems);
        Grid.SetColumn(equipmentSection, 2);
        columns.Children.Add(equipmentSection);
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        var inspector = new StackPanel { Margin = new Thickness(10) };
        inspector.Children.Add(controls);
        AddShipMap(inspector);
        var inspectorScroll = new ScrollViewer { Content = inspector, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(inspectorScroll, 4);
        columns.Children.Add(inspectorScroll);

        search.TextChanged += (_, _) =>
        {
            if (restoringView) return;
            controlView.Search = search.Text;
            if (report is { } current) view.SearchExpansion.Remove(current.SeatId);
            RememberControlView();
            Rebuild(preserveSelection: true);
            SynchronizeActions();
            viewChanged();
        };
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            // Reuse the same inspector and equipment controls for an authorized remote report.
            var localTab = (TabItem)tabs.Items[0];
            var remoteTab = (TabItem)tabs.Items[RemoteTabIndex];
            (OnRemotePage ? localTab : remoteTab).Content = null;
            (OnRemotePage ? remoteTab : localTab).Content = layout;
            remoteHeader.Visibility = OnRemotePage ? Visibility.Visible : Visibility.Collapsed;
            filterRow.Visibility = tabs.SelectedIndex == 0 || OnRemotePage ? Visibility.Visible : Visibility.Collapsed;
            UpdateRemoteDemand();
            RefreshPanel(OnRemotePage ? null : latestLocalFrame);
            if (restoringView) return;
            view.Tab = tabs.SelectedIndex;
            viewChanged();
        };
        RestoreView(view);
        IsVisibleChanged += (_, _) => UpdateRemoteDemand();
        StateChanged += (_, _) => UpdateRemoteDemand();
        Closed += (_, _) => StopRemoteReader();
        groups.SelectionChanged += (_, _) => SynchronizeActions();
        equipment.SelectionChanged += (_, _) => SynchronizeActions();
        gridLabel.Text = "Control Panel";
        status.Text = connection;
        SynchronizeActions();
    }

    private static Border Section(string title, Control list, params Button[] actions)
    {
        var body = new DockPanel { Margin = new Thickness(10) };
        var label = new TextBlock { Text = title, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(label, Dock.Top);
        body.Children.Add(label);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        foreach (var button in actions) buttons.Children.Add(button);
        body.Children.Add(buttons);
        System.Windows.Automation.AutomationProperties.SetName(list, title);
        list.Background = Shell;
        list.Foreground = Text;
        list.BorderBrush = Line;
        body.Children.Add(list);
        return new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), Child = body };
    }

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 5, 5) };
        button.Click += (_, _) => action();
        return button;
    }

    private static Button SettingButton(string label, bool current, bool ready, Action apply)
    {
        var button = ActionButton(label, apply);
        button.IsEnabled = ready && !current;
        if (current)
        {
            System.Windows.Controls.Primitives.Selector.SetIsSelected(button, true);
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, "Current setting");
        }
        return button;
    }

    internal void Refresh(JsonElement? frame, string connectionStatus, int? process = null)
    {
        connection = connectionStatus;
        live = connectionStatus == "Connected";
        gridManagementUnavailable = live && frame is { } statusFrame &&
            statusFrame.TryGetProperty("GridManagementUnavailable", out var reason) && reason.ValueKind == JsonValueKind.String
            ? reason.GetString()
            : null;
        RefreshCargoManager(live ? frame : null);
        powerPane.Refresh(live ? frame : null);
        UpdateRemoteContext(live ? frame : null, process);
        latestLocalFrame = live ? frame : null;
        if (lcdLogic.IsVisible) RefreshLcdLogic();
        if (lcdVideos.IsVisible) RefreshLcdVideos();
        if (OnRemotePage) { UpdateRemoteHint(); return; }
        RefreshPanel(latestLocalFrame);
    }

    private void RefreshPanel(JsonElement? frame, Report? remote = null)
    {
        Report? current = null;
        string? signature = null;
        if (OnRemotePage)
        {
            current = remote;
            if (current != null)
                signature = current.GridId + "|" + current.SeatId + "|" + current.RemoteToken + "|" +
                    JsonSerializer.Serialize(current.Items.Select(item => new { item.Id, item.Name, item.Type, item.IconPath })) +
                    JsonSerializer.Serialize(current.Groups);
        }
        else if (frame is { } snapshot && snapshot.TryGetProperty("ControlPanel", out var panel) &&
            panel.ValueKind == JsonValueKind.Object && !HasRemoteToken(panel) &&
            MfdDisplayWindow.String(panel, "GridId") == MfdDisplayWindow.String(snapshot, "GridId"))
        {
            try
            {
                current = panel.Deserialize<Report>();
                if (current is { GridId.Length: > 0, SeatId.Length: > 0, Items: not null, Groups: not null })
                {
                    signature = current.GridId + "|" + current.SeatId + "|" +
                        JsonSerializer.Serialize(current.Items.Select(item => new { item.Id, item.Name, item.Type, item.IconPath })) +
                        panel.GetProperty("Groups").GetRawText();
                }
                else current = null;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException) { current = null; }
        }

        bool sameSeat = current != null && report != null &&
            current.GridId == report.GridId && current.SeatId == report.SeatId;
        if (current != null && report != null && !sameSeat) feedback = null;
        report = current;
        if (current != null && current.GridId != controlViewGrid)
        {
            SelectControlView(current.GridId);
            RestoreControlView();
            viewChanged();
        }
        gridLabel.Text = OnRemotePage ? (remoteGrid == null ? "Access Remote Grid" : "Remote Control Panel  ·  " + remoteGrid.Name) :
            live && frame is { } data
            ? GridHeading(data) + (gridManagementUnavailable is null ? "" : " · " + gridManagementUnavailable)
            : "Grid Management · " + connection;

        if (pending is { } request)
        {
            if (current?.LastCommandId == request.Id && current.GridId == request.Grid && current.SeatId == request.Seat)
            {
                pending = null;
                feedback = string.IsNullOrWhiteSpace(current.LastCommandError)
                    ? "Control Panel updated in SE2." : current.LastCommandError;
            }
            else if (Environment.TickCount64 - request.Since >= 15000)
            {
                pending = null;
                feedback = "SE2 did not confirm the change. Check the in-game Control Panel before retrying.";
            }
        }

        if (treeKey != signature || showingEquipment != (current != null))
        {
            treeKey = signature;
            showingEquipment = current != null;
            Rebuild(sameSeat);
        }
        SynchronizeActions();
        if (lcdImages.IsVisible) UpdateLcdScreens();
    }

    private static string GridHeading(JsonElement data)
    {
        string grid = MfdDisplayWindow.String(data, "Ship");
        string seat = MfdDisplayWindow.String(data, "Seat");
        if (string.IsNullOrWhiteSpace(grid)) grid = "No current grid";
        return string.IsNullOrWhiteSpace(seat) ? grid : grid + " · " + seat;
    }

    private void ChangeFilter(string label)
    {
        if (updatingFilters || restoringView) return;
        updatingFilters = true;
        try
        {
            if (filters[label].IsChecked == true)
            {
                if (label == "All")
                    foreach (var (name, box) in filters)
                        if (name != "All") box.IsChecked = false;
                if (label != "All") filters["All"].IsChecked = false;
            }
            if (!filters.Values.Any(box => box.IsChecked == true))
                filters["All"].IsChecked = true;
        }
        finally { updatingFilters = false; }
        Rebuild(preserveSelection: true);
        SynchronizeActions();
        controlView.Filters = filters.Where(pair => pair.Key != "All" && pair.Value.IsChecked == true)
            .Select(pair => pair.Key).ToArray();
        RememberControlView();
        viewChanged();
    }

    internal void RestoreView(GridManagementView settings)
    {
        FitShipMap();
        view = settings;
        view.ControlViews ??= new(StringComparer.Ordinal);
        view.Expanded ??= new(StringComparer.Ordinal);
        view.Hidden ??= new(StringComparer.Ordinal);
        view.SearchExpansion ??= new(StringComparer.Ordinal);
        view.Cargo ??= new(StringComparer.Ordinal);
        SelectControlView(report?.GridId);
        RestoreControlView();
        restoringView = true;
        try
        {
            managementTabs.SelectedIndex = view.Tab >= 0 && view.Tab < managementTabs.Items.Count &&
                ((TabItem)managementTabs.Items[view.Tab]).IsEnabled ? view.Tab : 0;
            if (lcdImages.IsVisible) BindLcdLibrary();
            RestoreCargoView();
        }
        finally { restoringView = false; }
    }

    private void RestoreControlView()
    {
        restoringView = true;
        try
        {
            search.Text = controlView.Search ?? "";
            var selected = (controlView.Filters ?? []).Where(label => label != "All" && filters.ContainsKey(label)).ToHashSet();
            foreach (var (label, filter) in filters)
                filter.IsChecked = label == "All" ? selected.Count == 0 : selected.Contains(label);
        }
        finally { restoringView = false; }
        Rebuild(preserveSelection: false);
        SynchronizeActions();
    }

    private void SelectControlView(string? grid)
    {
        if (grid != controlViewGrid) FitShipMap();
        controlViewGrid = grid;
        if (grid != null && view.ControlViews.TryGetValue(grid, out var saved) && saved != null)
        {
            controlView = saved;
            return;
        }
        controlView = view.ControlViews.Count == 0
            ? new GridControlView { Search = view.Search, Filters = view.Filters }
            : new();
        if (grid != null) RememberControlView();
    }

    private void RememberControlView()
    {
        if (controlViewGrid is { } grid) view.ControlViews[grid] = controlView;
        else
        {
            view.Search = controlView.Search;
            view.Filters = controlView.Filters;
        }
    }

    private void ResetView()
    {
        FitShipMap();
        controlView.Search = "";
        controlView.Filters = [];
        if (report is { } current)
        {
            view.SearchExpansion.Remove(current.SeatId);
            view.Expanded.Remove(current.SeatId);
            view.Hidden.Remove(current.SeatId);
        }
        RememberControlView();
        RestoreControlView();
        viewChanged();
    }

    private bool FilterEnabled(string label) => filters[label].IsChecked == true;

    private static string Category(Equipment item) =>
        Categories.First(category => category.Terms.Length == 0 ||
            category.Terms.Any(term => item.Type.Contains(term, StringComparison.OrdinalIgnoreCase))).Label;

    private void Rebuild(bool preserveSelection)
    {
        var selectedGroupIds = preserveSelection ? SelectedGroups.Select(group => group.Id).ToHashSet() : [];
        var selectedMemberIds = preserveSelection ? SelectedMembers.Select(item => item.Id).ToHashSet() : [];
        var selectedIds = preserveSelection ? equipment.SelectedItems.Cast<ListBoxItem>().Select(row => ((Equipment)row.Tag).Id).ToHashSet() : [];
        rebuilding = true;
        try
        {
            groups.Items.Clear();
            equipment.Items.Clear();
            if (report is not { } current) return;
            var key = current.SeatId;
            if (!view.Expanded.TryGetValue(key, out var expanded) || expanded == null)
                view.Expanded[key] = expanded = new HashSet<string>(StringComparer.Ordinal);
            if (!view.Hidden.TryGetValue(key, out var hidden) || hidden == null)
                view.Hidden[key] = hidden = new HashSet<string>(StringComparer.Ordinal);
            var byId = current.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var groupIds = current.Groups.Select(group => group.Id).ToHashSet(StringComparer.Ordinal);
            var sortedGroups = current.Groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var byParent = sortedGroups.ToLookup(group => group.ParentId ?? "");
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string query = search.Text.Trim();
            bool filtering = query.Length > 0;
            if (!view.SearchExpansion.TryGetValue(key, out var searchExpansion) || searchExpansion == null)
                searchExpansion = new(StringComparer.Ordinal);
            bool Matches(string? value) => value?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;
            bool MatchesEquipment(Equipment item) => Matches(item.Name) || Matches(item.Type);
            var matchingGroupMembers = new HashSet<string>(StringComparer.Ordinal);
            bool all = FilterEnabled("All");
            bool groupFilter = FilterEnabled("Groups");

            IEnumerable<string> Members(EquipmentGroup group, HashSet<string> seen)
            {
                if (!seen.Add(group.Id)) yield break;
                foreach (string id in group.ItemIds) yield return id;
                foreach (var child in byParent[group.Id])
                    foreach (string id in Members(child, seen)) yield return id;
            }

            void PopulateEquipment(HashSet<string> selected)
            {
                var excluded = sortedGroups.Where(group => hidden.Contains(group.Id))
                    .SelectMany(group => Members(group, [])).ToHashSet(StringComparer.Ordinal);
                equipment.Items.Clear();
                foreach (var item in current.Items.Where(item => !excluded.Contains(item.Id) &&
                             (all || FilterEnabled(Category(item))) &&
                             (!filtering || MatchesEquipment(item) || matchingGroupMembers.Contains(item.Id)))
                             .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var entry = new ListBoxItem { Content = EquipmentRow(item, showType: true), Tag = item, Foreground = Text };
                    entry.PreviewMouseLeftButtonDown += (_, args) =>
                    {
                        if (Keyboard.Modifiers != ModifierKeys.None || !entry.IsSelected) return;
                        entry.IsSelected = false;
                        args.Handled = true;
                    };
                    equipment.Items.Add(entry);
                    entry.IsSelected = selected.Contains(item.Id);
                }
            }

            bool MatchesCategory(EquipmentGroup group)
            {
                if (all || groupFilter) return true;
                var counts = Members(group, []).Distinct().Where(byId.ContainsKey)
                    .GroupBy(id => Category(byId[id])).Select(set => (set.Key, Count: set.Count())).ToArray();
                int highest = counts.Select(set => set.Count).DefaultIfEmpty(0).Max();
                return counts.Any(set => set.Count == highest && FilterEnabled(set.Key));
            }

            var nodes = new List<TreeViewItem>();
            TreeViewItem? BuildGroup(EquipmentGroup group, bool matchingAncestor = false)
            {
                visited.Add(group.Id);
                bool categoryMatches = MatchesCategory(group);
                bool showMembers = categoryMatches && (!filtering || matchingAncestor || Matches(group.Name));
                var node = new TreeViewItem { Header = group.Name, Tag = group, Foreground = Text };
                foreach (var child in byParent[group.Id])
                    if (!visited.Contains(child.Id) && BuildGroup(child, showMembers) is { } descendant)
                        node.Items.Add(descendant);
                foreach (var item in group.ItemIds.Where(byId.ContainsKey).Select(id => byId[id])
                             .Where(item => categoryMatches && (showMembers || MatchesEquipment(item)))
                             .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    node.Items.Add(new TreeViewItem { Header = item, Tag = item, Foreground = Text });
                    if (filtering && showMembers) matchingGroupMembers.Add(item.Id);
                }

                if (!showMembers && node.Items.Count == 0) return null;
                node.IsExpanded = filtering ? searchExpansion.GetValueOrDefault(group.Id, node.Items.Count > 0) : expanded.Contains(group.Id);

                return node;
            }

            foreach (var group in sortedGroups.Where(group => group.ParentId == null || !groupIds.Contains(group.ParentId)))
                if (!visited.Contains(group.Id) && BuildGroup(group) is { } root) nodes.Add(root);
            foreach (var group in sortedGroups)
                if (!visited.Contains(group.Id) && BuildGroup(group) is { } root) nodes.Add(root);

            void AddRows(IEnumerable<TreeViewItem> branch, int level)
            {
                foreach (var node in branch)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(level * 16, 0, 0, 0) };
                    var entry = new ListBoxItem { Content = row, Tag = node.Tag, Foreground = Text };
                    bool selected = false;
                    if (node.Tag is EquipmentGroup group)
                    {
                        string toggleLabel = (node.IsExpanded ? "Collapse " : "Expand ") + group.Name;
                        var arrow = new System.Windows.Shapes.Path
                        {
                            Data = Geometry.Parse(node.IsExpanded ? "M 1,3.5 L 6,8.5 L 11,3.5" : "M 3.5,1 L 8.5,6 L 3.5,11"),
                            Stroke = node.HasItems ? MfdDisplayWindow.Accent : Muted,
                            StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
                            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                            IsHitTestVisible = false
                        };
                        var arrowSlot = new Canvas { Width = 12, Height = 12, IsHitTestVisible = false };
                        arrowSlot.Children.Add(arrow);
                        var toggle = new Button
                        {
                            Content = arrowSlot, Width = 24, IsEnabled = node.HasItems, Focusable = false,
                            Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 0), ToolTip = toggleLabel
                        };
                        System.Windows.Automation.AutomationProperties.SetName(toggle, toggleLabel);
                        toggle.Click += (_, _) =>
                        {
                            if (node.IsExpanded) expanded.Remove(group.Id);
                            else expanded.Add(group.Id);
                            if (filtering)
                            {
                                searchExpansion[group.Id] = !node.IsExpanded;
                                view.SearchExpansion[key] = searchExpansion;
                            }
                            Rebuild(preserveSelection: true);
                            SynchronizeActions();
                            viewChanged();
                        };
                        var groupDetails = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        groupDetails.Children.Add(new TextBlock { Text = group.Name, Foreground = Text });
                        var hide = new CheckBox
                        {
                            Content = "Hide Components from Equip List", Foreground = Text, FontSize = 11,
                            IsChecked = hidden.Contains(group.Id), Margin = new Thickness(0, 3, 0, 2)
                        };
                        System.Windows.Automation.AutomationProperties.SetName(hide, $"Hide Components from Equip List for {group.Name}");
                        void UpdateHiddenMembers()
                        {
                            if (hide.IsChecked == true) hidden.Add(group.Id);
                            else hidden.Remove(group.Id);
                            var selection = equipment.SelectedItems.Cast<ListBoxItem>()
                                .Select(item => ((Equipment)item.Tag).Id).ToHashSet();
                            rebuilding = true;
                            try { PopulateEquipment(selection); }
                            finally { rebuilding = false; }
                            SynchronizeActions();
                            viewChanged();
                        }
                        hide.Checked += (_, _) => UpdateHiddenMembers();
                        hide.Unchecked += (_, _) => UpdateHiddenMembers();
                        row.Children.Add(toggle);
                        groupDetails.Children.Add(hide);
                        row.Children.Add(groupDetails);
                        entry.PreviewMouseLeftButtonDown += (_, args) =>
                        {
                            if (Keyboard.Modifiers != ModifierKeys.None || !entry.IsSelected ||
                                toggle.IsMouseOver || hide.IsMouseOver) return;
                            entry.IsSelected = false;
                            args.Handled = true;
                        };
                        selected = selectedGroupIds.Contains(group.Id);
                    }
                    else if (node.Tag is Equipment item)
                    {
                        row.Children.Add(EquipmentRow(item, showType: false));
                        selected = selectedMemberIds.Contains(item.Id);
                    }
                    groups.Items.Add(entry);
                    entry.IsSelected = selected;
                    if (node.IsExpanded) AddRows(node.Items.Cast<TreeViewItem>(), level + 1);
                }
            }
            AddRows(nodes, 0);
            PopulateEquipment(selectedIds);
        }
        finally { rebuilding = false; }
    }

    private StackPanel EquipmentRow(Equipment item, bool showType)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (LoadIcon(item.IconPath) is { } icon)
            row.Children.Add(new Image { Source = icon, Width = 21, Height = 21, Margin = new Thickness(0, 0, 7, 0) });
        row.Children.Add(new TextBlock { Text = item.Name, VerticalAlignment = VerticalAlignment.Center });
        if (showType && !string.IsNullOrWhiteSpace(item.Type))
            row.Children.Add(new TextBlock { Text = item.Type, Foreground = Muted, Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private ImageSource? LoadIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        if (icons.TryGetValue(path, out var cached)) return cached;
        try
        {
            using var stream = File.OpenRead(path);
            var icon = new BitmapImage();
            icon.BeginInit();
            icon.CacheOption = BitmapCacheOption.OnLoad;
            icon.DecodePixelWidth = 32;
            icon.StreamSource = stream;
            icon.EndInit();
            icon.Freeze();
            icons[path] = icon;
            return icon;
        }
        catch (Exception ex) when (ex is IOException or FileFormatException or ArgumentException or UnauthorizedAccessException or
            NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            icons[path] = null;
            return null;
        }
    }

    private EquipmentGroup[] SelectedGroups => groups.SelectedItems.Cast<ListBoxItem>()
        .Select(row => row.Tag).OfType<EquipmentGroup>().ToArray();
    private EquipmentGroup? SelectedGroup => SelectedGroups is [var group] ? group : null;
    private Equipment[] SelectedMembers => groups.SelectedItems.Cast<ListBoxItem>()
        .Select(row => row.Tag).OfType<Equipment>().ToArray();
    private Equipment[] SelectedEquipment => equipment.SelectedItems.Cast<ListBoxItem>()
        .Select(row => (Equipment)row.Tag).Concat(SelectedMembers).DistinctBy(item => item.Id).ToArray();

    private void SynchronizeActions()
    {
        if (rebuilding) return;
        bool ready = live && report != null && pending == null;
        remotePicker.IsEnabled = RemoteFresh && remoteChoices.Length > 0 && pending == null;
        refreshLcdManagement?.Invoke();
        var selected = SelectedEquipment;
        var group = SelectedGroup;
        renameGroup.IsEnabled = ready && group != null;
        ungroup.IsEnabled = ready && SelectedGroups.Length > 0;
        renameItem.IsEnabled = ready && selected.Length == 1;
        bulkRename.IsEnabled = ready && selected.Length > 1;
        createGroup.IsEnabled = ready && selected.Length > 0;
        addItems.IsEnabled = ready && group != null && selected.Any(item => !group.ItemIds.Contains(item.Id));
        removeItems.IsEnabled = ready && group != null && selected.Any(item => group.ItemIds.Contains(item.Id));
        UpdateInspector(ready);
        status.Text = pending != null ? "Waiting for SE2 to confirm…" : gridManagementUnavailable ?? feedback ??
            (OnRemotePage && report == null ? remoteGrid != null ? "Confirming antenna link and control permissions…" : "" : null) ??
            (report != null
                ? live
                    ? groups.Items.Count == 0 && equipment.Items.Count == 0 && !string.IsNullOrWhiteSpace(search.Text)
                        ? "No matching groups or equipment."
                        : "Select equipment with Ctrl or Shift to manage multiple items."
                    : connection
                : live ? "Occupy a control seat to view the grid equipment." : connection);
    }

    private Equipment[] InspectedEquipment()
    {
        if (report is not { } current) return [];
        var ids = SelectedEquipment.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (SelectedGroups is { Length: > 0 } selectedGroups)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void IncludeGroup(EquipmentGroup target)
            {
                if (!seen.Add(target.Id)) return;
                ids.UnionWith(target.ItemIds);
                foreach (var child in current.Groups.Where(child => child.ParentId == target.Id))
                    IncludeGroup(child);
            }
            foreach (var group in selectedGroups) IncludeGroup(group);
        }
        return current.Items.Where(item => ids.Contains(item.Id)).ToArray();
    }

    private void UpdateInspector(bool ready)
    {
        var selected = InspectedEquipment();
        string signature = JsonSerializer.Serialize(new { ready, selected });
        if (inspectorKey != signature)
        {
            inspectorKey = signature;
            controls.Children.Clear();
            string title = selected.Length switch { 0 => "Select equipment", 1 => selected[0].Name, _ => $"{selected.Length} components" };
            controls.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap });
            void AddSetting(string label, string action, string?[] values, params (string Label, string Value)[] options)
            {
                string? common = values.Distinct().Count() == 1 ? values[0] : null;
                controls.Children.Add(new TextBlock { Text = label + (common == null ? " · Mixed" : ""),
                    Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 3) });
                var row = new WrapPanel();
                foreach (var option in options)
                {
                    bool active = string.Equals(common, option.Value, StringComparison.OrdinalIgnoreCase);
                    row.Children.Add(SettingButton(option.Label, active, ready,
                        () => Send(action, itemIds: selected.Select(item => item.Id).ToArray(), value: option.Value)));
                }
                controls.Children.Add(row);
            }
            if (selected.Length > 0 && selected.All(item => item.Enabled.HasValue))
                AddSetting("Power", "SetEnabled", selected.Select(item => item.Enabled?.ToString()).ToArray(), ("On", "True"), ("Off", "False"));
            if (selected.Length > 0 && selected.All(item => item.Mode != null))
                AddSetting("Charge mode", "SetMode", selected.Select(item => item.Mode).ToArray(), ("Auto", "Auto"), ("Charge", "Charge"), ("Discharge", "Discharge"));

            if (selected is [var owner] && owner.Toolbars is { Length: > 0 })
            {
                var toolbar = ActionButton("Configure toolbar", () => ConfigureToolbar(owner));
                toolbar.IsEnabled = ready;
                controls.Children.Add(toolbar);
            }
            if (selected.Length > 0)
            {
                var ids = selected.Select(item => item.Id).ToArray();
                bool separateLcds = selected.Length == 1 &&
                    (selected[0].Settings ?? []).Any(setting => setting.Id.StartsWith("lcd-", StringComparison.Ordinal));
                if (separateLcds)
                    controls.Children.Add(ActionButton("OCS LCD Options", () => OpenLcdManagement(selected[0])));
                var settingsByItem = selected.Select(item =>
                    (item.Settings ?? []).ToDictionary(setting => setting.Id, StringComparer.Ordinal)).ToArray();
                foreach (var first in settingsByItem[0].Values)
                {
                    if (!settingsByItem.All(settings => settings.ContainsKey(first.Id))) continue;
                    var settings = settingsByItem.Select(item => item[first.Id]).ToArray();
                    AddBlockSetting(first, settings, ids, ready);
                }
            }
        }
        DrawMap();
    }

    private void ConfigureToolbar(Equipment owner)
    {
        if (report is not { } current || owner.Toolbars is not { Length: > 0 } slots) return;
        var targets = current.Items.Select(item => new ToolbarTarget(item.Id, item.Name, false, [item])).ToList();
        var byId = current.Items.ToDictionary(item => item.Id);
        foreach (var group in current.Groups)
        {
            var members = group.ItemIds.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
            if (members.Length > 0) targets.Add(new(group.Id, group.Name + " (group)", true, members));
        }

        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Owner = this, Title = owner.Name + " toolbar", Content = panel,
            Width = 470, SizeToContent = SizeToContent.Height, ShowInTaskbar = false,
            Background = Shell, Foreground = Text, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var slotBox = new ComboBox { SelectedIndex = 0 };
        foreach (var slot in slots)
            slotBox.Items.Add(new ComboBoxItem
            {
                Content = $"Toolbar {slot.Toolbar + 1} · Page {slot.Page + 1} · Slot {slot.Slot + 1} · {slot.Label}",
                Tag = slot
            });
        slotBox.SelectedIndex = 0;
        var targetBox = new ComboBox
        {
            ItemsSource = targets.OrderBy(target => target.Label, StringComparer.CurrentCultureIgnoreCase),
            DisplayMemberPath = nameof(ToolbarTarget.Label), IsTextSearchEnabled = true
        };
        var actionBox = new ComboBox { DisplayMemberPath = nameof(ToolbarAction.Label) };
        void AddField(string title, Control field)
        {
            panel.Children.Add(new Label { Content = title, Target = field, Foreground = Text, Padding = new Thickness(0, 6, 0, 3) });
            panel.Children.Add(field);
        }
        AddField("_Slot", slotBox);
        AddField("_Target", targetBox);
        AddField("_Action", actionBox);

        ToolbarSlot? SelectedSlot() => (slotBox.SelectedItem as ComboBoxItem)?.Tag as ToolbarSlot;
        string? operation = null;
        var assign = ActionButton("Assign", () => { operation = "assign"; dialog.DialogResult = true; });
        var clear = ActionButton("Clear slot", () => { operation = "clear"; dialog.DialogResult = true; });
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(assign);
        buttons.Children.Add(clear);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        panel.Children.Add(buttons);

        void RefreshButtons()
        {
            assign.IsEnabled = SelectedSlot() != null && targetBox.SelectedItem != null && actionBox.SelectedItem != null;
            clear.IsEnabled = SelectedSlot() is { Label: not "Empty" };
        }
        targetBox.SelectionChanged += (_, _) =>
        {
            actionBox.ItemsSource = targetBox.SelectedItem is ToolbarTarget target
                ? (current.ToolbarActions ?? []).Where(action => target.Items.All(item => action.Capability == "power"
                    ? item.Enabled.HasValue : item.Settings?.Any(setting => setting.Id == action.Capability) == true)).ToArray()
                : Array.Empty<ToolbarAction>();
            actionBox.SelectedIndex = 0;
            RefreshButtons();
        };
        slotBox.SelectionChanged += (_, _) => RefreshButtons();
        actionBox.SelectionChanged += (_, _) => RefreshButtons();
        RefreshButtons();
        if (dialog.ShowDialog() != true || current.GridId != report?.GridId || current.SeatId != report?.SeatId ||
            SelectedSlot() is not { } chosen) return;

        string slotKey = FormattableString.Invariant($"{chosen.Toolbar}/{chosen.Page}/{chosen.Slot}");
        if (operation == "clear")
            Send("SetToolbar", itemId: owner.Id, name: slotKey, value: "clear", expected: chosen.Label);
        else if (targetBox.SelectedItem is ToolbarTarget target && actionBox.SelectedItem is ToolbarAction action)
            Send("SetToolbar", itemId: owner.Id, name: slotKey, value: action.Id, expected: chosen.Label,
                targetId: target.IsGroup ? null : target.Id, groupId: target.IsGroup ? target.Id : null);
    }

    private void AddBlockSetting(BlockSetting setting, BlockSetting[] selected, string[] ids, bool ready,
        Panel? destination = null, Window? dialogOwner = null)
    {
        destination ??= controls;
        if (setting.TextLimit is { } limit)
        {
            if (ids.Length != 1) return;
            var editText = ActionButton("Edit " + setting.Label, () =>
            {
                if (EditEquipmentText(setting.Label, setting.Value, limit, dialogOwner) is { } text && text != setting.Value)
                    Send("SetSetting", name: setting.Id, itemIds: ids, value: text, expected: setting.Value);
            });
            editText.IsEnabled = ready;
            destination.Children.Add(editText);
            return;
        }
        if (setting.Id == "script-operation" && ids.Length != 1) return;
        string? common = selected.All(item => item.Value == setting.Value) ? setting.Value : null;
        string? caption = common != null ? setting.ChoiceLabels?.GetValueOrDefault(common) ?? common : null;
        var heading = new TextBlock
        {
            Text = $"{setting.Label} · {caption ?? "Mixed"}",
            Foreground = Brushes.White,
            Margin = new Thickness(0, 8, 0, 3),
            TextWrapping = TextWrapping.Wrap
        };
        destination.Children.Add(heading);
        if (setting.Choices is { } choices)
        {
            var applicable = choices.Where(choice =>
                selected.All(item => item.Choices?.Contains(choice, StringComparer.Ordinal) == true)).ToArray();
            if (setting.ChoiceLabels is { } labels)
            {
                var options = new ComboBox
                {
                    ItemsSource = applicable.Select(key => new KeyValuePair<string, string>(key, labels.GetValueOrDefault(key) ?? key))
                        .OrderBy(pair => pair.Value, StringComparer.CurrentCultureIgnoreCase).ToArray(),
                    DisplayMemberPath = "Value", SelectedValuePath = "Key",
                    SelectedValue = common, IsEnabled = ready && applicable.Length > 0
                };
                System.Windows.Automation.AutomationProperties.SetName(options, setting.Label);
                var apply = ActionButton("Apply", () =>
                {
                    if (options.SelectedValue is string choice)
                        Send("SetSetting", name: setting.Id, itemIds: ids, value: choice);
                });
                apply.IsEnabled = false;
                options.SelectionChanged += (_, _) => apply.IsEnabled = ready && options.SelectedValue is string value && value != common;
                var catalogRow = new DockPanel();
                DockPanel.SetDock(apply, Dock.Right);
                catalogRow.Children.Add(apply);
                catalogRow.Children.Add(options);
                destination.Children.Add(catalogRow);
                return;
            }
            var row = new WrapPanel();
            string? current = (setting.Id, common) switch
            {
                ("door", "Opening") => "Open",
                ("door", "Closing" or "Closed") => "Close",
                _ => common
            };
            foreach (string choice in applicable)
            {
                row.Children.Add(SettingButton(choice, current == choice, ready,
                    () => Send("SetSetting", name: setting.Id, itemIds: ids, value: choice)));
            }
            destination.Children.Add(row);
            return;
        }

        if (!selected.All(item => item.Minimum.HasValue && item.Maximum.HasValue)) return;
        double min = selected.Max(item => item.Minimum!.Value);
        double max = selected.Min(item => item.Maximum!.Value);
        if (min > max) return;
        var edit = ActionButton("Edit " + setting.Label.ToLowerInvariant(), () =>
        {
            string? initial = common == null ? null : double.Parse(common, CultureInfo.InvariantCulture)
                .ToString("G", CultureInfo.CurrentCulture);
            if (PromptName(setting.Label, initial ?? "", $"Enter a value from {min:G} to {max:G}.", dialogOwner) is not { } input)
                return;
            if (!double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
                !double.IsFinite(value) || value < min || value > max)
            {
                feedback = $"Enter a number from {min:G} to {max:G}.";
                SynchronizeActions();
                return;
            }
            Send("SetSetting", name: setting.Id, itemIds: ids, value: value.ToString("R", CultureInfo.InvariantCulture));
        });
        edit.IsEnabled = ready;
        destination.Children.Add(edit);
    }

    private string? EditEquipmentText(string title, string initial, int limit, Window? owner = null)
    {
        var context = report;
        var editor = new TextBox
        {
            Text = initial, MaxLength = limit, AcceptsReturn = true, AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var layout = new DockPanel { Margin = new Thickness(12) };
        var dialog = new Window
        {
            Owner = owner ?? this, Title = title, Content = layout, Width = 760, Height = 520, MinWidth = 360, MinHeight = 240,
            ShowInTaskbar = false, Background = Shell, Foreground = Text, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var commands = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(commands, Dock.Bottom);
        commands.Children.Add(ActionButton("Save", () => dialog.DialogResult = true));
        commands.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 0, 5) });
        layout.Children.Add(commands);
        layout.Children.Add(editor);
        dialog.Loaded += (_, _) => editor.Focus();
        if (dialog.ShowDialog() != true || context?.GridId != report?.GridId || context?.SeatId != report?.SeatId)
            return null;
        return editor.Text;
    }

    private string? inspectorKey;
    private string? mapKey;

    private void DrawMap()
    {
        var points = report?.Items.Where(item => item.X.HasValue && item.Z.HasValue).ToArray() ?? [];
        var selected = InspectedEquipment().Select(item => item.Id).ToHashSet();
        var footprint = report?.Footprint ?? [];
        string key = JsonSerializer.Serialize(new { footprint, map.ActualWidth, map.ActualHeight, points = points.Select(item => new { item.Id, item.Name, item.X, item.Z }), selected });
        if (key == mapKey) return;
        mapKey = key;
        mapLayer.Children.Clear();
        if ((points.Length == 0 && footprint.Length == 0) || map.ActualWidth <= 24 || map.ActualHeight <= 24)
        {
            EndMapDrag();
            map.Cursor = Cursors.Arrow;
            fitMap.IsEnabled = false;
            return;
        }
        int minX = footprint.Length == 0 ? points.Min(item => item.X!.Value) : footprint.Min(box => box.MinX);
        int maxX = footprint.Length == 0 ? points.Max(item => item.X!.Value) : footprint.Max(box => box.MaxX);
        int minZ = footprint.Length == 0 ? points.Min(item => item.Z!.Value) : footprint.Min(box => box.MinZ);
        int maxZ = footprint.Length == 0 ? points.Max(item => item.Z!.Value) : footprint.Max(box => box.MaxZ);
        double scale = Math.Min((map.ActualWidth - 24) / Math.Max(1, maxX - minX + 1),
            (map.ActualHeight - 24) / Math.Max(1, maxZ - minZ + 1));
        mapExtent = new Size((maxX - minX + 1) * scale, (maxZ - minZ + 1) * scale);
        double Left(double x) => map.ActualWidth / 2 + (x - (minX + maxX) / 2.0) * scale;
        double Top(double z) => map.ActualHeight / 2 + (z - (minZ + maxZ) / 2.0) * scale;
        foreach (var box in footprint)
        {
            var tile = new System.Windows.Shapes.Rectangle
            {
                Width = (box.MaxX - box.MinX + 1) * scale,
                Height = (box.MaxZ - box.MinZ + 1) * scale, Fill = Line, IsHitTestVisible = false
            };
            Canvas.SetLeft(tile, Left(box.MinX - .5));
            Canvas.SetTop(tile, Top(box.MinZ - .5));
            mapLayer.Children.Add(tile);
        }
        foreach (var item in points.OrderBy(item => selected.Contains(item.Id)))
        {
            bool highlight = selected.Contains(item.Id);
            double size = highlight ? 9 : 5;
            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = size, Height = size, Fill = highlight ? Brushes.Gold : Muted, ToolTip = item.Name,
                RenderTransformOrigin = new(.5, .5), RenderTransform = mapMarkerScale
            };
            Canvas.SetLeft(marker, Left(item.X!.Value) - size / 2);
            Canvas.SetTop(marker, Top(item.Z!.Value) - size / 2);
            mapLayer.Children.Add(marker);
        }
        map.Cursor = map.IsMouseCaptured ? Cursors.SizeAll : Cursors.Hand;
        ApplyMapView();
    }

    private void RenameSelectedGroup()
    {
        if (SelectedGroup is { } group && PromptName("Rename group", group.Name) is { } name && name != group.Name)
            Send("RenameGroup", groupId: group.Id, name: name);
    }

    private void UngroupSelected()
    {
        var context = report;
        var selected = SelectedGroups;
        if (selected.Length == 0) return;
        string subject = selected.Length == 1 ? $"“{selected[0].Name}”" : $"{selected.Length} groups";
        if (MessageBox.Show(this, $"Ungroup {subject}? Equipment and subgroups will move up one level.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK &&
            context?.GridId == report?.GridId && context?.SeatId == report?.SeatId)
            Send("Ungroup", groupIds: selected.Select(group => group.Id).ToArray());
    }

    private void RenameSelectedItem()
    {
        if (SelectedEquipment is [var item] && PromptName("Rename component", item.Name) is { } name && name != item.Name)
            Send("RenameItem", itemId: item.Id, name: name);
    }

    private void BulkRenameSelected()
    {
        var selected = SelectedEquipment;
        if (selected.Length < 2) return;
        string initial = selected.All(item => item.Name == selected[0].Name) ? selected[0].Name : "";
        if (PromptName("Bulk rename", initial, $"All {selected.Length} selected components will receive the same name.") is { } name &&
            selected.Any(item => item.Name != name))
            Send("RenameItems", name: name, itemIds: selected.Select(item => item.Id).ToArray());
    }

    private void CreateGroup()
    {
        var ids = SelectedEquipment.Select(item => item.Id).ToArray();
        if (ids.Length > 0 && PromptName("Create group", "", "Selected equipment will move into the new group.") is { } name)
            Send("CreateGroup", name: name, itemIds: ids);
    }

    private void ChangeMembership(string action)
    {
        if (SelectedGroup is not { } group) return;
        bool removing = action == "RemoveItems";
        var ids = SelectedEquipment.Select(item => item.Id)
            .Where(id => group.ItemIds.Contains(id) == removing).ToArray();
        if (ids.Length == 0) return;
        Send(action, groupId: group.Id, itemIds: ids);
    }

    private string? PromptName(string title, string initial, string? detail = null, Window? owner = null)
    {
        var context = report;
        var input = new TextBox { Text = initial, MinHeight = 27, VerticalContentAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Margin = new Thickness(16) };
        if (detail != null)
            content.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        content.Children.Add(input);
        var dialog = new Window
        {
            Owner = owner ?? this, Title = title, Content = content, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Background = Shell, Foreground = Text
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0) };
        var submit = ActionButton(title, () => dialog.DialogResult = true);
        submit.IsDefault = true;
        submit.IsEnabled = !string.IsNullOrWhiteSpace(initial);
        input.TextChanged += (_, _) => submit.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        buttons.Children.Add(submit);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        content.Children.Add(buttons);
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        bool accepted = dialog.ShowDialog() == true;
        return accepted && context?.GridId == report?.GridId && context?.SeatId == report?.SeatId ? input.Text.Trim() : null;
    }

    private void Send(string action, string? itemId = null, string? groupId = null, string? name = null, string[]? itemIds = null, string? value = null, string[]? groupIds = null, string? expected = null, string? targetId = null)
    {
        if (report is not { } current || !live || pending != null) return;
        if (OnRemotePage != (remoteGrid != null)) return;
        if (remoteGrid != null && (!RemotePanelVisible || !RemoteFresh || current.RemoteToken == null ||
            current.GridId != remoteGrid.Id || current.SeatId != remoteSeat + "|" + remoteGrid.Id)) return;
        if (remoteGrid == null && current.RemoteToken != null) return;
        string destination = remoteGrid == null ? commandPath : remoteBase + ".remote.control-panel-command.json";
        string id = Guid.NewGuid().ToString("N");
        string temporary = destination + "." + id + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(commandPath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                CommandId = id, current.GridId, current.SeatId, current.RemoteToken, Action = action,
                ItemId = itemId, GroupId = groupId, Name = name, ItemIds = itemIds ?? [], Value = value, GroupIds = groupIds ?? [], Expected = expected, TargetId = targetId
            }));
            File.Move(temporary, destination, overwrite: remoteGrid != null);
            pending = (id, Environment.TickCount64, current.GridId, current.SeatId);
            feedback = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            feedback = "Could not send the Control Panel change to SE2. " + ex.Message;
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }

        SynchronizeActions();
    }
}
