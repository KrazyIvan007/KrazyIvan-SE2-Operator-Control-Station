using Keen.VRage.DCS.Components;
using Keen.Game2.Client.GameSystems.CameraSystems;
#if !SE2_PLAYTEST
using Keen.Game2.Client.GameSystems.Missions;
#endif
using Keen.Game2.Simulation.GameSystems.Colonization;
using Keen.Game2.Simulation.GameSystems.Missions;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Voxels.Components;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Tools.Voxels;
using Keen.Game2.Simulation.WorldObjects.Weapons;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Core;
using Keen.Game2.Client.WorldObjects.Voxels;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Factions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Relations;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Shared.Visuals.Lights;
using Keen.VRage.Library.Mathematics;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using SE2Core;

namespace SE2DamageMfd.Game;

[FeatureDeclarations]
internal static class Hooks
{
    private static FieldInfo _observedBlock = null!;
    private static Feature _main = null!;
    private static CockpitInputHandlerComponent? _pilot;
    private static CubeGridComponent? _grid;
    private static readonly DamageTracker Tracker = new();
    private static readonly string Telemetry = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "telemetry.json");
    private static int _publishing;
    private static long _nextTelemetryWriteWarning;
    private static long _nextFullFrame;
    private static long _nextSlowFrameWarning;
    private static long _nextCockpitWarning;
    private static bool _damageSampling;
    private static (CubeGridComponent Grid, BlockOctreeComponent? Storage, string Id)? _landingSource;
    private static int _landingPublishing;
    private static long _nextRadarFrame;
    private static long _nextLandingFrame;
    private static long _nextRadarSample;
    private static long _nextMotionOptions;
    private sealed record MotionOptions(int ProcessId, int Landing, int Discovery, int Radar, bool GroundRadar = false,
        int GroundRadarKm = 1, string[]? Pages = null, bool GridManagement = false, int? GroundRadarMeters = null);
    private static MotionOptions _rates = new(0, 0, 0, 0, Pages: []);
    private static CubeBlockComponent? _motionSeat;
    private static LandingReport? _landingMotion;
    private static long _landingMeasuredAt;
    private static long _nextGroundRadar;
    private static long _nextGroundRadarWarning;
    private static int _groundRadarPublishing;
    private static readonly GroundRadarTelemetry GroundRadar = new();
    private static (RadarContact Contact, Vector3D Position, string? Id)[] _groundSignals = [];
    private static (RadarReport Report, RadarTrack[] Tracks, TargetReport? Target)? _radarMotion;
    private sealed record RadarTrack(RadarContact Contact, Entity? Entity, Vector3D Anchor);
    private static readonly string LandingFile = Path.Combine(Path.GetDirectoryName(Telemetry)!, "landing.json");
    private static readonly string GroundRadarFile = Path.Combine(Path.GetDirectoryName(Telemetry)!, "ground-radar.json");

    public static void Declare()
    {
        _main = Feature.Define("Flight MFD telemetry", feature =>
        {
            _observedBlock = feature.NeedField(typeof(CockpitInputHandlerComponent), "_observedBlock")!;
            feature.Postfix(typeof(CockpitInputHandlerComponent), "Activate", typeof(Hooks), nameof(Enter));
            feature.Postfix(typeof(CockpitInputHandlerComponent), "Deactivate", typeof(Hooks), nameof(Leave));
        });
    }

    private static void Enter(CockpitInputHandlerComponent __instance) => Volatile.Write(ref _pilot, __instance);

    private static void Leave(CockpitInputHandlerComponent __instance) =>
        Interlocked.CompareExchange(ref _pilot, null, __instance);

    public static void Tick() => _main?.Run(() =>
    {
        long now = Environment.TickCount64;
        if (now >= _nextMotionOptions)
        {
            _nextMotionOptions = now + 333;
            _rates = ReadMotionOptions();
        }
        if (now >= _nextFullFrame)
        {
            _nextFullFrame = now + 1000;
            long started = Stopwatch.GetTimestamp();
            Update(out var timing);
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (elapsed >= 10 && now >= _nextSlowFrameWarning)
            {
                _nextSlowFrameWarning = now + 10000;
                string pages = _rates.Pages == null ? "legacy" : string.Join(", ", _rates.Pages);
                Log.Write($"MFD full telemetry update took {elapsed:F1} ms on the game thread. Visible desktop pages: [{pages}]. " +
                    $"Cargo sorting {timing.Cargo:F1} ms, player and cockpit requests {timing.Player:F1} ms, " +
                    $"grid {timing.Grid:F1} ms, GPS {timing.Gps:F1} ms, cockpit display {timing.Cockpit:F1} ms.");
            }
        }
        PublishLanding();
    });

    private static void PublishLanding()
    {
        if (_landingSource is not { } source || ReadOccupiedSeat() is not { } seat || !ReferenceEquals(source.Grid, seat.Grid))
        {
            _motionSeat = null;
            return;
        }
        PrepareMotionSeat(seat);
        long now = Environment.TickCount64;
        bool canPublishMotion = Volatile.Read(ref _landingPublishing) == 0;
        bool landingDue = canPublishMotion && _rates.Landing > 0 && now >= _nextLandingFrame;
        bool radarDue = canPublishMotion && _rates.Radar > 0 && now >= _nextRadarSample;
        bool groundDue = _rates.GroundRadar && now >= _nextGroundRadar;
        if (!_rates.GroundRadar) GroundRadar.Reset();
        bool discoveryDue = (_rates.Radar > 0 || _rates.GroundRadar) && (now >= _nextRadarFrame || _radarMotion == null);
        if (!landingDue && !radarDue && !discoveryDue && !groundDue) return;
        if (landingDue)
        {
            _nextLandingFrame = NextMotion(now, _nextLandingFrame, Math.Clamp(_rates.Landing, 5, 20));
            _landingMotion = LandingTelemetry.Capture(source.Storage, seat);
            _landingMeasuredAt = Environment.TickCount64;
        }
        if (discoveryDue)
        {
            _nextRadarFrame = NextMotion(now, _nextRadarFrame, Math.Clamp(_rates.Discovery, 1, 5));
            ReadRadar(source.Grid, seat, ContactTelemetry.LockedTarget(source.Grid), out _, captureTracks: true,
                simulationGrid: source.Storage);
        }
        if (radarDue) _nextRadarSample = NextMotion(now, _nextRadarSample, Math.Clamp(_rates.Radar, 4, 20));
        var landing = _rates.Landing > 0 ? _landingMotion : null;
        var radar = radarDue ? SampleRadarMotion(seat) : null;
        if (groundDue) PublishGroundRadar(seat, source.Id, now);
        if (!canPublishMotion || (landing == null && radar == null)) return;
        var captured = DateTimeOffset.UtcNow;
        var measuredAt = _landingMeasuredAt;
        var cell = seat.AABB.Min;
        string seatId = $"{source.Id}/{cell.X},{cell.Y},{cell.Z}";
        Volatile.Write(ref _landingPublishing, 1);
        _ = Task.Run(() =>
        {
            string staging = LandingFile + "." + Environment.ProcessId + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LandingFile)!);
                File.WriteAllText(staging, JsonSerializer.Serialize(new
                {
                    ProcessId = Environment.ProcessId, CapturedUtc = captured, GridId = source.Id, SeatId = seatId,
                    LandingMeasuredAt = measuredAt, Landing = landing, Radar = radar
                }));
                File.Move(staging, LandingFile, overwrite: true);
            }
            catch (IOException) { }
            catch (Exception ex) { Log.Write($"Landing telemetry output: {ex.Message}"); }
            finally { Volatile.Write(ref _landingPublishing, 0); }
        });
    }

    private static void PublishGroundRadar(CubeBlockComponent seat, string gridId, long now)
    {
        if (Volatile.Read(ref _groundRadarPublishing) != 0) return;
        _nextGroundRadar = NextMotion(now, _nextGroundRadar, 10);
        try
        {
            var transform = seat.Entity.Data.GetWorldTransform();
            var sample = GroundRadar.Capture(transform.Position,
                Vector3D.Transform(Vector3D.Forward, transform.Orientation), Vector3D.Transform(Vector3D.Right, transform.Orientation),
                Math.Clamp(_rates.GroundRadarMeters ?? _rates.GroundRadarKm * 1000, 500, 10000),
                (_radarMotion?.Tracks ?? []).Where(track => track.Contact.Kind == "Ore" || track.Contact.Static == true)
                .Select(track => (track.Contact, track.Entity?.Data.GetWorldTransform().Position ?? track.Anchor, (string?)null))
                .Concat(_groundSignals), GridHelper.GetGridId(seat.Grid.Data));
            var captured = DateTimeOffset.UtcNow;
            Volatile.Write(ref _groundRadarPublishing, 1);
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(GroundRadarFile)!);
                    var staging = GroundRadarFile + "." + Environment.ProcessId + ".tmp";
                    File.WriteAllText(staging, JsonSerializer.Serialize(new
                    {
                        ProcessId = Environment.ProcessId, CapturedUtc = captured, GridId = gridId, GroundRadar = sample
                    }));
                    File.Move(staging, GroundRadarFile, overwrite: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    LogGroundRadarError(error);
                }
                finally { Volatile.Write(ref _groundRadarPublishing, 0); }
            });
        }
        catch (Exception error) { LogGroundRadarError(error); }
    }

    private static void LogGroundRadarError(Exception error)
    {
        long now = Environment.TickCount64;
        if (now < _nextGroundRadarWarning) return;
        _nextGroundRadarWarning = now + 10000;
        Log.Write($"Ground Radar: {error.Message}");
    }

    private static long NextMotion(long now, long previous, int rate) => Math.Max(now - 49, previous) + 1000 / rate;

    private static MotionOptions ReadMotionOptions()
    {
        string path = Path.Combine(Path.GetDirectoryName(LandingFile)!, "motion-options.json");
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromSeconds(2) &&
                JsonSerializer.Deserialize<MotionOptions>(File.ReadAllText(path)) is { } options && options.ProcessId == Environment.ProcessId)
                return options;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new(0, 0, 0, 0, Pages: []);
    }

    private static void PrepareMotionSeat(CubeBlockComponent seat)
    {
        if (ReferenceEquals(_motionSeat, seat)) return;
        _motionSeat = seat;
        GroundRadar.Reset();
        _groundSignals = [];
        _nextGroundRadar = 0;
        _landingMotion = null;
        _landingMeasuredAt = 0;
        _radarMotion = null;
        _nextLandingFrame = _nextRadarFrame = _nextRadarSample = 0;
    }

    private static void Update(out (double Cargo, double Player, double Grid, double Gps, double Cockpit) timing)
    {
        timing = default;
        _landingSource = null;
        var pilot = Volatile.Read(ref _pilot);
        var occupiedSeat = ReadOccupiedSeat();
        var cockpit = occupiedSeat ?? (pilot == null ? null : _observedBlock.GetValue(pilot) as CubeBlockComponent);
        var grid = cockpit?.Grid;
        if (!ReferenceEquals(grid, _grid) && grid != null)
        {
            Tracker.Clear();
            _grid = grid;
            Log.Write("MFD attached to cockpit grid.");
        }
        if (grid == null && Sessions.Client == null && _grid != null)
        {
            _grid = null;
            Tracker.Clear();
        }

        var save = Sessions.Client?.SessionComponents.TryGet<GameSaveInfoSessionComponent>() ??
            Sessions.Server?.SessionComponents.TryGet<GameSaveInfoSessionComponent>();
        var worldId = save?.PersistentID ?? Guid.Empty;
        long phaseStarted = Stopwatch.GetTimestamp();
        try { CargoManager.Tick(worldId); }
        catch (Exception error) { Log.Write($"Cargo sorting: {error.Message}"); }
        timing.Cargo = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        var player = ReadPlayer(occupiedSeat, null, save);
        var pages = _rates.Pages?.ToHashSet(StringComparer.Ordinal);
        string? requestedSeat = occupiedSeat == null ? null : SeatKey(occupiedSeat, GridKey(occupiedSeat.Grid, worldId));
        if (pages != null)
        {
            try { pages.UnionWith(CockpitStreams.RequestedPages(requestedSeat, player)); }
            catch (Exception error) { LogCockpitError(error); }
        }
        timing.Player = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        var gridFrame = grid == null ? Tracker.Empty("Enter a cockpit") :
            ReadGrid(grid, cockpit!, worldId, ReferenceEquals(cockpit, occupiedSeat), pages);
        timing.Grid = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        Frame frame = gridFrame with
        {
            WorldId = worldId == Guid.Empty ? null : worldId.ToString("N"),
            Player = player,
            Gps = GpsTelemetry.Capture(worldId, Telemetry, cockpit?.Entity.Data.GetWorldTransform())
        };
        if (occupiedSeat != null && _rates.GroundRadar)
            _groundSignals = (frame.Gps?.Points ?? []).Where(point => point.Visible)
                .Select(point => (new RadarContact(0, 0, 0, "", "GPS", point.Name), new Vector3D(point.X, point.Y, point.Z), (string?)point.Id))
                .Concat((frame.Radio?.Contacts ?? []).Where(contact => contact.Static)
                    .Select(contact => (new RadarContact(0, 0, 0, "", "Radio", contact.Name, Static: true),
                        new Vector3D(contact.X, contact.Y, contact.Z), (string?)contact.Id))).ToArray();
        timing.Gps = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        if (occupiedSeat == null) CockpitStreams.LeaveSeat();
        else
        {
            try { frame = frame with { CockpitStreams = CockpitStreams.Update(frame, occupiedSeat, _landingSource?.Storage, Telemetry) }; }
            catch (Exception error) { LogCockpitError(error); }
        }
        timing.Cockpit = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        if (Interlocked.Exchange(ref _publishing, 1) != 0)
            return;

        _ = Task.Run(async () =>
        {
            string staging = Telemetry + "." + Environment.ProcessId + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Telemetry)!);
                File.WriteAllText(staging, JsonSerializer.Serialize(new { ProcessId = Environment.ProcessId, CapturedUtc = DateTimeOffset.UtcNow, Frame = frame }));
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Move(staging, Telemetry, overwrite: true);
                        break;
                    }
                    catch (Exception error) when (attempt < 3 && error is IOException or UnauthorizedAccessException)
                    {
                        await Task.Delay(25 * (attempt + 1)).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex)
            {
                long now = Environment.TickCount64;
                if (now >= _nextTelemetryWriteWarning)
                {
                    _nextTelemetryWriteWarning = now + 10000;
                    Log.Write($"MFD telemetry output failed for {Telemetry}: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");
                }
            }
            finally { Volatile.Write(ref _publishing, 0); }
        });
    }

    private static void LogCockpitError(Exception error)
    {
        long now = Environment.TickCount64;
        if (now < _nextCockpitWarning) return;
        _nextCockpitWarning = now + 10000;
        Log.Write($"Cockpit display: {error.Message}");
    }

    private static CubeBlockComponent? ReadOccupiedSeat()
    {
        var controller = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        if (controller == null) return null;
        foreach (var controllable in controller.IterateControllables())
        {
            var seat = controllable.Entity.TryGet<SeatableComponent>()?.CurrentSeat;
            var block = seat?.Entity.TryGet<CubeBlockComponent>() ?? seat?.Parent?.TryGet<CubeBlockComponent>();
            if (block != null) return block;
        }
        return null;
    }

    private static PlayerActivity? ReadPlayer(CubeBlockComponent? seat, RadarReport? radar, GameSaveInfoSessionComponent? save)
    {
        var client = Sessions.Client;
        var players = client?.SessionComponents.TryGet<ClientPlayersSessionComponent>();
        if (players?.LocalPlayerController is not { } controller || (long)players.LocalPlayerIdentity == 0)
            return null;
        Entity? character = null;
        foreach (var item in controller.IterateControllables())
            if (item.Entity.TryGet<CharacterComponent>() != null)
            {
                character = item.Entity;
                break;
            }
        var position = seat?.Entity.Data.GetWorldTransform().Position ?? character?.Data.GetWorldTransform().Position;
        var sector = position is { } point
            ? client!.SessionComponents.TryGet<SectorsSessionComponent>()?.TryGetSectorAt(point)?.Name : null;
        var mission = client!.SessionComponents.TryGet<MissionSessionComponent>() ??
            Sessions.Server?.SessionComponents.TryGet<MissionSessionComponent>();
        string? missionStatus = null;
        string? saveName = null;
        PlayerObjective[]? objectives = null;
#if !SE2_PLAYTEST
        saveName = save?.SaveName;
        if (mission is { IsMission: true })
            missionStatus = mission.IsCompleted ? "Completed" : mission.IsFailed ? "Failed" : mission.IsPlaying ? "In progress" : "Pending";
        if (client.SessionComponents.TryGet<MissionObjectiveNotificationSessionComponent>() is { } notification)
            objectives = notification.CurrentObjectives.Values.Where(objective => objective.IsVisible != false)
                .Take(100).Select(objective => new PlayerObjective(objective.Id, objective.State.ToString())).ToArray();
#else
        if (mission != null)
            missionStatus = mission.IsCompleted ? "Completed" : mission.IsFailed ? "Failed" : mission.IsPlaying ? "In progress" : null;
#endif
        var location = position is { } located
            ? seat?.Grid is { } grid
                ? ReadAltitude(grid.Data, located)
                : character != null ? ReadAltitude(character.Data, located) : default
            : default;
        return new(((long)players.LocalPlayerIdentity).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Environment.TickCount64, seat?.Grid?.DisplayName.ToString(),
            seat != null ? false : character != null ? true : null, sector ?? radar?.Sector,
            location.Planet ?? radar?.Planet, location.InGravity ?? radar?.InGravity, saveName, save?.WorldType, missionStatus,
            character?.TryGet<CharacterLifeComponent>()?.IsAlive, objectives);
    }

    private static string? GridKey(CubeGridComponent? grid, Guid worldId) =>
        grid != null && worldId != Guid.Empty && GridHelper.GetGridId(grid.Data) is >= 0 and var id
            ? $"{worldId:N}/{id}" : null;

    private static string? SeatKey(CubeBlockComponent seat, string? gridId)
    {
        var cell = seat.AABB.Min;
        return gridId == null ? null : $"{gridId}/{cell.X},{cell.Y},{cell.Z}";
    }

    private static Frame ReadGrid(CubeGridComponent grid, CubeBlockComponent cockpit, Guid worldId, bool seatOccupied,
        HashSet<string>? pages)
    {
        bool Wants(string page) => pages == null || pages.Contains(page);
        bool damage = Wants("Damage"), boost = Wants("Boost"), systemsPage = Wants("Systems");
        bool combat = Wants("Combat"), mining = Wants("Mining"), inventory = Wants("Cargo") || mining;
        bool ground = Wants("Ground Radar"), radarPage = Wants("Radar");
        bool radio = Wants("Radio") || radarPage || ground;
        bool management = _rates.GridManagement || pages == null;
        bool storageNeeded = inventory || systemsPage || combat || management || radio || Wants("Connected Grids") ||
            Wants("Landing Assist") || _rates.Landing > 0 || (pages?.Count ?? 0) > 0;
        if (damage && !_damageSampling) Tracker.Clear();
        _damageSampling = damage;

        var samples = new List<BlockSample>();
        var started = Stopwatch.GetTimestamp();
        var span = (damage || boost) && grid.Entity.TryGet<BlockOctreeComponent>() is { } blocks
            ? blocks.GetAllCubeBlocks() : default;
        for (int i = 0; i < span.Length; i++)
        {
            if ((i & 63) == 0 && (i >= 10000 || Stopwatch.GetElapsedTime(started).TotalMilliseconds > 5))
                return Tracker.Empty("Grid exceeds scan budget");
            if (span[i] is not { } block)
                continue;

            var box = block.AABB;
            string? name = block.HealthIntegrity < .995f ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : null;
            samples.Add(new BlockSample(new CellBox(box.Min.X, box.Min.Y, box.Min.Z,
                box.Max.X, box.Max.Y, box.Max.Z), block.HealthIntegrity, name));
        }

        float[]? thrust = null;
        if (damage && grid.Data.TryGet<MaxThrustData>(out var data))
        {
            var positive = data.Regular.Positive;
            var negative = data.Regular.Negative;
            thrust = [positive.X, Math.Abs(negative.X), positive.Y, Math.Abs(negative.Y), positive.Z, Math.Abs(negative.Z)];
        }

        var serverBlocks = storageNeeded ? FindServerBlocks(grid) : null;
        var cargo = ReadCargo(serverBlocks, inventory, systemsPage || management, management,
            out var systems, out var energy, out var power);
        RadarReport? radar = null;
        TargetReport? target = null;
        if ((radarPage || combat || ground) && seatOccupied)
        {
            PrepareMotionSeat(cockpit);
            if (_radarMotion is not { } radarScan || (_rates.Radar <= 0 && !_rates.GroundRadar))
            {
                _nextRadarFrame = Environment.TickCount64 + 333;
                radar = ReadRadar(grid, cockpit, ContactTelemetry.LockedTarget(grid), out target, captureTracks: true,
                    simulationGrid: serverBlocks);
            }
            else
            {
                radar = radarScan.Report;
                target = radarScan.Target;
            }
        }
        else if (radarPage || combat || ground)
            radar = ReadRadar(grid, cockpit, ContactTelemetry.LockedTarget(grid), out target, simulationGrid: serverBlocks);
        var details = systemsPage || combat || mining ? DetailTelemetry.Capture(grid, serverBlocks, energy.Battery, energy.BatteryMax,
            energy.Hydrogen, energy.HydrogenMax, radar?.AltitudeAgl, systemsPage, combat, mining) : null;
        int id = GridHelper.GetGridId(grid.Data);
        string? gridId = GridKey(grid, worldId);
        if (seatOccupied && gridId != null)
            _landingSource = (grid, serverBlocks, gridId);
        string? seatId = SeatKey(cockpit, gridId);
        var systemRows = systemsPage ? systems.Concat(ContactTelemetry.FlightStatus(grid, serverBlocks, cockpit)).ToArray() : [];
        string ship = grid.DisplayName.ToString();
        var baseline = damage ? Tracker.Update(ship, samples, thrust, cargo, radar, systemRows)
            : Tracker.Empty("") with { Ship = ship, Cargo = cargo, Radar = radar, Systems = systemRows };
        var serverGrid = serverBlocks?.Entity.TryGet<CubeGridComponent>();
        return baseline with
        {
            Details = details, GridId = gridId, SeatId = seatId, Target = target,
            TargetTelemetryAvailable = combat && ContactTelemetry.TargetAvailable(grid),
            Connected = management || Wants("Connected Grids") ? ConnectedTelemetry.Capture(serverGrid) : null,
            Power = power,
            ControlPanel = management && seatOccupied ? ControlPanelTelemetry.Capture(serverGrid, gridId, seatId, Telemetry) : null,
            CargoManager = management && seatOccupied ? ReadCargoManager(serverBlocks, gridId) : null,
            GridManagementUnavailable = seatOccupied && Sessions.Server == null
                ? "Grid Management requires access to the server simulation. Use the in-game terminal in this session."
                : null,
            Radio = radio ? RadioTelemetry.Capture(serverGrid, cockpit) : null,
            Boost = boost ? Tracker.WithBoostSilhouette(samples, BoostDisplayTelemetry.Read(Telemetry, id)) : null,
            Seat = cockpit.Definition.LocalizableBlockTypeDisplayName.EvaluateText()
        };
    }

    private static CargoManagerReport? ReadCargoManager(BlockOctreeComponent? blocks, string? gridId)
    {
        try { return CargoManager.Capture(blocks?.Entity.TryGet<CubeGridComponent>(), gridId, Telemetry); }
        catch (Exception error) { Log.Write($"Cargo manager telemetry: {error.Message}"); return null; }
    }

    private static BlockOctreeComponent? FindServerBlocks(CubeGridComponent grid)
    {
        var server = Sessions.Server;
        if (server == null) return null;

        var started = Stopwatch.GetTimestamp();
        var position = grid.Data.GetWorldTransform().Position;
        var name = grid.DisplayName.ToString();
        CubeGridComponent? matching = null;
        int gridId = GridHelper.GetGridId(grid.Data);
        double closest = 25;
        foreach (var entity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return null;
            if (entity.TryGet<CubeGridComponent>() is not { } candidate)
                continue;
            if (gridId >= 0)
            {
                if (GridHelper.GetGridId(candidate.Data) != gridId) continue;
                matching = candidate;
                break;
            }
            var distance = (candidate.Data.GetWorldTransform().Position - position).LengthSquared();
            if (distance < closest && candidate.DisplayName.ToString() == name)
            {
                matching = candidate;
                closest = distance;
            }
        }

        return matching?.Entity.TryGet<BlockOctreeComponent>();
    }

    private static CargoReport ReadCargo(BlockOctreeComponent? storage, bool inventoryRequested,
        bool systemsRequested, bool powerRequested, out SystemStatus[] systems,
        out (double Battery, double BatteryMax, double Hydrogen, double HydrogenMax) energy, out PowerStorage? power)
    {
        systems = [new("Local systems", "Unavailable", null)];
        energy = default;
        power = null;
        if (!inventoryRequested && !systemsRequested) return new("", 0, 0, []);
        if (storage == null)
            return new(Sessions.Server == null ? "Waiting for local simulation" : "Waiting for the matching ship on the local simulation",
                0, 0, []);

        var started = Stopwatch.GetTimestamp();
        var containers = new List<ContainerReport>();
        var ore = new Dictionary<ItemDefinition, double>();
        double used = 0, capacity = 0;
        double battery = 0, batteryMax = 0, fuel = 0, fuelMax = 0, oxygen = 0, oxygenMax = 0;
        ResourceStorage batteryFlow = new(0, 0, 0, 0, null, null);
        ResourceStorage hydrogenFlow = batteryFlow, oxygenFlow = batteryFlow;
        var batteryNodes = new HashSet<DEntityContext>();
        int thrusters = 0, workingThrusters = 0, lights = 0, workingLights = 0;
        int doors = 0, openDoors = 0, movingDoors = 0;
        var electrical = Guid.Parse("bcded093-f5c0-4997-af3a-a6fbd853ad66");
        var hydrogen = Guid.Parse("a0e12811-7f81-4735-aef4-b74ef0c2d395");
        int blockIndex = 0;
        foreach (var block in storage.GetAllCubeBlocks())
        {
            if ((++blockIndex & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return new("Cargo scan exceeds time budget", 0, 0, []);
            if (block == null)
                continue;

            bool thruster = false, light = false;
            bool working = block is FunctionalBlockComponent { Working: true };
            string? kind = null;
            bool classified = false;
            bool inTotals = false;
            int inventoryIndex = 0;
            foreach (var component in block.Entity.Components)
            {
                if (component is ThrusterComponent)
                    thruster = true;
                if (component is LightComponent)
                    light = true;
                if (component is DoorComponent door)
                {
                    doors++;
                    switch (door.DoorState.ToString())
                    {
                        case "Open": openDoors++; break;
                        case "Opening":
                        case "Closing": movingDoors++; break;
                    }
                }
                if (systemsRequested && component is ResourceContainerComponent store)
                {
                    if (store.ResourceType.Guid == electrical && IsBattery(block))
                    {
                        battery += (double)store.CurrentChargeValue;
                        batteryMax += (double)store.MaxChargeValue;
                        batteryFlow = AccumulateFlow(batteryFlow, store);
                        batteryNodes.Add(store.ResourceEntity);
                    }
                    if (store.ResourceType.Guid == hydrogen && IsHydrogenTank(block))
                    {
                        fuel += (double)store.CurrentChargeValue;
                        fuelMax += (double)store.MaxChargeValue;
                        hydrogenFlow = AccumulateFlow(hydrogenFlow, store);
                    }
                    if (DefinitionKey(block).Contains("oxygentank") && store.ResourceType.Guid != electrical &&
                        store.ResourceType.Guid != hydrogen)
                    {
                        oxygen += (double)store.CurrentChargeValue;
                        oxygenMax += (double)store.MaxChargeValue;
                        oxygenFlow = AccumulateFlow(oxygenFlow, store);
                    }
                }
                if (!inventoryRequested || component is not InventoryComponent inventory)
                    continue;
                if (!classified)
                {
                    kind = InventoryKind(block);
                    inTotals = CountsTowardCargo(kind);
                    classified = true;
                }
                if (kind == null) continue;
                var mass = inventory.Mass;
                double max = (double)mass.Max;
                double current = (double)mass.Current;
                if (max <= 0 || !double.IsFinite(max) || !double.IsFinite(current))
                    continue;

                if (inTotals)
                {
                    used += current;
                    capacity += max;
                }
                var items = new List<CargoItem>();
                foreach (var item in inventory.Items)
                {
                    if ((items.Count & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                        return new("Cargo scan exceeds time budget", 0, 0, []);
                    var definition = item.Definition;
                    var amount = (double)item.Amount;
                    items.Add(new(definition.DisplayName.EvaluateText(), amount));
                    if (definition.Type == ItemTypes.Ore)
                        ore[definition] = ore.GetValueOrDefault(definition) + amount * (double)definition.MassPerUnit;
                }
                var cell = block.AABB.Min;
                containers.Add(new(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText(),
                    $"{cell.X}, {cell.Y}, {cell.Z} / {++inventoryIndex}", current, max, items.ToArray(), kind, inTotals));
            }
            if (thruster)
            {
                thrusters++;
                if (working) workingThrusters++;
            }
            if (light)
            {
                lights++;
                if (working) workingLights++;
            }
        }

        energy = (battery, batteryMax, fuel, fuelMax);
        if (powerRequested) power = new(Environment.TickCount64,
            batteryFlow with { Stored = battery, Capacity = batteryMax },
            hydrogenFlow with { Stored = fuel, Capacity = fuelMax },
            oxygenFlow with { Stored = oxygen, Capacity = oxygenMax },
            storage.Entity.TryGet<CubeGridComponent>() is { } serverGrid
                ? ConnectedTelemetry.ReadElectricalPower(serverGrid, batteryNodes, batteryFlow.FlowUnit) : null);
        systems =
        [
            Stored("Battery", battery, batteryMax),
            Stored("Hydrogen", fuel, fuelMax),
            Working("Thrusters", workingThrusters, thrusters),
            Working("Lights", workingLights, lights),
            new("Doors", doors == 0 ? "None fitted" : $"{openDoors} open / {doors - openDoors - movingDoors} closed / {movingDoors} moving", null)
        ];
        var oreTotals = ore.Select(pair => new CargoItem(pair.Key.DisplayName.EvaluateText(), pair.Value))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new(containers.Count == 0 ? "No item inventories on this grid" : "", used, capacity,
            containers.ToArray(), Ore: oreTotals);
    }

    private static string DefinitionKey(CubeBlockComponent block) => string.Concat(
        (block.Definition.BlockKind?.Name.ToString() + block.Definition.LocalizableBlockTypeDisplayName.ToString() +
         block.Entity.DebugName).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static ResourceStorage AccumulateFlow(ResourceStorage total, ResourceContainerComponent store)
    {
        double flow = (double)store.CurrentChargeFlowRate;
        return total with
        {
            Inflow = total.Inflow + Math.Max(0, flow),
            Outflow = total.Outflow + Math.Max(0, -flow),
            StorageUnit = store.ResourceType.StorageUnits.ToString(),
            FlowUnit = store.ResourceType.FlowRateUnits.ToString()
        };
    }

    private static bool IsBattery(CubeBlockComponent block) => DefinitionKey(block).Contains("battery");

    private static bool IsHydrogenTank(CubeBlockComponent block) => DefinitionKey(block).Contains("hydrogentank");

    internal static bool CountsTowardCargo(string? kind) => kind is "Cargo" or "Drills" or "Connectors" or "Ejectors";

    internal static string? InventoryKind(CubeBlockComponent block)
    {
        string key = DefinitionKey(block);
        if (key.Contains("battery") || key.Contains("engine") || key.Contains("reactor") ||
            key.Contains("hydrogentank") || key.Contains("oxygentank") || key.Contains("rotor") ||
            key.Contains("hinge") || key.Contains("piston"))
            return null;
        if (block.Entity.TryGet<DrillComponent>() != null) return "Drills";
        if (block.Entity.TryGet<ConnectorComponent>() != null) return key.Contains("ejector") ? "Ejectors" : "Connectors";
        if (block.Entity.TryGet<ItemEjectorComponent>() != null) return "Ejectors";
        if (block.Entity.TryGet<ProjectileWeaponBaseComponent>() != null) return "Weapons";
        if (key.Contains("locker") || key.Contains("trunk") || key.Contains("chest") || key.Contains("seat") ||
            key.Contains("cockpit") || key.Contains("barrel") || key.Contains("crate"))
            return "Personal";
        return key.Contains("cargocontainer") ? "Cargo" : "Other";
    }

    private static SystemStatus Stored(string name, double current, double max)
    {
        double? percent = max > 0 && double.IsFinite(current / max) ? 100 * current / max : null;
        return new(name, percent.HasValue ? $"{percent:F0}%" : "None fitted", percent);
    }

    private static SystemStatus Working(string name, int working, int total) =>
        new(name, total == 0 ? "None fitted" : $"{working} / {total} working", null);

    private static RadarReport? ReadRadar(CubeGridComponent grid, CubeBlockComponent cockpit, Entity? locked,
        out TargetReport? target, bool captureTracks = false, BlockOctreeComponent? simulationGrid = null)
    {
        const double range = 20_000;
        const double targetScanRange = 5_000;
        target = null;
        var client = Sessions.Client;
        if (client == null)
            return null;

        var player = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        var relations = Sessions.Server?.SessionComponents.TryGet<RelationsSessionComponent>();
        var factions = Sessions.Server?.SessionComponents.TryGet<FactionsSessionComponent>();
        var transform = cockpit.Entity.Data.GetWorldTransform();
        var inverse = Quaternion.Inverse(transform.Orientation);
        var shipForward = grid.Entity.Data.GetWorldTransform().Orientation.GetForward();
        var cameraEntity = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?
            .LocalPlayerController.CameraSystem.RenderCameraEntity;
        var view = ReadRenderedView(cameraEntity);
        var ownShip = grid.GetAllGridsInShip().ToHashSet();
        ownShip.Add(grid.Entity);
        var physics = client.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
        var crosshairCandidates = new List<ScanCandidate>();
        var forwardCandidates = new List<ScanCandidate>();
        var directCrosshair = view is { } cameraRay
            ? DirectScan(physics, ownShip, cameraRay.Position, cameraRay.Direction, targetScanRange)
            : null;
        var directForward = DirectScan(physics, ownShip, transform.Position, shipForward, targetScanRange);
        var contacts = new List<(double Distance, RadarTrack Track)>();
        TargetReport? lockedData = null;
        if (locked != null)
        {
            double targetDistance = (locked.Data.GetWorldTransform().Position - transform.Position).Length();
            if (double.IsFinite(targetDistance))
                lockedData = ContactTelemetry.Describe(locked, targetDistance, Stopwatch.GetTimestamp(), 2);
        }
        target = lockedData;
        var started = Stopwatch.GetTimestamp();

        foreach (var entity in RadarCandidates(client.GetEntitiesOfType<CubeGridComponent>(), locked))
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4 || contacts.Count == 160)
                break;
            bool lockedHere = ReferenceEquals(entity, locked);
            if (entity == grid.Entity || (!lockedHere && ownShip.Contains(entity)))
                continue;
            var entityTransform = entity.Data.GetWorldTransform();
            var delta = entityTransform.Position - transform.Position;
            double distance = delta.LengthSquared();
            if (!double.IsFinite(distance) || distance > range * range)
                continue;

            if (!ownShip.Contains(entity) && distance > 0 && distance <= targetScanRange * targetScanRange &&
                (directForward == null || directCrosshair == null))
            {
                var center = entity.Data.TryGet<BoundingBoxData>(out var bounds)
                    ? WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, entityTransform)
                    : entityTransform.Position;
                if (directForward == null)
                    Consider(forwardCandidates, entity, center, transform.Position, shipForward);
                if (directCrosshair == null && view is { } rendered)
                    Consider(crosshairCandidates, entity, center, rendered.Position, rendered.Direction);
            }

            var owner = entity.Components.OfType<OwnershipComponent>().FirstOrDefault();
            if (owner == null && entity.TryGet<BlockOctreeComponent>() is { } storage)
            {
                int inspected = 0;
                foreach (var block in storage.GetAllCubeBlocks())
                {
                    if (++inspected > 32)
                        break;
                    if (block == null)
                        continue;
                    owner = block.Entity.Components.OfType<OwnershipComponent>().FirstOrDefault();
                    if (owner != null && (long)owner.Owner != 0)
                        break;
                }
            }

            string relation = "Neutral";
            if (player.HasValue && (long)player.Value != 0 && owner != null && (long)owner.Owner != 0)
            {
                if (player.Value.Equals(owner.Owner) || factions?.InSameFaction(player.Value, owner.Owner) == true)
                    relation = "Friendly";
                else if (relations?.GetRelationFromOwners(player.Value, owner.Owner) == RelationState.Hostile)
                    relation = "Hostile";
            }

            var local = Vector3D.Transform(delta, inverse);
            var details = lockedHere && lockedData != null ? lockedData :
                ContactTelemetry.Describe(entity, Math.Sqrt(distance), started, 3.5);
            contacts.Add((distance, new(new(local.X / range, local.Z / range, local.Y / range, relation,
                Name: details.Name, LengthMeters: details.LengthMeters, Static: details.Static,
                LockedTarget: lockedHere, HasSeatedPlayer: details.HasSeatedPlayer, PlayerNames: details.PlayerNames), entity, default)));
        }

        var gridContacts = contacts.OrderByDescending(contact => contact.Track.Contact.LockedTarget)
            .ThenByDescending(contact => contact.Track.Contact.Relation == "Hostile")
            .ThenBy(contact => contact.Distance).Take(64).Select(contact => contact.Track);
        var oreContacts = new List<(double Distance, RadarTrack Track)>();
        var seenDeposits = new HashSet<Vector3D>();
        started = Stopwatch.GetTimestamp();
        foreach (var entity in client.GetEntitiesOfType<OreDetectorLocalHUDComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3 || oreContacts.Count >= 160) break;
            if (entity.TryGet<OreDetectorLocalHUDComponent>() is not { } detector) continue;
            foreach (var marker in detector.Markers)
            {
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3 || oreContacts.Count >= 160) break;
                var delta = marker.Position - transform.Position;
                double distance = delta.LengthSquared();
                if (distance > range * range || !seenDeposits.Add(marker.Position)) continue;
                var local = Vector3D.Transform(delta, inverse);
                oreContacts.Add((distance, new(new(local.X / range, local.Z / range, local.Y / range, "", "Ore"), null, marker.Position)));
            }
        }
        var tracks = gridContacts.Concat(oreContacts.OrderBy(contact => contact.Distance).Take(64).Select(contact => contact.Track)).ToArray();
        var (altitude, inGravity, planet) = ReadAltitude(grid.Data, transform.Position, simulationGrid?.Entity.Data);
        var sector = client.SessionComponents.TryGet<SectorsSessionComponent>()?.TryGetSectorAt(transform.Position);
        var crosshair = directCrosshair ?? (view is { } renderedView
            ? VisibleScan(crosshairCandidates, physics, ownShip, renderedView.Position) : null);
        var forward = directForward ?? VisibleScan(forwardCandidates, physics, ownShip, transform.Position);
        var report = new RadarReport(range, new(transform.Position.X, transform.Position.Y, transform.Position.Z),
            tracks.Select(track => track.Contact).ToArray(), altitude, inGravity, Sector: sector?.Name, Planet: planet, PlanetKnown: planet != null || inGravity == false,
            CombatScan: new(view != null, DescribeScan(crosshair), DescribeScan(forward)),
            Right: Axis(transform.Orientation.GetRight()), Backward: Axis(-transform.Orientation.GetForward()),
            Up: Axis(transform.Orientation.GetUp()));
        if (captureTracks) _radarMotion = (report, tracks, target);
        return report;
    }

    private static RadarReport? SampleRadarMotion(CubeBlockComponent seat)
    {
        if (_radarMotion is not { } scan) return null;
        var pose = seat.Entity.Data.GetWorldTransform();
        var inverse = Quaternion.Inverse(pose.Orientation);
        double range = scan.Report.Range;
        var contacts = new List<RadarContact>(scan.Tracks.Length);
        foreach (var track in scan.Tracks)
        {
            var position = track.Anchor;
            if (track.Entity is { } entity)
            {
                if (entity.TryGet<CubeGridComponent>() == null) continue;
                position = entity.Data.GetWorldTransform().Position;
            }
            var offset = Vector3D.Transform(position - pose.Position, inverse);
            double distance = offset.LengthSquared();
            if (!double.IsFinite(distance) || distance > range * range) continue;
            contacts.Add(track.Contact with { X = offset.X / range, Y = offset.Z / range, Z = offset.Y / range });
        }
        return scan.Report with
        {
            Contacts = contacts.ToArray(), CombatScan = null, WorldPosition = Axis(pose.Position),
            Right = Axis(pose.Orientation.GetRight()), Backward = Axis(-pose.Orientation.GetForward()), Up = Axis(pose.Orientation.GetUp())
        };
    }

    private static WorldPosition Axis(Vector3D direction) => new(direction.X, direction.Y, direction.Z);

    private readonly record struct ScanCandidate(Entity Entity, Vector3D Position, double Angle, double Distance);
    private readonly record struct ScanRayHit(Entity? Grid, double Fraction);

    private static (Vector3D Position, Vector3D Direction)? ReadRenderedView(Entity? cameraEntity)
    {
        if (cameraEntity?.TryGet<CameraComponent>() is not { } camera)
            return null;

        // UpdateRenderSettingsInternal includes the render-only head-tracking transform.
        var world = MatrixD.Invert(camera.ViewProjectionMatrix * MatrixD.Invert((MatrixD)camera.ProjectionMatrix));
        double forwardLength = world.Forward.Length();
        if (double.IsFinite(world.Translation.LengthSquared()) && double.IsFinite(forwardLength) && forwardLength > 0)
            return (world.Translation, world.Forward / forwardLength);

        var fallback = cameraEntity.Data.GetWorldTransform();
        return (fallback.Position, fallback.Orientation.GetForward());
    }

    private static ScanResult? DescribeScan(ScanCandidate? match) =>
        match is { } best ? new(best.Angle, ContactTelemetry.Describe(best.Entity, best.Distance, Stopwatch.GetTimestamp(), 1)) : null;

    private static void Consider(List<ScanCandidate> candidates, Entity entity, Vector3D center, Vector3D origin, Vector3D direction)
    {
        var delta = center - origin;
        var distance = delta.Length();
        var cosine = Vector3D.Dot(delta, direction) / (distance * direction.Length());
        var minimumCosine = Math.Cos(22.5 * Math.PI / 180);
        if (!double.IsFinite(cosine) || cosine < minimumCosine)
            return;

        var angle = Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI;
        candidates.Add(new(entity, center, angle, distance));
    }

    private static ScanCandidate? DirectScan(IPhysics? physics, HashSet<Entity> ownShip,
        Vector3D origin, Vector3D direction, double range)
    {
        if (physics == null || FirstExternalRayHit(physics, ownShip, origin, direction * range) is not { Grid: { } grid } hit)
            return null;
        return new(grid, origin + direction * (hit.Fraction * range), 0, hit.Fraction * range);
    }

    private static ScanCandidate? VisibleScan(List<ScanCandidate> candidates, IPhysics? physics, HashSet<Entity> ownShip, Vector3D origin)
    {
        var started = Stopwatch.GetTimestamp();
        foreach (var candidate in candidates.OrderBy(contact => contact.Angle).ThenBy(contact => contact.Distance))
        {
            if (physics == null)
                return candidate;
            var hit = FirstExternalRayHit(physics, ownShip, origin, candidate.Position - origin);
            if (hit == null || ReferenceEquals(hit.Value.Grid, candidate.Entity))
                return candidate;
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2)
                break;
        }
        return null;
    }

    private static ScanRayHit? FirstExternalRayHit(IPhysics physics, HashSet<Entity> ownShip, Vector3D origin, Vector3D segment)
    {
        if (!double.IsFinite(origin.LengthSquared()) || !double.IsFinite(segment.LengthSquared()) || segment.LengthSquared() == 0)
            return null;

        if (Sessions.Client is not { } client) return null;
        var args = RayCastArgs.CreateFromTo(origin, origin + segment);
        using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("Combat target scan");
        physics.CastRay(hits, in args, CollisionPreset.Bodies);
        ScanRayHit? nearest = null;
        foreach (var hit in hits)
        {
            if (hit.Fraction < 0 || hit.Fraction > 1 || !double.IsFinite(hit.Fraction) ||
                (nearest is { } previous && hit.Fraction >= previous.Fraction))
                continue;

            var entity = Entity.TryGetFromDataEntity((Scene: client.Scene, Entity: hit.Body));
            var grid = entity?.TryGet<CubeGridComponent>()?.Entity ?? entity?.TryGet<CubeBlockComponent>()?.Grid.Entity;
            if (grid != null && ownShip.Contains(grid))
                continue;
            nearest = new(grid, hit.Fraction);
        }
        return nearest;
    }

    private static IEnumerable<Keen.VRage.DCS.Components.Entity> RadarCandidates(
        IEnumerable<Keen.VRage.DCS.Components.Entity> entities, Keen.VRage.DCS.Components.Entity? locked)
    {
        if (locked != null) yield return locked;
        foreach (var entity in entities)
            if (!ReferenceEquals(entity, locked)) yield return entity;
    }

    private static (double? Altitude, bool? InGravity, string? Planet) ReadAltitude(DEntityContext data,
        Vector3D position, DEntityContext? simulationData = null)
    {
        // A grid can exist without the gravity-probe data required by GetGravityAtPoint.
        if (!data.TryGet<GravityEffectData>(out var effect) &&
            (simulationData is not { } authoritative || !authoritative.TryGet<GravityEffectData>(out effect)))
            return (null, null, null);
        var gravity = new Vector3D(effect.GravitySum);
        double strength = gravity.Length();
        if (!double.IsFinite(strength)) return (null, null, null);
        if (strength < .01) return (null, false, null);
        var client = Sessions.Client;
        if (client == null) return (null, true, null);
        var down = gravity / strength;
        VoxelPlanetComponent? nearest = null;
        double closest = double.PositiveInfinity;
        var started = Stopwatch.GetTimestamp();
        foreach (var entity in client.GetEntitiesOfType<VoxelPlanetComponent>())
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 2) break;
            if (entity.TryGet<VoxelPlanetComponent>() is not { } planet) continue;
            var delta = planet.Data.GetWorldTransform().Position - position;
            double distance = delta.Length();
            if (distance <= 0 || Vector3D.Dot(delta / distance, down) < .985 || distance > planet.MaxAltimeterRadius)
                continue;
            double surfaceDistance = Math.Abs(distance - planet.Radius);
            if (surfaceDistance >= closest) continue;
            closest = surfaceDistance;
            nearest = planet;
        }
        if (nearest == null) return (null, true, null);
        var planetTransform = nearest.Data.GetWorldTransform();
        var local = (Vector3)Vector3D.Transform(position - planetTransform.Position, Quaternion.Inverse(planetTransform.Orientation));
        if (!nearest.QuerySurfacePosition(local, out Vector3 terrain, lod: 1, pinned: false)) return (null, true, nearest.Name);
        var localDown = Vector3D.Transform(down, Quaternion.Inverse(planetTransform.Orientation));
        double height = Vector3D.Dot(new Vector3D(terrain - local), localDown);
        return (double.IsFinite(height) && height >= 0 ? height : null, true, nearest.Name);
    }
}
