using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private readonly MfdNavigation? navigation;
    private readonly Dictionary<string, TextBlock> radioDistances = new(StringComparer.Ordinal);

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
        var signature = JsonSerializer.Serialize(new
        {
            World = String(gps, "WorldId"), CanAddCurrent = Member(gps, "CurrentPosition") is { ValueKind: JsonValueKind.Object },
            Points = Member(gps, "Points"), state.Busy, state.Text, Live = IsNavigationFrameFresh
        });
        if (lastPageKey == "GPS|" + signature) return;
        lastPageKey = "GPS|" + signature;
        pageContent.Content = BuildGps(gps, state);
    }

    private UIElement BuildGps(JsonElement? gps, (bool Busy, string? Text) state)
    {
        var body = new StackPanel();
        var header = new StackPanel();
        Add(header, "GPS", Accent, 14);
        string world = String(gps, "WorldId");
        bool ready = navigation != null && world.Length > 0 && !state.Busy && IsNavigationFrameFresh;
        var controls = new WrapPanel();
        var add = NavigationButton("Add GPS Point", () => EditGps(world, null));
        add.IsEnabled = ready;
        controls.Children.Add(add);
        var here = NavigationButton("Add Current Position", () => EditGps(world, Member(Member(frame, "Gps"), "CurrentPosition"), currentPosition: true));
        here.IsEnabled = ready && Member(gps, "CurrentPosition") is { ValueKind: JsonValueKind.Object };
        controls.Children.Add(here);
        header.Children.Add(controls);
        if (state.Text != null) Add(header, state.Text, Muted, 12);
        var points = Items(Member(gps, "Points")).ToArray();
        if (points.Length == 0)
            Add(body, world.Length == 0 ? "Open a saved single-player world to manage GPS points." : "No saved GPS points.", Muted);
        foreach (var point in points)
        {
            string id = String(point, "Id");
            string name = String(point, "Name");
            bool editable = ready && id.Length > 0 && Bool(point, "Editable") == true;
            var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            var visible = new CheckBox
            {
                IsChecked = Bool(point, "Visible") == true, IsEnabled = editable,
                Content = name, Foreground = Ink, ToolTip = "Show or hide this point in SE2",
                Margin = new Thickness(0, 4, 8, 0)
            };
            visible.Click += (_, _) => SendGps(world, "SetVisible", id, visible: visible.IsChecked == true);
            row.Children.Add(visible);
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
            body.Children.Add(row);
            Add(body, $"X {CoordinateText(point, "X")}   Y {CoordinateText(point, "Y")}   Z {CoordinateText(point, "Z")}", Muted, 11);
        }
        return StatePanel("GPS", header, body);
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
        double? x = null, double? y = null, double? z = null, bool? visible = null)
    {
        var gps = Member(frame, "Gps");
        if (!IsNavigationFrameFresh || String(gps, "WorldId") != world) return false;
        bool queued = navigation?.Send(gps, action, id, name, x, y, z, visible) == true;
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
