using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

[Flags]
internal enum Se2ControlContext { None = 0, OnFoot = 1, Flight = 2, Building = 4, Spectator = 8, Map = 16, Menus = 32,
    TerrainEditing = 64, GridEditing = 128, Gameplay = OnFoot | Flight | Building | Spectator | TerrainEditing | GridEditing }

internal sealed record Se2Binding(Guid Id, string Section, string Action, string Primary, string Secondary,
    string Assignment, string InputKind, JsonNode?[] Controls, Se2ControlContext Contexts, string[] StockInputs)
{
    public bool HasDuplicate { get; internal set; }
    public string SearchAliases { get; init; } = "";
}

internal sealed record Se2Bindings(string[] Sections,Se2Binding[] Rows,int CustomCount,string Culture)
{
    internal static string OptionsPath => Path.Combine(App.DataHome,
        "SpaceEngineers2", "AppData", "EngineOptions");
    internal static string ControlsPath => Path.Combine(OptionsPath, "CustomizedControlsOptionsPart");
    private static string PendingPath => Path.Combine(Profile.Root, "native-keybinds-pending.json");
    private static string ReceiptPath => Path.Combine(Profile.Root, "native-keybinds-applied.txt");
    private sealed record PendingControls(string? Original, string Updated, string? Id = null);

    internal static bool GameRunning()
    {
        var processes = Process.GetProcessesByName("SpaceEngineers2");
        foreach (var process in processes) process.Dispose();
        return processes.Length != 0;
    }

    internal static string? CurrentText() => File.Exists(ControlsPath) ? File.ReadAllText(ControlsPath) : null;

    internal static (string? Original, string? Updated) LoadForEditing()
    {
        var pending = ReadPending();
        return pending == null ? (CurrentText(), null) : (pending.Original, pending.Updated);
    }

    private static PendingControls? ReadPending() => File.Exists(PendingPath)
        ? JsonSerializer.Deserialize<PendingControls>(File.ReadAllText(PendingPath)) : null;

    internal static void DiscardPending() => File.Delete(PendingPath);

    internal static bool Save(string? original, string updated)
    {
        Directory.CreateDirectory(Profile.Root);
        var temp = PendingPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new PendingControls(original, updated, Guid.NewGuid().ToString("D"))));
        File.Move(temp, PendingPath, overwrite: true);
        return ApplyPending();
    }

    internal static bool ApplyPending()
    {
        if (!File.Exists(PendingPath)) return false;
        var pending = ReadPending()!;
        if (pending.Id != null && File.Exists(ReceiptPath) && File.ReadAllText(ReceiptPath).Trim() == pending.Id)
        {
            File.Delete(PendingPath);
            File.Delete(ReceiptPath);
            return true;
        }
        if (GameRunning()) return false;
        var current = CurrentText();
        if (current == pending.Updated)
        {
            File.Delete(PendingPath);
            return true;
        }
        if (current != pending.Original)
            throw new IOException("SE2's controls changed after this edit was started. Reopen the editor to review the saved draft.");
        Directory.CreateDirectory(OptionsPath);
        var temporary = ControlsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, pending.Updated);
            if (GameRunning()) return false;
            if (current == null) File.Move(temporary, ControlsPath);
            else File.Replace(temporary, ControlsPath, Path.Combine(Profile.Root, "native-keybinds-previous.json"));
            if (CurrentText() != pending.Updated)
                throw new IOException("Could not verify the saved changes in SE2's controls file.");
            File.Delete(PendingPath);
            return true;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal record Duplicate(string Input, Se2Binding[] Actions, Se2ControlContext Contexts);

    internal static Se2ControlContext SharedContexts(Se2Binding first, Se2Binding second, string? input = null) =>
        first.Id == second.Id || input != null &&
        first.StockInputs.Contains(input, StringComparer.OrdinalIgnoreCase) &&
        second.StockInputs.Contains(input, StringComparer.OrdinalIgnoreCase)
            ? Se2ControlContext.None : first.Contexts & second.Contexts;

    internal static bool CanEditNativeButtonSlot(Se2Binding row, int slot)
    {
        if (row.Controls.Length > 2 || row.InputKind is not ("Digital" or "Analog")) return false;
        var selected = row.Controls.ElementAtOrDefault(slot);
        if (row.InputKind == "Digital")
            return selected == null || (ControlName(selected) is "DigitalControl" or "DigitalCompositeInputControl" &&
                InputSignatures(selected).All(signature => signature.Split(" + ").All(IsKeyboardOrMouse)));
        return AnalogButtonTemplate(selected ?? row.Controls.ElementAtOrDefault(1 - slot)) != null;
    }

    internal static JsonObject NativeButtonControl(Se2Binding row, int slot, string inputId, IEnumerable<string> modifiers)
    {
        const string prefix = "VRage:Keen.VRage.Input.";
        JsonObject Digital(string input) => new()
        {
            ["$Type"] = prefix + "DigitalControl",
            ["Input"] = input
        };
        var main = row.InputKind == "Analog"
            ? (JsonObject)(ToSavedControl(AnalogButtonTemplate(row.Controls.ElementAtOrDefault(slot) ??
                row.Controls.ElementAtOrDefault(1 - slot)))
                ?? throw new InvalidOperationException("This action does not use a single keyboard or mouse button."))
            : Digital(inputId);
        main["Input"] = inputId;
        var keys = new JsonArray(modifiers.Select(key => Digital("Keyboard::" + key)).ToArray());
        return keys.Count == 0 ? main : new JsonObject
        {
            ["$Type"] = prefix + (row.InputKind == "Analog" ? "AnalogCompositeInputControl" : "DigitalCompositeInputControl"),
            ["_mainInput"] = main,
            ["_modifiers"] = keys
        };
    }

    private static JsonNode? AnalogButtonTemplate(JsonNode? control)
    {
        var value = control?["$Value"] ?? control;
        if (ControlName(control) == "AnalogCompositeInputControl")
            return AnalogButtonTemplate(value?["MainInput"] ?? value?["_mainInput"]);
        return ControlName(control) == "DigitalToAnalogControl" && (string?)(value?["InputId"] ?? value?["Input"]) is { } input &&
            IsKeyboardOrMouse(input) ? control : null;
    }

    private static bool IsKeyboardOrMouse(string input) =>
        input.StartsWith("Keyboard::", StringComparison.Ordinal) || input.StartsWith("Mouse::", StringComparison.Ordinal);

    private static string? ControlName(JsonNode? control)
    {
        string? name = ((string?)control?["$Type"])?.Split('.').Last();
        return name?.EndsWith("Builder", StringComparison.Ordinal) == true ? name[..^7] : name;
    }

    private static JsonNode? ToSavedControl(JsonNode? control)
    {
        if (control == null) return null;
        if ((string?)control["$Type"] is not { } type || !type.EndsWith("Builder", StringComparison.Ordinal))
            return control.DeepClone();
        var value = control["$Value"] as JsonObject ?? (JsonObject)control;
        var saved = new JsonObject { ["$Type"] = type[..^7] };
        foreach (var property in value)
        {
            switch (property.Key)
            {
                case "$Type": break;
                case "InputId": saved["Input"] = property.Value?.DeepClone(); break;
                case "MainInput": saved["_mainInput"] = ToSavedControl(property.Value); break;
                case "Modifiers": saved["_modifiers"] = new JsonArray(ListItems(property.Value).Select(ToSavedControl).ToArray()); break;
                case "PositiveControl":
                case "NegativeControl": saved[property.Key] = ToSavedControl(property.Value); break;
                default: saved[property.Key] = property.Value?.DeepClone(); break;
            }
        }
        return saved;
    }

    internal Duplicate[] Duplicates() => Rows.SelectMany(row => row.Controls.SelectMany(InputSignatures)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(input => (Input: input, Row: row)))
        .GroupBy(entry => entry.Input, StringComparer.OrdinalIgnoreCase)
        .SelectMany(group =>
        {
            var actions = group.Select(item => item.Row).ToArray();
            return actions.SelectMany((first, index) => actions.Skip(index + 1)
                .Select(second => new Duplicate(group.Key, [first, second], SharedContexts(first, second, group.Key))))
                .Where(duplicate => duplicate.Contexts != Se2ControlContext.None);
        })
        .OrderBy(duplicate => duplicate.Input).ToArray();

    internal static IEnumerable<string> InputSignatures(JsonNode? control)
    {
        if (control == null) yield break;
        control = control["$Value"] ?? control;
        if ((control["MainInput"] ?? control["_mainInput"]) is { } main)
        {
            var modifiers = ListItems(control["Modifiers"] ?? control["_modifiers"]).SelectMany(InputSignatures).Order(StringComparer.OrdinalIgnoreCase);
            foreach (var input in InputSignatures(main))
                yield return string.Join(" + ", modifiers.Append(input));
        }
        else if ((control["InputId"] ?? control["Input"]) is JsonValue value && value.TryGetValue<string>(out var input) &&
                 input.Length > 0) yield return input;
        else
        {
            foreach (var axisInput in InputSignatures(control["PositiveControl"]).Concat(InputSignatures(control["NegativeControl"])))
                yield return axisInput;
        }
    }

    public static Se2Bindings Read(string? savedControls = null,string? gameFolder=null)
    {
        var game = gameFolder ?? Installation.GameFolder();
        var data = Path.Combine(Directory.GetParent(game)!.FullName,"GameData","Vanilla","Content","MainMenuData");
        var input = Path.Combine(data,"Input");
        var options = OptionsPath;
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
        var categoryDefinitions = Directory.EnumerateFiles(Path.Combine(input,"Categories"),"*.def").Select(Value)
            .Where(item => item?["Guid"] != null && item["DisplayName"] != null)
            .ToDictionary(item => (string)item!["Guid"]!,item => (string)item!["DisplayName"]!);
        var categories = categoryDefinitions.ToDictionary(item => item.Key, item => Translate(item.Value));
        var order = Value(Path.Combine(input,"Categories","ActionCategoryConfiguration.def"))?["OrderedControlCategories"];
        var categoryOrder = ListItems(order).Select(item => (string)item!).Where(categories.ContainsKey).ToArray();
        var defaults = Value(Path.Combine(input,"ActionControlMapping.def"))?["ControlsPerAction"] as JsonObject
            ?? throw new InvalidDataException("SE2's default controls could not be read.");
        savedControls ??= ControlsPath;
        var customItems = File.Exists(savedControls)
            ? Value(savedControls)?["CustomizedControls"] ?? throw new InvalidDataException("SE2's saved controls use an unknown format.")
            : null;
        var custom = ListItems(customItems).OfType<JsonObject>().Where(item => item["Action"] != null)
            .ToDictionary(item => Guid.Parse((string)item["Action"]!));
        string FormatControl(JsonNode? control)
        {
            if (control == null) return "";
            control = control["$Value"] ?? control;
            if ((control["MainInput"] ?? control["_mainInput"]) is { } main)
                return string.Join(" + ",ListItems(control["Modifiers"] ?? control["_modifiers"]).Append(main).Select(FormatControl).Where(text => text.Length != 0));
            if (control["PositiveControl"] != null || control["NegativeControl"] != null)
                return string.Join(" / ",new[]{FormatControl(control["PositiveControl"]),FormatControl(control["NegativeControl"])}
                    .Where(text => text.Length != 0));
            var inputId = (control["InputId"] ?? control["Input"]) is JsonValue value && value.TryGetValue<string>(out var input) ? input : "";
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
        var contexts = ReadContexts(input);
        var rows = new List<Se2Binding>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(input,"Inputs"),"*.def",SearchOption.AllDirectories))
        {
            var action = Value(path);
            var section = (string?)action?["Category"];
            if (section == null || !categories.TryGetValue(section,out var caption) || !categoryOrder.Contains(section)
                || !Guid.TryParse((string?)action?["Guid"],out var id) || !actions.TryGetValue(id,out var entry)
                || (string?)action?["DisplayName"] is not { Length: > 0 } label) continue;
            var stockControls = ListItems(defaults[id.ToString("D")] ?? action!["DefaultInputControls"]).ToArray();
            var controls = custom.TryGetValue(id,out var saved)
                ? new[]{saved["PrimaryControl"],saved["SecondaryControl"]}
                : stockControls;
            var assignment = GameActions.Display(entry.Token);
            rows.Add(new(id, caption,Translate(label),FormatControl(controls.ElementAtOrDefault(0)),
                string.Join(" / ",controls.Skip(1).Select(FormatControl).Where(text => text.Length != 0)),assignment,
                (string?)action?["ExpectedInputType"] ?? "", controls,
                entry.Name is "MapScreen" or "ToggleUIVisibility"
                    ? Se2ControlContext.Gameplay | contexts.GetValueOrDefault(id)
                    : contexts.GetValueOrDefault(id, CategoryContext(categoryDefinitions[section])),
                stockControls.SelectMany(InputSignatures).ToArray())
                { SearchAliases = NativeBindingSearch.Aliases(entry.Name) });
        }
        // The settings dialog only lists visible entries. Review also needs hidden actions
        // such as paint, plus new actions added before the next desktop catalog update.
        if(gameFolder!=null)
        {
            var seen=rows.Select(row=>row.Id).ToHashSet();
            foreach(var path in Directory.EnumerateFiles(Path.Combine(input,"Inputs"),"*.def",SearchOption.AllDirectories))
            {
                var a=Value(path);
                if(!Guid.TryParse((string?)a?["Guid"],out var id) || !seen.Add(id))continue;
                var stock=ListItems(defaults[id.ToString("D")] ?? a!["DefaultInputControls"]).ToArray();
                var effective=custom.TryGetValue(id,out var saved)?new[]{saved["PrimaryControl"],saved["SecondaryControl"]}:stock;
                if(effective.Length==0)continue;
                var name=Path.GetFileNameWithoutExtension(path);
                rows.Add(new(id,"SE2",name,"","",name,"Digital",effective,contexts.GetValueOrDefault(id),stock.SelectMany(InputSignatures).ToArray()));
            }
        }
        if (rows.Count == 0) throw new InvalidDataException("No entries were found in SE2's Controls sections.");
        var sections = categoryOrder.Select(id => categories[id]).Distinct().ToArray();
        var result = new Se2Bindings(sections, rows.OrderBy(row => Array.IndexOf(sections,row.Section))
            .ThenBy(row => row.Action).ToArray(), custom.Count, culture);
        foreach (var duplicate in result.Duplicates())
            foreach (var row in duplicate.Actions) row.HasDuplicate = true;
        return result;
    }

    private static Dictionary<Guid, Se2ControlContext> ReadContexts(string input)
    {
        var result = new Dictionary<Guid, Se2ControlContext>();
        foreach (string path in Directory.EnumerateFiles(input, "*.def", SearchOption.AllDirectories))
        {
            var document = JsonNode.Parse(File.ReadAllText(path));
            if ((string?)document?["$Type"] is not { } type ||
                !type.EndsWith(".InputContextDefinitionObjectBuilder", StringComparison.Ordinal)) continue;
            var value = document!["$Value"];
            string name = Path.GetFileNameWithoutExtension(path);
            var context = name switch
            {
                var key when key.StartsWith("ColonizationMap", StringComparison.Ordinal) => Se2ControlContext.Map,
                var key when key.StartsWith("Spectator", StringComparison.Ordinal) => Se2ControlContext.Spectator,
                "CockpitMovementContext" or "CockpitUtilityContext" or "TurretMovementContext" => Se2ControlContext.Flight,
                var key when key.StartsWith("Character", StringComparison.Ordinal) || key.StartsWith("TurretCharacter", StringComparison.Ordinal)
                    => Se2ControlContext.OnFoot | Se2ControlContext.Building | Se2ControlContext.TerrainEditing | Se2ControlContext.GridEditing,
                "MenuContext" or "UiContext" => Se2ControlContext.Menus,
                "BlockPlacerContext" or "BlockPlacerRotationContext" => Se2ControlContext.Building,
                "BlueprintCreationToolInputContext" or "GridCopyContext" or "GridCopySizeContext" or "GridPastingInputContext"
                    => Se2ControlContext.GridEditing,
                "TerrainSculptorContext" or "WaterHandContext" or "AsteroidPlacerContext" => Se2ControlContext.TerrainEditing,
                "UndoContext" => Se2ControlContext.Building | Se2ControlContext.TerrainEditing | Se2ControlContext.GridEditing,
                "ToolContext" or "GunToolContext" or "PaintToolContext" or "IntegrityToolContext" or "ConsumablesToolInputContext"
                    => Se2ControlContext.OnFoot,
                "CameraFirstPersonContext" or "CameraThirdPersonContext" or "CameraFreeLookContext" or
                    "CameraStandaloneContext" or "CameraSystemContext" or "InteractorContext" or
                    "ToolbarAdapterInputContext" or "ToolbarControllerContext" => Se2ControlContext.Gameplay,
                _ => Se2ControlContext.None
            };
            if (context == Se2ControlContext.None) continue;
            foreach (var id in ContextActionIds(value))
                result[id] = result.GetValueOrDefault(id) | context;
        }
        return result;
    }

    internal static IEnumerable<Guid> ContextActionIds(JsonNode? value)
    {
        static IEnumerable<JsonNode?> ContextEntries(JsonNode? entries)
            => entries is JsonObject delta && (bool?)delta["$DeltaEncoded"] == true ? ListItems(delta["Added"]) : ListItems(entries);
        foreach (var action in ContextEntries(value?["Actions"]).Concat(ContextEntries(value?["PassthroughActions"])))
            if (Guid.TryParse((string?)action, out var id)) yield return id;
    }

    private static Se2ControlContext CategoryContext(string category) => category switch
    {
        "MovementCharacterControls" or "CharacterControls" => Se2ControlContext.OnFoot | Se2ControlContext.Building |
            Se2ControlContext.TerrainEditing | Se2ControlContext.GridEditing,
        "MovementFlightControls" or "GridControls" => Se2ControlContext.Flight,
        "BuildingControls" => Se2ControlContext.Building,
        "VoxelControls" => Se2ControlContext.TerrainEditing,
        "Cinematic" => Se2ControlContext.Spectator,
        _ => Se2ControlContext.Gameplay
    };

    internal static void WriteOverride(Se2Binding? row, int slot, JsonNode? replacement, bool reset, string? path = null)
    {
        path ??= ControlsPath;
        var original = File.Exists(path) ? File.ReadAllText(path) : null;
        if (reset && original == null) return;
        var root = original != null
            ? JsonNode.Parse(original) as JsonObject ?? throw new InvalidDataException("SE2's saved controls use an unknown format.")
            : new JsonObject
            {
                ["$Bundles"] = new JsonObject { ["VRage"] = GameActions.Build, ["Game2"] = GameActions.Build },
                ["$Type"] = "VRage:Keen.VRage.Input.EngineComponents.CustomizedControlsOptionsPart",
                ["$Value"] = new JsonObject { ["CustomizedControls"] = new JsonArray() }
            };
        var value = root["$Value"] as JsonObject;
        if (value?["CustomizedControls"] is not { } saved)
            throw new InvalidDataException("SE2's saved controls use an unknown format.");
        var entries = new JsonArray();
        foreach (var entry in ListItems(saved))
        {
            if (row == null || Guid.TryParse((string?)entry?["Action"], out var action) && action == row.Id) continue;
            entries.Add(entry?.DeepClone());
        }
        if (!reset && row != null)
            entries.Add(new JsonObject
            {
                ["Action"] = row.Id.ToString("D"),
                ["PrimaryControl"] = ToSavedControl(slot == 0 ? replacement : row.Controls.ElementAtOrDefault(0)),
                ["SecondaryControl"] = ToSavedControl(slot == 1 ? replacement : row.Controls.ElementAtOrDefault(1))
            });
        value["CustomizedControls"] = entries;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (original == null) File.Move(temporary, path);
            else
            {
                if (File.ReadAllText(path) != original)
                    throw new IOException("SE2's bindings changed while editing. Refresh and try again.");
                File.Replace(temporary, path, path + ".ocs-backup");
            }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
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
