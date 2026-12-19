using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

internal static class CleanInstallPreferences
{
    internal static JsonObject Open(string root, string preferences)
    {
        string marker = Path.Combine(root, "clean-install.pending");
        if (!File.Exists(marker)) return Read(preferences);

        var previous = new JsonObject();
        if (File.Exists(preferences))
        {
            string archive = Path.Combine(root, "Clean Install Backups");
            Directory.CreateDirectory(archive);
            string backup = Path.Combine(archive, $"control-station-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json");
            File.Copy(preferences, backup);
            try { previous = Read(backup); }
            catch (JsonException) { } // A clean launch should still work with a damaged workspace file.
        }
        var restored = new JsonObject();
        foreach (string key in new[] { "LastActiveProfile", "LastActiveProfileUsedUtc", "BackupFolder", "Hardware",
            "OcsBackgroundAudio", "MuteMusic", "MusicVolume", "DisableHomeMotion", "HomeEngineer" })
            if (previous[key] is { } value) restored[key] = value.DeepClone();

        if (!File.Exists(Text(restored, "LastActiveProfile")))
        {
            var library = Path.Combine(root, "profiles");
            var folders = new[] { Path.Combine(library, "named"), Text(restored, "BackupFolder") ?? library };
            var profile = folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Where(file => Path.GetExtension(file).Equals(".se2controls", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            restored["LastActiveProfile"] = profile;
            restored.Remove("LastActiveProfileUsedUtc");
        }
        string temporary = preferences + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, restored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, preferences, overwrite: true);
            File.Delete(marker);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return restored;
    }

    private static JsonObject Read(string path) =>
        File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new() : new();

    private static string? Text(JsonObject source, string key) =>
        source[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
