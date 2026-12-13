using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly MfdNavigation? navigation;
    private readonly Dictionary<string, TextBlock> radioDistances = new(StringComparer.Ordinal);
    private string gpsSearchWorld = "";
    private string gpsQuery = "";
    private TextBox? gpsSearchField;

    private void DrawRadio(JsonElement snapshot)
    {
        var radio = Member(snapshot, "Radio");
        var gps = Member(snapshot, "Gps");
        var state = navigation?.Status(gps) ?? default;
        var world = NavigationWorld(snapshot);
        var contacts = Items(Member(radio, "Contacts")).Where(item => String(item, "Id").Length != 0)
            .OrderBy(item => String(item, "Name"), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => String(item, "Id"), StringComparer.Ordinal).ToArray();
        var selected = navigation?.Selected(world);
        var signature = JsonSerializer.Serialize(new
        {
            World = world, Antenna = Bool(radio, "AntennaEnabled"), Gps = String(gps, "WorldId"),
            state.Busy, state.Text, Live = IsNavigationFrameFresh,
            Items = contacts.Select(item => new { Id = String(item, "Id"), Name = String(item, "Name"), Checked = selected?.Contains(String(item, "Id")) == true })
        });
        if (lastPageKey != "Radio|" + signature)
        {
            lastPageKey = "Radio|" + signature;
            pageContent.Content = BuildRadio(radio, gps, contacts, world, selected, state);
        }
        var units = MfdUnits.For(snapshot);
        foreach (var item in contacts)
            if (radioDistances.TryGetValue(String(item, "Id"), out var label))
                label.Text = OptionalNumber(item, "DistanceMeters") is { } distance ? units.Distance(distance) : "—";
    }

    private UIElement BuildRadio(JsonElement? radio, JsonElement? gps, JsonElement[] contacts, string world,
        HashSet<string>? selected, (bool Busy, string? Text) state)
    {
        radioDistances.Clear();
        var body = new StackPanel();
        var header = new StackPanel();
        Add(header, "RADIO", Accent, 14);
        var controls = new WrapPanel();
        var selectAll = NavigationButton("Select All Frequencies", () => SetRadioSelection(world,
            contacts.Select(item => String(item, "Id")), true));
        selectAll.IsEnabled = world.Length > 0 && contacts.Length > 0;
        controls.Children.Add(selectAll);
        var clear = NavigationButton("Uncheck All Frequencies", () =>
        {
            navigation?.ClearSelected(world);
            changed();
            DrawPage();
        });
        clear.IsEnabled = selected is { Count: > 0 };
        controls.Children.Add(clear);
        header.Children.Add(controls);
        if (state.Text != null) Add(header, state.Text, Muted, 12);
        if (Bool(radio, "AntennaEnabled") != true)
            Add(body, radio == null ? "Radio telemetry unavailable." : "Turn on a broadcasting antenna on your ship.", Muted);
        else if (contacts.Length == 0)
            Add(body, "No broadcasts in range.", Muted);
        foreach (var item in contacts)
        {
            string id = String(item, "Id");
            string name = String(item, "Name");
            var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 3) };
            var check = new CheckBox
            {
                Content = name, Foreground = Ink, IsChecked = selected?.Contains(id) == true,
                IsEnabled = world.Length > 0 && navigation != null,
                Margin = new Thickness(0, 4, 8, 0), ToolTip = "Track this frequency on Radar"
            };
            check.Click += (_, _) => SetRadioSelection(world, [id], check.IsChecked == true);
            row.Children.Add(check);
            var distance = Label("", Muted, 12);
            distance.Margin = new Thickness(0, 3, 8, 0);
            radioDistances[id] = distance;
            row.Children.Add(distance);
            var save = NavigationButton("Add GPS Location", () =>
            {
                var current = Items(Member(Member(frame, "Radio"), "Contacts"))
                    .FirstOrDefault(contact => String(contact, "Id") == id);
                if (OptionalNumber(current, "X") is not { } x ||
                    OptionalNumber(current, "Y") is not { } y ||
                    OptionalNumber(current, "Z") is not { } z) return;
                SendGps(world, "Add", name: String(current, "Name"), x: x, y: y, z: z, visible: true);
            });
            save.IsEnabled = navigation != null && String(gps, "WorldId") == world && world.Length > 0 && !state.Busy && IsNavigationFrameFresh;
            row.Children.Add(save);
            body.Children.Add(row);
        }
        return StatePanel("Radio", header, body);
    }

    private void SetRadioSelection(string world, IEnumerable<string> ids, bool enabled)
    {
        navigation?.SetSelected(world, ids, enabled);
        changed();
        DrawPage();
    }

    internal static string NavigationWorld(JsonElement? snapshot)
    {
        string world = String(snapshot, "WorldId");
        if (world.Length == 0) world = String(Member(snapshot, "Gps"), "WorldId");
        if (world.Length == 0) world = String(snapshot, "GridId").Split('/')[0];
        return Guid.TryParseExact(world, "N", out var id) && id != Guid.Empty ? id.ToString("N") : "";
    }

    private void DrawGps(JsonElement snapshot)
    {
        var gps = Member(snapshot, "Gps");
        var state = navigation?.Status(gps) ?? default;
        string world = String(gps, "WorldId");
        if (world.Length > 0 && gpsSearchWorld != world)
        {
            gpsSearchWorld = world;
            gpsQuery = "";
        }
        var points = Items(Member(gps, "Points")).ToArray();
        var sectors = Items(Member(gps, "Sectors")).Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? "").Concat(points.Select(point => String(point, "Sector")))
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var selected = navigation?.SelectedGpsSectors(world, sectors) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var signature = JsonSerializer.Serialize(new
        {
            World = world, CanAddCurrent = Member(gps, "CurrentPosition") is { ValueKind: JsonValueKind.Object },
            CanEdit = Bool(gps, "CanEdit"), FactionSharing = Bool(gps, "FactionSharing"),
            Groups = Member(gps, "Groups"), CanManageGroups = Bool(gps, "CanManageGroups"),
            Sectors = sectors, Selected = selected.OrderBy(name => name, StringComparer.Ordinal),
            Points = points.Select(point => new
            {
                Id = String(point, "Id"), Name = String(point, "Name"), Sector = String(point, "Sector"),
                X = OptionalNumber(point, "X"), Y = OptionalNumber(point, "Y"), Z = OptionalNumber(point, "Z"),
                Visible = Bool(point, "Visible"), Editable = Bool(point, "Editable"), CanShare = Bool(point, "CanShare"),
                GroupId = String(point, "GroupId"), CanGroup = Bool(point, "CanGroup")
            }),
            state.Busy, state.Text, Live = IsNavigationFrameFresh
        });
        if (lastPageKey == "GPS|" + signature) return;
        bool wasSearching = gpsSearchField?.IsKeyboardFocusWithin == true;
        int caret = gpsSearchField?.CaretIndex ?? 0;
        lastPageKey = "GPS|" + signature;
        pageContent.Content = BuildGps(gps, points, sectors, selected, state);
        if (wasSearching && gpsSearchField is { } field)
        {
            Keyboard.Focus(field);
            field.CaretIndex = Math.Min(caret, field.Text.Length);
        }
    }

    private UIElement BuildGps(JsonElement? gps, JsonElement[] points, string[] sectors, HashSet<string> selected,
        (bool Busy, string? Text) state)
    {
        var body = new StackPanel();
        var header = new StackPanel();
        Add(header, "GPS", Accent, 14);
        string world = String(gps, "WorldId");
        bool ready = navigation != null && world.Length > 0 && !state.Busy && IsNavigationFrameFresh;
        bool canEdit = ready && Bool(gps, "CanEdit") != false;
        bool factionSharing = Bool(gps, "FactionSharing") == true;
        var controls = new WrapPanel();
        var add = NavigationButton("Add GPS Point", () => EditGps(world, null));
        add.IsEnabled = canEdit;
        controls.Children.Add(add);
        var here = NavigationButton("Add Current Position", () => EditGps(world, Member(Member(frame, "Gps"), "CurrentPosition"), currentPosition: true));
        here.IsEnabled = canEdit && Member(gps, "CurrentPosition") is { ValueKind: JsonValueKind.Object };
        controls.Children.Add(here);
        var showAll = NavigationButton("Show All in Game", () => SendGps(world, "SetAllVisible", visible: true));
        showAll.IsEnabled = ready && points.Any(point => Bool(point, "Editable") == true && Bool(point, "Visible") != true);
        controls.Children.Add(showAll);
        var hideAll = NavigationButton("Hide All in Game", () => SendGps(world, "SetAllVisible", visible: false));
        hideAll.IsEnabled = ready && points.Any(point => Bool(point, "Editable") == true && Bool(point, "Visible") == true);
        controls.Children.Add(hideAll);
        header.Children.Add(controls);
        var groups = Items(Member(gps, "Groups")).ToArray();
        bool manageGroups = Bool(gps, "CanManageGroups") == true;
        if (manageGroups) header.Children.Add(GpsGroupControls(world, groups, ready));
        if (state.Text != null) Add(header, state.Text, Muted, 12);

        Add(header, "Search GPS points", Brushes.White, 12);
        var search = new TextBox
        {
            Text = gpsQuery, Foreground = Brushes.White, Background = Shell, CaretBrush = Brushes.White,
            BorderBrush = Line, Margin = new Thickness(0, 2, 0, 4), Padding = new Thickness(4, 2, 4, 2)
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search GPS points");
        gpsSearchField = search;
        header.Children.Add(search);

        var filters = new WrapPanel();
        var boxes = new List<(string? Sector, CheckBox Box)>();
        void RenderPoints() => PopulateGpsPoints(body, points, world, ready, factionSharing, search.Text.Trim(), selected, groups, manageGroups);
        void AddFilter(string? sector)
        {
            var box = new CheckBox
            {
                Content = sector ?? "All", Foreground = Brushes.White,
                IsChecked = sector == null ? selected.Count == 0 : selected.Contains(sector),
                Margin = new Thickness(0, 3, 9, 2)
            };
            boxes.Add((sector, box));
            filters.Children.Add(box);
            box.Click += (_, _) =>
            {
                if (sector == null) selected.Clear();
                else if (box.IsChecked == true) selected.Add(sector);
                else selected.Remove(sector);
                foreach (var (name, filter) in boxes)
                    filter.IsChecked = name == null ? selected.Count == 0 : selected.Contains(name);
                navigation?.SetGpsSectors(world, selected);
                changed();
                RenderPoints();
            };
        }
        AddFilter(null);
        foreach (string sector in sectors) AddFilter(sector);
        header.Children.Add(new ScrollViewer
        {
            Content = filters, MaxHeight = 88,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        search.TextChanged += (_, _) =>
        {
            gpsQuery = search.Text;
            RenderPoints();
        };
        RenderPoints();
        return StatePanel("GPS", header, body);
    }

    private void PopulateGpsPoints(StackPanel body, JsonElement[] points, string world, bool ready, bool factionSharing, string query,
        HashSet<string> selected, JsonElement[]? groups = null, bool manageGroups = false)
    {
        body.Children.Clear();
        if (points.Length == 0)
        {
            Add(body, world.Length == 0 ? "Open an SE2 world to view GPS points." : "No saved GPS points.", Muted);
            return;
        }
        bool Matches(JsonElement point) =>
            (selected.Count == 0 || selected.Contains(String(point, "Sector"))) &&
            (query.Length == 0 || String(point, "Name").Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
             String(point, "Sector").Contains(query, StringComparison.CurrentCultureIgnoreCase));
        var matches = points.Where(Matches).ToHashSet();
        var matchingGroups = matches.Select(point => String(point, "GroupId"))
            .Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var filtered = points.Where(point => matches.Contains(point) ||
            matchingGroups.Contains(String(point, "GroupId"))).ToArray();
        if (filtered.Length == 0) Add(body, "No GPS points match the current filters.", Muted);
        var groupNames = (groups ?? []).ToDictionary(group => String(group, "Id"), group => String(group, "Name"));
        foreach (var section in filtered.GroupBy(point => String(point, "GroupId")))
        {
            if (groupNames.TryGetValue(section.Key, out var groupName))
                Add(body, groupName, Accent, 13);
            foreach (var point in section)
            {
                string id = String(point, "Id");
                string name = String(point, "Name");
                bool editable = ready && id.Length > 0 && Bool(point, "Editable") == true;
                var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
                var visible = new CheckBox
                {
                    IsChecked = Bool(point, "Visible") == true, IsEnabled = editable,
                    Content = name, Foreground = Brushes.White, ToolTip = "Show or hide this point in SE2",
                    Margin = new Thickness(0, 4, 8, 0)
                };
                visible.Click += (_, _) => SendGps(world, "SetVisible", id, visible: visible.IsChecked == true);
                row.Children.Add(visible);
                if (!matches.Contains(point))
                    Add(row, "(Outside of Filter)", Brushes.Gold, 12);
                var edit = NavigationButton("Edit", () => EditGps(world, point));
                edit.IsEnabled = editable;
                row.Children.Add(edit);
                var remove = NavigationButton("Remove", () =>
                {
                    if (MessageBox.Show(this, $"Remove “{name}” from your in-game GPS?", "Remove GPS Point",
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                        SendGps(world, "Remove", id);
                });
                remove.IsEnabled = editable;
                row.Children.Add(remove);
                row.Children.Add(NavigationButton("Info", () => ShowGpsInfo(world, point)));
                if (manageGroups)
                {
                    var move = NavigationButton("Move to Group", () => ChooseGpsGroup(world, id, groups ?? [], section.Key));
                    move.IsEnabled = ready && id.Length > 0 && Bool(point, "CanGroup") == true &&
                        (groupNames.Count > 0 || section.Key.Length > 0);
                    row.Children.Add(move);
                }
                if (factionSharing)
                {
                    var share = NavigationButton("Send to Players", () =>
                    {
                        if (MessageBox.Show(this, $"Share “{name}” with your faction in SE2?", "Send to Players",
                            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                            SendGps(world, "ShareFaction", id);
                    });
                    share.ToolTip = "Share a copy with your faction using SE2’s GPS system.";
                    share.IsEnabled = ready && id.Length > 0 && Bool(point, "CanShare") == true;
                    if (Bool(point, "CanShare") != true)
                    {
                        share.ToolTip = "This GPS point is already shared or cannot be shared by SE2.";
                        ToolTipService.SetShowOnDisabled(share, true);
                    }
                    row.Children.Add(share);
                }
                body.Children.Add(row);
                string sector = String(point, "Sector");
                string coordinates = $"X {CoordinateText(point, "X")}   Y {CoordinateText(point, "Y")}   Z {CoordinateText(point, "Z")}";
                Add(body, sector.Length == 0 ? coordinates : $"{sector} · {coordinates}", Muted, 11);
            }
        }
    }

    private sealed record GpsGroupChoice(string? Id, string Name, bool Shared = false)
    {
        public string Label => Shared ? $"{Name} (Faction)" : Name;
    }

    private void ShowGpsInfo(string world, JsonElement point)
    {
        var history = navigation?.History.Read(world, point);
        string Format(DateTimeOffset? value, string fallback) => value?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? fallback;
        string sector = String(point, "Sector");
        var body = new StackPanel { Margin = new Thickness(16) };
        Add(body, String(point, "Name"), Accent, 16);
        Add(body, $"Created: {Format(history?.Created, "Unknown")}", Ink);
        Add(body, $"Sector: {(sector.Length == 0 ? "Unknown" : sector)}", Ink);
        if (history?.Created == null)
            Add(body, $"First seen by OCS: {Format(history?.FirstSeen, "Not recorded")}", Ink);
        Add(body, $"Last within 5 km: {Format(history?.LastNearby, "No recorded visit")}", Ink);
        Add(body, $"Shared: {(history?.Shared == true ? "Yes" : "No")}", Ink);
        var close = NavigationButton("Close", () => { });
        close.IsCancel = true;
        close.IsDefault = true;
        body.Children.Add(close);
        new Window
        {
            Owner = this, Title = "GPS Point Info", Width = 340, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Shell, Foreground = Ink, Content = body
        }.ShowDialog();
    }

    private static GpsGroupChoice[] EditableGpsGroups(JsonElement[] groups) => groups
        .Where(group => Bool(group, "Editable") == true)
        .Select(group => new GpsGroupChoice(String(group, "Id"), String(group, "Name"),
            Bool(group, "Shared") == true)).ToArray();

    private WrapPanel GpsGroupControls(string world, JsonElement[] groups, bool ready)
    {
        var controls = new WrapPanel();
        var create = NavigationButton("New GPS Group", () => NameGpsGroup(world, null));
        create.IsEnabled = ready;
        controls.Children.Add(create);

        var choices = EditableGpsGroups(groups);
        if (choices.Length == 0) return controls;
        var selector = new ComboBox
        {
            ItemsSource = choices, DisplayMemberPath = nameof(GpsGroupChoice.Label), SelectedIndex = 0,
            MinWidth = 110, MaxWidth = 230, Foreground = Brushes.Black, Margin = new Thickness(0, 2, 5, 2)
        };
        System.Windows.Automation.AutomationProperties.SetName(selector, "GPS group");
        controls.Children.Add(selector);
        var rename = NavigationButton("Rename Group", () =>
        {
            if (selector.SelectedItem is GpsGroupChoice choice) NameGpsGroup(world, choice);
        });
        rename.IsEnabled = ready;
        controls.Children.Add(rename);
        foreach (bool visible in new[] { true, false })
        {
            var toggle = NavigationButton(visible ? "Show Group" : "Hide Group", () =>
            {
                if (selector.SelectedItem is GpsGroupChoice choice)
                    SendGps(world, "SetGroupVisible", visible: visible, groupId: choice.Id);
            });
            toggle.IsEnabled = ready;
            controls.Children.Add(toggle);
        }
        return controls;
    }

    private void NameGpsGroup(string world, GpsGroupChoice? group)
    {
        var name = new TextBox { Text = group?.Name ?? "",
            MaxLength = 100, Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(name, "GPS group name");
        ConfirmGpsGroup(group == null ? "New GPS Group" : "Rename GPS Group", name, () =>
            name.Text.Trim() is { Length: > 0 } text &&
            SendGps(world, group == null ? "CreateGroup" : "RenameGroup", name: text, groupId: group?.Id));
    }

    private void ChooseGpsGroup(string world, string id, JsonElement[] groups, string current)
    {
        var choices = new[] { new GpsGroupChoice(null, "Ungrouped") }.Concat(EditableGpsGroups(groups)).ToArray();
        var selector = new ComboBox
        {
            ItemsSource = choices, DisplayMemberPath = nameof(GpsGroupChoice.Label),
            SelectedItem = choices.FirstOrDefault(choice => choice.Id == current) ?? choices[0],
            Foreground = Brushes.Black, Margin = new Thickness(0, 0, 0, 8)
        };
        System.Windows.Automation.AutomationProperties.SetName(selector, "Destination GPS group");
        ConfirmGpsGroup("Move to GPS Group", selector, () => selector.SelectedItem is GpsGroupChoice choice &&
            SendGps(world, "SetGroup", id, groupId: choice.Id));
    }

    private void ConfirmGpsGroup(string title, FrameworkElement editor, Func<bool> save)
    {
        var body = new StackPanel { Margin = new Thickness(14) };
        var dialog = new Window
        {
            Owner = this, Title = title, Width = 330, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Shell, Foreground = Ink
        };
        body.Children.Add(editor);
        var buttons = new WrapPanel();
        var apply = NavigationButton("Apply", () =>
        {
            if (save()) dialog.DialogResult = true;
        });
        apply.IsDefault = true;
        buttons.Children.Add(apply);
        var cancel = NavigationButton("Cancel", () => { });
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        body.Children.Add(buttons);
        dialog.Content = body;
        dialog.Loaded += (_, _) => editor.Focus();
        dialog.ShowDialog();
    }

    private static string CoordinateText(JsonElement? item, string axis) =>
        OptionalNumber(item, axis)?.ToString("G", CultureInfo.CurrentCulture) ?? "";

    private void EditGps(string world, JsonElement? point, bool currentPosition = false)
    {
        string id = String(point, "Id");
        var dialog = new Window
        {
            Owner = this, Title = id.Length == 0 ? "Add GPS Point" : "Edit GPS Point", Width = 340,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Shell, Foreground = Ink
        };
        var panel = new StackPanel { Margin = new Thickness(14) };
        TextBox Field(string title, string text, int maxLength)
        {
            Add(panel, title, Ink, 12);
            var field = new TextBox { Text = text, Margin = new Thickness(0, 0, 0, 6), MaxLength = maxLength };
            panel.Children.Add(field);
            return field;
        }
        var name = Field("Name", currentPosition ? "Current Position" : String(point, "Name"), 100);
        var x = currentPosition ? null : Field("X", CoordinateText(point, "X"), 32);
        var y = currentPosition ? null : Field("Y", CoordinateText(point, "Y"), 32);
        var z = currentPosition ? null : Field("Z", CoordinateText(point, "Z"), 32);
        if (currentPosition) Add(panel, "SE2 captures your position when you save.", Muted, 12);
        var error = Label("", Amber, 12);
        panel.Children.Add(error);
        var save = NavigationButton("Save to SE2", () =>
        {
            string title = name.Text.Trim();
            if (title.Length == 0)
            {
                error.Text = "Enter a GPS point name.";
                return;
            }
            bool queued;
            if (currentPosition)
                queued = SendGps(world, "AddCurrent", name: title, visible: true);
            else
            {
                if (!Coordinate(x!.Text, out double a) || !Coordinate(y!.Text, out double b) ||
                    !Coordinate(z!.Text, out double c))
                {
                    error.Text = "Enter valid X, Y, and Z coordinates.";
                    return;
                }
                queued = SendGps(world, id.Length == 0 ? "Add" : "Edit", id, title, a, b, c,
                    visible: id.Length == 0 ? true : null);
            }
            if (queued) dialog.DialogResult = true;
            else error.Text = "GPS is temporarily unavailable. Check the GPS panel and try again.";
        });
        save.IsDefault = true;
        panel.Children.Add(save);
        panel.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 4, 0, 0) });
        dialog.Content = panel;
        dialog.Loaded += (_, _) => name.Focus();
        dialog.ShowDialog();
    }

    private static bool Coordinate(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value);

    private bool IsNavigationFrameFresh => connection.StartsWith("Connected", StringComparison.Ordinal) &&
        connection != "Connected · Holding last data";

    private bool SendGps(string world, string action, string? id = null, string? name = null,
        double? x = null, double? y = null, double? z = null, bool? visible = null, string? groupId = null)
    {
        var gps = Member(frame, "Gps");
        if (!IsNavigationFrameFresh || String(gps, "WorldId") != world) return false;
        bool queued = navigation?.Send(gps, action, id, name, x, y, z, visible, groupId) == true;
        DrawPage();
        return queued;
    }

    private static Button NavigationButton(string text, Action onClick)
    {
        var button = new Button
        {
            Content = text, Foreground = Ink, Background = Line, BorderBrush = Line,
            Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 2, 5, 2)
        };
        button.Click += (_, _) => onClick();
        return button;
    }
}
