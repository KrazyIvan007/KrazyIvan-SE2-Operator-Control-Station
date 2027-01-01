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
internal static partial class Hooks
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
    private static long _nextHullScanNotice;
    private static (CubeGridComponent Grid, BlockOctreeComponent? Storage, string Id)? _landingSource;
    private static int _landingPublishing;
    private static double _nextRadarFrame, _nextLandingFrame, _nextRadarSample;
    private static long _nextRadarDetails;
    private static Task<MotionRead>? _optionsRead;
    private readonly record struct MotionRead(MotionOptions? Options, long WrittenAt, DateTime Modified = default);
    private const int RequestTimeoutMs = 2000;
    private const int DisplayTimeoutMs = 4000;
    private static long _lastOptionsWrite;
    private static DateTime _lastOptionsModified;
    private static bool _holdingDisplay;
    private static long _optionsReadStarted;
    private static long _nextMotionOptions;
    private sealed record MotionOptions(int ProcessId, int Landing, int Discovery, int Radar, bool GroundRadar = false,
        int GroundRadarKm = 1, string[]? Pages = null, bool GridManagement = false, int? GroundRadarMeters = null,
        int GroundRadarDockingMeters = 0, bool LandingNamedOnly = false, string? LandingConnectorId = null,
        bool GroundRadarManualDocking = false, int FpsRadarMeters = 0, int FpsRadarHz = 20,
        bool FpsRadarHideSeated = true, bool RemotePanelVisible = false,
        string? RemoteGridId = null, string? RemoteSeatId = null, int GroundRadarHz = 20,
        string? RadarContext = null, Ocs.Lcd.LcdRadarView[]? LcdRadars = null, string? RadarProfile = null);
    private static string? _radarProfile;
    private static readonly MotionOptions Inactive = new(0, 0, 0, 0, Pages: []);
    private static MotionOptions _rates = Inactive;
    private const int MaxStreamHz = 60;

    // Service fractional deadlines twice per interval to allow for timer jitter.
    // Inactive channels must not speed up the normal 50 ms housekeeping timer.
    internal static int PumpPeriodMilliseconds
    {
        get
        {
            int fastest = Math.Max(_rates.Landing, _rates.Radar);
            if (_rates.Radar > 0 || _rates.GroundRadar) fastest = Math.Max(fastest, _rates.Discovery);
            if (_rates.GroundRadar) fastest = Math.Max(fastest, _rates.GroundRadarHz);
            if (_rates.FpsRadarMeters > 0) fastest = Math.Max(fastest, _rates.FpsRadarHz);
            if (NativeLcdImages.RadarActive) fastest = MaxStreamHz;
#if !SE2_PLAYTEST
            if (NativeLcdImages.PlayingVideo) fastest = MaxStreamHz;
#endif
            return 500 / Math.Clamp(fastest, 10, MaxStreamHz);
        }
    }
    private static CubeBlockComponent? _motionSeat;
    private static LandingReport? _landingMotion;
    private static long _landingMeasuredAt;
    private static double _nextGroundRadar, _nextDesktopGround;
    private static GroundRadarReport? _lastTopo;
    private static long _lastDockingInRange;
    private static int _lastDockingRange;
    private static long _nextDockingTargetScan;
    private static (string? Connector, bool NamedOnly) _dockingSelection;
    private static LandingTelemetry.DockingLink? _dockingPair;
    private static long _nextGroundRadarWarning;
    private static int _groundRadarPublishing;
    private static readonly GroundRadarTelemetry GroundRadar = new();
    private static (RadarContact Contact, Vector3D Position, string? Id)[] _groundSignals = [];
    private static (RadarReport Report, RadarTrack[] Tracks, TargetReport? Target)? _radarMotion;
    private sealed record RadarTrack(RadarContact Contact, Entity? Entity, Vector3D Anchor)
    {
        // An unloaded entity can retain its grid component until the next detail pass.
        // Retire this track once instead of querying its missing transform every frame.
        private bool retired;
        internal bool TryPosition(out Vector3D position)
        {
            position = Anchor;
            if (Entity == null) return true;
            if (retired) return false;
            if (!TryRadarPose(Entity,out var pose,gridContact:true))
            {
                retired = true;
                return false;
            }
            position = pose.Position;
            return true;
        }
    }

    private static long _nextPoseWarning;

    // Limit recovery to the native lookup. A grid or seat may lose its transform
    // before SE2 removes it from the enumerator or clears the occupied seat.
    private static bool TryRadarPose(Entity? entity, out WorldTransform pose, bool gridContact=false)
    {
        pose = default;
        if (entity == null) return false;
        try
        {
            if (gridContact && entity.TryGet<CubeGridComponent>() == null) return false;
            pose = entity.Data.GetWorldTransform();
            return double.IsFinite(pose.Position.LengthSquared());
        }
        catch (Exception error) when (error is NullReferenceException or InvalidOperationException)
        {
            long now = Environment.TickCount64;
            if (now >= _nextPoseWarning)
            {
                _nextPoseWarning = now + 10000;
                Log.Write($"Radar skipped unavailable {(gridContact ? "contact" : "reference")} transform ({error.GetType().Name}).");
            }
            return false;
        }
    }

    private static IEnumerable<(RadarContact Contact,Vector3D Position,string? Id)> TopoContacts()
    {
        if (_radarMotion is not { } scan) yield break;
        foreach (var track in scan.Tracks)
            if ((track.Contact.Kind == "Ore" || track.Contact.Static == true) && track.TryPosition(out var position))
                yield return (track.Contact,position,null);
    }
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
        DeclareFpsHitIndicator();
        PlayerToolbars.DeclareSampler();
        NativeLcdImages.Declare();
        LocalAudio.Declare();
    }

    private static void Enter(CockpitInputHandlerComponent __instance) => Volatile.Write(ref _pilot, __instance);

    private static void Leave(CockpitInputHandlerComponent __instance) =>
        Interlocked.CompareExchange(ref _pilot, null, __instance);

    // Each reader recovers on the engine queue, independently. The outer
    // compatibility guard remains in force for broken hooks and fatal faults.
    private static readonly TelemetryFeed SessionFeed = new("Session telemetry");
    private static readonly TelemetryFeed MotionFeed = new("Ship instruments");
    private static readonly TelemetryFeed TopoFeed = new("Topo Radar");
    private static readonly TelemetryFeed FpsFeed = new("FPS Radar");
    private static readonly TelemetryFeed MediaFeed = new("LCD playback");
    private static readonly TelemetryFeed ImageFeed = new("LCD registration");
    private static readonly TelemetryFeed OptionsFeed = new("Display settings");
    private static readonly TelemetryFeed ControlsFeed = new("Native control updates");
    private static readonly TelemetryFeed RemoteFeed = new("Remote panel");

    public static void Tick() => _main?.Run(() =>
    {
        long now = Environment.TickCount64;
#if !SE2_PLAYTEST
        LocalAudio.Tick(now);
        ProjectProjection.Tick(now,Telemetry);
#endif
        MediaFeed.Poll(now, NativeLcdImages.RefreshImages);
        PlayerToolbars.Tick(Telemetry, now);
        PlayerToolbars.SampleInput(now);
        if (!OptionsFeed.Poll(now, ReadOptions))
        {
            _holdingDisplay = false;
            _rates = Inactive;
        }
        if (now >= _nextFullFrame)
        {
            _nextFullFrame = now + 1000;
            ImageFeed.Poll(now, static _ => NativeLcdImages.RegisterSavedImages());
            ControlsFeed.Poll(now, NativeControlUpdates.Tick);
            if (!SessionFeed.Poll(now, PublishSession, ResetShipReaders))
                _landingSource = null;
        }
        RemoteFeed.Poll(now, TickRemotePanel);
        MotionFeed.Poll(now, static _ => PublishLanding(), ResetShipReaders);
        FpsFeed.Poll(now, static tick => PublishFpsRadar(_rates.FpsRadarMeters, _rates.FpsRadarHz,
            _rates.FpsRadarHideSeated, tick), ResetFpsRadar);
    });

    private static void ResetShipReaders()
    {
        _motionSeat = null;
        _landingMotion = null;
        _landingMeasuredAt = 0;
        _nextLandingFrame = 0;
        ClearRadarTracks();
        ResetGroundRadar();
    }

    private static void ReadOptions(long now)
    {
        if (_optionsRead is { IsCompleted: true } pending)
        {
            _optionsRead = null;
            var result = pending.IsCompletedSuccessfully && now - _optionsReadStarted < RequestTimeoutMs
                ? pending.Result : default;
            SetMotionOptions(ResolveMotion(result, now, _motionSeat != null));
        }
        if (_optionsRead == null && now >= _nextMotionOptions)
        {
            _optionsReadStarted = now;
            _nextMotionOptions = now + (_rates.RemotePanelVisible ? 200 : 333);
            _optionsRead = Task.Run(ReadMotionOptions);
        }
        if (_rates != Inactive && now - _lastOptionsWrite >= (_holdingDisplay ? DisplayTimeoutMs : RequestTimeoutMs))
            SetMotionOptions(ResolveMotion(default, now, _motionSeat != null));
    }

    private static void PublishSession(long now)
    {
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

    private static void SetMotionOptions(MotionOptions requested)
    {
        if (requested == Inactive) _holdingDisplay = false;
        // Hidden MFDs and transient desktop disconnects do not end the LCD assignment.
        if (Guid.TryParseExact(requested.RadarProfile,"N",out _) && _radarProfile != requested.RadarProfile)
        {
            if (_radarProfile != null) CockpitStreams.LeaveSeat();
            _radarProfile = requested.RadarProfile;
        }
        if (!RemoteGridFeature.Available && (requested.RemotePanelVisible || requested.RemoteGridId != null || requested.RemoteSeatId != null))
            requested = requested with { RemotePanelVisible = false, RemoteGridId = null, RemoteSeatId = null };
        if (_rates.GroundRadar && !requested.GroundRadar
            && NativeLcdImages.TopoMeters == 0
        ) ResetGroundRadar();
        if (requested.GroundRadarHz != _rates.GroundRadarHz) _nextGroundRadar = 0;
        if ((_rates.Radar > 0 || _rates.GroundRadar) && requested.Radar <= 0 && !requested.GroundRadar
            && !NativeLcdImages.RadarActive
            )
            ClearRadarTracks();
        if (requested.Radar != _rates.Radar) _nextRadarSample = 0;
        if (requested.Discovery != _rates.Discovery) _nextRadarFrame = 0;
        if (requested.Landing != _rates.Landing || requested.LandingConnectorId != _rates.LandingConnectorId)
        {
            _nextLandingFrame = 0;
            _landingMotion = null;
        }
        _rates = requested;
    }

    private static void PublishLanding()
    {
        bool lcdRadar = false, lcdDue = false, lcdStandard = false, lcdManual = false;
        int lcdMeters = 0, lcdDock = 0;
        if (_rates.Landing <= 0 && _rates.Radar <= 0 && !_rates.GroundRadar && !NativeLcdImages.HasRadarScreens) return;
        var seat = ReadOccupiedSeat();
        if (_holdingDisplay && (seat == null || !ReferenceEquals(seat, _motionSeat)))
            SetMotionOptions(Inactive);
        lcdDue = NativeLcdImages.CheckRadar(_landingSource.HasValue ? seat : null,_rates.RadarContext,_rates.LcdRadars,
            _lastTopo is { Altitude:null, Flight:null, Range:>0 });
        lcdMeters = NativeLcdImages.TopoMeters;
        lcdDock = NativeLcdImages.DockMeters;
        lcdManual = NativeLcdImages.ManualTopo;
        lcdStandard = NativeLcdImages.StandardRadar;
        lcdRadar = lcdStandard || lcdMeters > 0;
        if (_landingSource is not { } source || seat == null || !ReferenceEquals(source.Grid, seat.Grid))
        {
            _motionSeat = null;
            return;
        }
        PrepareMotionSeat(seat);
        long now = Environment.TickCount64;
        bool canPublishMotion = Volatile.Read(ref _landingPublishing) == 0;
        bool landingDue = canPublishMotion && _rates.Landing > 0 && now >= Math.Round(_nextLandingFrame);
        bool radarDue = canPublishMotion && _rates.Radar > 0 && now >= Math.Round(_nextRadarSample);
        bool groundDue = (_rates.GroundRadar || lcdMeters > 0) && now >= Math.Round(_nextGroundRadar);
        if (!_rates.GroundRadar && lcdMeters == 0 && _lastTopo != null) ResetGroundRadar();
        bool discoveryDue = (_rates.Radar > 0 || _rates.GroundRadar || lcdRadar) &&
            (now >= Math.Round(_nextRadarFrame) || _radarMotion == null);
        if (!landingDue && !radarDue && !discoveryDue && !groundDue && !lcdDue) return;
        if (landingDue)
        {
            _nextLandingFrame = NextMotion(now, _nextLandingFrame, _rates.Landing);
            _landingMotion = LandingTelemetry.Capture(source.Storage, seat, _rates.LandingConnectorId);
            _landingMeasuredAt = Environment.TickCount64;
        }
        if (discoveryDue)
        {
            _nextRadarFrame = NextMotion(now, _nextRadarFrame, _rates.Discovery);
            if (_radarMotion == null || now >= _nextRadarDetails)
                ReadRadar(source.Grid, seat, ContactTelemetry.LockedTarget(source.Grid), out _, captureTracks: true,
                    simulationGrid: source.Storage);
            else DiscoverNewContacts(seat);
        }
        if (radarDue) _nextRadarSample = NextMotion(now, _nextRadarSample, _rates.Radar);
        var landing = _rates.Landing > 0 ? _landingMotion : null;
        var sample = radarDue || lcdDue && lcdStandard ? SampleRadarMotion(seat,source.Storage) : null;
        if (groundDue) PublishGroundRadar(seat, source.Id, source.Storage, now, lcdMeters, lcdDock, lcdManual);
        if (lcdDue)
        {
            // One connector scan serves all panels. Reuse a recent desktop
            // measurement when possible. LCD-only draws never publish motion files.
            LandingReport? forDisplay = null;
            if (NativeLcdImages.LandingView is { } assist)
            {
                bool shared = _landingMotion != null && now - _landingMeasuredAt < 42 &&
                    string.Equals(_rates.LandingConnectorId ?? "",assist.ConnectorId ?? "",StringComparison.Ordinal);
                forDisplay = shared ? _landingMotion : LandingTelemetry.Capture(source.Storage,seat,assist.ConnectorId);
            }
            NativeLcdImages.DrawRadars(sample,_lastTopo,forDisplay);
        }
        var radar = radarDue ? sample : null;

        if (!canPublishMotion || (!landingDue && radar == null)) return;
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
                PublishMotionFile(staging,LandingFile);
            }
            catch (IOException) { }
            catch (Exception ex) { Log.Write($"Landing telemetry output: {ex.Message}"); }
            finally { Volatile.Write(ref _landingPublishing, 0); }
        });
    }

    // Background file writers only. Retry short sharing conflicts without
    // truncating the last valid sample or waiting on the simulation thread.
    private static void PublishMotionFile(string staging,string destination)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { File.Move(staging,destination,overwrite:true); return; }
            catch (Exception ex) when (attempt < 5 && (ex is UnauthorizedAccessException ||
                ex is IOException && (ex.HResult & 0xffff) is 5 or 32 or 33))
            {
                if (attempt == 0) Thread.Yield();
                else Thread.Sleep(1 << (attempt - 1));
            }
        }
    }

    private static GroundFlight? ReadGroundFlight(CubeGridComponent grid, BlockOctreeComponent? storage,
        Quaternion orientation, double? altitude)
    {
        // The local simulation can own the physics components instead of the rendered grid.
        var data = grid.Data;
        if (!data.TryGet<GravityEffectData>(out var effect) &&
            (storage == null || !storage.Entity.Data.TryGet<GravityEffectData>(out effect))) return null;
        var down = Vector3D.Transform(new Vector3D(effect.GravitySum), Quaternion.Inverse(orientation));
        return GroundFlight.FromGravity(down.X, down.Y, down.Z, ReadShipSpeed(grid,storage), altitude);
    }

    private static double? ReadShipSpeed(CubeGridComponent grid, BlockOctreeComponent? storage)
    {
        if (!grid.Data.TryGet<RigidBodyData>(out var body) &&
            (storage == null || !storage.Entity.Data.TryGet<RigidBodyData>(out body))) return null;
        double speed = new Vector3D(body.LinearVelocity).Length();
        return double.IsFinite(speed) ? speed : null;
    }

    private static void PublishGroundRadar(CubeBlockComponent seat, string gridId, BlockOctreeComponent? storage,
        long now, int lcdMeters, int lcdDock, bool lcdManual)
    {
        bool desktop = _rates.GroundRadar && Volatile.Read(ref _groundRadarPublishing) == 0;
        if (lcdMeters == 0 && !desktop || !TopoFeed.Ready(now)) return;
        int desktopHz = _rates.GroundRadar ? Math.Clamp(_rates.GroundRadarHz, 5, MaxStreamHz) : 0;
        int hz = Math.Max(lcdMeters > 0 ? 24 : 0, desktopHz);
        _nextGroundRadar = NextMotion(now, _nextGroundRadar, hz);
        // Spread the old ten scan slices per second over faster pose updates.
        // At lower rates keep each slice bounded so one tick cannot stall the game.
        double scanFraction = Math.Min(1, 10d / hz);
        try
        {
            TopoFeed.Begin(ResetGroundRadar);
            if (!TryRadarPose(seat.Entity,out var transform)) return;
            var sample = GroundRadar.Capture(transform.Position, transform.Orientation,
                Vector3D.Transform(Vector3D.Forward, transform.Orientation), Vector3D.Transform(Vector3D.Right, transform.Orientation),
                Math.Max(lcdMeters,_rates.GroundRadar ? _rates.GroundRadarMeters == 100 ? 100 : Math.Clamp(_rates.GroundRadarMeters ?? _rates.GroundRadarKm * 1000, 500, 10000) : 0),
                TopoContacts().Concat(_groundSignals), GridHelper.GetGridId(seat.Grid.Data), scanFraction);
            sample = sample with
            {
                ShipModel = GroundRadar.CaptureShip(seat, storage, now),
                InSafeZone = GroundRadarTelemetry.IsFullyInSafeZone(seat.Grid),
                Flight = ReadGroundFlight(seat.Grid, storage, transform.Orientation,
                    sample.Altitude ?? _radarMotion?.Report.AltitudeAgl)
            };
            int range = Math.Max(lcdDock, _rates.GroundRadar && _rates.GroundRadarDockingMeters > 0
                ? Math.Clamp(_rates.GroundRadarDockingMeters, 20, 5000) : 0);
            var selection = (_rates.LandingConnectorId, _rates.LandingNamedOnly);
            if (_lastDockingRange != range || _dockingSelection != selection)
            {
                _lastDockingRange = range;
                _dockingSelection = selection;
                _lastDockingInRange = 0;
                _nextDockingTargetScan = 0;
                _dockingPair = null;
            }
            if (range > 0)
            {
                // Enter at the selected range and allow a small margin on exit to absorb distance jitter.
                bool recentlyInRange = _lastDockingInRange != 0 && now - _lastDockingInRange < 1500;
                double exitRange = range + Math.Clamp(range * .05, 1, 5);
                if (now >= _nextDockingTargetScan)
                {
                    _nextDockingTargetScan = now + 330;
                    var ports = LandingTelemetry.Capture(storage, seat, _rates.LandingConnectorId, exitRange, trackDocking: true);
                    var link = ports?.Pair(_rates.LandingConnectorId, _rates.LandingNamedOnly)?.Link;
                    // The live link still validates both entities and their separation below.
                    if (link != null || ports?.Complete == true || !recentlyInRange) _dockingPair = link;
                }
                var pair = _dockingPair?.Read();
                bool automatic = pair?.InRange(recentlyInRange ? exitRange : range) == true;
                if (automatic)
                    _lastDockingInRange = now;
                bool manual = lcdManual || _rates.GroundRadar && _rates.GroundRadarManualDocking;
                if (automatic || manual)
                {
                    sample = sample with { Docking = GroundRadar.CaptureDocking(seat, range, automatic ? pair : null, automatic, scanFraction, sample, manual) };
                }
            }
            _lastTopo = sample;
            TopoFeed.Succeeded(now);
            // LCD-only demand does not write desktop frames or raise a low desktop file rate.
            if (!desktop || desktopHz < hz && now < Math.Round(_nextDesktopGround)) return;
            _nextDesktopGround = NextMotion(now,_nextDesktopGround,desktopHz);
            // Retain the full cockpit scan in _lastTopo, but don't serialize
            // an LCD-only docking mesh to every ordinary desktop Topo view.
            if (sample.Docking is { } mesh && (_rates.GroundRadarDockingMeters<=0 ||
                !mesh.Automatic && !_rates.GroundRadarManualDocking))
                sample=sample with { Docking=null };
            var captured = DateTimeOffset.UtcNow;
            Volatile.Write(ref _groundRadarPublishing, 1);
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(GroundRadarFile)!);
                var frame = JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        ProcessId = Environment.ProcessId, CapturedUtc = captured, GridId = gridId, GroundRadar = sample
                });
                Ocs.Telemetry.TopoFrameFiles.Publish(GroundRadarFile,frame);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    LogGroundRadarError(error);
                }
                finally { Volatile.Write(ref _groundRadarPublishing, 0); }
            });
        }
        catch (Exception error) when (TelemetryFeed.Recoverable(error))
        {
            _lastTopo = null;
            TopoFeed.Failed(now,error);
        }
    }

    private static void LogGroundRadarError(Exception error)
    {
        long now = Environment.TickCount64;
        if (now < _nextGroundRadarWarning) return;
        _nextGroundRadarWarning = now + 10000;
        Log.Write($"Ground Radar: {error.Message}");
    }

    private static double NextMotion(long now, double previous, int rate)
    {
        double interval = 1000d / Math.Clamp(rate, 5, MaxStreamHz);
        return (previous <= 0 || now - previous >= interval ? now : previous) + interval;
    }

    // A busy desktop can miss several 400 ms refreshes. Only an already active
    // display may bridge that delay. Read new measurements from the same seat,
    // never extend the timestamp of an old measurement or a control request.
    private static MotionOptions ResolveMotion(MotionRead read, long now, bool sameSeat)
    {
        if (read.Options is { } options)
        {
            if (options.ProcessId != Environment.ProcessId || read.WrittenAt > now)
            {
                _holdingDisplay = false;
                return Inactive;
            }
            if (now - read.WrittenAt < RequestTimeoutMs)
            {
                _lastOptionsWrite = read.WrittenAt;
                _lastOptionsModified = read.Modified;
                _holdingDisplay = false;
                return options;
            }
            // A newer, already expired request may have hidden a page.
            if (read.Modified != _lastOptionsModified) return Inactive;
        }
        if (!sameSeat || _rates == Inactive || now - _lastOptionsWrite >= DisplayTimeoutMs ||
            (_rates.Landing <= 0 && !_rates.GroundRadar && _rates.Radar <= 0))
            return Inactive;

        if (_holdingDisplay) return _rates;
        _holdingDisplay = true;
        return _rates with
        {
            GridManagement = false, RemotePanelVisible = false, RemoteGridId = null, RemoteSeatId = null,
            FpsRadarMeters = 0, FpsRadarHz = 0,
            Pages = _rates.Pages?.Where(p => p is "Landing Assist" or "Ground Radar" or "Radar").ToArray() ?? []
        };
    }

    private static MotionRead ReadMotionOptions()
    {
        string path = Path.Combine(Path.GetDirectoryName(LandingFile)!, "motion-options.json");
        try
        {
            using var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            var modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
            var age = DateTime.UtcNow - modified;
            long written = Environment.TickCount64 - (long)age.TotalMilliseconds;
            if (age < TimeSpan.Zero || age.TotalMilliseconds >= DisplayTimeoutMs) return new(Inactive,0);
            return new(JsonSerializer.Deserialize<MotionOptions>(stream) ?? Inactive, written, modified);
        }
        catch (FileNotFoundException) { return new(Inactive,0); }
        catch (DirectoryNotFoundException) { return new(Inactive,0); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { return default; }
    }

    private static void ResetGroundRadar()
    {
        GroundRadar.Reset();
        _nextDesktopGround = 0;
        _lastTopo = null;
        _groundSignals = [];
        _nextGroundRadar = 0;
        _lastDockingInRange = 0;
        _nextDockingTargetScan = 0;
        _dockingPair = null;
    }

    private static void PrepareMotionSeat(CubeBlockComponent seat)
    {
        if (ReferenceEquals(_motionSeat, seat)) return;
        _motionSeat = seat;
        ResetGroundRadar();
        _landingMotion = null;
        _landingMeasuredAt = 0;
        _nextLandingFrame = 0;
        ClearRadarTracks();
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
#if SE2_PLAYTEST
        // Never reuse a missing world identifier across unrelated servers.
        worldId=Sessions.WorldKey(worldId);
#endif
        long phaseStarted = Stopwatch.GetTimestamp();
        try { GridMotionControl.Maintain(worldId,occupiedSeat==null ? -1 : GridHelper.GetGridId(occupiedSeat.Grid.Data)); }
        catch (Exception error) { Log.Write($"Grid motion preferences unavailable: {error.Message}"); }
        LocalAudio.Session(worldId, _radarProfile);
        ProjectRecipes.ReadOnce(worldId,Telemetry);
        try { CargoManager.Tick(worldId); }
        catch (Exception error) { Log.Write($"Cargo sorting: {error.Message}"); }
        try { CockpitStreams.RefreshProductionDisplays(worldId); }
        catch (Exception error) { Log.Write($"Grid production displays: {error.Message}"); }
        timing.Cargo = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        var player = ReadPlayer(occupiedSeat, null, save);
        var pages = _rates.Pages?.ToHashSet(StringComparer.Ordinal);
        string? requestedSeat = occupiedSeat == null ? null : SeatKey(occupiedSeat, GridKey(occupiedSeat.Grid, worldId));
        if (pages != null)
        {
            try { pages.UnionWith(CockpitStreams.RequestedPages(requestedSeat, player, _radarProfile)); }
            catch (Exception error) { LogCockpitError(error); }
        }
        timing.Player = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        var gridFrame = grid == null ? Tracker.Empty("Enter a cockpit") :
            ReadGrid(grid, cockpit!, worldId, ReferenceEquals(cockpit, occupiedSeat), pages);
#if SE2_PLAYTEST
        bool guestInventory = Sessions.Server == null && (pages?.Contains("Cargo")==true || pages?.Contains("Mining")==true);
        if (GuestCargo.Poll(guestInventory ? occupiedSeat : null) is { } shared)
            gridFrame = gridFrame with { Cargo=shared };
#endif
        timing.Grid = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        phaseStarted = Stopwatch.GetTimestamp();
        Frame frame = gridFrame with
        {
            SeatOccupied = occupiedSeat != null,
#if SE2_PLAYTEST
            PlaytestDockingHost = occupiedSeat != null && PlaytestDocking.IsHost(),
            GuestFlight = Sessions.Server==null,
            FlightMembers = occupiedSeat!=null && pages?.Contains("Autopilot")==true
                ? PlaytestRendezvous.List(occupiedSeat) : [],
#endif
            WorldId = worldId == Guid.Empty ? null : worldId.ToString("N"),
            Player = player,
            ToolbarSession = PlayerToolbars.Token,
            Gps = GpsTelemetry.Capture(worldId, Telemetry, TryRadarPose(cockpit?.Entity,out var cockpitPose) ? cockpitPose : null)
        };
        if (occupiedSeat != null && (_rates.GroundRadar || pages?.Contains("LCD Radar") == true))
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
            try { frame = frame with { CockpitStreams = CockpitStreams.Update(frame, occupiedSeat, _landingSource?.Storage, Telemetry, _radarProfile) }; }
            catch (Exception error) { LogCockpitError(error); }
        }
        // Linked native notes keep updating even if the player is on foot or on another grid.
        try { frame = frame with { NoteBoards = CockpitStreams.RefreshNotes(frame, _radarProfile) }; }
        catch (Exception error) { LogCockpitError(error); }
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

    internal static CubeBlockComponent? ReadOccupiedSeat()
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
            character?.TryGet<CharacterLifeComponent>()?.IsAlive, objectives,
            position is { } pointPosition ? new WorldPosition(pointPosition.X, pointPosition.Y, pointPosition.Z) : null)
            { AltitudeAgl = location.Altitude, Vitals=_rates.Pages?.Contains("Player vitals")==true ? SuitReadings(character,seat) : null };
    }

    private static string? GridKey(CubeGridComponent? grid, Guid worldId) =>
        grid != null && worldId != Guid.Empty && GridHelper.GetGridId(grid.Data) is >= 0 and var id
            ? $"{worldId:N}/{id}" : null;

    private static string? SeatKey(CubeBlockComponent seat, string? gridId)
    {
        var cell = seat.AABB.Min;
        return gridId == null ? null : $"{gridId}/{cell.X},{cell.Y},{cell.Z}";
    }

    private static (string? Grid, long Time, Vector3D Velocity) lastLcdMotion;
    private static (double? Speed, double? Acceleration) LcdMotion(CubeGridComponent grid, BlockOctreeComponent? storage,
        string? key, bool requested)
    {
        if (!requested || (!grid.Data.TryGet<RigidBodyData>(out var body) &&
            (storage == null || !storage.Entity.Data.TryGet<RigidBodyData>(out body))))
        {
            lastLcdMotion = default;
            return default;
        }
        var velocity = new Vector3D(body.LinearVelocity);
        double speed = velocity.Length();
        if (!double.IsFinite(speed)) { lastLcdMotion = default; return default; }
        var prior = lastLcdMotion;
        long now = Environment.TickCount64;
        lastLcdMotion = (key, now, velocity);
        double dt = (now - prior.Time) / 1000d;
        return (speed, key != null && key == prior.Grid && dt is >= .01 and <= 2
            ? (velocity - prior.Velocity).Length() / dt : null);
    }

    private static Frame ReadGrid(CubeGridComponent grid, CubeBlockComponent cockpit, Guid worldId, bool seatOccupied,
        HashSet<string>? pages)
    {
        bool Wants(string page) => pages == null || pages.Contains(page);
        bool damage = Wants("Damage"), boost = Wants("Boost"), systemsPage = Wants("Systems");
        bool bridge=seatOccupied && pages?.Contains("Bridge controls")==true;
        bool bridgeResources=seatOccupied && pages?.Contains("Bridge resources")==true;
        bool bridgeHull=seatOccupied && pages?.Contains("3D ship")==true;
        bool combat = Wants("Combat"), mining = Wants("Mining"), inventory = Wants("Cargo") || mining;
        bool ground = Wants("Ground Radar"), radarPage = Wants("Radar");
        bool lcdRadar = pages?.Contains("LCD Radar") == true;
        bool radio = Wants("Radio") || radarPage || ground || lcdRadar;
        bool management = _rates.GridManagement || pages == null;
        bool lcdPower = pages?.Contains("LCD Power") == true;
        bool readPower = management || lcdPower;
        bool storageNeeded = inventory || systemsPage || combat || management || radio || Wants("Connected Grids") ||
            Wants("Landing Assist") || _rates.Landing > 0 || (pages?.Count ?? 0) > 0;
        if (damage && !_damageSampling) Tracker.Clear();
        _damageSampling = damage;

        var samples = new List<BlockSample>();
        List<(int Index,CubeBlockComponent Block)>? glass = null;
        List<BridgeFault>? faults=bridgeHull ? [] : null;
        bool scanIncomplete = false;
        var started = Stopwatch.GetTimestamp();
        var span = (damage || boost) && grid.Entity.TryGet<BlockOctreeComponent>() is { } blocks
            ? blocks.GetAllCubeBlocks() : default;
        for (int i = 0; i < span.Length; i++)
        {
            if ((i & 63) == 0 && (i >= 10000 || Stopwatch.GetElapsedTime(started).TotalMilliseconds > 5))
            {
                // Only the hull inventory ran out of time. Returning an empty
                // grid here also drops the live seat and motion source for a
                // second. Never feed a partial list to the damage tracker.
                scanIncomplete = true;
                if (Environment.TickCount64 >= _nextHullScanNotice)
                {
                    _nextHullScanNotice = Environment.TickCount64 + 30000;
                    Log.Write($"Hull scan deferred after {i} of {span.Length} blocks. Continuing ship telemetry.");
                }
                break;
            }
            if (span[i] is not { } block)
                continue;

            var box = block.AABB;
            string? name = block.HealthIntegrity < .995f ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : null;
            if (name!=null && faults is { Count:<128 })
                faults.Add(new(samples.Count,name,Math.Clamp(block.HealthIntegrity*100,0,100)));
            if (damage && IsAngledPane(block)) (glass ??= []).Add((samples.Count,block));
            samples.Add(new BlockSample(new CellBox(box.Min.X, box.Min.Y, box.Min.Z,
                box.Max.X, box.Max.Y, box.Max.Z), block.HealthIntegrity, name));
        }

        // Read cached local collider triangles outside the time-limited inventory pass.
        if (!scanIncomplete && glass != null)
        {
            var gridPose = grid.Data.GetWorldTransform();
            var inverse = Quaternion.Inverse(gridPose.Orientation);
            Vector3D Local(Vector3D world) => Vector3D.Transform(world-gridPose.Position,inverse);
            int remaining = 73728;
            foreach (var (index,block) in glass)
            {
                if (remaining < 9) break;
                var bounds = CubeGridCoords.GridToLocal(block.AABB);
                var min = (Vector3D)bounds.Min;
                var max = (Vector3D)bounds.Max;
                var size = max-min;
                if (size.X<=0 || size.Y<=0 || size.Z<=0) continue;
                var faces = PaneFaces(block,min,max,Local);
                if (faces.Length==0 || faces.Length*9>remaining) continue;
                static int Axis(double v,double length) => (int)Math.Round(Math.Clamp(v/length,0,1)*1000);
                var coords = new int[faces.Length*9];
                int at=0;
                foreach (var face in faces)
                foreach (var vertex in face)
                {
                    var p=vertex-min;
                    coords[at++]=Axis(p.X,size.X);
                    coords[at++]=Axis(p.Y,size.Y);
                    coords[at++]=Axis(p.Z,size.Z);
                }
                samples[index]=samples[index] with { Pane=coords };
                remaining-=coords.Length;
            }
        }

        float[]? thrust = null;
        if (damage && grid.Data.TryGet<MaxThrustData>(out var data))
        {
            var positive = data.Regular.Positive;
            var negative = data.Regular.Negative;
            thrust = [positive.X, Math.Abs(negative.X), positive.Y, Math.Abs(negative.Y), positive.Z, Math.Abs(negative.Z)];
        }

        var serverBlocks = storageNeeded ? FindServerBlocks(grid) : null;
        var serverGrid = serverBlocks?.Entity.TryGet<CubeGridComponent>();
        var assembly = (readPower || pages?.Contains("LCD Cargo") == true) && serverGrid != null
            ? MechanicalGridScope.Collect(serverGrid) : [];
        var lcdBlocks = seatOccupied ? LcdBlockReadings.Create(pages) : null;
        var cargo = ReadCargo(serverBlocks, assembly, inventory, systemsPage || readPower, readPower, lcdBlocks, worldId,
            out var systems, out var energy, out var power,bridge,out var switches,out var oxygenLevel);
        RadarReport? radar = null;
        TargetReport? target = null;
        if ((radarPage || combat || ground) && seatOccupied)
        {
            PrepareMotionSeat(cockpit);
            if (_radarMotion is not { } radarScan || (_rates.Radar <= 0 && !_rates.GroundRadar))
            {
                _nextRadarFrame = NextMotion(Environment.TickCount64, 0, _rates.Discovery);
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
        // Reuse the seat pose and gravity calculation. Bridge needs no Topo map or radar sweep.
        GroundFlight? bridgeFlight=null;
        if (bridge && TryRadarPose(cockpit.Entity,out var pose))
        {
            double? altitude=radar?.AltitudeAgl ?? ReadAltitude(grid.Data,pose.Position,serverBlocks?.Entity.Data).Altitude;
            bridgeFlight=ReadGroundFlight(grid,serverBlocks,pose.Orientation,altitude);
        }
        var details = systemsPage || combat || mining ? DetailTelemetry.Capture(grid, serverBlocks, energy.Battery, energy.BatteryMax,
            energy.Hydrogen, energy.HydrogenMax, radar?.AltitudeAgl ?? bridgeFlight?.Altitude, systemsPage, combat, mining, lcdBlocks) : null;
        int id = GridHelper.GetGridId(grid.Data);
        string? gridId = GridKey(grid, worldId);
        if (seatOccupied && gridId != null)
            _landingSource = (grid, serverBlocks, gridId);
        string? seatId = SeatKey(cockpit, gridId);
        var motion = LcdMotion(grid, serverBlocks, gridId, seatOccupied && pages?.Contains("LCD Motion") == true);
        var systemRows = systemsPage ? systems.Concat(ContactTelemetry.FlightStatus(grid, serverBlocks, cockpit)).ToArray() : [];
        string ship = grid.DisplayName.ToString();
        var baseline = damage && !scanIncomplete ? Tracker.Update(ship, samples, thrust, cargo, radar, systemRows)
            : Tracker.Empty("") with
                { Ship = ship, Cargo = cargo, Radar = radar, Systems = systemRows, Thrust = thrust,
                    HullScanIncomplete = scanIncomplete,
                    HullCells = boost && !scanIncomplete ? Tracker.Hull(samples, false) : null };
        var boostReport = boost ? BoostDisplayTelemetry.Read(Telemetry, id) : null;
        return baseline with
        {
            SpeedLimitEnabled = grid.Entity.TryGet<GridSpeedLimitComponent>()?.SpeedLimitEnabled,
            BridgeFlight=bridgeFlight,BridgeControls=switches,BridgeFaults=scanIncomplete ? null : faults?.ToArray(),
            BridgeOxygen=bridgeResources ? oxygenLevel : null,
            // A speed dial alone must not enable contact discovery or radar tracking.
            FlightSpeed = seatOccupied && pages?.Contains("Flight data")==true
                ? radar?.SpeedMetersPerSecond ?? bridgeFlight?.Speed ?? ReadShipSpeed(grid,serverBlocks) : null,
            Details = details, GridId = gridId, SeatId = seatId, Target = target,
            TargetTelemetryAvailable = combat && ContactTelemetry.TargetAvailable(grid),
            Connected = Wants("Connected Grids") ? ConnectedTelemetry.Capture(serverGrid) : null,
            Power = power, LcdBlocks = lcdBlocks, LcdSpeed = motion.Speed, LcdAcceleration = motion.Acceleration,
            ControlPanel = management && seatOccupied && _rates.RemoteGridId == null
                ? ControlPanelTelemetry.Capture(assembly, gridId, seatId, Telemetry) : null,
            CargoManager = management && seatOccupied ? ReadCargoManager(assembly, gridId) : null,
            GridManagementUnavailable = seatOccupied && Sessions.Server == null
                ? "Grid Management requires access to the server simulation. Use the in-game terminal in this session."
                : null,
            Radio = radio ? RadioTelemetry.Capture(serverGrid, cockpit) : null,
            Boost = scanIncomplete ? boostReport : Tracker.WithBoostSilhouette(samples, boostReport),
            Seat = cockpit.Definition.LocalizableBlockTypeDisplayName.EvaluateText()
        };
    }

    private static CargoManagerReport? ReadCargoManager(CubeGridComponent[] assembly, string? gridId)
    {
        try { return CargoManager.Capture(assembly, gridId, Telemetry); }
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

    internal static PowerStorage? ReadManagerStorage(BlockOctreeComponent blocks, CubeGridComponent grid, Guid world)
    {
        ReadCargo(blocks,MechanicalGridScope.Collect(grid),false,true,true,null,world,
            out _,out _,out var power,false,out _,out _);
        return power;
    }

    private static CargoReport ReadCargo(BlockOctreeComponent? storage, CubeGridComponent[] assembly, bool inventoryRequested,
        bool systemsRequested, bool powerRequested, LcdBlockReadings? lcdBlocks, Guid worldId, out SystemStatus[] systems,
        out (double Battery, double BatteryMax, double Hydrogen, double HydrogenMax) energy, out PowerStorage? power,
        bool bridge,out BridgeSwitches? switches,out double? oxygenLevel)
    {
        oxygenLevel=null;
        switches=null;
        int gearCount=0,locked=0,auto=0,engines=0,enginesOn=0,lamps=0,lampsOn=0;
        systems = [new("Local systems", "Unavailable", null)];
        energy = default;
        power = null;
        if (!inventoryRequested && !systemsRequested) return new("", 0, 0, []);
        if (storage == null)
            return new(Sessions.Server == null ? "Multiplayer cargo requires an occupied seat and an active inventory feed" : "Waiting for the matching ship on the local simulation",
                0, 0, []);

        var started = Stopwatch.GetTimestamp();
        var containers = new List<ContainerReport>();
        var ore = new Dictionary<ItemDefinition, double>();
        double used = 0, capacity = 0;
        double battery = 0, batteryMax = 0, fuel = 0, fuelMax = 0, oxygen = 0, oxygenMax = 0;
        ResourceStorage batteryFlow = new(0, 0, 0, 0, null, null);
        ResourceStorage hydrogenFlow = batteryFlow, oxygenFlow = batteryFlow;
        var batteryNodes = new HashSet<DEntityContext>();
        var resourceBlocks = new Dictionary<DEntityContext, (CubeGridComponent Grid, string Name, bool StoresResource, CubeBlockComponent Block)>();
        int thrusters = 0, workingThrusters = 0, lights = 0, workingLights = 0;
        int doors = 0, openDoors = 0, movingDoors = 0;
        var electrical = Guid.Parse("bcded093-f5c0-4997-af3a-a6fbd853ad66");
        var hydrogen = Guid.Parse("a0e12811-7f81-4735-aef4-b74ef0c2d395");
        int blockIndex = 0;
        var gridStorage = new List<BlockOctreeComponent> { storage };
        foreach (var subgrid in assembly.Skip(1))
            if (subgrid.Entity.TryGet<BlockOctreeComponent>() is { } attached)
                gridStorage.Add(attached);
        foreach (var scan in gridStorage)
        foreach (var block in scan.GetAllCubeBlocks())
        {
            if ((++blockIndex & 31) == 0 && Stopwatch.GetElapsedTime(started).TotalMilliseconds > 7)
                return new("Cargo scan exceeds time budget", 0, 0, []);
            if (block == null)
                continue;
            bool onSeatedGrid = block.Grid.Entity == storage.Entity;
            if (powerRequested)
            {
                string? name = (block as FunctionalBlockComponent)?.DisplayName.EvaluateText();
                resourceBlocks[block.Data] = (block.Grid,
                    string.IsNullOrWhiteSpace(name) ? block.Definition.LocalizableBlockTypeDisplayName.EvaluateText() : name,
                    false, block);
            }

            lcdBlocks?.Equipment(block, onSeatedGrid);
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
                if (bridge && onSeatedGrid && component is MagneticBlockComponent leg)
                {
                    gearCount++;
                    if (leg.IsLocked) locked++;
                    if (leg.AutoLock) auto++;
                }
                if (lcdBlocks != null)
                {
                    if (component is ConnectorComponent connector)
                        lcdBlocks.Status("Connectors", block, onSeatedGrid, connector.IsConnected ? "Locked" : "Unlocked");
                    if (component is MagneticBlockComponent gear)
                        lcdBlocks.Status("Landing gear", block, onSeatedGrid, gear.IsLocked ? "Locked" :
                            gear.ReadyToLockEntity != null ? "Ready to lock" : "Unlocked");
                }
                if (component is DoorComponent door)
                {
                    doors++;
                    lcdBlocks?.Status("Open doors", block, onSeatedGrid, door.DoorState.ToString());
                    switch (door.DoorState.ToString())
                    {
                        case "Open": openDoors++; break;
                        case "Opening":
                        case "Closing": movingDoors++; break;
                    }
                }
                if (systemsRequested && component is ResourceContainerComponent store)
                {
                    if (powerRequested)
                    {
                        var entry = resourceBlocks[block.Data];
                        resourceBlocks[block.Data] = (entry.Grid, entry.Name, true, entry.Block);
                    }
                    if (store.ResourceType.Guid == electrical && IsBattery(block))
                    {
                        battery += (double)store.CurrentChargeValue;
                        batteryMax += (double)store.MaxChargeValue;
                        batteryFlow = AccumulateFlow(batteryFlow, store);
                        lcdBlocks?.Store("Battery", block, onSeatedGrid, store);
                        batteryNodes.Add(store.ResourceEntity);
                    }
                    if (store.ResourceType.Guid == hydrogen && IsHydrogenTank(block))
                    {
                        fuel += (double)store.CurrentChargeValue;
                        fuelMax += (double)store.MaxChargeValue;
                        hydrogenFlow = AccumulateFlow(hydrogenFlow, store);
                        lcdBlocks?.Store("Hydrogen", block, onSeatedGrid, store);
                    }
                    if (DefinitionKey(block).Contains("oxygentank") && store.ResourceType.Guid != electrical &&
                        store.ResourceType.Guid != hydrogen)
                    {
                        oxygen += (double)store.CurrentChargeValue;
                        oxygenMax += (double)store.MaxChargeValue;
                        oxygenFlow = AccumulateFlow(oxygenFlow, store);
                        lcdBlocks?.Store("Oxygen", block, onSeatedGrid, store);
                    }
                }
                if (!onSeatedGrid || component is not InventoryComponent inventory) continue;
                if (lcdBlocks?.EstimateItems == true) lcdBlocks.ItemCapacity(block, inventory);
                if (lcdBlocks?.AllInventories == true)
                    lcdBlocks.Inventory(block, (double)inventory.Mass.Current, (double)inventory.Mass.Max);
                if (!inventoryRequested) continue;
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
                if (inTotals) lcdBlocks?.Cargo(block, kind, current, max, inventory, inventoryIndex,worldId);
                var cell = block.AABB.Min;
                containers.Add(new(block.Definition.LocalizableBlockTypeDisplayName.EvaluateText(),
                    $"{cell.X}, {cell.Y}, {cell.Z} / {++inventoryIndex}", current, max, items.ToArray(), kind, inTotals));
            }
            if (bridge && onSeatedGrid && (thruster || light) &&
                block.Entity.TryGet<PowerableBlockComponent>() is { } switchable)
            {
                if(thruster) { engines++; if(switchable.Enabled) enginesOn++; }
                if(light) { lamps++; if(switchable.Enabled) lampsOn++; }
            }
            if (thruster)
            {
                thrusters++;
                if (working) workingThrusters++;
                lcdBlocks?.Status("Thrusters", block, onSeatedGrid, working ? "Working" : "Offline");
            }
            if (light)
            {
                lights++;
                if (working) workingLights++;
                lcdBlocks?.Status("Lights", block, onSeatedGrid, working ? "Working" : "Offline");
            }
        }

        if (lcdBlocks != null && storage.Entity.TryGet<CubeGridComponent>() is { } mainGrid)
        {
            lcdBlocks.Finish(mainGrid,started);
            lcdBlocks.Complete = true;
        }
        energy = (battery, batteryMax, fuel, fuelMax);
        if (powerRequested)
        {
            var electricalBlocks = new HashSet<DEntityContext>();
            var flows = lcdBlocks?.Consumers ?? new Dictionary<DEntityContext,(double Input,double Output,double MaxIn,double MaxOut,bool Battery)>();
            var electricalPower = ConnectedTelemetry.ReadAssemblyElectricalPower(assembly, batteryNodes, batteryFlow.FlowUnit, electricalBlocks, resourceBlocks.ContainsKey, flows);
            var sources = new List<Ocs.Production.PowerSource>();
            foreach (var (owner, entry) in resourceBlocks)
            {
                var flow = electricalPower == null ? default : flows.GetValueOrDefault(owner);
                string? category = entry.Block.Definition.BlockKind?.Guid switch
                {
                    var g when g == BatteryKind => "Batteries",
                    var g when g == SolarKind => "Solar Panels",
                    var g when g == ReactorKind => "Reactors",
                    var g when g == TurbineKind => "Wind Turbines",
                    _ when flow.Battery => "Batteries",
                    _ when flow.MaxOut > 0 || flow.Output > 0 => DefinitionKey(entry.Block).Contains("engine") ? "Engines" : "Other Sources",
                    _ => null
                };
                if (category == null) continue;
                var tank = category == "Batteries" ? entry.Block.Entity.TryGet<ResourceContainerComponent>() : null;
                sources.Add(new(ControlPanelTelemetry.GetItemId(entry.Block.Entity),category,entry.Name,GridHelper.GetGridId(entry.Grid.Data),
                    flow.Output,flow.Input,flow.MaxOut,tank == null ? 0 : (double)tank.CurrentChargeValue,
                    tank == null ? 0 : (double)tank.MaxChargeValue));
            }
            if (lcdBlocks?.Consumers is { } consumers && electricalPower != null)
            {
                lcdBlocks.PowerRows(electricalPower.Unit,batteryFlow,battery);
                lcdBlocks.SetPowerLeaders(consumers.Where(p => p.Value.Input > 0 && resourceBlocks.ContainsKey(p.Key) && lcdBlocks.CanShowLoad(p.Key))
                    .OrderByDescending(p => p.Value.Input).ThenBy(p => resourceBlocks[p.Key].Name).Take(5)
                    .Select(p => (resourceBlocks[p.Key].Name, p.Value.Input)), electricalPower.Unit);
            }
            var byGrid = resourceBlocks.Where(pair => pair.Value.StoresResource || electricalBlocks.Contains(pair.Key))
                .Select(pair => pair.Value).ToLookup(block => block.Grid, block => block.Name);
            power = new(Environment.TickCount64,
            batteryFlow with { Stored = battery, Capacity = batteryMax },
            hydrogenFlow with { Stored = fuel, Capacity = fuelMax },
            oxygenFlow with { Stored = oxygen, Capacity = oxygenMax },
            electricalPower, assembly.Select(grid => new GridPowerScope(GridHelper.GetGridId(grid.Data),
                grid.DisplayName.EvaluateText(), byGrid[grid].Order(StringComparer.CurrentCultureIgnoreCase).ToArray())).ToArray(), sources.ToArray());
        }
        static string State(int count,int on,string yes="On",string no="Off") =>
            count==0 ? "None fitted" : on==0 ? no : on==count ? yes : "Mixed";
        if(bridge) switches=new(State(engines,enginesOn),State(lamps,lampsOn),
            State(gearCount,locked,"Locked","Unlocked"),State(gearCount,auto));
        if(oxygenMax>0 && double.IsFinite(oxygen/oxygenMax)) oxygenLevel=oxygen*100/oxygenMax;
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

    private static readonly Guid BatteryKind = new("5743835c-a47e-4bfd-ac3c-c0f77a885586");
    private static readonly Guid SolarKind = new("39139558-e634-4e8d-84b9-796eff712221");
    private static readonly Guid ReactorKind = new("47df8385-d76d-4136-84eb-ec9108c5a09c");
    private static readonly Guid TurbineKind = new("16284fd0-7737-431f-8bc5-e6b6034ad928");
    private static bool IsBattery(CubeBlockComponent block) =>
        block.Definition.BlockKind?.Guid == BatteryKind || DefinitionKey(block).Contains("battery");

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

    private static readonly HashSet<Entity> KnownGrids = [];
    private static readonly HashSet<Vector3D> KnownOres = [];

    private static void ClearRadarTracks()
    {
        _radarMotion = null;
        _nextRadarFrame = _nextRadarSample = _nextRadarDetails = 0;
        KnownGrids.Clear();
        KnownOres.Clear();
    }

    // Between detail passes, only classify new returns. No repeated seat searches,
    // line-of-sight queries or altitude calculations for already known contacts.
    private static void DiscoverNewContacts(CubeBlockComponent seat)
    {
        if (Sessions.Client is not { } client || _radarMotion is not { } scan) return;
        long start = Stopwatch.GetTimestamp();
        if (!TryRadarPose(seat.Entity,out var seatPose)) return;
        var origin = seatPose.Position;
        double rangeSquared = scan.Report.Range * scan.Report.Range;
        List<RadarTrack>? additions = null;
        int grids = 0, ores = 0;
        foreach (var track in scan.Tracks)
            if (track.Entity != null) grids++; else ores++;
        foreach (var entity in client.GetEntitiesOfType<CubeGridComponent>())
        {
            if (grids >= 64 || Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .35) break;
            if (KnownGrids.Contains(entity)) continue;
            if (!TryRadarPose(entity,out var contactPose)) continue;
            double distance = (contactPose.Position - origin).LengthSquared();
            if (!double.IsFinite(distance) || distance > rangeSquared) continue;
            var details = ContactTelemetry.Describe(entity, Math.Sqrt(distance), start, 0);
            (additions ??= []).Add(new(new(0, 0, 0, RadarRelation(entity), Name: details.Name,
                LengthMeters: details.LengthMeters, Static: details.Static), entity, default));
            KnownGrids.Add(entity);
            grids++;
        }
        foreach (var entity in client.GetEntitiesOfType<OreDetectorLocalHUDComponent>())
        {
            if (ores >= 64 || Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .6) break;
            if (entity.TryGet<OreDetectorLocalHUDComponent>() is not { } detector) continue;
            foreach (var marker in detector.Markers)
            {
                if (ores >= 64 || Stopwatch.GetElapsedTime(start).TotalMilliseconds >= .6) break;
                if ((marker.Position - origin).LengthSquared() > rangeSquared || !KnownOres.Add(marker.Position)) continue;
                (additions ??= []).Add(new(new(0, 0, 0, "", "Ore", Name: marker.Name), null, marker.Position));
                ores++;
            }
        }
        if (additions != null) _radarMotion = (scan.Report, [..scan.Tracks, ..additions], scan.Target);
    }

    private static string RadarRelation(Entity entity) => RadioTelemetry.RadarRelation(entity);

    private static RadarReport? ReadRadar(CubeGridComponent grid, CubeBlockComponent cockpit, Entity? locked,
        out TargetReport? target, bool captureTracks = false, BlockOctreeComponent? simulationGrid = null)
    {
        const double range = 20_000;
        const double targetScanRange = 5_000;
        target = null;
        var client = Sessions.Client;
        if (client == null)
            return null;

        if (!TryRadarPose(cockpit.Entity,out var transform) || !TryRadarPose(grid.Entity,out var gridPose))
        {
            if (captureTracks) ClearRadarTracks();
            return null;
        }
        var inverse = Quaternion.Inverse(transform.Orientation);
        var shipForward = gridPose.Orientation.GetForward();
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
        if (locked != null && TryRadarPose(locked,out var lockPose))
        {
            double targetDistance = (lockPose.Position - transform.Position).Length();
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
            if (!TryRadarPose(entity,out var entityTransform,gridContact:true)) continue;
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

            string relation = RadarRelation(entity);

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
                oreContacts.Add((distance, new(new(local.X / range, local.Z / range, local.Y / range, "", "Ore",
                    Name: marker.Name), null, marker.Position)));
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
            Up: Axis(transform.Orientation.GetUp()), SpeedMetersPerSecond: ReadShipSpeed(grid,simulationGrid));
        if (captureTracks)
        {
            _radarMotion = (report, tracks, target);
            _nextRadarDetails = Environment.TickCount64 + 200;
            KnownGrids.Clear();
            KnownGrids.UnionWith(ownShip);
            foreach (var contact in contacts)
                if (contact.Track.Entity is { } known) KnownGrids.Add(known);
            KnownOres.Clear();
            KnownOres.UnionWith(seenDeposits);
        }
        return report;
    }

    private static RadarReport? SampleRadarMotion(CubeBlockComponent seat, BlockOctreeComponent? storage)
    {
        if (_radarMotion is not { } scan) return null;
        if (!TryRadarPose(seat.Entity,out var pose))
        {
            ClearRadarTracks();
            return null;
        }
        var inverse = Quaternion.Inverse(pose.Orientation);
        double range = scan.Report.Range;
        var contacts = new List<RadarContact>(scan.Tracks.Length);
        foreach (var track in scan.Tracks)
        {
            if (!track.TryPosition(out var position)) continue;
            var offset = Vector3D.Transform(position - pose.Position, inverse);
            double distance = offset.LengthSquared();
            if (!double.IsFinite(distance) || distance > range * range) continue;
            contacts.Add(track.Contact with { X = offset.X / range, Y = offset.Z / range, Z = offset.Y / range });
        }
        return scan.Report with
        {
            SpeedMetersPerSecond = ReadShipSpeed(seat.Grid,storage),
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

        if (!TryRadarPose(cameraEntity,out var fallback)) return null;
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
