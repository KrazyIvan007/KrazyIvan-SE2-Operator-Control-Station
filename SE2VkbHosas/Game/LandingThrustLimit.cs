using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Movement;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed class LandingThrustLimit
{
    private static readonly string DirectoryPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");
    private const int SampleLifetime = 500;
    private CubeBlockComponent? seat;
    private long nextRead;
    private float limit = 1;

    private sealed record Options(int ProcessId, string? GridId, bool LandingThrustLimitEnabled,
        int LandingThrustLimitPercent, int LandingRange, bool LandingNamedOnly, string? LandingConnectorId = null);

    internal float Read(CubeBlockComponent? currentSeat)
    {
        long now = Environment.TickCount64;
        if (!ReferenceEquals(seat, currentSeat))
        {
            seat = currentSeat;
            limit = 1;
            nextRead = 0;
        }
        if (currentSeat == null || now < nextRead) return limit;
        nextRead = now + 75;
        limit = ReadFiles(currentSeat, now);
        return limit;
    }

    private static float ReadFiles(CubeBlockComponent seat, long now)
    {
        string path = Path.Combine(DirectoryPath, "motion-options.json");
        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            if (age < TimeSpan.Zero || age >= TimeSpan.FromSeconds(2)) return 1;
            using var optionsStream = Open(path);
            var options = JsonSerializer.Deserialize<Options>(optionsStream);
            if (options is not { LandingThrustLimitEnabled: true, LandingThrustLimitPercent: >= 1 and < 100,
                LandingRange: >= 10 and <= 100 } || options.ProcessId != Environment.ProcessId) return 1;

            var save = Sessions.Client?.SessionComponents.TryGet<GameSaveInfoSessionComponent>() ??
                Sessions.Server?.SessionComponents.TryGet<GameSaveInfoSessionComponent>();
            int grid = GridHelper.GetGridId(seat.Grid.Data);
            if (save == null || save.PersistentID == Guid.Empty || grid < 0 ||
                options.GridId != $"{save.PersistentID:N}/{grid}") return 1;
            var cell = seat.AABB.Min;
            string seatId = $"{options.GridId}/{cell.X},{cell.Y},{cell.Z}";
            using var landingStream = Open(Path.Combine(DirectoryPath, "landing.json"));
            using var landing = JsonDocument.Parse(landingStream);
            var root = landing.RootElement;
            if (root.GetProperty("ProcessId").GetInt32() != options.ProcessId ||
                root.GetProperty("SeatId").GetString() != seatId) return 1;
            long measured = root.GetProperty("LandingMeasuredAt").GetInt64();
            if (measured <= 0 || measured > now || now - measured >= SampleLifetime) return 1;
            var report = root.GetProperty("Landing");
            if (report.ValueKind != JsonValueKind.Object) return 1;
            string pairKey = options.LandingNamedOnly ? "Parking" : "Nearest";
            if (!string.IsNullOrEmpty(options.LandingConnectorId))
            {
                if (!report.TryGetProperty("SelectedConnectorId", out var selected) ||
                    selected.ValueKind != JsonValueKind.String || selected.GetString() != options.LandingConnectorId) return 1;
                pairKey = "Selected";
            }
            else if (report.TryGetProperty("SelectedConnectorId", out var previous) &&
                previous.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(previous.GetString())) return 1;
            if (!report.TryGetProperty(pairKey, out var pair) ||
                pair.ValueKind != JsonValueKind.Object) return 1;
            double distance = pair.GetProperty("Distance").GetDouble();
            return distance >= 0 && distance <= options.LandingRange ? options.LandingThrustLimitPercent / 100f : 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            KeyNotFoundException or InvalidOperationException or FormatException) { return 1; }
    }

    private static FileStream Open(string path) =>
        File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    internal static void ClampTranslation(ref MovementInputs input, float limit)
    {
        float forward = input.Forward - input.Backward;
        float right = input.Right - input.Left;
        float up = input.Up - input.Down;
        float peak = Math.Max(Math.Abs(forward), Math.Max(Math.Abs(right), Math.Abs(up)));
        if (peak <= limit) return;

        // Scale all directions together to preserve the requested direction.
        float scale = limit / peak;
        input.Forward = Math.Max(0, forward) * scale;
        input.Backward = Math.Max(0, -forward) * scale;
        input.Right = Math.Max(0, right) * scale;
        input.Left = Math.Max(0, -right) * scale;
        input.Up = Math.Max(0, up) * scale;
        input.Down = Math.Max(0, -up) * scale;
    }
}
