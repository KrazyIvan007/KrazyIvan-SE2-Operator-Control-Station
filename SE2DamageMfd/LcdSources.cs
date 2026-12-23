using System.Globalization;

namespace Ocs.Lcd;

// Grid-relative cells disambiguate equal names. Portable setups can follow a name or group instead.
internal sealed record LcdPick(string Name, string Cell);
internal sealed record LcdStock(string Name, double Amount, string Category = "", double Goal = 0);
internal sealed record LcdField(string Id, string Name, string Value, bool Toggle = false, bool Numeric = false);
internal sealed record LcdOptions(string Match = "", string Category = "", int Limit = 5, string On = "On", string Off = "Off",
    LcdStock[]? Goals = null);
internal sealed record LcdDevice(LcdPick Block, string[] Groups, double Used, double Capacity,
    string Unit = "", double Flow = 0, string RateUnit = "", string? State = null, LcdStock[]? Items = null, string Kind = "", LcdField[]? Fields = null,
    double Out = 0, double MaxOut = 0, double X = 0, double Y = 0, double Z = 0);

internal sealed partial record LcdScope(string Mode = "All", string Filter = "", LcdPick[]? Picks = null,
    bool Separate = false, string Metric = "Percent", string Item = "", int Target = 0, string Kind = "", LcdOptions? Options = null, bool IncludeSummary = false)
{
    internal const int MaxPicks = 64;
    internal static readonly Dictionary<string,string> CargoKinds = new()
    {
        [""] = "All cargo", ["Cargo"] = "Cargo containers", ["Drills"] = "Drills",
        ["Connectors"] = "Connectors", ["Ejectors"] = "Ejectors"
    };
    internal static string Title(string function) => function switch
    {
        "Hydrogen" or "Oxygen" => function + " tanks",
        "Cargo" => "Cargo used",
        _ => function
    };
    internal static string? Source(string function) => function switch
    {
        "Free cargo" or "Stock target" or "Cargo contents" or "Stock quotas" => "Cargo",
        "Power used" or "Generation" or "Top consumers" or "Power flow" => "Power flow",
        "Switch property" or "Number property" or "Block details" => "Block details",
        "Block position" or "Block to GPS" => "Block position",
        "Build integrity" or "Count by type" => function,
        "Item capacity" or "Mechanisms" or "Connectors" or "Landing gear" or "Drills" or "Working blocks" or "Enabled blocks" or "Production" or "Seat occupancy" => function,
        "Battery" or "Hydrogen" or "Oxygen" or "Cargo" or "Open doors" or "Thrusters" or "Lights" => function,
        _ => null
    };
    internal static string? PositiveState(string function) => function switch
    {
        "Open doors" => "Closed",
        "Connectors" or "Landing gear" => "Locked",
        "Thrusters" or "Lights" or "Working blocks" => "Working",
        "Enabled blocks" => "Enabled",
        "Production" => "Producing",
        "Seat occupancy" => "Occupied",
        "Drills" => "Running",
        _ => null
    };

    // Preserve legacy grid summaries unless a layout needs device-level data.
    internal static LcdScope? ForLine(LcdLine line) => line.Scope ??
        (line.Function is "Power used" or "Generation" && (line.Bar || line.Condition!="Always") || line.Function is "Stock quotas" or "Power flow" or "Block details" or "Switch property" or "Number property" or "Build integrity" or "Count by type" or "Block position" or "Block to GPS" or "Item capacity" or "Mechanisms" or "Enabled blocks" or "Working blocks" or "Production" or "Seat occupancy" or "Connectors" or "Landing gear" or "Cargo contents" ||
            PositiveState(line.Function) != null && (line.Bar || line.Condition != "Always")
            ? Default(line.Function) : null);

    internal static string[] Metrics(string function) => function switch
    {
        "Battery" or "Hydrogen" or "Oxygen" => ["Percent", "Stored / capacity", "Net flow", "Time to full or empty",
            function == "Battery" ? "Lowest charge" : "Lowest fill", "Room left", "Fullest"],
        "Cargo" or "Free cargo" => ["Percent", "Mass / capacity", function == "Cargo" ? "Most full" : "Least free", "Room left"],
        "Cargo contents" => ["Item list", "By category"],
        "Stock quotas" => ["Stock / target", "Shortage", "Shortage by category"],
        "Power used" => ["Input", "Maximum input"],
        "Generation" => ["Generated", "Maximum output"],
        "Power flow" => ["Input and output", "Battery input", "Battery output", "By type"],
        "Top consumers" => ["Highest loads"],
        "Count by type" => ["Blocks by type"],
        "Build integrity" => ["Damaged only", "Incomplete only", "Damaged or incomplete", "All blocks"],
        "Block position" => ["XYZ", "GPS"],
        "Block to GPS" => ["Distance"],
        "Block details" => ["Terminal settings"],
        "Number property" => ["Numeric setting"],
        "Switch property" => ["Switch state"],
        "Stock target" => ["Stock / target", "Shortage"],
        "Open doors" => ["Status", "Closed %", "Open or moving"],
        "Item capacity" => ["Estimated count"],
        "Mechanisms" => ["Position", "State", "Details"],
        "Enabled blocks" => ["Status", "Enabled %", "Disabled only"],
        "Production" => ["Status", "Producing %", "Idle only"],
        "Seat occupancy" => ["Status", "Occupied %", "Empty only"],
        "Lights" or "Thrusters" or "Working blocks" => ["Status", "Working %", "Offline only"],
        "Connectors" or "Landing gear" => ["Status", "Locked %", "Unlocked only"],
        "Drills" => ["Status", "Running %", "Idle only"],
        _ => ["Status"]
    };
    internal static LcdScope Default(string function) => new(Metric: Metrics(function)[0], Separate: function is "Mechanisms" or "Item capacity" or "Block details" or "Number property" or "Switch property" or "Build integrity" or "Block position" or "Block to GPS");
    private static bool Safe(string? value) => value is { Length: > 0 and <= 128 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
    internal static bool Extreme(string metric) => metric is "Lowest charge" or "Lowest fill" or "Most full" or "Least free" or "Fullest";
    internal static bool Exceptions(string metric) => metric is "Open or moving" or "Offline only" or "Unlocked only" or "Idle only" or "Disabled only" or "Empty only";
    internal bool Valid(string function) => Source(function) != null && Metrics(function).Contains(Metric) && !(Separate && (Extreme(Metric) || Exceptions(Metric)))
        && (Kind == "" || Kind != null && Source(function) == "Cargo" && CargoKinds.ContainsKey(Kind))
        && (function == "Stock target" ? Safe(Item) && Target is > 0 and <= 1000000000 : Item == "" && Target == 0)
        && (!IncludeSummary || (Mode == "SE2 group" && Separate && GroupRows(function,Metric)))
        && ValidOptions(function)
        && Mode switch
        {
            "All" => Filter == "" && Picks == null,
            "Name contains" or "SE2 group" => Safe(Filter) && Picks == null,
            "Pick blocks" => Filter == "" && Picks is { Length: > 0 and <= MaxPicks } &&
                Picks.All(p => p != null && Safe(p.Name) && Safe(p.Cell)) && Picks.Distinct().Count() == Picks.Length,
            _ => false
        };

    internal string Summary => Mode switch
    {
        "Pick blocks" => Picks is { Length: 1 } ? Picks[0].Name : $"{Picks?.Length} selected",
        "SE2 group" => "Group · " + Filter,
        "Name contains" => "Name · " + Filter,
        _ => Kind == "" ? "All blocks" : CargoKinds[Kind]
    };

    internal bool MatchesKind(LcdDevice d) => Kind == "" || Kind == d.Kind;
    internal bool Matches(LcdDevice d) => MatchesKind(d) && Mode switch
    {
        "All" => true,
        "Name contains" => d.Block.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase),
        "SE2 group" => d.Groups.Contains(Filter, StringComparer.OrdinalIgnoreCase),
        "Pick blocks" => Picks?.Contains(d.Block) == true,
        _ => false
    };

    private static bool Positive(string function, LcdDevice block) => function == "Drills"
        ? block.State is "Collecting" or "Running" : block.State == PositiveState(function);

    internal static bool GroupRows(string function,string metric) =>
        !FixedRows(function) && !Extreme(metric) && !Exceptions(metric) && metric != "By type";

    internal IEnumerable<LcdReading> Resolve(string function, LcdDevice[]? devices, LcdDevice[]? points = null)
    {
        if (devices == null) { yield return new("Data unavailable", Warning:true); yield break; }
        var selected = devices.Where(Matches).OrderBy(d => d.Block.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Block.Cell, StringComparer.Ordinal).ToArray();
        if (Picks != null && (selected.Length != Picks.Length || selected.Select(d => d.Block).Distinct().Count() != Picks.Length))
        {
            var missing = Picks.FirstOrDefault(p => selected.Count(d => d.Block == p) != 1);
            yield return new(missing == null ? "Check selected blocks" : $"Check selected block · {missing.Name} ({missing.Cell})", Warning:true);
            yield break;
        }
        bool group = Mode == "SE2 group";
        if (selected.Length == 0)
        {
            yield return new(group ? Filter + "  ·  No matching blocks" : "No matching blocks");
            yield break;
        }
        // Use the same identities in desktop previews and native SE2 text.
        // Qualify duplicate names by cell even if only one copy was selected.
        if (Mode != "All" || Separate || Extreme(Metric) || Exceptions(Metric))
        {
            var duplicate = devices.GroupBy(d => d.Block.Name,StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (int i=0; i<selected.Length; ++i)
            {
                var d = selected[i];
                if (duplicate.Contains(d.Block.Name) && function != "Build integrity")
                    selected[i] = d with { Block = d.Block with { Name = $"{d.Block.Name} ({d.Block.Cell})" } };
            }
        }

        if (group && GroupRows(function,Metric) && (!Separate || IncludeSummary))
        {
            if (function == "Battery" && Metric == "Percent")
            {
                // An average of individual charge levels gives each battery one vote.
                if (selected.Any(d=>d.Capacity<=0)) yield return new(Filter+"  ·  Charge unavailable",Warning:true);
                else
                {
                    var average = LcdLayout.RatioValue(selected.Average(d=>d.Used/d.Capacity),1);
                    yield return average with { Value = Filter+"  ·  Avg "+average.Value };
                }
            }
            else
            {
                var combined = this with { Separate=false, IncludeSummary=false };
                foreach (var summary in combined.Rows(function,selected,points))
                    yield return summary with { Value = Filter + "  ·  " + summary.Value,
                        Details = function == "Mechanisms" ? null : summary.Details };
            }
            if (!Separate) yield break;
        }

        bool named = !Separate && GroupRows(function,Metric);
        string[]? memberNames = null;
        string prefix = group && !IncludeSummary ? Filter + "  ·  " : "";
        if (named && Mode is "Pick blocks" or "Name contains")
        {
            // Explicit selections must never collapse to an anonymous "Offline".
            // Long lists still use the combined reading for bars and alert thresholds.
            string names = string.Join(", ", selected.Select(d=>d.Block.Name));
            if (names.Length > 76 && selected.Length > 1)
            {
                prefix = $"{selected.Length} selected  ·  ";
                if (function != "Mechanisms") memberNames = selected.Select(d=>d.Block.Name).ToArray();
            }
            else prefix = names+"  ";
        }
        else if (named && selected.Length == 1 && PositiveState(function) != null)
            prefix = selected[0].Block.Name+"  ";
        foreach (var row in Rows(function,selected,points))
        {
            yield return prefix.Length == 0 ? row : row with { Value = prefix+row.Value,
                Details = memberNames == null ? row.Details : [..memberNames, ..row.Details ?? []] };
            memberNames = null;
        }
    }

    private IEnumerable<LcdReading> Rows(string function,LcdDevice[] selected,LcdDevice[]? points)
    {
        if (function is "Stock quotas" or "Build integrity" or "Block details" or "Switch property" or "Number property" or "Count by type"
            or "Power flow" or "Top consumers" or "Power used" or "Generation" or "Block position" or "Block to GPS" ||
            function == "Item capacity" && Options?.Match.Length > 0)
        {
            foreach (var result in Report(function, selected,points)) yield return result;
            yield break;
        }
        if (Exceptions(Metric))
        {
            selected = selected.Where(d => !Positive(function,d)).ToArray();
            if (selected.Length == 0) { yield return new("All " + PositiveState(function)!.ToLowerInvariant(),100); yield break; }
        }
        else if (!Separate && !Extreme(Metric)) { yield return Measure(function, selected); yield break; }

        if (Extreme(Metric))
        {
            if (selected.Any(d => d.Capacity <= 0)) { yield return new("Capacity unavailable"); yield break; }
            var worst = function is "Cargo" or "Free cargo" || Metric == "Fullest"
                ? selected.MaxBy(d => d.Used / d.Capacity) : selected.MinBy(d => d.Used / d.Capacity);
            selected = [worst!];
        }
        foreach (var device in selected)
        {
            var value = Measure(function, [device]);
            string name = device.Block.Name;
            yield return value with { Value = name + "  " + value.Value, Warning = Exceptions(Metric) };
        }
    }

    private LcdReading Measure(string function, LcdDevice[] blocks)
    {
        if (function == "Item capacity")
        {
            if (blocks.Any(b => b.Capacity <= 0 || string.IsNullOrEmpty(b.Unit)))
                return new(blocks.Length == 1 ? blocks[0].State ?? "Capacity unavailable" : "Select single-item holds");
            if (blocks.Any(b => b.Unit != blocks[0].Unit)) return new("Mixed items · use individual rows");
            double count = blocks.Sum(b => b.Used), estimated = blocks.Sum(b => b.Capacity);
            return LcdLayout.RatioValue(count, estimated) with { Value = $"{blocks[0].Unit}  {Number(count)} / ~{Number(estimated)}" };
        }
        if (function == "Mechanisms")
        {
            string Detail(LcdDevice d) => Metric switch
            {
                "Position" => d.Unit, "State" => d.State ?? "N/A", _ => d.Unit + "  " + (d.State ?? "N/A")
            };
            return blocks.Length == 1 ? new(Detail(blocks[0])) :
                new($"{blocks.Length} mechanisms", Details: blocks.Select(b => b.Block.Name + "  " + Detail(b)).ToArray());
        }
        if (PositiveState(function) is string status)
        {
            int good = blocks.Count(d => Positive(function,d));
            var ratio = LcdLayout.RatioValue(good, blocks.Length);
            if (Metric.EndsWith('%')) return ratio with { Value = ratio.Value + " " + status.ToLowerInvariant() };
            string state = blocks.Length == 1 ? blocks[0].State ?? "N/A" : function switch
            {
                "Open doors" => $"{blocks.Count(b => b.State == "Open")} open / {good} closed / " +
                    $"{blocks.Count(b => b.State is not ("Open" or "Closed"))} moving",
                "Drills" => $"{good} / {blocks.Length} running · {blocks.Count(b => b.State == "Collecting")} collecting",
                _ => $"{good} / {blocks.Length} {status.ToLowerInvariant()}"
            };
            return new(state, ratio.Percent);
        }
        if (function == "Stock target")
        {
            if (blocks.Any(b => b.Items == null)) return new("Stock unavailable");
            double amount = blocks.SelectMany(b => b.Items!).Where(i => string.Equals(i.Name, Item, StringComparison.OrdinalIgnoreCase)).Sum(i => i.Amount);
            string value = Metric == "Shortage" ? $"{Number(Math.Max(0, Target - amount))} short" : $"{Number(amount)} / {Target}";
            return new($"{Item}  {value}", 100 * amount / Target);
        }

        double capacity = blocks.Sum(b => b.Capacity);
        double used = blocks.Sum(b => b.Used);
        double room = Math.Max(0, capacity - used);
        if (function == "Free cargo" || Metric == "Room left") used = room;
        var percent = LcdLayout.RatioValue(used, capacity);
        if (function == "Cargo contents")
        {
            if (blocks.Any(b => b.Items == null)) return new("Stock unavailable");
            var contents = blocks.SelectMany(b => b.Items!).Where(InCategory)
                .Where(i => i.Name.Contains(Options?.Match ?? "", StringComparison.OrdinalIgnoreCase))
                .GroupBy(i => Metric == "By category" ? i.Category : "").OrderBy(g => g.Key)
                .SelectMany(section => (section.Key == "" ? Array.Empty<string>() : new[] { "— " + section.Key + " —" })
                    .Concat(section.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(g => $"{g.Key}  {Number(g.Sum(i => i.Amount))}"))).ToArray();
            return percent with { Details = contents.Length == 0 ? ["Empty"] : contents };
        }
        if (percent.Percent == null || Metric == "Percent" || Extreme(Metric)) return percent;
        var first = blocks[0];
        if (blocks.Any(b => b.Unit != first.Unit || b.RateUnit != first.RateUnit)) return new("Mixed units");
        double rate = blocks.Sum(b => b.Flow);
        string unit = Unit(first.Unit), rateUnit = Unit(first.RateUnit);
        string text = Metric switch
        {
            "Room left" => $"{Number(room)} {unit} free",
            "Net flow" => (rate > 0 ? "+" : "") + Number(rate) + " " + rateUnit,
            "Time to full or empty" => Estimate(used, capacity, rate, unit, rateUnit),
            _ => $"{Number(used)} / {Number(capacity)} {unit}"
        };
        return new(text.TrimEnd(), percent.Percent);
    }

    internal static string Unit(string? unit) => unit switch
    {
        "Kilowatts" => "kW", "KilowattHours" => "kWh", "Liters" => "L", "LitersPerSecond" => "L/s",
        "Megawatts" => "MW", "MegawattHours" => "MWh", _ => unit ?? ""
    };

    private static string Number(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);

    // Convert only units with a known time basis. Never assume a game storage unit equals a second of output.
    private static string Estimate(double stored, double capacity, double rate, string unit, string flow)
    {
        if (rate == 0) return stored >= capacity ? "Full" : stored <= 0 ? "Empty" : "Steady";
        double seconds = unit.Length == 0 || flow.Length == 0 ? 0 :
            flow == unit + "/s" || unit == flow + "s" ? 1 :
            flow == unit + "/h" || unit == flow + "h" ? 3600 :
            (unit, flow) switch
            {
                ("J", "W") or ("kJ", "kW") or ("MJ", "MW") => 1,
                ("MWh", "kW") => 3600000, ("kWh", "MW") => 3.6,
                _ => 0
            };
        if (seconds == 0) return "Time N/A";
        double minutes = Math.Max(0, rate > 0 ? capacity - stored : stored) / Math.Abs(rate) * seconds / 60;
        double whole = Math.Ceiling(Math.Round(minutes, 8));
        string eta = minutes < 1 ? "<1 min" : whole < 60 ? $"{whole} min" :
            $"{Math.Floor(whole / 60)}h {whole % 60}m";
        return (rate > 0 ? "Full in " : "Empty in ") + eta;
    }
}
