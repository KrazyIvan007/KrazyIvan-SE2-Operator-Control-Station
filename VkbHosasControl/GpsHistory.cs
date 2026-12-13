using System.IO;
using System.Text.Json;

namespace VkbHosasControl;

internal sealed class GpsHistory(string path)
{
    internal sealed record Entry(DateTimeOffset FirstSeen, DateTimeOffset? Created,
        DateTimeOffset? LastNearby, bool Shared);

    private Dictionary<string, Entry>? entries;
    private readonly Dictionary<string, string> liveMarkerKeys = new(StringComparer.Ordinal);
    private string? observedWorld;
    private long nextSample;
    private long nextSave;
    private bool changed;

    internal Entry? Read(string world, JsonElement point)
    {
        if (Key(world, point) is not { } key) return null;
        return Entries().GetValueOrDefault(key);
    }

    internal void Observe(JsonElement gps)
    {
        long tick = Environment.TickCount64;
        if (tick < nextSample) return;
        nextSample = tick + 1000;
        string world = MfdDisplayWindow.String(gps, "WorldId");
        if (world.Length == 0 || !gps.TryGetProperty("Points", out var points) || points.ValueKind != JsonValueKind.Array)
            return;
        if (observedWorld != world)
        {
            liveMarkerKeys.Clear();
            observedWorld = world;
        }
        var here = gps.TryGetProperty("CurrentPosition", out var position) ? Coordinates(position) : null;
        var now = DateTimeOffset.UtcNow;
        var saved = Entries();
        foreach (var point in points.EnumerateArray())
        {
            if (Key(world, point) is not { } key || Coordinates(point) is not { } target) continue;
            var existing = saved.GetValueOrDefault(key);
            var previous = existing;
            var id = MfdDisplayWindow.String(point, "Id");
            if (id.Length > 0)
            {
                if (previous == null && liveMarkerKeys.TryGetValue(id, out var previousKey))
                    previous = saved.GetValueOrDefault(previousKey);
                liveMarkerKeys[id] = key;
            }
            var created = point.TryGetProperty("CreatedAt", out var date) && date.ValueKind == JsonValueKind.String &&
                date.TryGetDateTimeOffset(out var createdAt) ? createdAt : previous?.Created;
            var nearby = previous?.LastNearby;
            if (here is { } own && InVisitRange(own.X - target.X, own.Y - target.Y, own.Z - target.Z))
                nearby = now;
            bool shared = previous?.Shared == true ||
                point.TryGetProperty("SharedByOcs", out var sent) && sent.ValueKind == JsonValueKind.True;
            var updated = new Entry(previous?.FirstSeen ?? now, created, nearby, shared);
            if (updated == existing) continue;
            saved[key] = updated;
            changed = true;
        }
        if (tick >= nextSave) Save();
    }

    internal static bool InVisitRange(double x, double y, double z) =>
        x * x + y * y + z * z <= 5000d * 5000d;

    internal void Save()
    {
        if (!changed || entries == null) return;
        nextSave = Environment.TickCount64 + 20000;
        string temporary = path + $".{Environment.ProcessId}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            File.Move(temporary, path, overwrite: true);
            changed = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private Dictionary<string, Entry> Entries()
    {
        if (entries != null) return entries;
        try
        {
            if (File.Exists(path))
                entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return entries ??= new(StringComparer.Ordinal);
    }

    private static string? Key(string world, JsonElement point) =>
        world.Length > 0 && Coordinates(point) is { } target
            ? FormattableString.Invariant($"{world}/{target.X:R}/{target.Y:R}/{target.Z:R}/{MfdDisplayWindow.String(point, "Name")}")
            : null;

    private static (double X, double Y, double Z)? Coordinates(JsonElement point) =>
        Number(point, "X") is { } x && Number(point, "Y") is { } y && Number(point, "Z") is { } z
            ? (x, y, z) : null;

    private static double? Number(JsonElement point, string axis) =>
        point.ValueKind == JsonValueKind.Object && point.TryGetProperty(axis, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number : null;
}
