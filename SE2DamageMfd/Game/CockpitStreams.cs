using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.VRage.Library.Localization;
using SE2Core;
using Ocs.Lcd;
using ProductionDisplay = Ocs.Production.ProductionDisplay;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Sound;

namespace SE2DamageMfd.Game;

internal sealed record CockpitStreamReport(string? Context, CockpitScreen[] Screens, string? CommandId, string? Message,
    Dictionary<string,LcdReading>? Readings = null, string? RadarProfile = null, bool Identifying = false,
    CockpitScreen[]? PilotScreens = null);
internal sealed record CockpitScreen(string Id, string Name, string? Page, int Width, int Height, string Block, int Surface,
    LcdLayout? Layout, int SourceSlot = 0, LcdDevice? PanelOrigin=null);

internal static partial class CockpitStreams
{
    private static readonly string StoragePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "VkbHosas", "cockpit-streams.json");
    private sealed record Target(string Id, string Name, bool IsSeat, LcdMultiPanelComponent Lcd, int Surface, string Block);
    private sealed record Assignment(string Page, string? OriginalText, LcdPanelContent OriginalContent, int Slot = 0,
        LcdLayout? Layout = null, Style? OriginalStyle = null, LcdRadarView? Radar = null,
        string? RadarMarker = null, int RadarSlot = 0, int TextSourceSlot = 0, BoardLink? Notes = null);
    private sealed record Command(string Context, string CommandId, string? Screen, string? Page, int Slot = 0,
        int Direction = 0, LcdLayout? Layout = null, bool StopLayout = false, string? Block = null, string? Snapshot = null,
        string[]? Clip = null, int FramesPerSecond = 0, string? Speaker = null, LcdRadarView? Radar = null,
        string? RadarProfile = null, bool? Identify = null, string? ExpectedPage = null,
        int ExpectedSlot = 0, string? ExpectedProfile = null, Dictionary<string,string>? MoveFrom = null,
        NoteSource? Notes = null, bool UnlinkNotes = false, int? ProductionGrid = null, string? ManagerPage = null);
    private static Dictionary<string, Dictionary<string, Assignment>>? saved;
    private static string? scope, context, commandId, message;
    private static CubeBlockComponent? activeSeat;
    private static CockpitStreamReport? lastRadarReport;
    private static long lastRadarVerified;
    private static long nextWrite;
    private static int SourceSlot(Assignment? a) => a == null ? 0 :
        LcdRadarView.IsGraphic(a.Page) ? a.RadarSlot : a.Slot != 0 ? a.Slot : a.TextSourceSlot;
    private static readonly Dictionary<string, CockpitStreamText.Viewport> viewports = [];
    private static readonly Dictionary<string,string> writtenText = [];

    internal static void LeaveSeat()
    {
        NativeLcdImages.ClearRadarSeat();
#if !SE2_PLAYTEST
        foreach (var capture in radarCaptures.Values) RestoreRadar(capture);
        radarCaptures.Clear();
#endif
        activeSeat = null;
        lastRadarReport = null;
        scope = context = commandId = message = null;
        viewports.Clear();
        writtenText.Clear();
    }

    private static string? RadarKey(string? profile, string identity, string grid, string seat) =>
#if SE2_PLAYTEST
        Guid.TryParseExact(profile,"N",out _) ? $"pilot/{profile}/{identity}/{seat}" : null;
#else
        Guid.TryParseExact(profile,"N",out _) ? $"radar/{profile}/{identity}/{grid}" : null;
#endif

    internal static IEnumerable<string> RequestedPages(string? seatId, PlayerActivity? player, string? profile)
    {
        if (seatId == null || player == null) return [];
        saved ??= Load();
        IEnumerable<string> pages = [];
        if (saved.TryGetValue(Key(player,seatId),out var assignments))
            pages = assignments.Values.SelectMany(a => a.Layout is { } layout && layout.Valid() ? layout.Pages() :
                new[] { LcdRadarView.IsGraphic(a.Page) ? "LCD Radar" : a.Page });
        int cell = seatId.LastIndexOf('/');
        if (cell > 0 && RadarKey(profile,$"{player.Identity}",seatId[..cell],seatId) is { } key &&
            saved.TryGetValue(key,out var graphics))
            pages = pages.Append(graphics.Values.Any(a => a.Page != "Landing Assist") ? "LCD Radar" : "LCD Landing");
        return pages;
    }

    private static string Key(PlayerActivity player, string seatId) =>
#if SE2_PLAYTEST
        $"playtest/{player.Identity}/{seatId}";
#else
        $"{player.Identity}/{seatId}";
#endif

    private static Dictionary<string, LcdReading> ReadingsWithoutDevices(Dictionary<string, LcdReading> values)
    {
        foreach (var (key, value) in values)
            if (value.Devices != null) values[key] = value with { Devices = null };
        return values;
    }

    internal static CockpitStreamReport? Update(Frame frame, CubeBlockComponent seat, BlockOctreeComponent? storage,
        string telemetryPath, string? radarProfile)
    {
#if SE2_PLAYTEST
        // Remote clients need only their occupied seat. Shared writes still
        // require verified server storage and MayPublish on each block.
        if (frame.SeatId == null || frame.GridId == null || frame.Player is not { } player ||
            frame.SeatOccupied != true || !frame.GridId.EndsWith($"/{GridHelper.GetGridId(seat.Grid.Data)}", StringComparison.Ordinal) ||
            storage != null && GridHelper.GetGridId(storage.Entity.Data) != GridHelper.GetGridId(seat.Grid.Data))
#else
        // Server block lookup can miss its 7 ms budget. Allow two short retries
        // for the same occupied seat. Do not process any commands or write LCDs
        // until the server grid is verified again.
        if (storage == null && lastRadarReport is { } held && Sessions.Server != null &&
            held.RadarProfile == radarProfile && ReferenceEquals(seat,activeSeat) &&
            frame.Player != null && frame.SeatId != null && Key(frame.Player,frame.SeatId) == scope &&
            Environment.TickCount64 - lastRadarVerified < 2500)
            return held with { Message = "Waiting for the LCD grid to refresh." };
        if (storage == null || frame.SeatId == null || frame.GridId == null || frame.Player is not { } player ||
            !frame.GridId.EndsWith($"/{GridHelper.GetGridId(storage.Entity.Data)}", StringComparison.Ordinal))
#endif
        {
            LeaveSeat();
            return new(null, [], null, "SE2 has not provided the matching cockpit grid or player identity.");
        }
        string key = Key(player, frame.SeatId);
#if SE2_PLAYTEST
        string? pilotKey = RadarKey(radarProfile,player.Identity,frame.GridId,frame.SeatId);
        string? radarKey = null;
        var pilotTargets = PilotTargets(seat);
#else
        string? radarKey = RadarKey(radarProfile,player.Identity,frame.GridId,frame.SeatId);
#endif
        if (scope != key || !ReferenceEquals(seat, activeSeat))
        {
            LeaveSeat();
            scope = key;
            activeSeat = seat;
            context = Guid.NewGuid().ToString("N");
            commandId = message = null;
            nextWrite = 0;
            viewports.Clear();
        }
        saved ??= Load();
        if (radarKey != null) MigrateRadar(key,radarKey);
        var surfaces = storage == null ? new Dictionary<string,Target>() : FindSurfaces(seat, storage);
        var boardKey = BoardKey(frame.GridId);
        var productionKey = ProductionKey(frame.GridId);
        LcdLayout? requestedLayout = null;
        var commandPath = telemetryPath + ".cockpit-command.json";
        if (ReadCommand(commandPath) is { } command && command.Context == context)
        {
            commandId = command.CommandId;
            requestedLayout = command.Layout;
            bool radarRequest = LcdRadarView.IsGraphic(command.Page) || command.RadarProfile != null;
            bool radarTarget = radarKey != null && command.Screen != null &&
                saved.GetValueOrDefault(radarKey)?.ContainsKey(command.Screen) == true;
            if (command.Identify is { } identify)
            {
                message = NativeLcdImages.IdentifyCockpit(seat, identify);
            }
            else if (command.ProductionGrid != null)
            {
                if (storage == null || command.Screen is not { } display || command.Notes != null || radarRequest ||
                    command.Clip != null || command.Snapshot != null || NativeLcdImages.Identifying)
                    message = "Select an authorized LCD on the seated grid.";
                else if (command.Page != null && OtherGridStream(frame.GridId, display))
                    message = "Another seat or stream uses this LCD.";
                else
                    message = Apply(productionKey, command, surfaces, storage);
            }
            else if (command.Screen != null && saved.GetValueOrDefault(productionKey)?.ContainsKey(command.Screen) == true)
                message = "Stop this stream in Grid Management first.";
            else if (command.Notes != null)
                message = ApplyNotes(frame,radarProfile,player.Identity,boardKey,command,surfaces);
            else if (command.Screen != null && saved.GetValueOrDefault(boardKey)?.ContainsKey(command.Screen)==true)
                message = "Unlink the notebook in Player Management first.";
#if SE2_PLAYTEST
            else if (radarRequest) message = ApplyPilot(pilotKey, radarProfile, command, pilotTargets);
#endif
            else if (storage == null) message = "No authorized shared LCDs are available.";
            else if (radarRequest && (radarKey == null || command.RadarProfile != radarProfile ||
                command.Screen == null || command.Direction != 0 || command.Page != null && !LcdRadarView.IsGraphic(command.Page) ||
                command.Clip != null || command.Layout != null || command.Snapshot != null || command.StopLayout))
                message = "The Radar profile changed. Reopen the picker.";
            else if (command.ExpectedProfile != null && command.Screen is { } requested && command.Page != null &&
                command.Direction == 0 && command.Clip == null && command.Layout == null &&
                command.Snapshot == null && !command.StopLayout)
            {
                // A replacement may move between the seat's native text table and
                // the profile/grid graphics table. Validate both before committing either.
                var text = saved.GetValueOrDefault(key)?.GetValueOrDefault(requested);
                var graphic = radarKey == null ? null : saved.GetValueOrDefault(radarKey)?.GetValueOrDefault(requested);
                var active = text ?? graphic;
                if (command.ExpectedProfile != radarProfile || text != null && graphic != null ||
                    active?.Page != command.ExpectedPage || SourceSlot(active) != command.ExpectedSlot ||
                    !surfaces.TryGetValue(requested,out var chosen) || chosen.Block != command.Block)
                    message = "This LCD or its stream changed. Reopen the picker and select the screen again.";
                else
                    message = Apply(radarRequest ? radarKey! : key,command,surfaces,storage,
                        radarRequest ? key : radarKey,confirmed:true);
            }
            else if (radarRequest && command.Page != null && saved.GetValueOrDefault(key)?.ContainsKey(command.Screen!) == true)
                message = "Stop the existing text stream on this LCD first.";
            else if (!radarRequest && radarTarget)
                message = "Stop Radar on this LCD first.";
            else
                message = Apply(radarRequest ? radarKey! : key, command, surfaces, storage);
            Log.Write($"Cockpit stream request {commandId}: {message}");
            nextWrite = 0;
        }
        var assignments = saved.GetValueOrDefault(key);
        var radarAssignments = radarKey == null ? null : saved.GetValueOrDefault(radarKey);
        NativeLcdImages.BeginRadarSeat(seat,context!,frame);
#if SE2_PLAYTEST
        var pilotScreens = BindPilotTargets(seat, pilotKey, pilotTargets);
#else
        if (radarAssignments != null && NativeLcdImages.SupportsLocalImages)
            foreach (var (id, assigned) in radarAssignments.ToArray())
                if (assignments?.ContainsKey(id) != true &&
                    assigned is { Radar: { Valid:true } view, RadarMarker: { } tag } && view.Matches(assigned.Page) &&
                    surfaces.TryGetValue(id,out var display) && IsRadarTag(tag))
                {
                    string marker = RadarText(tag);
                    if (CaptureRadar(display, marker, assigned, radarAssignments))
                        NativeLcdImages.BindRadar(marker, assigned.RadarSlot, view);
                }
#endif
        var values = Readings(frame);
        if (frame.LcdBlocks is { Mirrors.Length: > 0 } inputs && !NativeLcdImages.Identifying)
        {
            foreach (var id in inputs.Mirrors)
            {
                if (!surfaces.TryGetValue(id, out var source) ||
                    assignments?.GetValueOrDefault(id)?.Layout?.Lines.Any(l=>l.Mirror!=null)==true ||
                    radarAssignments?.ContainsKey(id) == true) continue;
                var panel = source.Lcd.GetSurfaceState(source.Surface);
                if (panel.Content != LcdPanelContent.TextAndImage || string.IsNullOrWhiteSpace(panel.Text) ||
                    IsRadarMarker(panel.Text)) continue;
                string text=panel.Text;
                if(assignments?.GetValueOrDefault(id)?.Layout is { } board && board.Valid())
                {
                    var res=source.Lcd.Definition.Surfaces[source.Surface].Resolution;
                    int cols=LcdLayout.Columns((int)panel.Orientation is 1 or 3 ? res.Y : res.X,board.FontSize);
                    text=string.Join("\n",board.Render(board.AtPanel(values,Panel(source)),cols).Select(r=>r.Text+r.Gauge));
                }
                values[LcdLayout.MirrorPrefix + id] = LcdLayout.MirrorReading(source.Name,text);
            }
        }
        long now = Environment.TickCount64;
        if (assignments != null && now >= nextWrite)
        {
            nextWrite = now + 1000;
            var pageRows = new Dictionary<string, string[]>();
            foreach (var (id, assignment) in assignments)
            {
                if (!surfaces.TryGetValue(id, out var target)) continue;
                if (assignment.Layout is { } layout)
                {
                    // Only the accepted assignment contains this command's layout instance.
                    // A rejected request must keep its error even when an older board refreshes.
                    if (layout.Valid())
                    {
                        bool applied = WriteLayout(target, layout, values);
                        if (ReferenceEquals(requestedLayout, layout))
                        {
                            message = applied ? $"SE2 confirmed live text on {target.Name}." :
                                $"Layout saved. Waiting for SE2 to show the text on {target.Name}.";
                            Log.Write($"OCS-LCDs {commandId}: {message}");
                        }
                    }
                    continue;
                }
                if (!CockpitStreamText.Supports(assignment.Page)) continue;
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
                string text = viewport.Render(assignment.Page, rows, visibleRows, columns, now);
                SetDisplay(target, text, LcdPanelContent.TextAndImage);
                writtenText[id] = text;
            }
        }
        // Device details are needed locally for live text, but only sent when editing a board.
        if (frame.LcdBlocks is { Editor: false } local)
        {
            values = ReadingsWithoutDevices(values);
            foreach (var sourceId in local.Mirrors) values.Remove(LcdLayout.MirrorPrefix + sourceId);
        }
        var report = new CockpitStreamReport(context, surfaces.Values.OrderByDescending(surface => surface.IsSeat)
            .ThenBy(surface => surface.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(surface =>
            {
                var active = saved.GetValueOrDefault(productionKey)?.GetValueOrDefault(surface.Id) ??
                    saved.GetValueOrDefault(boardKey)?.GetValueOrDefault(surface.Id) ??
                    assignments?.GetValueOrDefault(surface.Id) ?? radarAssignments?.GetValueOrDefault(surface.Id);
                var resolution = surface.Lcd.Definition.Surfaces[surface.Surface].Resolution;
                bool swap = (int)surface.Lcd.GetSurfaceState(surface.Surface).Orientation is 1 or 3;
                return new CockpitScreen(surface.Id, surface.Name, active?.Page, swap ? resolution.Y : resolution.X,
                    swap ? resolution.X : resolution.Y, surface.Block, surface.Surface, active?.Layout, SourceSlot(active),frame.LcdBlocks?.Editor==true?Panel(surface):null);
            }).ToArray(), commandId, message, values, radarProfile, NativeLcdImages.Identifying
#if SE2_PLAYTEST
            , pilotScreens
#endif
        );
        lastRadarReport = report.Identifying || radarAssignments?.Count > 0 ? report : null;
        lastRadarVerified = Environment.TickCount64;
        return report;
    }

    // Upgrade the seat-only assignments created by the first local Radar test.
    // Copy-on-write keeps both the original text links and recovery state on failure.
    private static void MigrateRadar(string seat,string grid)
    {
        if (!saved!.TryGetValue(seat,out var old) || !old.Values.Any(a=>a.Page=="Radar")) return;
        var text = new Dictionary<string,Assignment>(old);
        var radar = new Dictionary<string,Assignment>(saved.GetValueOrDefault(grid) ?? []);
        foreach (var (surface,assignment) in old)
            if (assignment.Page == "Radar")
            {
                radar.TryAdd(surface,assignment with { Slot=0 });
                text.Remove(surface);
            }
        var next = new Dictionary<string,Dictionary<string,Assignment>>(saved) { [grid]=radar };
        if (text.Count == 0) next.Remove(seat); else next[seat]=text;
        SaveStreams(next);
        saved = next;
    }

    private static bool IsRadarMarker(string text) =>
        text.StartsWith(CockpitStreamText.Heading("Radar") + "Standby · ", StringComparison.Ordinal);

    private static Dictionary<string, Target> FindSurfaces(CubeBlockComponent seat, BlockOctreeComponent storage)
    {
        var surfaces = new Dictionary<string, Target>(StringComparer.Ordinal);
        var seatCell = seat.AABB.Min;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if (block?.Entity.TryGet<LcdMultiPanelComponent>() is not { } lcd) continue;
#if SE2_PLAYTEST
            if (!MayPublish(block)) continue;
#endif
            var cell = block.AABB.Min;
            bool isSeat = cell.Equals(seatCell);
            string? name = block.Entity.TryGet<FunctionalBlockComponent>()?.DisplayName.EvaluateText();
            if (string.IsNullOrWhiteSpace(name)) name = block.Definition.LocalizableBlockTypeDisplayName.EvaluateText();
            for (int index = 0; index < lcd.SurfaceCount; index++)
            {
                string id = SurfaceId(block,index);
                string label = $"{(isSeat ? "Cockpit · " : "")}{name} · {lcd.GetSurfaceEffectiveDisplayName(index)} ({index + 1})";
                surfaces.TryAdd(id, new(id, label, isSeat, lcd, index, ControlPanelTelemetry.GetItemId(block.Entity)));
            }
        }
        return surfaces;
    }

    private static Command? ReadCommand(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 65536) return null;
            var payload = File.ReadAllText(path);
            File.Delete(path);
            return JsonSerializer.Deserialize<Command>(payload);
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    private static string Apply(string key, Command command, Dictionary<string, Target> surfaces, BlockOctreeComponent storage,
        string? otherKey = null, bool confirmed = false)
    {
        var current = saved!.GetValueOrDefault(key);
        string? screen = command.Screen;
        string? page = command.Page;
        int slot = command.Slot;
        bool cycling = command.Direction is -1 or 1;
        if (cycling && screen == null && slot is >= 1 and <= 4)
        {
            screen = current?.FirstOrDefault(entry => !LcdRadarView.IsGraphic(entry.Value.Page) && entry.Value.Slot == slot).Key;
        }
        if (cycling && screen == null) return "Assign a screen from this MFD before cycling its page.";
        if (string.IsNullOrEmpty(screen) || !surfaces.TryGetValue(screen, out var target))
            return "That LCD is no longer available.";
        var other = otherKey != null ? saved!.GetValueOrDefault(otherKey) : null;
        var existing = current?.GetValueOrDefault(screen) ?? other?.GetValueOrDefault(screen);
#if !SE2_PLAYTEST
        if (LcdRadarView.IsGraphic(page) || LcdRadarView.IsGraphic(existing?.Page))
        {
            if (cycling) return "Stop the live Radar stream before cycling text pages.";
            if (target.Block != command.Block) return "That LCD has changed. Select it again.";
            if (!confirmed && page != null && existing != null && existing.Page != page)
                return "Stop the current stream on this LCD first.";
            if (LcdRadarView.IsGraphic(page))
            {
                if (!NativeLcdImages.SupportsLocalImages || command.Radar is not { Valid:true } ||
                    !command.Radar.Matches(page!) ||
                    !IsRadarTag(command.CommandId) || slot is < 1 or > 4)
                    return "Live graphics need the Single Player renderer and a valid MFD.";
            }
        }
        if (command.Clip != null)
        {
            if (target.Block != command.Block || existing != null || !NativeLcdImages.SupportsLocalImages)
                return "Stop other streams and confirm the video screen first.";
            SoundBlockServerComponent? speaker = null;
            if (command.Speaker != null)
            {
                foreach (var block in storage.GetAllCubeBlocks())
                    if (block?.Entity.TryGet<SoundBlockServerComponent>() is { } sound &&
                        ControlPanelTelemetry.GetItemId(block.Entity) == command.Speaker) { speaker = sound; break; }
                if (speaker == null || speaker.Sounds.Count == 0 || speaker.IsPlaying || speaker.Looping)
                    return "Select an idle sound block with a non-looping sound on the same grid.";
            }
            var failure = NativeLcdImages.ApplyClip(target.Lcd,target.Surface,command.Clip,command.FramesPerSecond);
            if (failure != null) return failure;
            speaker?.RequestPlay();
            return $"Assigned {command.Clip.Length} frames to {target.Name}. OCS target {command.FramesPerSecond} fps.";
        }
        if (command.Snapshot != null)
        {
            if (target.Block != command.Block || existing != null || !NativeLcdImages.SupportsLocalImages ||
                target.Lcd.Entity.TryGet<FunctionalBlockComponent>() is not { } block)
                return "Stop other streams and confirm the selected LCD first.";
            return NativeLcdImages.Apply([block], target.Surface.ToString(), command.Snapshot, snapshot: true)
                ?? $"Assigned the local snapshot to {target.Name}.";
        }
#endif
        bool production = command.ProductionGrid.HasValue;
        if (production)
        {
            if (command.ProductionGrid != GridHelper.GetGridId(storage.Entity.Data) || target.Block != command.Block ||
                command.Direction != 0 || slot != 0 || command.Layout != null || command.StopLayout ||
                (page == null ? existing?.Page != (command.ManagerPage ?? ProductionDisplay.Page) || !ProductionDisplay.Managed(existing?.Page) : !ProductionDisplay.Managed(page) || existing != null))
                return "LCD assignment or grid changed. Select an unused LCD on the seated grid.";
        }
        else if (ProductionDisplay.Managed(page) || ProductionDisplay.Managed(existing?.Page))
            return "Manage this LCD in Grid Management.";
        bool setup = command.Layout != null || command.StopLayout;
#if SE2_PLAYTEST
        if (!setup && !production) return "Only native OCS-LCDs layouts are enabled in the playtest.";
#endif
        if (setup && (command.Block != target.Block || cycling || command.Direction != 0 || slot != 0 ||
            (command.StopLayout ? page != null || command.Layout != null || existing?.Layout == null
                : page != LcdLayout.Page || command.Layout?.Valid() != true)))
            return "The LCD or layout has changed. Select the screen again.";
        if (command.Layout is { } plan)
        {
            foreach (var mirror in plan.Lines.Select(l => l.Mirror).OfType<LcdPick>())
            {
                if (mirror.Cell == screen || !surfaces.TryGetValue(mirror.Cell, out var source) ||
                    mirror.Name != source.Name || current?.GetValueOrDefault(source.Id)?.Layout?.Lines.Any(l=>l.Mirror!=null)==true || other?.ContainsKey(source.Id) == true)
                    return "Choose a different text screen without a mirror or graphics stream.";
                var panel = source.Lcd.GetSurfaceState(source.Surface);
                if (panel.Content != LcdPanelContent.TextAndImage || string.IsNullOrWhiteSpace(panel.Text) ||
                    IsRadarMarker(panel.Text) || NativeLcdImages.Identifying)
                    return "Choose a source LCD with visible native text.";
            }
        }
        if (!confirmed && existing != null && (existing.Layout != null) != setup)
            return existing.Layout != null ? "Stop OCS-LCDs on that screen first." : "Stop the existing MFD stream first.";
        if (cycling)
        {
            if (existing == null) return "Start a stream on this LCD before cycling its page.";
            page = CockpitStreamText.Cycle(existing.Page, command.Direction);
            slot = existing.Slot;
        }
        // Only an explicit picker assignment moves a feed. Never infer a move
        // from switching desktop pages, cycling text, stopping or applying a layout.
        var previous = new List<(Target Display, Assignment Feed)>();
        if (confirmed && !cycling && !setup && page != null &&
            !TryPlanMove(current,other,surfaces,command.MoveFrom,screen,page,slot,previous))
            return "The previous stream changed. Reopen the picker and select the screen again.";
        var updated = current == null ? new Dictionary<string, Assignment>() : new Dictionary<string, Assignment>(current);
        foreach (var source in previous) updated.Remove(source.Display.Id);
        if (page == null) updated.Remove(screen);
        else
        {
            if (!setup && !production && ((!CockpitStreamText.Supports(page) && !LcdRadarView.IsGraphic(page)) || (!cycling && slot is < 1 or > 4)))
                return "That MFD page cannot stream to an LCD yet.";
            // Radar follows its source MFD independently of text page cycling.
            if (!cycling && !setup && !production && !LcdRadarView.IsGraphic(page))
                foreach (var assignedScreen in updated.Where(entry => !LcdRadarView.IsGraphic(entry.Value.Page) && entry.Value.Slot == slot).Select(entry => entry.Key).ToArray())
                    // Only the most recent text assignment follows the page-cycle
                    // shortcut. Keep the source identity of other, independent feeds.
                    updated[assignedScreen] = updated[assignedScreen] with
                        { Slot = 0, TextSourceSlot = SourceSlot(updated[assignedScreen]) };
            var state = target.Lcd.GetSurfaceState(target.Surface);
            updated[screen] = new(page, existing == null ? state.Text : existing.OriginalText,
                existing?.OriginalContent ?? state.Content, LcdRadarView.IsGraphic(page) ? 0 : slot, command.Layout,
                setup || production ? existing?.OriginalStyle ?? Remember(state) : null,
                LcdRadarView.IsGraphic(page) ? command.Radar : null,
                LcdRadarView.IsGraphic(page) ? existing?.RadarMarker ?? command.CommandId : null,
                LcdRadarView.IsGraphic(page) ? slot : 0);
        }
        var all = new Dictionary<string, Dictionary<string, Assignment>>(saved!);
        if (otherKey != null && other?.ContainsKey(screen) == true)
        {
            var remaining = new Dictionary<string,Assignment>(other);
            remaining.Remove(screen);
            if (remaining.Count == 0) all.Remove(otherKey);
            else all[otherKey] = remaining;
        }
        if (updated.Count == 0) all.Remove(key);
        else all[key] = updated;
        try
        {
            SaveStreams(all);
            saved = all;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "Could not save the cockpit stream assignment.";
        }
        viewports.Remove(screen);
        writtenText.Remove(screen);
        // Both sides of the move are now durable. A failed save above leaves
        // the running screens, previous snapshots and viewport state intact.
        int restored = 0;
        foreach (var source in previous)
        {
            if (ReleasePrevious(source.Display,source.Feed)) restored++;
            viewports.Remove(source.Display.Id);
            writtenText.Remove(source.Display.Id);
        }
#if !SE2_PLAYTEST
        if (page != null && confirmed && existing != null)
        {
            // Keep the original pre-stream text, image mode and style, never the
            // outgoing OCS text or radar standby marker. Do not blank the LCD.
            if (LcdRadarView.IsGraphic(page))
            {
                var marker = RadarText(updated[screen].RadarMarker);
                var prior = target.Lcd.GetSurfaceState(target.Surface);
                if (existing.OriginalStyle is { } priorStyle)
                {
                    prior.FontSize = priorStyle.Size;
                    if (priorStyle.Alignment.HasValue) prior.HorizontalAlignment=priorStyle.Alignment.Value;
                    prior.TextColor = new(priorStyle.R,priorStyle.G,priorStyle.B,priorStyle.A);
                }
                prior.Text = marker;
                prior.Content = LcdPanelContent.TextAndImage;
                target.Lcd.SetSurfaceState(target.Surface,prior);
                radarCaptures[screen] = new(target,marker,existing.OriginalText,existing.OriginalContent);
            }
            else
            {
                radarCaptures.Remove(screen);
                if (existing.OriginalStyle is { } original)
                {
                    var prior = target.Lcd.GetSurfaceState(target.Surface);
                    prior.FontSize = original.Size;
                    if (original.Alignment.HasValue) prior.HorizontalAlignment=original.Alignment.Value;
                    prior.TextColor = new(original.R,original.G,original.B,original.A);
                    target.Lcd.SetSurfaceState(target.Surface,prior);
                }
            }
        }
        else if (LcdRadarView.IsGraphic(page)) radarCaptures.Remove(screen);
        if (LcdRadarView.IsGraphic(existing?.Page) && page == null && radarCaptures.Remove(screen, out var captured))
        {
            string title = existing?.Page == "Ground Radar" ? "Topo Radar" : existing?.Page ?? "Radar";
            return RestoreRadar(captured) ? $"Stopped {title} and restored {target.Name}." :
                $"Stopped {title}. A newer screen edit was left intact.";
        }
#endif
        if ((command.StopLayout || production && page == null) && existing is { OriginalStyle: { } style })
        {
            var prior = target.Lcd.GetSurfaceState(target.Surface);
            prior.Text = existing.OriginalText ?? "";
            prior.Content = existing.OriginalContent;
            prior.FontSize = style.Size;
            if (style.Alignment.HasValue) prior.HorizontalAlignment=style.Alignment.Value;
            prior.TextColor = new(style.R, style.G, style.B, style.A);
            target.Lcd.SetSurfaceState(target.Surface, prior);
            return $"Restored {target.Name}.";
        }
        if (page != null)
        {
            string title = page == "Ground Radar" ? "Topo Radar" : page;
            if (previous.Count == 0) return $"Streaming {title} to {target.Name}.";
            return $"Moved {title} to {target.Name}. Restored {restored} of {previous.Count} previous screens." +
                (restored < previous.Count ? " Check the other screens for newer edits." : "");
        }
        var currentText = target.Lcd.GetSurfaceState(target.Surface).Text;
        if (existing != null && (LcdRadarView.IsGraphic(existing.Page) ? currentText == RadarText(existing.RadarMarker) :
                currentText?.StartsWith(CockpitStreamText.Heading(existing.Page), StringComparison.Ordinal) == true))
            SetDisplay(target, existing.OriginalText ?? "", existing.OriginalContent);
        return "Cockpit stream stopped.";
    }

    private static bool TryPlanMove(Dictionary<string,Assignment>? current, Dictionary<string,Assignment>? other,
        Dictionary<string,Target> surfaces, Dictionary<string,string>? expected, string destination, string page,
        int slot, List<(Target Display, Assignment Feed)> previous)
    {
        if (current != null)
            foreach (var (id, feed) in current)
            {
                if (feed.Layout != null || !LcdStreamRoute.MovesFrom(destination,page,slot,id,feed.Page,SourceSlot(feed)) ||
                    !surfaces.TryGetValue(id,out var display)) continue;
                if (other?.ContainsKey(id) == true || expected == null ||
                    !expected.TryGetValue(id,out var block) || block != display.Block) return false;
                previous.Add((display,feed));
            }
        return previous.Count == (expected?.Count ?? 0);
    }

    private static bool ReleasePrevious(Target display, Assignment feed)
    {
#if !SE2_PLAYTEST
        if (LcdRadarView.IsGraphic(feed.Page))
        {
            radarCaptures.Remove(display.Id,out var captured);
            if (!IsRadarTag(feed.RadarMarker)) return false;
            string marker = RadarText(feed.RadarMarker);
            if (captured != null && (captured.Marker != marker ||
                !ReferenceEquals(captured.Display.Lcd,display.Lcd))) return false;
            return RestoreRadar(captured ?? new(display,marker,feed.OriginalText,feed.OriginalContent));
        }
#endif
        var state = display.Lcd.GetSurfaceState(display.Surface);
        if (state.Content != LcdPanelContent.TextAndImage || !writtenText.TryGetValue(display.Id,out var text) ||
            state.Text != text || !text.StartsWith(CockpitStreamText.Heading(feed.Page),StringComparison.Ordinal))
            return false;
        SetDisplay(display,feed.OriginalText ?? "",feed.OriginalContent);
        var restored = display.Lcd.GetSurfaceState(display.Surface);
        return restored.Content == feed.OriginalContent && (restored.Text ?? "") == (feed.OriginalText ?? "");
    }

    private static bool IsRadarTag(string? id) => Guid.TryParseExact(id, "N", out _);
    private static string RadarText(string? id) => CockpitStreamText.Heading("Radar") +
        "Standby · " + (IsRadarTag(id) ? id![..12] : "");

    private static void SaveStreams(Dictionary<string, Dictionary<string, Assignment>> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StoragePath)!);
        var pending = StoragePath + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(data));
        File.Move(pending, StoragePath, overwrite: true);
    }

#if !SE2_PLAYTEST
    // Only Radar changes the two fields captured here. Native image lists,
    // rotation, fonts, colors, orientation and other screens remain untouched.
    private sealed record RadarCapture(Target Display, string Marker, string? Text, LcdPanelContent Content);
    private static readonly Dictionary<string,RadarCapture> radarCaptures = [];

    private static bool CaptureRadar(Target target, string marker, Assignment assigned,
        Dictionary<string,Assignment> assignments)
    {
        var state = target.Lcd.GetSurfaceState(target.Surface);
        if (radarCaptures.TryGetValue(target.Id,out var previous))
        {
            if (ReferenceEquals(previous.Display.Lcd,target.Lcd))
                return state.Text == marker && state.Content == LcdPanelContent.TextAndImage;
            radarCaptures.Remove(target.Id);
        }
        // A world saved while streaming already contains our marker. Retain its
        // saved pre-stream state. A fresh boarding instead captures the LCD now.
        if (state.Text != marker && (state.Text != assigned.OriginalText || state.Content != assigned.OriginalContent))
        {
            var prior = assigned;
            assigned = assigned with { OriginalText = state.Text, OriginalContent = state.Content };
            assignments[target.Id] = assigned;
            try { SaveStreams(saved!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                assignments[target.Id] = prior;
                message = "Could not save the previous screen. Radar paused.";
                return false;
            }
        }
        radarCaptures[target.Id] = new(target,marker,assigned.OriginalText,assigned.OriginalContent);
        SetDisplay(target,marker,LcdPanelContent.TextAndImage);
        Log.Write($"LCD Radar took {target.Name}, previous content {assigned.OriginalContent}.");
        return true;
    }

    private static bool RestoreRadar(RadarCapture capture)
    {
        try
        {
            var display = capture.Display;
            if (Sessions.Server == null || display.Surface >= display.Lcd.SurfaceCount) return false;
            var current = display.Lcd.GetSurfaceState(display.Surface);
            if (current.Text != capture.Marker || current.Content != LcdPanelContent.TextAndImage) return false;
            SetDisplay(display, capture.Text ?? "", capture.Content);
            var restored = display.Lcd.GetSurfaceState(display.Surface);
            bool ok = restored.Content == capture.Content && (restored.Text ?? "") == (capture.Text ?? "");
            Log.Write($"LCD Radar released {display.Name}, restored {capture.Content}, verified {ok}.");
            return ok;
        }
        catch (Exception ex) { Log.Write($"LCD Radar restore: {ex.Message}"); return false; }
    }
#endif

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
