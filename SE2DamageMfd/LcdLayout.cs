using System.Globalization;

namespace Ocs.Lcd;

// Shared by the WPF preview and the simulation. Templates contain no world IDs or commands.
internal sealed record LcdReading(string Value, double? Percent = null);
internal sealed record LcdLine(string Function, string Label, string Style = "Text",
    string Color = "#C1EEFF", string Font = "Segoe UI", int Size = 28,
    string Condition = "Always", int Limit = 20, bool Bar = false);
internal sealed record LcdRenderedLine(LcdLine Source, string Text, bool Warning);
internal sealed record LcdLayout(string Name, LcdLine[] Lines, string Ink = "#B9EDFF", int FontSize = 24)
{
    internal const string Page = "OCS-LCDs";
    internal const int MaxLines = 24;
    internal static readonly string[] Functions = ["Text", "Divider", "Grid name", "Seat", "Sector", "Gravity",
        "Battery", "Hydrogen", "Oxygen", "Cargo", "Free cargo", "Power margin", "Open doors",
        "Thrusters", "Drills", "Top ore", "Damaged blocks", "Docked grids"];
    internal static readonly string[] Styles = ["Text", "Heading", "Bold", "Italic", "Code"];
    internal static readonly string[] Conditions = ["Always", "Alert below", "Alert above", "Only below", "Only above"];
    internal static readonly string[] Fonts = ["Segoe UI", "Consolas", "Arial", "Georgia", "Verdana"];
    internal static bool Ratio(string key) => key is "Battery" or "Hydrogen" or "Oxygen" or "Cargo" or "Free cargo";
    internal static bool ColorValid(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
    internal bool Valid() => Name is { Length: > 0 and <= 60 } && !string.IsNullOrWhiteSpace(Name)
        && !Name.Any(char.IsControl) && ColorValid(Ink) && FontSize is >= 8 and <= 80
        && Lines is { Length: > 0 and <= MaxLines } && Lines.All(l => l != null &&
            Functions.Contains(l.Function) && Styles.Contains(l.Style) && Conditions.Contains(l.Condition) &&
            Fonts.Contains(l.Font) && ColorValid(l.Color) && l.Size is >= 8 and <= 96 &&
            l.Label is { Length: <= 80 } && !l.Label.Any(char.IsControl) && l.Limit is >= 0 and <= 100 &&
            (Ratio(l.Function) || (!l.Bar && l.Condition == "Always")));

    internal static LcdLayout Starter() => new("Bridge status", [
        new("Grid name", "", "Heading", "#71E6EE", Size: 38),
        new("Battery", "Battery", Condition: "Alert below", Limit: 20, Bar: true),
        new("Hydrogen", "Hydrogen", Condition: "Alert below", Limit: 15, Bar: true),
        new("Cargo", "Cargo", Condition: "Alert above", Limit: 90, Bar: true),
        new("Open doors", "Doors"), new("Power margin", "Power margin", "Bold", "#77EAB4")
    ]);

    internal IEnumerable<string> Pages() => Lines.Select(l => l.Function switch
    {
        "Battery" or "Hydrogen" or "Oxygen" or "Power margin" => "LCD Power",
        "Cargo" or "Free cargo" => "Cargo",
        "Drills" or "Top ore" => "Mining",
        "Damaged blocks" => "Damage",
        "Docked grids" => "Connected Grids",
        "Open doors" or "Thrusters" => "Systems",
        _ => Page
    }).Append(Page).Concat(Lines.Any(l => l.Function is "Cargo" or "Free cargo" or "Top ore" or "Drills" or "Open doors" or "Thrusters")
        ? new[] { "LCD Cargo" } : Array.Empty<string>()).Distinct();

    internal LcdRenderedLine[] Render(IReadOnlyDictionary<string,LcdReading> readings, int columns)
    {
        var result = new List<LcdRenderedLine>();
        foreach (var line in Lines)
        {
            readings.TryGetValue(line.Function, out var reading);
            var pct = reading?.Percent;
            bool alert = pct.HasValue && line.Condition switch
            {
                "Alert below" or "Only below" => pct.Value < line.Limit,
                "Alert above" or "Only above" => pct.Value > line.Limit,
                _ => false
            };
            if (line.Condition.StartsWith("Only", StringComparison.Ordinal) && pct.HasValue && !alert) continue;
            string label = line.Label.Trim();
            string text = line.Function switch
            {
                "Text" => label,
                "Divider" => new string('─', Math.Clamp(columns - 1, 4, 52)),
                _ => (label.Length == 0 ? "" : label + "  ") + (reading?.Value ?? "N/A")
            };
            text = text.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
            if (text.Length > 160) text = text[..159] + "…";
            if (alert) text = "! " + text;
            int length = Math.Min(18, columns - text.Length - 4);
            if (line.Bar && pct is double value && double.IsFinite(value) && length >= 4)
            {
                int fill = (int)Math.Round(length * Math.Clamp(value,0,100) / 100);
                text += "  [" + new string('|', fill) + new string('.', length - fill) + "]";
            }
            result.Add(new(line, text, alert));
        }
        if (result.Count == 0) result.Add(new(new("Text", ""), "No active alerts", false));
        return result.ToArray();
    }

    internal static string NativeText(LcdRenderedLine[] rows)
    {
        static string Format(LcdRenderedLine row)
        {
            string escaped = string.Concat(row.Text.Select(c => char.IsAscii(c) && char.IsPunctuation(c) ? "\\" + c : c.ToString()));
            return row.Source.Style switch
            {
                "Heading" => "## " + escaped, "Bold" => "**" + escaped + "**",
                "Italic" => "*" + escaped + "*", "Code" => ExpandCode(row.Text), _ => escaped
            };
        }
        static string ExpandCode(string text) => "\x60" + text.Replace('\x60','\'') + "\x60";
        return string.Join("\n\n", rows.Select(Format));
    }

    internal static int Columns(int width, int size) => Math.Clamp((int)(width / (.72 * size)), 4, 130);
    internal static LcdReading RatioValue(double used, double total)
    {
        if (total <= 0 || !double.IsFinite(used / total)) return new("N/A");
        double percent = 100 * Math.Clamp(used / total, 0, 1);
        return new(percent.ToString("0.#", CultureInfo.InvariantCulture) + "%", percent);
    }
}
