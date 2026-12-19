#if SE2_PLAYTEST
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Ocs.Lcd;

namespace SE2DamageMfd.Game;

internal static partial class CockpitStreams
{
    // Client-only graphics are scoped to the pilot's actual seat. Never consult
    // other blocks, or pass these identifiers to the shared text/layout writer.
    private static Dictionary<string,Target> PilotTargets(CubeBlockComponent seat)
    {
        var targets = new Dictionary<string,Target>(StringComparer.Ordinal);
        if (seat.Entity.TryGet<LcdMultiPanelComponent>() is not { } lcd) return targets;
        string block = $"pilot/{seat.Definition.Guid:N}";
        for (int i = 0; i < lcd.SurfaceCount; i++)
        {
            string id = $"{block}/{i}";
            targets[id] = new(id, $"{lcd.GetSurfaceEffectiveDisplayName(i)} ({i + 1})", true, lcd, i, block);
        }
        return targets;
    }

    private static string ApplyPilot(string? key, string? profile, Command command, Dictionary<string,Target> surfaces)
    {
        if (key == null || command.RadarProfile != profile || command.Screen is not { } screen ||
            !surfaces.TryGetValue(screen, out var target) || command.Block != target.Block ||
            !IsRadarTag(command.CommandId) || command.Direction != 0 || command.Clip != null ||
            command.Layout != null || command.Snapshot != null || command.StopLayout)
            return "Seat or profile changed. Reopen the picker.";

        var store = saved ??= Load();
        var current = store.GetValueOrDefault(key);
        var active = current?.GetValueOrDefault(screen);
        if (active?.Page != command.ExpectedPage || SourceSlot(active) != command.ExpectedSlot)
            return "The stream changed. Reopen the picker.";
        var next = new Dictionary<string,Assignment>(current ?? []);
        if (command.Page is { } page)
        {
            if (!NativeLcdImages.PilotRendererReady) return "The pilot display renderer is unavailable.";
            var previous = new List<(Target Display,Assignment Feed)>();
            if (!LcdRadarView.IsGraphic(page) || command.ExpectedProfile != profile ||
                command.Slot is < 1 or > 4 || command.Radar is not { Valid: true } view || !view.Matches(page) ||
                !TryPlanMove(current,null,surfaces,command.MoveFrom,screen,page,command.Slot,previous))
                return "Check the MFD source and reopen the picker.";
            foreach (var prior in previous) next.Remove(prior.Display.Id);
            next[screen] = new(page,null,default,Radar:view,RadarSlot:command.Slot,RadarMarker:command.CommandId);
        }
        else if (!next.Remove(screen)) return "This pilot display has already stopped.";

        var all = new Dictionary<string,Dictionary<string,Assignment>>(store);
        if (next.Count == 0) all.Remove(key); else all[key] = next;
        try { SaveStreams(all); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return "Could not save this pilot display. The previous assignment is unchanged."; }
        saved = all;
        return command.Page == null ? "Pilot display stopped." : "Pilot display saved · visible only to you.";
    }

    private static CockpitScreen[] BindPilotTargets(CubeBlockComponent seat, string? key, Dictionary<string,Target> targets)
    {
        var assignments = key == null ? null : saved!.GetValueOrDefault(key);
        return targets.Values.Select(t =>
        {
            var a = assignments?.GetValueOrDefault(t.Id);
            if (a is { Radar: { Valid:true } view, RadarMarker: { } tag, RadarSlot: >= 1 and <= 4 } &&
                IsRadarTag(tag) && view.Matches(a.Page))
                NativeLcdImages.BindPilotScreen(seat, t.Surface, tag, a.RadarSlot, view);
            var size = t.Lcd.Definition.Surfaces[t.Surface].Resolution;
            bool swap = (int)t.Lcd.GetSurfaceState(t.Surface).Orientation is 1 or 3;
            return new CockpitScreen(t.Id,t.Name,a?.Page,swap ? size.Y : size.X,swap ? size.X : size.Y,
                t.Block,t.Surface,null,SourceSlot(a));
        }).ToArray();
    }
}
#endif
