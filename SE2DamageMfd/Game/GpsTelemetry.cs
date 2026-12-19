using System.Runtime.CompilerServices;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GPS;
using Keen.Game2.Simulation.GameSystems.Colonization;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using SE2Core;
#if SE2_PLAYTEST
using Keen.Game2.Simulation.GameSystems.Factions;
#endif

namespace SE2DamageMfd.Game;

internal sealed record GpsPoint(string Id, string Name, double X, double Y, double Z, bool Visible,
    bool Editable, double? RadarX, double? RadarY, double? RadarZ, string? Sector, bool CanShare = false,
    string? GroupId = null, bool CanGroup = false, DateTimeOffset? CreatedAt = null, bool SharedByOcs = false);

internal sealed record GpsGroup(string Id, string Name, string? ParentId, bool Shared, bool Editable);

internal sealed record GpsReport(string WorldId, WorldPosition? CurrentPosition, GpsPoint[] Points,
    string? LastCommandId, string? LastCommandError, string[] Sectors, bool CanEdit = true, bool FactionSharing = false,
    GpsGroup[]? Groups = null, bool CanManageGroups = false);

internal static class GpsTelemetry
{
    private sealed record Command(string? WorldId, string? CommandId, string? Action, string? Id,
        string? Name, double? X, double? Y, double? Z, bool? Visible, string? GroupId);
    private sealed record MarkerId(string Id);
    private sealed record CreationTime(DateTimeOffset Date);

    private static ConditionalWeakTable<GPSMarker, MarkerId> ids = new();
    private static ConditionalWeakTable<Group, MarkerId> groupIds = new();
    private static readonly ConditionalWeakTable<GPSMarker, CreationTime> creations = new();
    private static readonly ConditionalWeakTable<GPSMarker, object> shares = new();
    private static readonly System.Reflection.FieldInfo? MarkerGroups = typeof(GPSMarkersData).GetField("MarkersGroups",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
    private static Session? activeSession;
    private static string? activeWorld;
    private static string? lastCommandId;
    private static string? lastCommandError;
    private static string? captureError;
    private static (string Id, Task<string?> Result)? pending;

    internal static GpsReport? Capture(Guid worldId, string telemetryPath, WorldTransform? radarOrigin = null)
    {
        if (Sessions.Client is not { } client
#if !SE2_PLAYTEST
            || Sessions.Server == null || worldId == Guid.Empty
#endif
            )
        {
            if (activeSession != null) Reset(null, null);
            return null;
        }
        if (client.SessionComponents?.TryGet<ClientPlayersSessionComponent>() is not { LocalPlayerController: { } controller } players ||
            (long)players.LocalPlayerIdentity == 0)
            return null;

        var world = worldId == Guid.Empty
            ? ReferenceEquals(activeSession, client) ? activeWorld ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N")
            : worldId.ToString("N");
        if (!ReferenceEquals(activeSession, client) || activeWorld != world) Reset(client, world);

        try
        {
            if (!DefinitionManager.Instance.TryGetConfiguration<GPSMarkersConfiguration>(out var config))
                return null;
#if SE2_PLAYTEST
            var clientMarkers = client.SessionComponents.TryGet<GPSMarkersClientSessionComponent>();
            if (clientMarkers is not { IsReady: true }) return null;
            var visibleMarkers = clientMarkers.Markers.ToArray();
            var sharedMarkers = GetFactionMarkers(client, players);
            var editableMarkers = sharedMarkers;
            var displayedGroups = clientMarkers.Groups.ToArray();
            bool canEdit = false;
#else
            var playerData = client.Get<IPerPlayerData>();
            if (playerData is IPerPlayerDataClient { IsReplicated: false }) return null;
            var markers = playerData.GetPerPlayerData<GPSMarkersData>(players.LocalPlayerIdentity);
            if (markers == null) return null;
            var visibleMarkers = markers.GPSMarkers;
            var editableMarkers = markers;
            var displayedGroups = GroupRoots(markers);
            bool canEdit = true;
#endif
            var editableGroups = FlattenGroups(GroupRoots(editableMarkers)).ToDictionary(entry => GetGroupId(entry.Group), entry => entry.Group);
            var groups = FlattenGroups(displayedGroups).Select(entry =>
            {
                var id = GetGroupId(entry.Group);
                bool editable = editableGroups.ContainsKey(id);
                return new GpsGroup(id, entry.Group.Name, entry.Parent == null ? null : GetGroupId(entry.Parent),
                    !canEdit && editable, editable);
            }).DistinctBy(group => group.Id).ToArray();
            Vector3D? position = controller.GetTopObservableEntity() != null || controller.CameraSystem.RenderCameraEntity != null
                ? GPSMarkerHelpers.GetAnchorPosition(controller)
                : null;
            if (position is { } current && !Finite(current)) position = null;

            Task<string?> ApplyCommand(Command command)
            {
                if (command.Action is "CreateGroup" or "RenameGroup" or "SetGroup" or "SetGroupVisible")
                    return ApplyGroup(client, editableMarkers, editableGroups, config, command);
#if SE2_PLAYTEST
                if (command.Action == "ShowHome")
                {
                    // Only the local player's named, editable waypoint can be revealed.
                    var home = visibleMarkers.FirstOrDefault(p => GetId(p) == command.Id);
                    if (home == null || !CanEdit(home, config) || sharedMarkers?.GPSMarkers.Contains(home) == true)
                        return Task.FromResult<string?>("Show this GPS marker in SE2 before flying home.");
                    home.Hidden = false;
                    home.ShowOnMap = true;
                    return Task.FromResult<string?>(!home.Hidden && home.ShowOnMap ? null : "SE2 could not show Home.");
                }
                return ShareGps(client, visibleMarkers, sharedMarkers, config, command);
#else
                return Apply(client, markers, config, position, command);
#endif
            }

            ProcessCommand(world, telemetryPath + ".gps-command.json", ApplyCommand);
            var points = new List<GpsPoint>();
            var sectors = client.SessionComponents.TryGet<SectorsSessionComponent>();
            var sectorNames = sectors?.Sectors.Select(sector => sector.Name).Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray() ?? [];
            var inverse = radarOrigin is { } origin ? Quaternion.Inverse(origin.Orientation) : (Quaternion?)null;
            foreach (var marker in visibleMarkers)
            {
                var coordinates = marker.Position;
                if (!Finite(coordinates)) continue;
                Vector3D? local = inverse is { } rotation && radarOrigin is { } transform
                    ? Vector3D.Transform(coordinates - transform.Position, rotation)
                    : null;
                if (local is { } offset && !Finite(offset)) local = null;
                bool personal = CanEdit(marker, config);
                bool canShare = false;
#if SE2_PLAYTEST
                canShare = personal && sharedMarkers != null && !AlreadyShared(sharedMarkers, marker);
                var groupId = clientMarkers.TryGetGroup(marker, out var group) ? GetGroupId(group) : null;
#else
                var groupId = markers.TryGetGroup(marker, out var group) ? GetGroupId(group) : null;
#endif
                points.Add(new(GetId(marker), marker.Name, coordinates.X, coordinates.Y, coordinates.Z, !marker.Hidden,
                    canEdit && personal, local?.X, local?.Z, local?.Y, sectors?.TryGetSectorAt(coordinates)?.Name, canShare,
                    groupId, personal && editableMarkers?.GPSMarkers.Contains(marker) == true,
                    creations.TryGetValue(marker, out var created) ? created.Date : null, shares.TryGetValue(marker, out _)));
            }
            WorldPosition? reportedPosition = position is { } here ? new(here.X, here.Y, here.Z) : null;
            captureError = null;
            return new(world, reportedPosition, points.ToArray(), lastCommandId, lastCommandError, sectorNames,
                canEdit, !canEdit && editableMarkers != null, groups, editableMarkers != null && MarkerGroups != null);
        }
        catch (Exception ex)
        {
            // An unavailable GPS service should not interrupt the other MFD pages.
            if (pending is { } request && request.Result.IsFaulted)
            {
                lastCommandId = request.Id;
                lastCommandError = "Space Engineers 2 could not complete the GPS request.";
                pending = null;
            }
            if (captureError != ex.Message)
            {
                captureError = ex.Message;
                Log.Write($"GPS telemetry unavailable: {captureError}");
            }
            return null;
        }
    }

    private static void Reset(Session? session, string? world)
    {
        activeSession = session;
        activeWorld = world;
        ids = new();
        groupIds = new();
        pending = null;
        lastCommandId = lastCommandError = captureError = null;
    }

    private static string GetId(GPSMarker marker) =>
        ids.GetValue(marker, static _ => new(Guid.NewGuid().ToString("N"))).Id;

    private static string GetGroupId(Group group) =>
        groupIds.GetValue(group, static _ => new(Guid.NewGuid().ToString("N"))).Id;

    private static Group[] GroupRoots(GPSMarkersData? data) =>
        data != null && MarkerGroups?.GetValue(data) is IEnumerable<Group> groups ? groups.ToArray() : [];

    private static IEnumerable<(Group Group, Group? Parent)> FlattenGroups(IEnumerable<Group> roots, Group? parent = null)
    {
        foreach (var group in roots)
        {
            yield return (group, parent);
            foreach (var child in FlattenGroups(group.SubGroups, group))
                yield return child;
        }
    }

    private static async Task<string?> ApplyGroup(Session client, GPSMarkersData? data,
        Dictionary<string, Group> groups, GPSMarkersConfiguration config, Command command)
    {
        if (data == null || MarkerGroups == null) return "SE2 did not expose an editable GPS group list.";
        var name = command.Name?.Trim();
        if (command.Action is "CreateGroup" or "RenameGroup" &&
            (string.IsNullOrWhiteSpace(name) || name.Length > config.NameMaxLength))
            return $"Enter a group name between 1 and {config.NameMaxLength} characters.";
        var group = command.GroupId == null ? null : groups.GetValueOrDefault(command.GroupId);
        if (command.GroupId != null && group == null) return "That GPS group is no longer available.";

        switch (command.Action)
        {
            case "CreateGroup":
#if SE2_PLAYTEST
                var created = await GPSSessionComponent.CreateGroup(client, name!, (Group?)null);
#else
                var created = await GPSMarkersData.CreateGroup(client, name!, null);
#endif
                return created == null ? "SE2 did not confirm the new GPS group." : null;
            case "RenameGroup" when group != null:
#if SE2_PLAYTEST
                await GPSSessionComponent.RenameGroup(client, group, name!);
#else
                await GPSMarkersData.RenameGroup(client, group, name!);
#endif
                return null;
            case "SetGroup":
                var point = data.GPSMarkers.FirstOrDefault(marker => GetId(marker) == command.Id);
                if (point == null || !CanEdit(point, config)) return "That GPS point cannot be moved to a group.";
#if SE2_PLAYTEST
                await GPSSessionComponent.SetMarkerGroup(client, point, group);
#else
                await GPSMarkersData.SetMarkerGroup(client, point, group);
#endif
                return null;
            case "SetGroupVisible" when group != null && command.Visible is { } visible:
                var members = FlattenGroups([group]).SelectMany(entry => entry.Group.Markers)
                    .Where(marker => data.GPSMarkers.Contains(marker) && CanEdit(marker, config)).Distinct().ToArray();
                foreach (var marker in members)
                {
                    marker.Hidden = !visible;
                    marker.ShowOnMap = visible;
                }
                return members.All(marker => marker.Hidden == !visible && marker.ShowOnMap == visible)
                    ? null : "SE2 rejected one or more GPS visibility changes.";
            default:
                return "Choose an editable GPS group.";
        }
    }

    private static bool CanEdit(GPSMarker marker, GPSMarkersConfiguration configuration) =>
        marker.GPSMarkerType == configuration.PlayerMadeMarkerType && marker.GPSMarkerType.Editable;

    private static void ProcessCommand(string world, string path, Func<Command, Task<string?>> apply)
    {
        if (pending is { } running)
        {
            if (!running.Result.IsCompleted) return;
            lastCommandId = running.Id;
            lastCommandError = running.Result.IsCompletedSuccessfully
                ? running.Result.Result : "Space Engineers 2 could not complete the GPS request.";
            pending = null;
        }

        var claimed = path + $".processing-{Environment.ProcessId}";
        Command? command;
        DateTime writtenAt;
        try
        {
            if (!File.Exists(path)) return;
            File.Move(path, claimed, overwrite: true);
            try
            {
                writtenAt = File.GetLastWriteTimeUtc(claimed);
                using var file = File.OpenRead(claimed);
                if (file.Length > 16 * 1024) return;
                command = JsonSerializer.Deserialize<Command>(file);
            }
            finally { File.Delete(claimed); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        if (command?.CommandId is not { } id || !Guid.TryParseExact(id, "N", out _) || id == lastCommandId)
            return;

        if (command.WorldId != world || DateTime.UtcNow - writtenAt > TimeSpan.FromSeconds(15))
        {
            lastCommandId = id;
            lastCommandError = "The GPS request expired or belongs to a different save.";
            return;
        }

        pending = (id, apply(command));
    }

#if SE2_PLAYTEST
    private static GPSMarkersData? GetFactionMarkers(Session client, ClientPlayersSessionComponent players)
    {
        var faction = client.SessionComponents.TryGet<FactionsSessionComponent>()?.TryGetFactionOf(players.LocalPlayerIdentity);
        return faction == null ? null : client.Get<IPerFactionData>().GetPerFactionData<GPSMarkersData>(faction.FactionId);
    }

    private static bool AlreadyShared(GPSMarkersData shared, GPSMarker marker) =>
        shared.GPSMarkers.Any(point => point.Name == marker.Name && point.Position == marker.Position);

    private static async Task<string?> ShareGps(Session client, GPSMarker[] markers, GPSMarkersData? shared,
        GPSMarkersConfiguration config, Command command)
    {
        if (command.Action != "ShareFaction")
            return "GPS editing is unavailable in the Multiplayer Play Test. Use the in-game GPS panel.";
        if (shared == null) return "SE2 has no shared faction GPS list for this player.";
        var marker = markers.FirstOrDefault(point => GetId(point) == command.Id);
        if (marker == null || !CanEdit(marker, config) || !Finite(marker.Position))
            return "That personal GPS point is unavailable.";
        if (AlreadyShared(shared, marker)) return "This GPS point is already shared with your faction.";
        var parameters = GPSMarkerParams.PlayerPlaced(marker.Name, marker.Position, config) with
        {
            Color = marker.Color,
            Icon = marker.Icon,
            Description = marker.Description
        };
        var created = await GPSSessionComponent.AddMarker(client, parameters);
        if (created != null)
        {
            RecordCreation(created);
            shares.GetValue(marker, static _ => new object());
        }
        return created == null ? "SE2 did not confirm the shared GPS point." : null;
    }
#else
    private static async Task<string?> Apply(Session client, GPSMarkersData markers, GPSMarkersConfiguration config,
        Vector3D? position, Command command)
    {
        var name = command.Name?.Trim();
        if (command.Action is "AddCurrent" && string.IsNullOrEmpty(name)) name = "Current position";
        if (command.Action is "AddCurrent" or "Add" or "Edit" &&
            (string.IsNullOrEmpty(name) || name.Length > config.NameMaxLength))
            return $"Enter a GPS name between 1 and {config.NameMaxLength} characters.";

        Vector3D? coordinates = command.Action == "AddCurrent" ? position :
            command.X is { } x && command.Y is { } y && command.Z is { } z ? new Vector3D(x, y, z) : null;
        if (command.Action is "AddCurrent" or "Add" or "Edit" &&
            (coordinates is not { } location || !Finite(location)))
            return "A valid world position is required.";

        if (command.Action is "AddCurrent" or "Add")
        {
            var created = await GPSMarkersData.AddMarker(client, GPSMarkerParams.PlayerPlaced(name!, coordinates!.Value, config));
            if (created != null) RecordCreation(created);
            return created == null ? "Space Engineers 2 did not create the GPS point." : null;
        }

        if (command.Action == "SetAllVisible" && command.Visible is { } showAll)
        {
            var personal = markers.GPSMarkers.Where(item => CanEdit(item, config)).ToArray();
            foreach (var point in personal)
            {
                point.Hidden = !showAll;
                point.ShowOnMap = showAll;
            }
            return personal.All(point => point.Hidden == !showAll && point.ShowOnMap == showAll)
                ? null : "Space Engineers 2 rejected one or more visibility changes.";
        }

        var marker = markers.GPSMarkers.FirstOrDefault(item => GetId(item) == command.Id);
        if (marker == null || !CanEdit(marker, config)) return "That personal GPS point is unavailable.";

        switch (command.Action)
        {
            case "Edit":
                marker.Name = name!;
                marker.Position = coordinates!.Value;
                return marker.Name == name && marker.Position == coordinates.Value ? null : "Space Engineers 2 rejected the edit.";
            case "SetVisible" when command.Visible is { } visible:
                marker.Hidden = !visible;
                marker.ShowOnMap = visible;
                return marker.Hidden == !visible && marker.ShowOnMap == visible ? null : "Space Engineers 2 rejected the visibility change.";
            case "Remove":
                await GPSMarkersData.RemoveMarker(client, marker);
                return null;
            default:
                return "Unknown GPS command.";
        }
    }

#endif
    private static void RecordCreation(GPSMarker marker) =>
        creations.GetValue(marker, static _ => new(DateTimeOffset.UtcNow));

    private static bool Finite(Vector3D p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
}
