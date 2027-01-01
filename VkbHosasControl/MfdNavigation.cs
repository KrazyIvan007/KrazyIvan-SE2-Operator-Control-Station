using System.IO;
using System.Text.Json;

namespace VkbHosasControl;

internal sealed record GpsDestination(string Id, string Name, double X, double Y, double Z)
{
    // SE2 marker handles are session-local. A reload must resolve the same named
    // coordinates unambiguously. Never redirect a flight to a moved marker.
    internal GpsDestination? Resolve(IEnumerable<GpsDestination> points)
    {
        var same = points.Where(p => p.X == X && p.Y == Y && p.Z == Z).ToArray();
        if (same.FirstOrDefault(p => p.Id == Id) is { } live) return live;
        var matching = same.Where(p => p.Name == Name).Take(2).ToArray();
        return matching.Length == 1 ? matching[0] : null;
    }
}

internal sealed class MfdNavigation
{
    private readonly string commandPath;
    private readonly string cockpitCommandPath;
    private string? pendingId;
    internal string? PendingGpsId => pendingId;
    private string? pendingWorld;
    private string? pendingAction;
    private long pendingSince;
    private string? feedback;
    internal GpsHistory History { get; }
    internal string RadarProfile { get; set; } = Guid.NewGuid().ToString("N");
    internal Action? SaveRadarProfile { get; set; }

    internal Dictionary<string, HashSet<string>> Frequencies { get; set; } = new(StringComparer.Ordinal);
    internal Dictionary<string, GpsDestination> GpsHomes { get; set; } = new(StringComparer.Ordinal);
    internal Func<string,string,string,bool>? OwnsLegacyHome { get; init; }

    // SE2 can replace both the world ID and all GPS handles when loading a
    // save. The profile owns this dictionary. Never share Home across pilots.
    internal static string? HomeKey(JsonElement? frame)
    {
        var player = MfdDisplayWindow.Member(frame,"Player");
        string id = MfdDisplayWindow.String(player,"Identity");
        string world = MfdDisplayWindow.String(MfdDisplayWindow.Member(frame,"Gps"),"WorldId");
        string save = MfdDisplayWindow.String(player,"SaveName").Trim();
        if (world.Length == 0 || id.Length == 0 || id == "0") return null;
        return "pilot/" + id + (save.Length == 0 ? "/world/" + world : "/save/" + save);
    }

    private IEnumerable<string> LegacyHomes(JsonElement? frame)
    {
        var player = MfdDisplayWindow.Member(frame,"Player");
        string id = MfdDisplayWindow.String(player,"Identity");
        string save = MfdDisplayWindow.String(player,"SaveName").Trim();
        string current = MfdDisplayWindow.String(MfdDisplayWindow.Member(frame,"Gps"),"WorldId");
        foreach (var world in GpsHomes.Keys)
            if (!world.Contains('/') && (world == current || save.Length > 0) &&
                OwnsLegacyHome?.Invoke(world,id,world == current ? "" : save) == true)
                yield return world;
    }

    internal GpsDestination? SavedHome(JsonElement? frame)
    {
        if (HomeKey(frame) is not { } key) return null;
        if (GpsHomes.TryGetValue(key,out var saved)) return saved;
        var gps = MfdDisplayWindow.Member(frame,"Gps");
        string current = MfdDisplayWindow.String(gps,"WorldId");
        var legacy = LegacyHomes(frame).ToArray();
        if (legacy.Contains(current)) return GpsHomes[current];
        if (legacy.Length == 0) return null;
        var points = MfdDisplayWindow.Items(MfdDisplayWindow.Member(gps,"Points"))
            .Select(MfdDisplayWindow.Destination).OfType<GpsDestination>().ToArray();
        // No default based on name alone, or on the first dictionary entry.
        var candidates = legacy.Select(world => GpsHomes[world]?.Resolve(points))
            .OfType<GpsDestination>().Distinct().Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    internal bool SetHome(JsonElement? frame,GpsDestination? target)
    {
        if (HomeKey(frame) is not { } key) return false;
        foreach (var alias in LegacyHomes(frame).ToArray()) GpsHomes.Remove(alias);
        if (target == null) GpsHomes.Remove(key);
        else GpsHomes[key] = target;
        return true;
    }
    internal Dictionary<string, HashSet<string>> GpsSectors { get; set; } = new(StringComparer.Ordinal);

    internal HashSet<string> SelectedGpsSectors(string world, IEnumerable<string> available)
    {
        var selection = new HashSet<string>(available, StringComparer.OrdinalIgnoreCase);
        selection.IntersectWith(GpsSectors.GetValueOrDefault(world) ?? []);
        return selection;
    }

    internal void SetGpsSectors(string world, IEnumerable<string> sectors)
    {
        if (world.Length == 0) return;
        var selected = new HashSet<string>(sectors, StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0) GpsSectors.Remove(world);
        else GpsSectors[world] = selected;
    }

    internal MfdNavigation(string telemetryPath)
    {
        commandPath = telemetryPath + ".gps-command.json";
        cockpitCommandPath = telemetryPath + ".cockpit-command.json";
        History = new(telemetryPath + ".gps-history.json");
    }

    internal HashSet<string>? Selected(string world) => Frequencies.GetValueOrDefault(world);

    internal void SetSelected(string world, IEnumerable<string> ids, bool enabled)
    {
        if (world.Length == 0) return;
        if (!Frequencies.TryGetValue(world, out var saved) || saved == null)
            Frequencies[world] = saved = new HashSet<string>(StringComparer.Ordinal);
        if (enabled) saved.UnionWith(ids);
        else saved.ExceptWith(ids);
        if (!enabled && saved.Count == 0) Frequencies.Remove(world);
    }

    internal void ClearSelected(string world) => Frequencies.Remove(world);

    internal string SendCockpitStream(string context, string? screen, string? page, int slot, int direction = 0,
        Ocs.Lcd.LcdRadarView? radar = null, string? block = null, bool radarCommand = false, bool? identify = null,
        string? expectedPage = null, int expectedSlot = 0, string? expectedProfile = null,
        Dictionary<string,string>? moveFrom = null, Ocs.Lcd.NoteSource? notes = null, bool unlinkNotes = false)
    {
        if (radarCommand || notes!=null) SaveRadarProfile?.Invoke();
        string id = Guid.NewGuid().ToString("N");
        string staging = cockpitCommandPath + "." + id + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cockpitCommandPath)!);
            File.WriteAllText(staging, JsonSerializer.Serialize(new
            {
                Context = context, CommandId = id, Screen = screen, Page = page, Slot = slot, Direction = direction,
                ExpectedPage = expectedPage, ExpectedSlot = expectedSlot, ExpectedProfile = expectedProfile,
                MoveFrom = moveFrom, Notes = notes, UnlinkNotes = unlinkNotes,
                Identify = identify, Radar = radar, Block = block, RadarProfile = radarCommand ? RadarProfile : null
            }));
            File.Move(staging, cockpitCommandPath);
            return id;
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }

    internal (bool Busy, string? Text) Status(JsonElement? gps)
    {
        string world = MfdDisplayWindow.String(gps, "WorldId");
        if (pendingId != null)
        {
            if (world.Length > 0 && world != pendingWorld)
            {
                pendingId = null;
                feedback = null;
            }
            else if (MfdDisplayWindow.String(gps, "LastCommandId") == pendingId)
            {
                pendingId = null;
                string error = MfdDisplayWindow.String(gps, "LastCommandError");
                feedback = string.IsNullOrWhiteSpace(error)
                    ? pendingAction == "ShareFaction" ? "GPS shared with your faction in SE2." : "GPS updated in SE2."
                    : error;
            }
            else if (Environment.TickCount64 - pendingSince >= 15000)
            {
                pendingId = null;
                feedback = "SE2 did not confirm the GPS change. Check the GPS list before retrying.";
            }
        }
        return pendingId != null ? (true, "Waiting for SE2 to confirm…") : (false, world == pendingWorld ? feedback : null);
    }

    internal bool Send(JsonElement? gps, string action, string? id = null, string? name = null,
        double? x = null, double? y = null, double? z = null, bool? visible = null, string? groupId = null)
    {
        string world = MfdDisplayWindow.String(gps, "WorldId");
        if (world.Length == 0 || Status(gps).Busy) return false;
        if (action == "ShareFaction" && MfdDisplayWindow.Bool(gps, "FactionSharing") != true)
            return false;
        string commandId = Guid.NewGuid().ToString("N");
        string temporary = commandPath + "." + commandId + ".tmp";
        pendingWorld = world;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(commandPath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new
            {
                WorldId = world, CommandId = commandId, Action = action, Id = id, Name = name,
                X = x, Y = y, Z = z, Visible = visible, GroupId = groupId
            }));
            File.Move(temporary, commandPath);
            pendingId = commandId;
            pendingAction = action;
            pendingSince = Environment.TickCount64;
            feedback = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            feedback = "Could not send the GPS change to SE2. " + ex.Message;
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
