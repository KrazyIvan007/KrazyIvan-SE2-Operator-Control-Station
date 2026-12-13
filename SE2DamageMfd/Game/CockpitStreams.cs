using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Library.Localization;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record CockpitStreamReport(string? Context, CockpitScreen[] Screens, string? CommandId, string? Message);
internal sealed record CockpitScreen(string Id, string Name, string? Page);

internal static class CockpitStreams
{
    private static readonly string StoragePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "VkbHosas", "cockpit-streams.json");
    private sealed record Target(string Id, string Name, bool IsSeat, LcdMultiPanelComponent Lcd, int Surface);
    private sealed record Assignment(string Page, string? OriginalText, LcdPanelContent OriginalContent, int Slot = 0);
    private sealed record Command(string Context, string CommandId, string? Screen, string? Page, int Slot = 0, int Direction = 0);
    private static Dictionary<string, Dictionary<string, Assignment>>? saved;
    private static string? scope, context, commandId, message;
    private static CubeBlockComponent? activeSeat;
    private static long nextWrite;
    private static readonly Dictionary<string, CockpitStreamText.Viewport> viewports = [];

    internal static void LeaveSeat()
    {
        activeSeat = null;
        scope = context = commandId = message = null;
        viewports.Clear();
    }

    internal static IEnumerable<string> RequestedPages(string? seatId, PlayerActivity? player)
    {
#if SE2_PLAYTEST
        return [];
#else
        if (seatId == null || player == null) return [];
        saved ??= Load();
        return saved.TryGetValue($"{player.Identity}/{seatId}", out var assignments)
            ? assignments.Values.Select(assignment => assignment.Page) : [];
#endif
    }

    internal static CockpitStreamReport? Update(Frame frame, CubeBlockComponent seat, BlockOctreeComponent? storage, string telemetryPath)
    {
#if SE2_PLAYTEST
        return new(null, [], null, "Cockpit streaming is available in regular single-player SE2.");
#else
        if (storage == null || frame.SeatId == null || frame.GridId == null || frame.Player is not { } player ||
            !frame.GridId.EndsWith($"/{GridHelper.GetGridId(storage.Entity.Data)}", StringComparison.Ordinal))
        {
            LeaveSeat();
            return new(null, [], null, "SE2 has not provided the matching cockpit grid or player identity.");
        }
        string key = $"{player.Identity}/{frame.SeatId}";
        if (scope != key || !ReferenceEquals(seat, activeSeat))
        {
            scope = key;
            activeSeat = seat;
            context = Guid.NewGuid().ToString("N");
            commandId = message = null;
            nextWrite = 0;
            viewports.Clear();
        }
        saved ??= Load();
        var surfaces = FindSurfaces(seat, storage);
        var commandPath = telemetryPath + ".cockpit-command.json";
        if (ReadCommand(commandPath) is { } command && command.Context == context)
        {
            commandId = command.CommandId;
            message = Apply(key, command, surfaces);
            Log.Write($"Cockpit stream request {commandId}: {message}");
            nextWrite = 0;
        }
        var assignments = saved.GetValueOrDefault(key);
        long now = Environment.TickCount64;
        if (assignments != null && now >= nextWrite)
        {
            nextWrite = now + 1000;
            var pageRows = new Dictionary<string, string[]>();
            foreach (var (id, assignment) in assignments)
            {
                if (!surfaces.TryGetValue(id, out var target) || !CockpitStreamText.Supports(assignment.Page)) continue;
                if (!pageRows.TryGetValue(assignment.Page, out var rows))
                    pageRows[assignment.Page] = rows = CockpitStreamText.Rows(frame, assignment.Page);
                if (!viewports.TryGetValue(id, out var viewport))
                    viewports[id] = viewport = new();
                var state = target.Lcd.GetSurfaceState(target.Surface);
                var resolution = target.Lcd.Definition.Surfaces[target.Surface].Resolution;
                bool rotated = (int)state.Orientation is 1 or 3;
                double fontSize = Math.Max(1, state.FontSize);
                double padding = Math.Max(0, state.Padding) * 2;
                int visibleRows = Math.Clamp((int)(((rotated ? resolution.X : resolution.Y) - padding) / (fontSize * 1.55)) - 2, 1, 40);
                int columns = Math.Clamp((int)(((rotated ? resolution.Y : resolution.X) - padding) / (fontSize * .9)), 4, 100);
                SetDisplay(target, viewport.Render(assignment.Page, rows, visibleRows, columns, now), LcdPanelContent.TextAndImage);
            }
        }
        return new(context, surfaces.Values.OrderByDescending(surface => surface.IsSeat)
            .ThenBy(surface => surface.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(surface => new CockpitScreen(surface.Id, surface.Name,
            assignments?.GetValueOrDefault(surface.Id)?.Page)).ToArray(), commandId, message);
#endif
    }

    private static Dictionary<string, Target> FindSurfaces(CubeBlockComponent seat, BlockOctreeComponent storage)
    {
        var surfaces = new Dictionary<string, Target>(StringComparer.Ordinal);
        var seatCell = seat.AABB.Min;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if (block?.Entity.TryGet<LcdMultiPanelComponent>() is not { } lcd) continue;
            var cell = block.AABB.Min;
            bool isSeat = cell.Equals(seatCell);
            string? name = block.Entity.TryGet<FunctionalBlockComponent>()?.DisplayName.EvaluateText();
            if (string.IsNullOrWhiteSpace(name)) name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
            for (int index = 0; index < lcd.SurfaceCount; index++)
            {
                string id = $"{cell.X},{cell.Y},{cell.Z}/{block.Definition.Guid:N}/{index}";
                string label = $"{(isSeat ? "Cockpit · " : "")}{name} · {lcd.GetSurfaceEffectiveDisplayName(index)} ({index + 1})";
                surfaces.TryAdd(id, new(id, label, isSeat, lcd, index));
            }
        }
        return surfaces;
    }

    private static Command? ReadCommand(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var payload = File.ReadAllText(path);
            File.Delete(path);
            return JsonSerializer.Deserialize<Command>(payload);
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    private static string Apply(string key, Command command, Dictionary<string, Target> surfaces)
    {
        var current = saved!.GetValueOrDefault(key);
        string? screen = command.Screen;
        string? page = command.Page;
        int slot = command.Slot;
        bool cycling = command.Direction is -1 or 1;
        if (cycling && screen == null && slot is >= 1 and <= 4)
        {
            screen = current?.FirstOrDefault(entry => entry.Value.Slot == slot).Key;
        }
        if (cycling && screen == null) return "Assign a screen from this MFD before cycling its page.";
        if (string.IsNullOrEmpty(screen) || !surfaces.TryGetValue(screen, out var target))
            return "That LCD is no longer available.";
        var existing = current?.GetValueOrDefault(screen);
        if (cycling)
        {
            if (existing == null) return "Start a stream on this LCD before cycling its page.";
            page = CockpitStreamText.Cycle(existing.Page, command.Direction);
            slot = existing.Slot;
        }
        var updated = current == null ? new Dictionary<string, Assignment>() : new Dictionary<string, Assignment>(current);
        if (page == null) updated.Remove(screen);
        else
        {
            if (!CockpitStreamText.Supports(page) || (!cycling && slot is < 1 or > 4))
                return "That MFD page cannot stream to an LCD yet.";
            if (!cycling)
                foreach (var assignedScreen in updated.Where(entry => entry.Value.Slot == slot).Select(entry => entry.Key).ToArray())
                    updated[assignedScreen] = updated[assignedScreen] with { Slot = 0 };
            var state = target.Lcd.GetSurfaceState(target.Surface);
            updated[screen] = new(page, existing == null ? state.Text : existing.OriginalText,
                existing?.OriginalContent ?? state.Content, slot);
        }
        var all = new Dictionary<string, Dictionary<string, Assignment>>(saved!);
        if (updated.Count == 0) all.Remove(key);
        else all[key] = updated;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StoragePath)!);
            var pending = StoragePath + $".{Environment.ProcessId}.tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(all));
            File.Move(pending, StoragePath, overwrite: true);
            saved = all;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "Could not save the cockpit stream assignment.";
        }
        viewports.Remove(screen);
        if (page != null) return $"Streaming {page} to {target.Name}.";
        if (existing != null && target.Lcd.GetSurfaceState(target.Surface).Text?.StartsWith(
                CockpitStreamText.Heading(existing.Page), StringComparison.Ordinal) == true)
            SetDisplay(target, existing.OriginalText ?? "", existing.OriginalContent);
        return "Cockpit stream stopped.";
    }

    private static void SetDisplay(Target target, string text, LcdPanelContent content)
    {
        var state = target.Lcd.GetSurfaceState(target.Surface);
        if (state.Text == text && state.Content == content) return;
        state.Text = text;
        state.Content = content;
        target.Lcd.SetSurfaceState(target.Surface, state);
    }

    private static Dictionary<string, Dictionary<string, Assignment>> Load() =>
        File.Exists(StoragePath)
            ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Assignment>>>(File.ReadAllText(StoragePath)) ?? []
            : [];
}
