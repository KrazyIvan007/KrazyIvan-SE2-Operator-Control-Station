using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed record GameAction(Guid Id, string Name, string Type)
{
    public string Token => "game:" + Id.ToString("D");
    public string Label => $"SE2 / {Name} · {Type}";
}

internal static class GameActions
{
    public static IReadOnlyList<GameAction> Available { get; private set; } = [];
    public static string Build { get; private set; } = "";

    public static void Scan()
    {
        var game = Installation.GameFolder();
        Build = FileVersionInfo.GetVersionInfo(Path.Combine(game, "Game2.Simulation.dll")).FileVersion ?? "";
        var mainMenu = Path.Combine(Directory.GetParent(game)!.FullName, "GameData", "Vanilla", "Content", "MainMenuData");
        var actions = new Dictionary<Guid,GameAction>();
        var cockpit = new HashSet<Guid>();
        var flightCategories = new HashSet<Guid>();
        var categories = new Dictionary<Guid,Guid>();
        foreach (var path in Directory.EnumerateFiles(mainMenu, "*.def", SearchOption.AllDirectories))
        {
            var json = File.ReadAllText(path);
            if (!json.Contains("InputActionDefinitionObjectBuilder", StringComparison.Ordinal) &&
                !json.Contains("InputContextDefinitionObjectBuilder", StringComparison.Ordinal) &&
                !json.Contains("ActionCategoryDefinitionObjectBuilder", StringComparison.Ordinal)) continue;
            try
            {
                var entry = JsonNode.Parse(json);
                if ((string?)entry?["$Type"] is not string type) continue;
                var data = entry["$Value"];
                if (type.EndsWith(".InputContextDefinitionObjectBuilder", StringComparison.Ordinal) &&
                    Path.GetFileNameWithoutExtension(path) is "CockpitMovementContext" or "CockpitUtilityContext" or "TurretMovementContext")
                    cockpit.UnionWith(Se2Bindings.ContextActionIds(data));
                if (type.EndsWith(".ActionCategoryDefinitionObjectBuilder", StringComparison.Ordinal) &&
                    (string?)data?["DisplayName"] is "GridControls" or "MovementFlightControls" &&
                    Guid.TryParse((string?)data?["Guid"], out var categoryId)) flightCategories.Add(categoryId);
                if (!type.EndsWith(".InputActionDefinitionObjectBuilder",StringComparison.Ordinal)) continue;
                if (!Guid.TryParse((string?)data?["Guid"], out var id) || (string?)data?["ExpectedInputType"] is not string kind
                    || kind is not ("Digital" or "Analog" or "Pointer")) continue;
                var name = (string?)data?["Name"];
                if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                actions.TryAdd(id, new(id,name,kind));
                if (Guid.TryParse((string?)data?["Category"], out var category)) categories[id] = category;
            }
            catch (System.Text.Json.JsonException) { }
        }
        Available = actions.Values.OrderBy(a=>a.Name).ThenBy(a=>a.Id).ToArray();
        // Shared camera and UI contexts also work on foot. Only explicit seat controls
        // and grid/flight categories need the Boost warning.
        cockpit.UnionWith(categories.Where(pair => flightCategories.Contains(pair.Value)).Select(pair => pair.Key));
        FlightActions = cockpit;
        duplicateLabels = Available.GroupBy(a=>a.Label).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
    }

    internal static IReadOnlySet<Guid> FlightActions { get; private set; } = new HashSet<Guid>();

    private static HashSet<string> duplicateLabels = [];
    // Preserve legacy button tokens as +1, while keeping continuous axes unsigned.
    internal static string ButtonToken(string token) =>
        token.StartsWith("game:",StringComparison.Ordinal) && Available.Any(a=>a.Type=="Analog" && a.Token==token)
            ? token + ":+1" : token;
    internal static string Stored(string token) => token.StartsWith("game:", StringComparison.Ordinal)
        && token.EndsWith(":+1", StringComparison.Ordinal) ? token[..^3] : token;

    private static string Direction(GameAction action, bool negative)
    {
        string sign = negative ? "(-1)" : "(+1)";
        if (action.Name == "SelectAdjacentTile")
            return $"SE2 / Toolbar {(negative ? "Right" : "Left")} {sign} · SelectAdjacentTile · Analog";
        return $"{Label(action)} {sign}";
    }

    internal static IEnumerable<string> Choices(bool axis)
    {
        foreach (var action in Available)
        {
            if (axis || action.Type!="Analog") yield return Label(action);
            else
            {
                yield return Direction(action,false);
                yield return Direction(action,true);
            }
        }
    }

    private static string NativeToken(string label)
    {
        if (!label.StartsWith("SE2 / ",StringComparison.Ordinal)) return label;
        foreach (var action in Available)
        {
            if (label==Label(action)) return action.Token;
            if (action.Type!="Analog") continue;
            if (label==Direction(action,false)) return action.Token;
            if (label==Direction(action,true)) return action.Token + ":-1";
        }
        return label;
    }
    private static string Label(GameAction action) => !duplicateLabels.Contains(action.Label)
        ? action.Label : $"{action.Label} [{action.Id.ToString("N")[..8]}]";
    public static string Display(string value)
    {
        if (ShipControls.Labels.TryGetValue(value,out var ship)) return ship;
        if (value.StartsWith("custom:",StringComparison.Ordinal)) return "Custom / " + value[7..];
        if (value=="TobiiRecenter") return "Head tracking · Recenter (Tobii / TrackIR)";
        if (value=="TobiiToggle") return "Head tracking · Toggle on/off (Tobii / TrackIR)";
        if (value=="ToggleSpeedLimit") return "Toggle Speed Limiter (Control Seat / Cockpit)";
        if (value=="Power") return "Toggle Grid Power On/Off";
        if (value=="GridPowerOn") return "Toggle Grid Power On";
        if (value=="GridPowerOff") return "Toggle Grid Power Off";
        if (value=="ThirdPersonZoomIn") return "Camera Distance: Zoom in (Alt + wheel up)";
        if (value=="ThirdPersonZoomOut") return "Camera Distance: Zoom out (Alt + wheel down)";
        if (!value.StartsWith("game:", StringComparison.Ordinal)) return value;
        bool signed=value.EndsWith(":-1",StringComparison.Ordinal) || value.EndsWith(":+1",StringComparison.Ordinal);
        string raw=signed ? value[..^3] : value;
        var action = Available.FirstOrDefault(a=>a.Token==raw);
        if (action==null || signed && action.Type!="Analog") return $"Unavailable in this SE2 build ({value[5..]})";
        return signed ? Direction(action,value[^2]=='-') : Label(action);
    }
        public static string Token(string label) => label switch
    {
        _ when label.StartsWith("Custom / ",StringComparison.Ordinal) => "custom:" + label[9..],
        "Tobii · Recenter" or "Head tracking · Recenter (Tobii / TrackIR)" => "TobiiRecenter",
        "Tobii · Toggle on/off" or "Head tracking · Toggle on/off (Tobii / TrackIR)" => "TobiiToggle",
        "Toggle Speed Limiter (Control Seat / Cockpit)" => "ToggleSpeedLimit",
        "Toggle Grid Power On/Off" => "Power",
        "Toggle Grid Power On" => "GridPowerOn",
        "Toggle Grid Power Off" => "GridPowerOff",
        "Camera Distance: Zoom in (Alt + wheel up)" => "ThirdPersonZoomIn",
        "Camera Distance: Zoom out (Alt + wheel down)" => "ThirdPersonZoomOut",
        _ => ShipControls.Labels.FirstOrDefault(pair=>pair.Value==label).Key ?? NativeToken(label)
    };
}


