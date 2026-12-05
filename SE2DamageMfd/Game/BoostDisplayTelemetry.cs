using System.Text.Json;

namespace SE2DamageMfd.Game;

internal static class BoostDisplayTelemetry
{
    private sealed record Snapshot(int ProcessId, DateTimeOffset CapturedUtc, int GridId,
        bool GroupFound, bool Active, bool Braking, Thruster[] Thrusters);

    private sealed record Thruster(int X, int Y, int Z, string Direction, bool Engaged, double? Percent);

    internal static BoostReport? Read(string telemetryFile, int gridId)
    {
        if (gridId < 0) return null;
        var file = Path.Combine(Path.GetDirectoryName(telemetryFile)!, "boost.json");
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1024 * 1024) return null;
            var frame = JsonSerializer.Deserialize<Snapshot>(stream);
            if (frame == null || frame.ProcessId != Environment.ProcessId || frame.GridId != gridId ||
                DateTimeOffset.UtcNow - frame.CapturedUtc is var age && (age < TimeSpan.Zero || age > TimeSpan.FromSeconds(2)))
                return null;
            var thrusters = (frame.Thrusters ?? [])
                .Select(thruster => new BoostThruster(thruster.X, thruster.Y, thruster.Z, thruster.Direction,
                    thruster.Percent is double percent && double.IsFinite(percent) ? Math.Clamp(percent / 100, 0, 1) : null,
                    thruster.Engaged))
                .ToArray();
            return new(frame.GroupFound, frame.Active, frame.Braking, thrusters, [], []);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
