using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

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
    private static string Label(GameAction action) => !duplicateLabels.Contains(action.Label)
        ? action.Label : $"{action.Label} [{action.Id.ToString("N")[..8]}]";
    public static string Display(string value)
    {
        if (value=="TobiiRecenter") return "Head tracking · Recenter (Tobii / TrackIR)";
        if (value=="TobiiToggle") return "Head tracking · Toggle on/off (Tobii / TrackIR)";
        if (value=="Power") return "Toggle Grid Power On/Off";
        if (value=="GridPowerOn") return "Toggle Grid Power On";
        if (value=="GridPowerOff") return "Toggle Grid Power Off";
        if (value=="ThirdPersonZoomIn") return "Camera Distance: Zoom in (Alt + wheel up)";
        if (value=="ThirdPersonZoomOut") return "Camera Distance: Zoom out (Alt + wheel down)";
        if (!value.StartsWith("game:", StringComparison.Ordinal)) return value;
        var action = Available.FirstOrDefault(a=>a.Token==value);
        return action == null ? $"Unavailable in this SE2 build ({value[5..]})" : Label(action);
    }
        public static string Token(string label) => label switch
    {
        "Tobii · Recenter" or "Head tracking · Recenter (Tobii / TrackIR)" => "TobiiRecenter",
        "Tobii · Toggle on/off" or "Head tracking · Toggle on/off (Tobii / TrackIR)" => "TobiiToggle",
        "Toggle Grid Power On/Off" => "Power",
        "Toggle Grid Power On" => "GridPowerOn",
        "Toggle Grid Power Off" => "GridPowerOff",
        "Camera Distance: Zoom in (Alt + wheel up)" => "ThirdPersonZoomIn",
        "Camera Distance: Zoom out (Alt + wheel down)" => "ThirdPersonZoomOut",
        _ => Available.FirstOrDefault(a=>label.StartsWith("SE2 / ",StringComparison.Ordinal) && Label(a)==label)?.Token ?? label
    };
}


