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

    internal static Button NavigationButton(string text, Action onClick)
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
