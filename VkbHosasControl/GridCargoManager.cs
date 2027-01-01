using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private sealed record CargoView(Guid World, int ProcessId, string Context, CargoGrid[] Grids, CatalogItem[] Catalog, string? CommandId, string? Status, Dictionary<int,Ocs.Production.Monitor>? Production = null,
        Dictionary<int, string>? Sorting = null);
    private sealed record CargoGrid(int Id, string Name, bool Enabled, CargoContainer[] Containers);
    private sealed record CargoContainer(string Id, string Name, bool Connected, string[] Categories, string[] Items,
        bool PlayerManaged = false, bool Dump = false, bool All = false, Dictionary<string, decimal>? Quotas = null);
    private sealed record CatalogItem(string Id, string Name, string Category);
    private readonly ComboBox cargoGrid = new() { MinWidth = 230 };
    private readonly ComboBox cargoContainer = new() { MinWidth = 310 };
    private readonly StackPanel cargoItems = new();
    private readonly TextBlock cargoFeedback = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock cargoSaved = new()
    {
        Text = "Changes to Container Saved", Foreground = Brushes.LightGreen, FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 8, 4)
    };
    private readonly TextBlock cargoEnabled = new() { Foreground = Brushes.White, Margin = new Thickness(0, 5, 0, 5), TextWrapping = TextWrapping.Wrap };
    private readonly Button renameCargo = new() { Content = "Rename Container…" };
    private readonly Button setQuota = new() { Content = "Set Stocking Target" };
    private readonly Button enableCargo = new() { Content = "Enable Cargo Sorting on Grid" };
    private readonly Button disableCargo = new() { Content = "Disable Cargo Sorting on Grid" };
    private readonly HashSet<string> cargoCategories = new(StringComparer.Ordinal);
    private readonly HashSet<string> cargoItemIds = new(StringComparer.Ordinal);
    private Dictionary<string, decimal> cargoQuotas = new(StringComparer.Ordinal);
    private CargoManagementView cargoPreferences = new();
    private readonly ScrollViewer cargoScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private CargoView? cargoView;
    private string? cargoSignature, pendingCargo;
    private DateTimeOffset cargoSent;
    private sealed record Assignment(string[] Categories, string[] Items, bool PlayerManaged, bool Dump, bool All,
        Dictionary<string, decimal> Quotas, DateTimeOffset Sent);
    private readonly Dictionary<(int Grid, string Container), Assignment> pendingAssignments = new();
    private bool cargoPlayerManaged;
    private bool cargoDump;
    private bool cargoAll;
    private bool rebuildingCargo;

    // Existing profiles store these page numbers. Display order can change independently.
    private readonly List<TabItem> gridPagesById = [];

    private TabControl BuildGridManagementTabs(UIElement controls)
    {
        var tabs = new TabControl { Background = Shell, Foreground = Brushes.White, TabStripPlacement = Dock.Left };
        var tabStyles = new ResourceDictionary
        {
            Source = new Uri("/KrazyIvan.SE2Controls;component/GridManagementTabs.xaml", UriKind.Relative)
        };
        tabs.Style = (Style)tabStyles["GridManagementTabs"];
        cargoGrid.ItemTemplate = (DataTemplate)tabStyles["CargoGridName"];
        TextSearch.SetTextPath(cargoGrid, nameof(CargoGrid.Name));
        cargoContainer.ItemTemplate = (DataTemplate)tabStyles["CargoContainerName"];
        TextSearch.SetTextPath(cargoContainer, nameof(CargoContainer.Name));
        var tabButtonStyle = (Style)tabStyles["GridManagementTab"];
        var cargo = new DockPanel { Background = Shell, Margin = new Thickness(16) };
        var selectors = new WrapPanel { Margin = new Thickness(0, 0, 0, 7) };
        foreach (var (caption, choice) in new[] { ("Grid", cargoGrid), ("Cargo Container", cargoContainer) })
        {
            var field = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            field.Children.Add(new Label { Content = caption, Target = choice, Foreground = Brushes.White });
            field.Children.Add(choice);
            selectors.Children.Add(field);
        }
        setQuota.VerticalAlignment = VerticalAlignment.Bottom;
        setQuota.Margin = new Thickness(0, 0, 10, 0);
        setQuota.ToolTip = "Set automatic stocking targets for the selected container's assigned items.";
        setQuota.Click += (_, _) => EditCargoQuota();
        selectors.Children.Add(setQuota);
        var reset = ActionButton("Reset View to Default", ResetCargoView);
        reset.VerticalAlignment = VerticalAlignment.Bottom;
        selectors.Children.Add(reset);
        DockPanel.SetDock(selectors, Dock.Top);
        cargo.Children.Add(selectors);
        DockPanel.SetDock(cargoEnabled, Dock.Top);
        cargo.Children.Add(cargoEnabled);
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        footer.Children.Add(cargoFeedback);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(cargoSaved);
        foreach (var button in new[] { renameCargo, enableCargo, disableCargo })
        {
            button.Margin = new Thickness(0, 0, 8, 4);
            actions.Children.Add(button);
        }
        footer.Children.Add(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        cargo.Children.Add(footer);
        cargoScroll.Content = cargoItems;
        cargo.Children.Add(cargoScroll);
        gridPagesById.Add(new TabItem { Header = "Control Panel", Content = controls, Style = tabButtonStyle });
        gridPagesById.Add(new TabItem { Header = "Grid Cargo Manager", Content = cargo, Style = tabButtonStyle });
        gridPagesById.Add(new TabItem { Header = "Power Management", Content = CreatePowerManagement(), Style = tabButtonStyle });
        var remote = new TabItem { Header = "Access Remote Grid", Style = tabButtonStyle };
        if (!RemoteGridFeature.Available)
        {
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = "Access Remote Grid", TextAlignment = TextAlignment.Center, Foreground = Brushes.White });
            header.Children.Add(new TextBlock { Text = "(Coming Soon)", TextAlignment = TextAlignment.Center, Foreground = Brushes.Yellow });
            remote.Header = header;
            remote.IsEnabled = false;
            remote.Cursor = System.Windows.Input.Cursors.Arrow;
            remote.ToolTip = "Remote grid access is unavailable in this build.";
            ToolTipService.SetShowOnDisabled(remote, true);
            System.Windows.Automation.AutomationProperties.SetName(remote, "Access Remote Grid (Coming Soon)");
        }
        gridPagesById.Add(remote);
        gridPagesById.Add(new TabItem { Header = "LCD Images", Content = lcdImages, Style = tabButtonStyle });
        gridPagesById.Add(new TabItem { Header = "LCD Videos", Content = lcdVideos, Style = tabButtonStyle });
        gridPagesById.Add(new TabItem { Header = "OCS-LCDs", Content = lcdLogic, Style = tabButtonStyle });
        gridPagesById.Add(new TabItem { Header = "Audio Panel", Content = audioPanel, Style = tabButtonStyle });
        gridPagesById.Add(dockingTab=new TabItem { Header = "Docking Manager", Content = CreateDockingManager(), Style = tabButtonStyle });
        var productionTab = new TabItem { Header = "Grid Production Manager", Content = CreateProduction(), Style = tabButtonStyle };
        gridPagesById.Add(productionTab);
        var gasTab = new TabItem { Header = "O₂ / H₂ Management", Content = CreateGasManagement(), Style = tabButtonStyle };
        gridPagesById.Add(gasTab);
        foreach (var page in gridPagesById.OrderByDescending(page => page.IsEnabled).ThenBy(page => page == productionTab || page == gasTab ? 1 : gridPagesById.IndexOf(page)))
            tabs.Items.Add(page);
        cargoGrid.SelectionChanged += (_, _) =>
        {
            if (rebuildingCargo) return;
            LoadContainers(null);
            RememberCargoSelection();
        };
        cargoContainer.SelectionChanged += (_, _) =>
        {
            if (rebuildingCargo) return;
            LoadContainerRule();
            RememberCargoSelection();
        };
        renameCargo.Click += (_, _) =>
        {
            if (SelectedCargo() is { } container && PromptName("Rename cargo container", container.Name) is { } name && name != container.Name)
                SendCargo(null, name);
        };
        enableCargo.Click += (_, _) => SendCargo(true);
        disableCargo.Click += (_, _) => SendCargo(false);
        UpdateCargoButtons();
        return tabs;
    }

    private void RefreshCargoManager(JsonElement? frame)
    {
        CargoView? view = null;
        if (frame is { } snapshot && snapshot.TryGetProperty("CargoManager", out var value) && value.ValueKind == JsonValueKind.Object)
        {
            try { view = value.Deserialize<CargoView>(); }
            catch (JsonException) { }
        }
        var signature = view == null ? null : view.Context + JsonSerializer.Serialize(view.Grids);
        bool contextChanged = cargoView?.Context != view?.Context;
        cargoView = view;
        RefreshProduction();
        RefreshProductionLcd(frame);
        if (contextChanged)
        {
            pendingAssignments.Clear();
            cargoSaved.Visibility = Visibility.Collapsed;
        }
        if (view != null)
        {
            bool confirmedAny = false;
            bool failed = false;
            foreach (var (key, draft) in pendingAssignments.ToArray())
            {
                var saved = view.Grids.FirstOrDefault(grid => grid.Id == key.Grid)?.Containers.FirstOrDefault(c => c.Id == key.Container);
                bool confirmed = saved != null && saved.PlayerManaged == draft.PlayerManaged && saved.Dump == draft.Dump && saved.All == draft.All &&
                    saved.Categories.SequenceEqual(draft.Categories) && saved.Items.SequenceEqual(draft.Items) &&
                    (saved.Quotas?.Count ?? 0) == draft.Quotas.Count &&
                    draft.Quotas.All(pair => saved.Quotas?.TryGetValue(pair.Key, out var amount) == true && amount == pair.Value);
                bool expired = DateTimeOffset.UtcNow - draft.Sent > TimeSpan.FromSeconds(7);
                if (!confirmed && !expired) continue;
                pendingAssignments.Remove(key);
                confirmedAny |= confirmed;
                failed |= !confirmed;
            }
            if (failed)
            {
                cargoFeedback.Text = "The game did not confirm the container change.";
                cargoSignature = null;
            }
            else if (confirmedAny && pendingAssignments.Count == 0)
            {
                cargoFeedback.Text = "";
                cargoSaved.Visibility = Visibility.Visible;
            }
        }
        if (pendingCargo != null && (pendingCargo == view?.CommandId || DateTimeOffset.UtcNow - cargoSent > TimeSpan.FromSeconds(6) || contextChanged))
        {
            cargoFeedback.Text = pendingCargo == view?.CommandId ? view.Status ?? "" : "Cargo update was not confirmed.";
            pendingCargo = null;
        }
        if (view == null) cargoFeedback.Text = gridManagementUnavailable ?? "Occupy a seat on an accessible grid to edit cargo rules.";
        else if (contextChanged) cargoFeedback.Text = view.Status ?? "";
        if (cargoSignature != signature)
        {
            cargoSignature = signature;
            if (contextChanged) RestoreCargoView();
            else ShowCargoSelection((cargoGrid.SelectedItem as CargoGrid)?.Id, SelectedCargo()?.Id);
        }
        UpdateCargoButtons();
    }

    private void RestoreCargoView()
    {
        cargoPreferences = cargoView == null ? new() : view.Cargo.GetValueOrDefault(cargoView.Context) ?? new();
        cargoPreferences.ExpandedCategories ??= new(StringComparer.Ordinal);
        ShowCargoSelection(cargoPreferences.Grid, cargoPreferences.Container);
    }

    private void ShowCargoSelection(int? gridId, string? container)
    {
        rebuildingCargo = true;
        cargoGrid.ItemsSource = cargoView?.Grids;
        var requested = cargoView?.Grids.FirstOrDefault(grid => grid.Id == gridId);
        cargoGrid.SelectedItem = requested ?? cargoView?.Grids.FirstOrDefault();
        rebuildingCargo = false;
        LoadContainers(requested != null ? container : null);
    }

    private void RememberCargoSelection()
    {
        cargoPreferences.Grid = (cargoGrid.SelectedItem as CargoGrid)?.Id;
        cargoPreferences.Container = SelectedCargo()?.Id;
        SaveCargoView();
    }

    private void SaveCargoView()
    {
        if (restoringView || cargoView == null) return;
        view.Cargo[cargoView.Context] = cargoPreferences;
        viewChanged();
    }

    private void ResetCargoView()
    {
        if (cargoView != null) view.Cargo.Remove(cargoView.Context);
        RestoreCargoView();
        cargoScroll.ScrollToTop();
        viewChanged();
    }

    private void LoadContainers(string? selected)
    {
        rebuildingCargo = true;
        var containers = (cargoGrid.SelectedItem as CargoGrid)?.Containers;
        cargoContainer.ItemsSource = containers;
        cargoContainer.SelectedItem = containers?.FirstOrDefault(c => c.Id == selected) ?? containers?.FirstOrDefault();
        rebuildingCargo = false;
        LoadContainerRule();
    }

    private CargoContainer? SelectedCargo() => cargoContainer.SelectedItem as CargoContainer;

    private void LoadContainerRule()
    {
        cargoCategories.Clear();
        cargoItemIds.Clear();
        cargoQuotas.Clear();
        cargoPlayerManaged = false;
        cargoDump = false;
        cargoAll = false;
        if (SelectedCargo() is { } model)
        {
            var grid = (CargoGrid)cargoGrid.SelectedItem;
            var draft = pendingAssignments.GetValueOrDefault((grid.Id, model.Id));
            cargoCategories.UnionWith(draft?.Categories ?? model.Categories);
            cargoItemIds.UnionWith(draft?.Items ?? model.Items);
            cargoPlayerManaged = draft?.PlayerManaged ?? model.PlayerManaged;
            cargoDump = draft?.Dump ?? model.Dump;
            cargoAll = draft?.All ?? model.All;
            if ((draft?.Quotas ?? model.Quotas) is { } quotas) cargoQuotas = new(quotas, StringComparer.Ordinal);
            if (cargoAll && cargoView is { } view) cargoCategories.UnionWith(view.Catalog.Select(item => item.Category));
        }
        DrawCargoChecklist();
        UpdateCargoButtons();
    }

    private void DrawCargoChecklist()
    {
        cargoItems.Children.Clear();
        if (cargoView == null || SelectedCargo() == null) return;
        var categories = cargoView.Catalog.GroupBy(i => i.Category).OrderBy(group => group.Key).ToArray();
        var selectAll = new CheckBox { Content = "All", Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 5),
            ToolTip = "Normal cargo storage. OCS can send overflow here and this container does not pull cargo through OCS." };
        var selectNone = new CheckBox { Content = "None", Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 5),
            ToolTip = "Use as a dump box. Cargo can enter normally, then sorting moves it to matching or unfiltered storage." };
        var selectPlayerManaged = new CheckBox { Content = "Player Managed (manual transfers only)", Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 7) };
        cargoItems.Children.Add(selectAll);
        cargoItems.Children.Add(selectNone);
        cargoItems.Children.Add(selectPlayerManaged);
        bool AllSelected() => cargoAll || categories.Length > 0 && categories.All(group => cargoCategories.Contains(group.Key) ||
            group.All(item => cargoItemIds.Contains(item.Id)));
        void UpdateGlobalChecks()
        {
            selectAll.IsChecked = AllSelected();
            selectNone.IsChecked = cargoDump;
            selectPlayerManaged.IsChecked = cargoPlayerManaged;
        }
        selectAll.Click += (_, _) =>
        {
            bool chooseAll = !AllSelected();
            cargoAll = chooseAll;
            cargoPlayerManaged = false;
            cargoDump = false;
            cargoCategories.Clear();
            cargoItemIds.Clear();
            if (chooseAll) cargoCategories.UnionWith(categories.Select(group => group.Key));
            SendAssignment();
            DrawCargoChecklist();
        };
        selectNone.Click += (_, _) =>
        {
            cargoDump = selectNone.IsChecked == true;
            cargoAll = false;
            cargoPlayerManaged = false;
            cargoCategories.Clear();
            cargoItemIds.Clear();
            SendAssignment();
            DrawCargoChecklist();
        };
        selectPlayerManaged.Click += (_, _) =>
        {
            cargoPlayerManaged = selectPlayerManaged.IsChecked == true;
            cargoDump = false;
            cargoAll = false;
            cargoCategories.Clear();
            cargoItemIds.Clear();
            SendAssignment();
            DrawCargoChecklist();
        };
        UpdateGlobalChecks();
        foreach (var category in categories)
        {
            var items = new WrapPanel { Margin = new Thickness(22, 4, 0, 7) };
            var all = new CheckBox { Content = category.Key, Foreground = Brushes.White, IsChecked = cargoCategories.Contains(category.Key) };
            var expand = new Expander { Header = all, Foreground = Brushes.White, Content = items,
                IsExpanded = cargoPreferences.ExpandedCategories.Contains(category.Key) };
            expand.Expanded += (_, _) =>
            {
                if (cargoPreferences.ExpandedCategories.Add(category.Key)) SaveCargoView();
            };
            expand.Collapsed += (_, _) =>
            {
                if (cargoPreferences.ExpandedCategories.Remove(category.Key)) SaveCargoView();
            };
            foreach (var item in category)
            {
                var choice = new CheckBox { Content = item.Name, Foreground = Brushes.White,
                    IsChecked = all.IsChecked == true || cargoItemIds.Contains(item.Id), MinWidth = 210, Margin = new Thickness(0, 0, 8, 5) };
                choice.Click += (_, _) =>
                {
                    cargoPlayerManaged = false;
                    cargoDump = false;
                    cargoAll = false;
                    if (cargoCategories.Remove(category.Key))
                    {
                        all.IsChecked = false;
                        cargoItemIds.UnionWith(category.Select(candidate => candidate.Id));
                    }
                    if (choice.IsChecked == true) cargoItemIds.Add(item.Id);
                    else cargoItemIds.Remove(item.Id);
                    SendAssignment();
                    UpdateGlobalChecks();
                };
                items.Children.Add(choice);
            }
            all.Click += (_, _) =>
            {
                cargoPlayerManaged = false;
                cargoDump = false;
                cargoAll = false;
                if (all.IsChecked == true) cargoCategories.Add(category.Key);
                else cargoCategories.Remove(category.Key);
                cargoItemIds.ExceptWith(category.Select(item => item.Id));
                foreach (CheckBox choice in items.Children) choice.IsChecked = all.IsChecked;
                SendAssignment();
                UpdateGlobalChecks();
            };
            cargoItems.Children.Add(expand);
        }
    }

    private void UpdateCargoButtons()
    {
        var grid = cargoGrid.SelectedItem as CargoGrid;
        var available = cargoView != null && grid != null && pendingCargo == null;
        renameCargo.IsEnabled = available && SelectedCargo() != null;
        setQuota.IsEnabled = available && SelectedCargo() != null && QuotaItems().Any();
        enableCargo.IsEnabled = available && grid!.Enabled == false;
        disableCargo.IsEnabled = available && grid!.Enabled;
        cargoEnabled.Text = grid == null ? "" : !grid.Enabled ? "Cargo sorting disabled on this grid" :
            "Cargo sorting enabled on this grid  ·  " + SortingStatus(grid);
    }

    private string SortingStatus(CargoGrid grid)
    {
        if (pendingAssignments.Keys.Any(key => key.Grid == grid.Id)) return "Waiting for SE2 to confirm assignments…";
        if (grid.Containers.Length == 0) return "No dedicated cargo containers found.";
        if (!grid.Containers.Any(c => !c.PlayerManaged && !c.All && (c.Dump || c.Categories.Length > 0 || c.Items.Length > 0)))
            return "Select a category or item for a destination. All accepts overflow. None empties a container.";
        return cargoView?.Sorting?.GetValueOrDefault(grid.Id) ?? "Checking containers and conveyor routes…";
    }

    private IEnumerable<CatalogItem> QuotaItems() =>
        cargoView == null || cargoAll || cargoDump || cargoPlayerManaged ? [] :
            cargoView.Catalog.Where(item => cargoCategories.Contains(item.Category) || cargoItemIds.Contains(item.Id));

    private void EditCargoQuota()
    {
        if (cargoView is not { } current || cargoGrid.SelectedItem is not CargoGrid grid ||
            SelectedCargo() is not { } selected) return;
        var items = QuotaItems().OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (items.Length == 0) return;
        var panel = new DockPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Owner = this, Title = "Stocking Targets · " + selected.Name, Content = panel,
            Width = 445, Height = 480, MinWidth = 360, MinHeight = 270,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Shell, Foreground = Brushes.White
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/KrazyIvan.SE2Controls;component/MfdScrollbars.xaml", UriKind.Relative)
        });
        var help = new TextBlock
        {
            Text = "Enter a target amount in inventory units. Leave a field blank for no quota. Normal production can still pull items.",
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(help, Dock.Top);
        panel.Children.Add(help);
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var error = new TextBlock { Foreground = Brushes.Gold, TextWrapping = TextWrapping.Wrap };
        footer.Children.Add(error);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = "Save Targets", IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var rows = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        var fields = new List<(CatalogItem Item, TextBox Input)>();
        foreach (var item in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var field = new TextBox
            {
                Width = 115, MinHeight = 25, MaxLength = 20, VerticalContentAlignment = VerticalAlignment.Center,
                Text = cargoQuotas.TryGetValue(item.Id, out var amount) ? amount.ToString(CultureInfo.CurrentCulture) : ""
            };
            DockPanel.SetDock(field, Dock.Right);
            row.Children.Add(field);
            System.Windows.Automation.AutomationProperties.SetName(field, item.Name);
            row.Children.Add(new Label
            {
                Content = new TextBlock { Text = item.Name, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                Target = field, Foreground = Brushes.White
            });
            rows.Children.Add(row);
            fields.Add((item, field));
        }
        panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Dictionary<string, decimal> edited = new(StringComparer.Ordinal);
        save.Click += (_, _) =>
        {
            edited.Clear();
            foreach (var (item, input) in fields)
            {
                if (string.IsNullOrWhiteSpace(input.Text)) continue;
                if (!decimal.TryParse(input.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount) ||
                    amount is < 0 or > 1_000_000_000)
                {
                    error.Text = $"Enter an amount from 0 to 1,000,000,000 for {item.Name}, or leave it blank.";
                    input.Focus();
                    return;
                }
                edited[item.Id] = amount;
            }
            dialog.DialogResult = true;
        };
        if (dialog.ShowDialog() != true || cargoView?.Context != current.Context ||
            cargoView.World != current.World || cargoView.ProcessId != current.ProcessId ||
            (cargoGrid.SelectedItem as CargoGrid)?.Id != grid.Id || SelectedCargo()?.Id != selected.Id) return;
        cargoQuotas = edited;
        SendAssignment();
    }

    private void SendAssignment()
    {
        if (cargoView is not { } view || cargoGrid.SelectedItem is not CargoGrid grid || SelectedCargo() is not { } container) return;
        cargoSaved.Visibility = Visibility.Collapsed;
        string folder = Path.Combine(Path.GetDirectoryName(commandPath)!, "cargo-assignments", view.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var key = System.Text.Encoding.UTF8.GetBytes($"{view.Context}/{grid.Id}/{container.Id}");
        string file = Path.Combine(folder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key)) + ".json");
        bool all = cargoAll || view.Catalog.Length > 0 && view.Catalog.All(item =>
            cargoCategories.Contains(item.Category) || cargoItemIds.Contains(item.Id));
        var draft = new Assignment(all ? [] : cargoCategories.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            all ? [] : cargoItemIds.OrderBy(x => x, StringComparer.Ordinal).ToArray(), cargoPlayerManaged, cargoDump, all,
            all ? new(StringComparer.Ordinal) : QuotaItems().Where(item => cargoQuotas.ContainsKey(item.Id))
                .ToDictionary(item => item.Id, item => cargoQuotas[item.Id], StringComparer.Ordinal), DateTimeOffset.UtcNow);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new
            {
                view.World, view.ProcessId, CommandId = Guid.NewGuid().ToString("N"), view.Context, Grid = grid.Id,
                Container = container.Id, Categories = draft.Categories, Items = draft.Items, PlayerManaged = draft.PlayerManaged, Dump = draft.Dump,
                All = draft.All, draft.Quotas
            }));
            File.Move(file + ".tmp", file, overwrite: true);
            pendingAssignments[(grid.Id, container.Id)] = draft;
            cargoQuotas = new(draft.Quotas, StringComparer.Ordinal);
            cargoFeedback.Text = "Saving container assignments…";
            UpdateCargoButtons();
        }
        catch (IOException e) { cargoFeedback.Text = e.Message; LoadContainerRule(); }
        catch (UnauthorizedAccessException e) { cargoFeedback.Text = e.Message; LoadContainerRule(); }
    }

    private void SendCargo(bool? enabled, string? name = null)
    {
        if (cargoView is not { } view || cargoGrid.SelectedItem is not CargoGrid grid || pendingCargo != null) return;
        var file = commandPath.Replace(".control-panel-command.json", ".cargo-command.json", StringComparison.Ordinal);
        var id = Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new
            {
                view.World, view.ProcessId, CommandId = id, view.Context, Grid = grid.Id, Container = SelectedCargo()?.Id,
                Enabled = enabled, Categories = cargoCategories.ToArray(), Items = cargoItemIds.ToArray(), Name = name
            }));
            File.Move(file + ".tmp", file, overwrite: true);
            pendingCargo = id;
            cargoSent = DateTimeOffset.UtcNow;
            cargoFeedback.Text = "Saving cargo settings…";
            UpdateCargoButtons();
        }
        catch (IOException e) { cargoFeedback.Text = e.Message; }
        catch (UnauthorizedAccessException e) { cargoFeedback.Text = e.Message; }
    }
}
