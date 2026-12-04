using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

internal sealed record Se2Binding(string Section,string Action,string Primary,string Secondary,string Assignment);

internal sealed record Se2Bindings(string[] Sections,Se2Binding[] Rows,int CustomCount,string Culture)
{
    public static Se2Bindings Read(string? savedControls = null)
    {
        var game = Installation.GameFolder();
        var data = Path.Combine(Directory.GetParent(game)!.FullName,"GameData","Vanilla","Content","MainMenuData");
        var input = Path.Combine(data,"Input");
        var options = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SpaceEngineers2","AppData","EngineOptions");
        var culturePath = Path.Combine(options,"LocalizationOptionsPart");
        var culture = File.Exists(culturePath)
            ? (string?)Value(culturePath)?["PreferredCulture"] ?? "en-US" : "en-US";
        var strings = new Dictionary<string,string>();
        var languages = Directory.EnumerateDirectories(Path.Combine(data,"Texts")).Select(Path.GetFileName)
            .Where(language => language == "en-US" || language == culture).OrderBy(language => language != "en-US");
        foreach (var language in languages)
            foreach (var file in new[]{"ControlsTexts","HelpScreenTexts","KeyCodes"})
            {
                var suffix = language == "en-US" ? "" : "-" + language;
                var path = Path.Combine(data,"Texts",language!,file + suffix + ".loc-texts");
                if (!File.Exists(path)) continue;
                foreach (var item in JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))!)
                    strings[item.Key] = item.Value;
            }

        string Translate(string key) => strings.GetValueOrDefault(key,key);
        var categories = Directory.EnumerateFiles(Path.Combine(input,"Categories"),"*.def").Select(Value)
            .Where(item => item?["Guid"] != null && item["DisplayName"] != null)
            .ToDictionary(item => (string)item!["Guid"]!,item => Translate((string)item!["DisplayName"]!));
        var order = Value(Path.Combine(input,"Categories","ActionCategoryConfiguration.def"))?["OrderedControlCategories"];
        var categoryOrder = ListItems(order).Select(item => (string)item!).Where(categories.ContainsKey).ToArray();
        var defaults = Value(Path.Combine(input,"ActionControlMapping.def"))?["ControlsPerAction"] as JsonObject
            ?? throw new InvalidDataException("SE2's default controls could not be read.");
        savedControls ??= Path.Combine(options,"CustomizedControlsOptionsPart");
        var customItems = File.Exists(savedControls)
            ? Value(savedControls)?["CustomizedControls"] ?? throw new InvalidDataException("SE2's saved controls use an unknown format.")
            : null;
        var custom = ListItems(customItems).OfType<JsonObject>().Where(item => item["Action"] != null)
            .ToDictionary(item => Guid.Parse((string)item["Action"]!));
        string FormatControl(JsonNode? control)
        {
            if (control == null) return "";
            control = control["$Value"] ?? control;
            if (control["MainInput"] is { } main)
                return string.Join(" + ",ListItems(control["Modifiers"]).Append(main).Select(FormatControl).Where(text => text.Length != 0));
            if (control["PositiveControl"] != null || control["NegativeControl"] != null)
                return string.Join(" / ",new[]{FormatControl(control["PositiveControl"]),FormatControl(control["NegativeControl"])}
                    .Where(text => text.Length != 0));
            var inputId = (string?)control["InputId"] ?? "";
            var parts = inputId.Split("::",2);
            if (parts.Length != 2) return inputId;
            var key = parts[1];
            return parts[0] switch
            {
                "Keyboard" => strings.GetValueOrDefault("KeyCode_" + key,key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1]) ? key[1..] : key),
                "Mouse" => key switch
                {
                    "VerticalWheel" => "Mouse wheel", "HorizontalWheel" => "Horizontal mouse wheel", "Position" => "Mouse movement",
                    _ => "Mouse " + key
                },
                _ => inputId
            };
        }

        var actions = GameActions.Available.ToDictionary(action => action.Id);
        var rows = new List<Se2Binding>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(input,"Inputs"),"*.def",SearchOption.AllDirectories))
        {
            var action = Value(path);
            var section = (string?)action?["Category"];
            if (section == null || !categories.TryGetValue(section,out var caption) || !categoryOrder.Contains(section)
                || !Guid.TryParse((string?)action?["Guid"],out var id) || !actions.TryGetValue(id,out var entry)
                || (string?)action?["DisplayName"] is not { Length: > 0 } label) continue;
            var controls = custom.TryGetValue(id,out var saved)
                ? new[]{saved["PrimaryControl"],saved["SecondaryControl"]}
                : ListItems(defaults[id.ToString("D")] ?? action!["DefaultInputControls"]).ToArray();
            var assignment = GameActions.Display(entry.Token);
            rows.Add(new(caption,Translate(label),FormatControl(controls.ElementAtOrDefault(0)),
                string.Join(" / ",controls.Skip(1).Select(FormatControl).Where(text => text.Length != 0)),assignment));
        }
        if (rows.Count == 0) throw new InvalidDataException("No entries were found in SE2's Controls sections.");
        var sections = categoryOrder.Select(id => categories[id]).Distinct().ToArray();
        return new(sections,rows.OrderBy(row => Array.IndexOf(sections,row.Section)).ThenBy(row => row.Action).ToArray(),custom.Count,culture);
    }

    private static JsonNode? Value(string path) => JsonNode.Parse(File.ReadAllText(path))?["$Value"];

    private static IEnumerable<JsonNode?> ListItems(JsonNode? node)
    {
        if (node is JsonArray array) return array;
        if (node is not JsonObject wrapped) return [];
        if (wrapped["Changed"] is JsonArray changes)
            return changes.OfType<JsonObject>().OrderBy(item => (int?)item["Index"]).Select(item => item["Value"]);
        return wrapped["Items"] as JsonArray ?? throw new InvalidDataException("SE2's controls list uses an unknown format.");
    }
}
