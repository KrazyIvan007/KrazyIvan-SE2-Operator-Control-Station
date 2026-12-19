using System.Collections.ObjectModel;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal static class RadarPalette
{
    internal static IReadOnlyDictionary<string,string> Defaults { get; } =
        new ReadOnlyDictionary<string,string>(new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["Friendly"] = "#76F5A6",
            ["Neutral"] = "#EDF7FC",
            ["Hostile"] = "#FF6776",
            ["Ore"] = "#DE8249",
            ["Locked"] = "#FFE65B",
            ["Player"] = "#C989FF",
            ["LockedPlayer"] = "#FF52BD"
        });

    private static readonly Dictionary<string,(string Hex, Brush Brush)> cache = new(StringComparer.Ordinal);

    internal static Brush BrushFor(IReadOnlyDictionary<string,string>? colors, string key)
    {
        if (!Defaults.TryGetValue(key,out var fallback)) fallback = Defaults["Neutral"];
        string hex = colors != null && colors.TryGetValue(key,out var custom) && IsColor(custom) ? custom : fallback;
        if (cache.TryGetValue(key,out var existing) && existing.Hex == hex) return existing.Brush;
        var brush = ColorBrush(hex);
        cache[key] = (hex,brush);
        return brush;
    }

    private static bool IsColor(string? value) =>
        value is { Length: 7 or 9 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
