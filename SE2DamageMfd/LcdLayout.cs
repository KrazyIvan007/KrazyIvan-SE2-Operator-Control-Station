using System.Globalization;

namespace Ocs.Lcd;

// Shared by the WPF preview and the simulation. Templates contain no world IDs or commands.
internal sealed record LcdReading(string Value, double? Percent = null, LcdDevice[]? Devices = null, string[]? Details = null, bool Warning = false, double? Amount=null);
internal sealed record LcdLine(string Function, string Label, string Style = "Text",
    string Color = "#C1EEFF", string Font = "Segoe UI", int Size = 28,
    string Condition = "Always", int Limit = 20, bool Bar = false, LcdScope? Scope = null, LcdPick? Mirror = null, double Reference=0)
{
    // Center a group of left-aligned lines using the width of its longest line.
    internal int CenterGroupWidth { get; init; }
}
internal sealed record LcdRenderedLine(LcdLine Source, string Text, bool Warning, double? Fill = null, string? Gauge = null);
internal sealed record LcdLayout(string Name, LcdLine[] Lines, string Ink = "#B9EDFF", int FontSize = 24)
{
    internal const string Page = "OCS-LCDs";
    internal const int MaxLines = 24;
    internal const string MirrorPrefix = "LCD Mirror/";
    internal static bool ValidMirror(LcdPick? source) =>
        source is { Name.Length: > 0 and <= 256, Cell.Length: > 0 and <= 128 } &&
        !source.Name.Any(char.IsControl) && source.Cell.All(c => char.IsAsciiLetterOrDigit(c) || c is ',' or '-' or '/');
    internal static readonly string[] Functions = ["Text", "Divider", "Grid name", "Seat", "Sector", "Gravity",
        "Battery", "Hydrogen", "Oxygen", "Cargo", "Free cargo", "Cargo contents", "Stock target",
        "Power margin", "Power demand", "Generation", "Open doors", "Thrusters", "Lights", "Drills",
        "Connectors", "Landing gear", "Top ore", "Damaged blocks", "Repair list", "Docked grids", "Docking list",
        "All inventories", "Item capacity", "Mirror LCD text", "Power used", "Top consumers", "Power summary", "Block count", "Enabled blocks",
        "Working blocks", "Production", "Seat occupancy", "Mechanisms", "Position", "Altitude", "Speed", "Speed km/h", "Speed mph", "Acceleration",
        "Gravity strength", "Ship mass", "Stopping distance", "Stopping time", "Dampeners", "GPS distance",
        "Stock quotas", "Build integrity", "Count by type", "Block details", "Switch property", "Number property",
        "Power flow", "Block position", "Block to GPS", "Sea altitude", "Natural gravity", "Artificial gravity",
        "Dry mass", "Connected mass", "Connected cargo", "Reactor endurance", "Power endurance", "LCD position", "LCD to GPS",
        "Centered text", "Right text", "Scrolling text", "Scroll right", "Time", "Date", "Date and time", "Countdown"];
    internal static readonly string[] Styles = ["Text", "Heading", "Bold", "Italic", "Code"];
    internal static readonly string[] Conditions = ["Always", "Alert below", "Alert above", "Only below", "Only above"];
    internal static readonly string[] Fonts = ["Segoe UI", "Consolas", "Arial", "Georgia", "Verdana"];
    internal static bool Budget(string key) => key is "Ship mass" or "Dry mass" or "Connected mass" or "Power endurance" or "Reactor endurance";
    internal static bool Ratio(string key) => Budget(key) || (LcdScope.Source(key) != null && key is not ("Mechanisms" or "Top consumers" or "Block details" or "Number property" or "Block position" or "Block to GPS" or "Count by type")) || key is "All inventories" or "Connected cargo";
    internal static bool Literal(string key) => key is "Text" or "Centered text" or "Right text" or "Scrolling text" or "Scroll right";
    internal const string DateFormat = "yyyy-MM-dd HH:mm";
    private static bool Deadline(string label, out DateTime end) => DateTime.TryParseExact(label.Trim(),
        DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
    internal static bool ColorValid(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
    internal bool Valid() => Name is { Length: > 0 and <= 60 } && !string.IsNullOrWhiteSpace(Name)
        && !Name.Any(char.IsControl) && ColorValid(Ink) && FontSize is >= 8 and <= 80
        && Lines is { Length: > 0 and <= MaxLines } && Lines.All(l => l != null &&
            Functions.Contains(l.Function) && Styles.Contains(l.Style) && Conditions.Contains(l.Condition) &&
            Fonts.Contains(l.Font) && ColorValid(l.Color) && l.Size is >= 8 and <= 96 &&
            l.Label is { Length: <= 80 } && !l.Label.Any(char.IsControl) && l.Limit is >= 0 and <= 100 &&
            (l.Function == "Mirror LCD text" ? ValidMirror(l.Mirror) : l.Mirror == null) &&
            (l.Function != "Countdown" || Deadline(l.Label, out _)) &&
            (l.Function is not ("GPS distance" or "LCD to GPS") || !string.IsNullOrWhiteSpace(l.Label)) &&
            (l.Scope?.Valid(l.Function) ?? l.Function is not ("Stock target" or "Stock quotas" or "Switch property" or "Number property" or "Block to GPS")) &&
            (Budget(l.Function) ? l.Reference is >=0 and <=1e15 && (l.Reference>0 || !l.Bar && l.Condition=="Always") : l.Reference==0) &&
            (Ratio(l.Function) || (!l.Bar && l.Condition == "Always")));

    internal static LcdLayout Starter() => new("Bridge status", [
        new("Grid name", "", "Heading", "#71E6EE", Size: 38),
        new("Battery", "Battery", Condition: "Alert below", Limit: 20, Bar: true),
        new("Hydrogen", "Hydrogen", Condition: "Alert below", Limit: 15, Bar: true),
        new("Cargo", "Cargo", Condition: "Alert above", Limit: 90, Bar: true),
        new("Open doors", "Doors"), new("Power margin", "Power margin", "Bold", "#77EAB4")
    ]);

    internal IEnumerable<string> Pages(bool editor = false) => Lines.Select(l => l.Function switch
    {
        "Battery" or "Hydrogen" or "Oxygen" or "Power margin" or "Power demand" or "Generation" or "Power summary" or "Power used" or "Top consumers" or "Power flow" or "Reactor endurance" or "Power endurance" => "LCD Power",
        "Block count" => "Damage",
        "Connected mass" or "Connected cargo" or "Dry mass" or "Build integrity" or "Count by type" or "Block details" or "Switch property" or "Number property"
            or "Block position" or "Block to GPS" or "Sea altitude" or "Natural gravity" or "Artificial gravity" => "Systems",
        "Item capacity" or "Mechanisms" or "Seat occupancy" or "Working blocks" or "Enabled blocks" or "Production" or "All inventories"
            or "Speed" or "Speed km/h" or "Speed mph" or "Acceleration" or "Gravity strength" or "Ship mass" or "Stopping distance"
            or "Stopping time" or "Dampeners" => "Systems",
        "Cargo" or "Free cargo" or "Cargo contents" or "Stock target" or "Stock quotas" => "Cargo",
        "Drills" or "Top ore" => "Mining",
        "Damaged blocks" or "Repair list" => "Damage",
        "Docked grids" or "Docking list" => "Connected Grids",
        "Open doors" or "Thrusters" or "Lights" or "Landing gear" or "Connectors" => "Systems",
        _ => Page
    }).Append(Page)
        .Concat(Lines.Where(l => l.Function == "Mirror LCD text" && ValidMirror(l.Mirror)).Select(l => MirrorPrefix + l.Mirror!.Cell))
        .Concat(Lines.Any(l => l.Function is "Speed" or "Speed km/h" or "Speed mph" or "Acceleration" or "Stopping time") ? new[] { "LCD Motion" } : Array.Empty<string>())
        .Concat(Lines.Where(l => l.Function is "Top consumers" or "All inventories" or "GPS distance")
            .Select(l => "LCD " + l.Function))
        .Concat(Lines.Any(l => l.Function is "Top ore" || LcdScope.Source(l.Function) == "Cargo" || LcdScope.PositiveState(l.Function) != null)
        ? new[] { "LCD Cargo" } : Array.Empty<string>())
        .Concat(Lines.Where(l => l.Function is "Connected mass" or "Connected cargo" or "Dry mass" or "Sea altitude" or "Natural gravity" or "Artificial gravity" or "Reactor endurance" or "Power endurance")
            .Select(l => "LCD:" + l.Function))
        .Concat(Lines.Any(l => l.Function is "Block to GPS" or "LCD to GPS") ? new[] { "LCD GPS distance" } : Array.Empty<string>())
        .Concat(Lines.Where(l=>l.Function=="Item capacity" && l.Scope?.Options?.Match.Length>0).Select(l=>"LCD item/"+l.Scope!.Options!.Match))
        .Concat(Lines.Any(l => l.Function=="Stock quotas") ? new[] { "LCD quotas" } : Array.Empty<string>())
        .Concat(Lines.Any(l => l.Function is "Stock target" or "Cargo contents" or "Stock quotas") ? new[] { "LCD Stock" } : Array.Empty<string>())
        .Concat(Lines.Where(l => editor || LcdScope.ForLine(l) != null).Select(l => LcdScope.Source(l.Function))
            .OfType<string>().Select(source => "LCD:" + source)).Distinct();

    internal IReadOnlyDictionary<string,LcdReading> AtPanel(IReadOnlyDictionary<string,LcdReading> values,LcdDevice? panel)
    {
        if (panel==null || !Lines.Any(l=>l.Function is "LCD position" or "LCD to GPS")) return values;
        var result=new Dictionary<string,LcdReading>(values);
        result["LCD position"]=new($"{panel.X:0.##}, {panel.Y:0.##}, {panel.Z:0.##} m");
        if(values.GetValueOrDefault("GPS distance")?.Devices is { } points)
            result["LCD to GPS"]=new("",Devices:points.Select(p=>p with {
                Used=Math.Sqrt(Math.Pow(panel.X-p.X,2)+Math.Pow(panel.Y-p.Y,2)+Math.Pow(panel.Z-p.Z,2)) }).ToArray());
        return result;
    }

    internal LcdRenderedLine[] Render(IReadOnlyDictionary<string,LcdReading> readings, int columns, DateTime? localTime = null)
    {
        var now = localTime ?? DateTime.Now;
        columns = Math.Clamp(columns, 4, 130);
        var result = new List<LcdRenderedLine>();
        int omitted = 0;
        foreach (var line in Lines)
        {
            if (line.Function == "Mirror LCD text")
            {
                if (line.Mirror == null) Add(line, new("Choose source LCD"));
                else if (!readings.TryGetValue(MirrorPrefix + line.Mirror.Cell, out var mirror) ||
                    mirror.Value != line.Mirror.Name || mirror.Details == null)
                    Add(line, new("Check source LCD", Warning:true));
                else foreach (var text in mirror.Details) Add(line, new(text));
            }
            else if (LcdScope.ForLine(line) is { } scope)
            {
                readings.TryGetValue(LcdScope.Source(line.Function)!, out var source);
                foreach (var reading in scope.Resolve(line.Function, source?.Devices,readings.GetValueOrDefault("GPS distance")?.Devices))
                    Add(line, reading);
            }
            else
            {
                readings.TryGetValue(line.Function, out var reading);
                Add(line, line.Function == "Stock target" ? new("Choose item and target") : reading);
            }
        }
        if (omitted > 0)
            result[^1] = new(new("Text", ""), $"+ {omitted + 1} more · narrow selection", true);
        if (result.Count == 0) result.Add(new(new("Text", ""), "No active alerts", false));
        return result.ToArray();

        void Add(LcdLine line, LcdReading? reading)
        {
            var pct = line.Reference>0 && reading?.Amount is double amount ? amount/line.Reference*100 : reading?.Percent;
            bool threshold = pct.HasValue && line.Condition switch
            {
                "Alert below" or "Only below" => pct.Value < line.Limit,
                "Alert above" or "Only above" => pct.Value > line.Limit,
                _ => false
            };
            if (line.Condition.StartsWith("Only", StringComparison.Ordinal) && pct.HasValue && !threshold) return;
            bool alert = reading?.Warning == true || threshold;
            if (result.Count == MaxLines)
            {
                omitted += 1 + (reading?.Details?.Length ?? 0);
                return;
            }
            string label = line.Label.Trim();
            if (label == line.Function && line.Scope != null &&
                (line.Scope.Separate || line.Scope.Mode != "All" || LcdScope.Exceptions(line.Scope.Metric))) label = "";
            string text = line.Function switch
            {
                "Text" or "Centered text" or "Right text" => label,
                "Scrolling text" or "Scroll right" => Scroll(label, columns, now,line.Function=="Scroll right"),
                "Countdown" => Countdown(label, now),
                "GPS distance" or "LCD to GPS" => Distance(label, reading?.Devices),
                "Time" or "Date" or "Date and time" => (label.Length == 0 ? "" : label + "  ") +
                    now.ToString(line.Function switch { "Time" => "HH:mm:ss", "Date" => "yyyy-MM-dd", _ => DateFormat }, CultureInfo.InvariantCulture),
                "Divider" => new string('─', Math.Clamp(columns - 1, 4, 52)),
                _ => (label.Length == 0 ? "" : label + "  ") + (reading?.Value ?? "N/A")
            };
            text = text.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
            if (text.Length > 160) text = text[..159] + "…";
            if (alert) text = "! " + text;
            if (line.Bar && pct is double value && double.IsFinite(value))
            {
                int room = columns - text.Length - 4;
                bool wrap = room < 6;
                int length = Math.Clamp(wrap ? columns - 2 : room, 2, 18);
                double fraction = Math.Clamp(value, 0, 100) / 100;
                int fill = (int)Math.Round(length * fraction);
                string gauge = (wrap ? "\n" : "  ") + "[" + new string('|', fill) + new string('.', length - fill) + "]";
                result.Add(new(line, text, alert, fraction, gauge));
            }
            else result.Add(new(line, text, alert));
            if (reading?.Details != null && (line.Scope != null ||
                line.Function is "Repair list" or "Docking list" or "Cargo contents" or "Top consumers" or "Power summary" or "Mechanisms"))
                foreach (string detail in reading.Details) Add(line with { Label = "" }, new(detail));
        }
    }

    internal static LcdReading MirrorReading(string name, string text)
    {
        // Never execute or recursively interpret an LCD as another layout.
        string[] lines = text[..Math.Min(4096,text.Length)].ReplaceLineEndings("\n").Split('\n',MaxLines+1);
        if (lines.Length > MaxLines || text.Length > 4096) lines[^1] = "…";
        return new(name, Details:lines.Select(s => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c))).ToArray());
    }

    private static string Scroll(string label, int columns, DateTime now, bool reverse)
    {
        if (label.Length <= columns) return label;
        string loop = label + "    ";
        var cells = StringInfo.ParseCombiningCharacters(loop);
        if (cells.Length <= columns + 4) return label;
        int first = (int)((now.Ticks / TimeSpan.TicksPerSecond) % cells.Length);
        if (reverse) first = (cells.Length-first)%cells.Length;
        int last = (first + columns) % cells.Length;
        return last > first ? loop[cells[first]..cells[last]] : loop[cells[first]..] + loop[..cells[last]];
    }

    private static string Countdown(string label, DateTime now)
    {
        if (!Deadline(label, out var end)) return "Use " + DateFormat;
        var left = end - now;
        if (left <= TimeSpan.Zero) return "00:00:00";
        return (left.Days > 0 ? $"{left.Days}d " : "") + $"{left.Hours:00}:{left.Minutes:00}:{left.Seconds:00}";
    }

    private static string Distance(string target, LcdDevice[]? points)
    {
        var matches = points?.Where(p => string.Equals(p.Block.Name, target, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches == null) return "GPS unavailable";
        if (matches.Length == 0) return "Check active GPS name";
        if (matches.Length > 1) return "Duplicate GPS name";
        double distance = matches[0].Used;
        return target + "  " + (distance >= 1000 ? $"{distance / 1000:0.##} km" : $"{distance:0} m");
    }

    internal static string NativeText(LcdRenderedLine[] rows, int columns = 0)
    {
        string Format(LcdRenderedLine row)
        {
            if (row.Gauge?.StartsWith('\n') == true)
                return Format(row with { Gauge = null }) + "\n\n" + Format(new(new("Text", ""), row.Gauge[1..], false));
            string text = row.Text + row.Gauge;
            // SE2 has one alignment per panel. Preserve approximate column offsets with nonbreaking spaces.
            int span=Math.Max(text.Length,row.Source.CenterGroupWidth);
            if (Math.Min(columns,130) > span && row.Source.Function is "Centered text" or "Right text")
                text = new string('\u00a0', (Math.Min(columns,130) - span) / (row.Source.Function == "Right text" ? 1 : 2)) + text;
            string escaped = string.Concat(text.Select(c => char.IsAscii(c) && char.IsPunctuation(c) ? "\\" + c : c.ToString()));
            return row.Source.Style switch
            {
                "Heading" => "## " + escaped, "Bold" => "**" + escaped + "**",
                "Italic" => "*" + escaped + "*", "Code" => ExpandCode(text), _ => escaped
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
