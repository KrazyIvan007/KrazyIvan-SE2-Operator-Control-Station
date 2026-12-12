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

namespace SE2DamageMfd.Game;

internal sealed record GpsPoint(string Id, string Name, double X, double Y, double Z, bool Visible,
    bool Editable, double? RadarX, double? RadarY, double? RadarZ, string? Sector);

internal sealed record GpsReport(string WorldId, WorldPosition? CurrentPosition, GpsPoint[] Points,
    string? LastCommandId, string? LastCommandError, string[] Sectors);

internal static class GpsTelemetry
{
    private sealed record Command(string? WorldId, string? CommandId, string? Action, string? Id,
        string? Name, double? X, double? Y, double? Z, bool? Visible);
    private sealed record MarkerId(string Id);

    private static ConditionalWeakTable<GPSMarker, MarkerId> ids = new();
    private static Session? activeSession;
    private static string? activeWorld;
    private static string? lastCommandId;
    private static string? lastCommandError;
    private static string? captureError;
    private static (string Id, Task<string?> Result)? pending;

    internal static GpsReport? Capture(Guid worldId, string telemetryPath, WorldTransform? radarOrigin = null)
    {
        // This bridge is for locally hosted, single-player worlds.
        if (Sessions.Client is not { } client || Sessions.Server == null || worldId == Guid.Empty)
        {
            if (activeSession != null) Reset(null, null);
            return null;
        }
        if (client.SessionComponents?.TryGet<ClientPlayersSessionComponent>() is not { LocalPlayerController: { } controller } players ||
            (long)players.LocalPlayerIdentity == 0)
            return null;

        var world = worldId.ToString("N");
        if (!ReferenceEquals(activeSession, client) || activeWorld != world) Reset(client, world);

        try
        {
            var markers = client.Get<IPerPlayerData>().GetPerPlayerData<GPSMarkersData>(players.LocalPlayerIdentity);
            if (markers == null || !DefinitionManager.Instance.TryGetConfiguration<GPSMarkersConfiguration>(out var config))
                return null;

            Vector3D? position = controller.GetTopObservableEntity() != null || controller.CameraSystem.RenderCameraEntity != null
                ? GPSMarkerHelpers.GetAnchorPosition(controller)
                : null;
            if (position is { } current && !Finite(current)) position = null;

            ProcessCommand(client, markers, config, world, position, telemetryPath + ".gps-command.json");
            var points = new List<GpsPoint>();
            var sectors = client.SessionComponents.TryGet<SectorsSessionComponent>();
            var sectorNames = sectors?.Sectors.Select(sector => sector.Name).Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray() ?? [];
            var inverse = radarOrigin is { } origin ? Quaternion.Inverse(origin.Orientation) : (Quaternion?)null;
            foreach (var marker in markers.GPSMarkers)
            {
                var coordinates = marker.Position;
                if (!Finite(coordinates)) continue;
                Vector3D? local = inverse is { } rotation && radarOrigin is { } transform
                    ? Vector3D.Transform(coordinates - transform.Position, rotation)
                    : null;
                if (local is { } offset && !Finite(offset)) local = null;
                points.Add(new(GetId(marker), marker.Name, coordinates.X, coordinates.Y, coordinates.Z, !marker.Hidden,
                    CanEdit(marker, config), local?.X, local?.Z, local?.Y, sectors?.TryGetSectorAt(coordinates)?.Name));
            }
            WorldPosition? reportedPosition = position is { } here ? new(here.X, here.Y, here.Z) : null;
            captureError = null;
            return new(world, reportedPosition, points.ToArray(), lastCommandId, lastCommandError, sectorNames);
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
        pending = null;
        lastCommandId = lastCommandError = captureError = null;
    }

    private static string GetId(GPSMarker marker) =>
        ids.GetValue(marker, static _ => new(Guid.NewGuid().ToString("N"))).Id;

    private static bool CanEdit(GPSMarker marker, GPSMarkersConfiguration configuration) =>
        marker.GPSMarkerType == configuration.PlayerMadeMarkerType && marker.GPSMarkerType.Editable;

    private static void ProcessCommand(Session client, GPSMarkersData markers, GPSMarkersConfiguration config,
        string world, Vector3D? position, string path)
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

        pending = (id, Apply(client, markers, config, position, command));
    }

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

    private static bool Finite(Vector3D p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z);
}
