using System.IO;
using System.Text.Json;

namespace VkbHosasControl;

internal sealed record MfdUnits(string SpeedUnit, string DistanceUnit, string MassUnit)
{
    private static readonly string Options = Path.Combine(App.DataHome,
        "SpaceEngineers2", "AppData", "EngineOptions", "GUIOptions");
    private static long nextRead;
    private static DateTime lastWrite;
    private static MfdUnits current = new("MetersPerSecond", "Meters", "Kilograms");

    internal static MfdUnits For(JsonElement? frame)
    {
        long now = Environment.TickCount64;
        if (now < nextRead) return current;
        nextRead = now + 1000;
        try
        {
            var written = File.GetLastWriteTimeUtc(Options);
            if (lastWrite == written || !File.Exists(Options)) return current;
            using var stream = File.Open(Options, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.TryGetProperty("$Value", out var value)) root = value;
            current = new(Option(root, "SpeedUnit", "MetersPerSecond"), Option(root, "DistanceUnit", "Meters"),
                Option(root, "MassUnit", "Kilograms"));
            lastWrite = written;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return current;
    }

    private static string Option(JsonElement root, string key, string fallback) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback : fallback;

    internal string Speed(double metersPerSecond) => SpeedUnit switch
    {
        "KilometersPerHour" => $"{metersPerSecond * 3.6:N1} km/h",
        "MilesPerHour" => $"{metersPerSecond * 2.2369362920544:N1} mph",
        _ => $"{metersPerSecond:N1} m/s"
    };

    internal string Distance(double meters) => DistanceUnit switch
    {
        "Feet" or "Imperial" => $"{meters * 3.280839895:N1} ft",
        "Miles" => $"{meters / 1609.344:N2} mi",
        "Kilometers" => $"{meters / 1000:N2} km",
        _ => Math.Abs(meters) >= 1000 ? $"{meters / 1000:N2} km" : $"{meters:N1} m"
    };

    internal string Mass(double kilograms) => MassUnit switch
    {
        "Pounds" or "Imperial" => $"{kilograms * 2.20462262185:N1} lb",
        "Tonnes" or "MetricTons" => $"{kilograms / 1000:N2} t",
        _ => $"{kilograms:N1} kg"
    };
}
