using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Library.Utils;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Colliders;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");
    private static readonly string CommandPath = Path.Combine(Folder, "autopilot-command.json");
    private static readonly string StatusPath = Path.Combine(Folder, "autopilot-status.json");
    private static readonly string OptionsPath = Path.Combine(Folder, "motion-options.json");
    private sealed record AlertSounds(string? Arrival, string? Interrupted, string? Attack, string? Hostile, string? Started, string? Routing, string? Rejoined, string? Docked = null);
    private sealed record Command(Guid Id, string Action, string SeatId, DateTimeOffset IssuedUtc,
        double X, double Y, double Z, bool Walk = false, string? Arrival = null, string? Interrupted = null,
        string? Attack = null, int ProcessId = 0, string? Hostile = null, bool Home = false, string? Started = null, AlertSounds? Sounds = null,
        string? Routing = null, string? Rejoined = null, DockSelection? Dock = null, string? Docked = null, Guid? Member = null, AlertSounds? Fallback = null);
    private sealed record Settings(int ProcessId, int AutopilotSpaceClearance = 500,
        int AutopilotSurfaceClearance = 75, int AutopilotMaxSpeed = 100, int AutopilotEscapeSeconds = 30,
        bool AutopilotFaceTravel = true, double AutopilotPilotDistance = FlightPlan.PilotReach, string[]? DockingReceivers = null,
        string[]? DisabledPorts=null, Dictionary<string,double>? DockAngles=null, string[]? SavedDockPairs=null);
    private Guid handled;
    private string? flightFailure;
    private bool launching;
    private bool startAlertPending;
    private readonly Ocs.Flight.ObstacleCallouts obstacleAlerts = new();
    private bool physicalTurn;
    private Vector3D? destination;
    private Vector3D? waypoint;
    private double turnLimit = double.PositiveInfinity;
    private long nextBypassLog;
    private bool controlledDepartureTurn;
    private long gridBrakeSince;
    private int gridBrakes;
    private double descentCorridor;
    private double bypassProbe;
    private bool escaping;
    private Vector3D escapeDirection;
    private long lastEscapeTick;
    private double outboundSeconds;
    private bool braking, cancelling;
    private long nextRead, nextScan, nextToggle;
    private FlightScanPlan? sensorPlan;
    private long nextStatus;
    private string? pendingReport;
    private long nextReportAttempt, reportDeadline;
    private int speedSamples, trimSamples;
    private double minimumSpeed, maximumSpeed;
    private Vector3D cruiseVelocity;
    private bool driftOrder;
    private string status = "Ready";
    private string? seatId;
    private Settings preferences = new(0);
    private string stopReason = "Autopilot cancelled";
    private long nextProbe, nextGravity, nextSettings;
    private Vector3D? arrivalGravity;
    private sealed record Approach(DEntity Body, Vector3D Target, bool Rock = false);
    private Approach? surface;
    private Vector3D? gridApproach;
    private long gridProgressTime;
    private double bestGridRange;
    private Vector3D? ArrivalTarget => surface?.Target ?? gridApproach;
    private Command? pending;
    private long lastControl;
    private int readinessAttempts;
    private long retryAfter;
    private double? reportedBrake, reportedLeg;
    private bool retrying;
    private FlightTurn turn;
    private CruiseAttitude cruise;
    private Vector3D brakingAxis;
    private bool directionalBraking;
    private DescentStability steadyDescent;
    private long nextSurfacePreview;
    private bool steeringEnabled;
    private long yieldTurnUntil;

    // Capture angular controls only while seated and actively guiding. Manual
    // translation, CANCEL AUTOPILOT and the override binding still release the ship.
    internal bool ControlsRotation => Flying && walkingSeat == null &&
        FlightPlan.Fresh(Environment.TickCount64-lastControl);

    internal FlightTurn Steering(bool manual)
    {
        long now = Environment.TickCount64;
        if (manual)
        {
            cruise = default;
            yieldTurnUntil = now + 1500;
            if (braking) EndRecovery();
        }
        return (Flying || braking && recover) && walkingSeat == null && now >= yieldTurnUntil && FlightPlan.Fresh(now - lastControl)
            ? turn : default;
    }

    internal void Interrupt(bool stop)
    {
        if (!Active && pending!=null)
        {
            pending=null;
            retrying=launching=false;
            Report("Autopilot cancelled before departure",force:true);
            return;
        }
        if (!Active) return;
        bool brakeAndLevel = stop && Flying && dock == null && departure==null && exitPoint==null;
        dock = departure = null;
        FlightGuard.Clear();
        EndRecovery();
        recover = brakeAndLevel;
        destination = waypoint = null;
        escaping = arrivalPending = false;
        braking = stop || walkingSeat != null;
        cancelling = !braking;
        stopReason = "Autopilot cancelled";
        turn = default;
        Report(braking ? "Autopilot cancelled · Braking" : "Cancelling · Enabling dampeners");
    }

    private bool Flying => destination.HasValue || escaping;
    internal bool Active => Flying || braking || cancelling;
    internal bool DeparturePending => pending!=null && launching;

    // Native cockpit callbacks are edge-driven on some builds. A stationary
    // ship must still receive a route check and a flight must keep steering.
    internal bool NeedsUpdate()
    {
        long now = Environment.TickCount64;
        if (Active) return now - lastControl >= 12;
        if (pending!=null) return now >= retryAfter;
        if (now < nextProbe) return false;
        nextProbe = now + 200;
        return DateTime.UtcNow - File.GetLastWriteTimeUtc(CommandPath) < TimeSpan.FromSeconds(3) ||
            DateTime.UtcNow - File.GetLastWriteTimeUtc(DockRequestPath) < TimeSpan.FromSeconds(4);
    }

    internal void Leave(CubeBlockComponent? seat, Action toggle)
    {
        // Release every transient coast/turn command before losing cockpit
        // control. Braking no longer depends on a successful post-ejection toggle.
        FlightGuard.Clear();
        if (Flying && departure==null && exitPoint==null && allowWalk && seat != null && SameShip(seat) && DampenersOn(seat) && pilot != null)
        {
            walkingSeat = seat;
            FlightGuard.Begin();
            nextScan = 0;
            Report("Pilot aboard · Walking", force: true);
            return;
        }
        if (Active && seat != null && SameShip(seat) && DampenersOn(seat))
        {
            // Keep observing speed until the native dampeners finish braking.
            // No unseated thrust or leveling is authorized on this path.
            walkingSeat = seat;
            Hold(seat, Environment.TickCount64, () => { }, "Pilot left seat · Braking", allowRecovery: false);
            return;
        }
        if (Active && seat != null && Live(seat.Entity) && Live(seat.Grid.Entity) && !DampenersOn(seat)) toggle();
        if (Active) Abort("Pilot left the seat · Autopilot stopped");
        pending=null;
        retrying=false;
        ResetFlight();
        seatId = null;
        survey = null;
        speakers = [];
        soundBlocks.Clear();
        simulationGrid = null;
    }

    internal Vector3D? Update(CubeBlockComponent seat, bool manualInput, bool rover, Action toggle)
    {
        cruiseVelocity = default;
        driftOrder=false;
        try { return Control(seat, manualInput, rover, toggle); }
        catch (Exception ex)
        {
            Log.Write($"GPS guidance failed: {ex.Message}");
            pending = null;
            if (!Active) { if (launching) flightFailure = "Route check unavailable"; Report("Route check unavailable", force: true); return null; }
            return Hold(seat, Environment.TickCount64, toggle, "Navigation error · Braking", allowRecovery: false);
        }
        finally
        {
            // Any early exit, including a control takeover, restores normal braking.
            if (cruiseVelocity == default) FlightGuard.EndGlide();
        }
    }

    private Vector3D? Control(CubeBlockComponent seat, bool manualInput, bool rover, Action toggle)
    {
        long now = lastControl = Environment.TickCount64;
        turn = default;
        walkRate = default;
        steeringEnabled = false;
        if (Active) WatchHits(now);
        if (now >= nextRead)
        {
            nextRead = now + (Active ? 40 : 150);
            ReadCommand(seat, rover);
            if (!Active && pending == null) ReadPortRequest(seat);
            if (pending != null || Flying && now >= nextSettings)
            {
                nextSettings = now + 400;
                if (!ReadSettings()) return RejectOrHold(seat, now, toggle, "OCS disconnected");
            }
        }
        if (!Active && pending == null) return null;
        if (pending is { } waiting && retrying)
        {
            if (manualInput || !DampenersOn(seat) || SeatKey(seat)!=waiting.SeatId ||
                DateTimeOffset.UtcNow-waiting.IssuedUtc>TimeSpan.FromSeconds(3))
                return RejectOrHold(seat,now,toggle,"Departure cancelled · Check seat, controls and dampeners");
            if (now<retryAfter) return null;
        }
        if (manualInput && (Flying || braking))
        {
            EndRecovery();
            arrivalPending = false;
            destination = waypoint = null;
            dock = departure = null;
            escaping = false;
            braking = false;
            cancelling = true;
        }
        if (cancelling)
        {
            if (!EnsureDampeners(seat, true, now, toggle)) return Vector3D.Zero;
            ResetFlight();
            Report("Cancelled · Dampeners on");
            return null;
        }
        var data = seat.Grid.Data;
        if (!data.TryGet<RigidBodyData>(out var body))
            return RejectOrHold(seat, now, toggle, "Waiting for ship velocity");
        var velocity = new Vector3D(body.LinearVelocity);
        double speed = velocity.Length();
        if (!double.IsFinite(speed)) return RejectOrHold(seat, now, toggle, "Waiting for ship velocity");
        if (braking)
        {
            if (!EnsureDampeners(seat, true, now, toggle))
            {
                Report(status);
                return Vector3D.Zero;
            }
            if (recover && RecoverAttitude(seat, rover, now, speed, new Vector3D(body.AngularVelocity)))
                return Vector3D.Zero;
            if (speed > .35)
            {
                Report(status);
                return Vector3D.Zero;
            }
            if (arrivalPending && flight?.Dock?.NearGps==true && speed>.1)
                return Vector3D.Zero;
            if (arrivalPending && flight != null)
            {
                var goal = ArrivalTarget ?? new Vector3D(flight.X, flight.Y, flight.Z);
#if SE2_PLAYTEST
                if (meeting is { } arrival)
                {
                    goal=ArrivalTarget ?? arrival.Aim;
                    if (!PlaytestRendezvous.Locate(arrival.Key,out _,out var latest) ||
                        (latest-arrival.LastPosition).Length()>25)
                    {
                        stopReason="Faction contact changed during braking";
                        arrivalPending=false;
                    }
                }
#endif
                if (arrivalPending && data.TryGet<BoundingBoxData>(out var box) &&
                    (WorldTransform.Transform((Vector3D)box.BoundingBox.Center, data.GetWorldTransform()) - goal).Length() <= 8)
                {
                    if (flight is { Action:"Start", Dock.NearGps:true, Home:false } trip)
                    {
                        // Walking applies only to the GPS leg. Never select or launch a berth
                        // until the original pilot has returned and clearance is checked afresh.
                        if(trip.Walk && walkingSeat!=null)
                        {
                            if(!Aboard(seat))
                            {
                                Abort("Pilot separated at GPS · Docking cancelled");
                                return null;
                            }
                            Report("GPS reached · Dampeners on · Return to the original seat to dock");
                            return Vector3D.Zero;
                        }
                        var at=WorldTransform.Transform((Vector3D)box.BoundingBox.Center,data.GetWorldTransform());
                        var radius=((Vector3D)box.BoundingBox.Max-(Vector3D)box.BoundingBox.Min).Length()/2;
                        if (FindBerth(seat,trip,at,radius) is { } pair)
                        {
                            ResetFlight();
                            pending=trip with { Action="Dock", Walk=false, Dock=pair, IssuedUtc=DateTimeOffset.UtcNow };
                            readinessAttempts=0;
                            launching=true;
                            expectedLock=null;
                            retryAfter=nextRead=wakeUntil=0;
                            retrying=false;
                            Report("GPS reached · Checking selected berth",force:true);
                            return Vector3D.Zero;
                        }
                        stopReason="GPS reached · No available enabled receiver with verified clearance within 500 m. Check Docking Manager.";
                    }
                    Play(flight.Arrival, flight.Sounds?.Arrival);
                }
                else { if (arrivalPending) stopReason = "Outside arrival tolerance"; Interrupted(); }
            }
            string outcome = recoveryResult;
            ResetFlight();
            Report($"{stopReason} · Stopped{outcome} · Dampeners on", force: true);
            return null;
        }
        // Once locked, SE2 can immediately change the ship's motion type.
        if (dock is { } locking)
        {
            if (!locking.Ship.Current || !locking.Station.Current)
                return Hold(seat,now,toggle,"Docking pair lost · Braking", allowRecovery:false);
            if (locking.Locked) return Docked(locking);
            // TryConnect can update the two ends on different simulation ticks.
            // During this interval a port is no longer Available. Never thrust,
            // issue a second request or announce success on a one-sided lock.
            if (locking.Requested != 0)
            {
                var ship = locking.Ship.Port;
                var station = locking.Station.Port;
                if ((ship.IsConnected && ship.ConnectedEntity != station.Entity) ||
                    (station.IsConnected && station.ConnectedEntity != ship.Entity))
                    return Hold(seat,now,toggle,"Unexpected connector lock · Braking", allowRecovery:false);
                if (now-locking.Requested > 2000)
                    return Hold(seat,now,toggle,"Connection not confirmed · Braking", allowRecovery:false);
                EnsureDampeners(seat,true,now,toggle);
                Report("Verifying connector lock");
                return Vector3D.Zero;
            }
        }
        // Guests fly through ordinary seated input only. Keep the selected grid
        // bound to the same session and controller throughout the flight.
        bool guest=Sessions.Server==null;
        if (guest && (!GuestPilot(seat) || walkingSeat!=null || dock!=null))
            return RejectOrHold(seat,now,toggle,"Multiplayer flight requires the active pilot seat");
        if (rover ||
            seat.Grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType != BodyArgs.Motion.Dynamic)
            return RejectOrHold(seat, now, toggle, "Flight unavailable for this grid");

        if (pending != null) simulationGrid = guest ? seat.Grid : FindSimulationGrid(seat.Grid);
        if (simulationGrid == null || !SameShip(seat))
            return RejectOrHold(seat, now, toggle, "Ship simulation unavailable");
        DockRun? leavingPort=null;
        if(!data.TryGet<BoundingBoxData>(out var bounds))
            return RejectOrHold(seat,now,toggle,"Waiting for ship dimensions");
        var center = WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, data.GetWorldTransform());
        double hull = ((Vector3D)bounds.BoundingBox.Max - (Vector3D)bounds.BoundingBox.Min).Length() / 2;
        if(pending is { Action:"Start" or "Dock" or "Check" or "CheckDock" } request)
        {
            if(launching && (manualInput || SeatKey(seat)!=request.SeatId ||
                DateTimeOffset.UtcNow-request.IssuedUtc>TimeSpan.FromSeconds(3)))
                return RejectOrHold(seat,now,toggle,"Check seat and controls · Departure expired or cancelled");
            if(now<retryAfter) return null;
            if(ReadDeparture(seat,simulationGrid,center,hull,launching,now,toggle,out leavingPort,out var waitingForThrust) is { } error)
                return RejectOrHold(seat,now,toggle,error);
            if(waitingForThrust)
            {
                // The MFD treats a non-active result for this command as a
                // refusal. Keep the request pending (and cancellable) until
                // SE2 confirms thrust capability and dampeners.
                retryAfter=now+100;
                return null;
            }
        }
        var serverData = simulationGrid.Data;
        if ((!serverData.TryGet<RigidBodyMassProperties>(out var mass) && !data.TryGet(out mass)) || mass.Mass <= 0 ||
            (!serverData.TryGet<MaxThrustData>(out var thrust) && !data.TryGet(out thrust)))
            return RejectOrHold(seat, now, toggle, guest ? "SE2 has not supplied ship mass, thrust or hull bounds" : "Waiting for flight capability data");

        var gravity = serverData.TryGet<GravityEffectData>(out var gravityData) || data.TryGet(out gravityData)
            ? new Vector3D(gravityData.GravitySum) : Vector3D.Zero;
        double g = gravity.Length();
        double accel = Math.Min(MinAxis(thrust.Regular.Positive), MinAxis(thrust.Regular.Negative)) / mass.Mass;
        if (guest)
        {
            if (!DampenersOn(seat) || !double.IsFinite(accel) || accel<=0)
                return RejectOrHold(seat,now,toggle,"Guest flight requires dampeners on and six-axis thrust");
            // Leave extra reaction margin for replicated ship motion.
            accel*=.85;
        }
        bool inGravity = g > .01;
        if (!double.IsFinite(hull + center.Length() + g + accel) || hull <= 0)
            return RejectOrHold(seat, now, toggle, "Waiting for ship bounds or thrust");
        double cruiseSpeed = Math.Clamp(preferences.AutopilotMaxSpeed, 5, 300);
        bool surveyed = false;
        if (pending is { } command)
        {
            if (retrying && speed>.2)
                return RejectOrHold(seat,now,toggle,"Ship moved during departure check");
            Vector3D? RetrySurvey(string reason)
            {
                if (!manualInput && speed<=.2 && DampenersOn(seat) && readinessAttempts<3 &&
                    DateTimeOffset.UtcNow-command.IssuedUtc<TimeSpan.FromSeconds(2))
                {
                    retrying=true;
                    retryAfter=nextRead=now+200;
                    readinessAttempts++;
                    Log.Write($"Autopilot {handled} waiting for survey {readinessAttempts}/3 · {reason}");
                    return null;
                }
                return RejectOrHold(seat,now,toggle,reason);
            }
            DockRun? requestedDock = null;
            if (command.Action is "Dock" or "CheckDock")
            {
                if (PrepareDock(seat, command, center, hull, out requestedDock,leavingPort) is { } problem)
                    return RejectOrHold(seat, now, toggle, problem);
                if (leavingPort==null && seat.Grid.GetAllGridsInShip().Any(e => e != seat.Grid.Entity))
                    return RejectOrHold(seat, now, toggle, "Docking requires a single free ship grid");
            }
            bool gps = requestedDock != null || command.Action is "Start" or "Check";
            var point = requestedDock is { } port ? port.Approach
                : gps ? new Vector3D(command.X, command.Y, command.Z) : center;
#if SE2_PLAYTEST
            meeting=null;
            if (command.Action is "Player" or "CheckPlayer")
            {
                if (command.Member is not Guid selected || !PlaytestRendezvous.Seated(seat))
                    return RejectOrHold(seat,now,toggle,"Select a faction member from the pilot seat");
                var issue=ApproachMember(selected,center,hull,now,out meeting);
                if (issue!=null || meeting==null) return RejectOrHold(seat,now,toggle,issue ?? "Player unavailable");
                gps=true;
                point=meeting.Aim;
                nextMemberCheck=now+150;
            }
#endif
            contacts.Clear();
            legs.Clear();
            transitWells.Clear();
            exitWell = null;
            arrivalGravity = null;
            peakGravity = gravity;
            nextWarning = 0;
            radarRetry = default;
            if (command.Action != "Sounds")
            {
                if (Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault()==null)
                    return RetrySurvey("Waiting for flight clearance data");
                // Do not scan twice on the launch tick. A cold client query
                // can need extra time before we have issued any thrust.
                if (!ObserveEnemies(seat, center, hull, now, readinessAttempts==0 ? 24 : 36).HasValue)
                    return RetrySurvey("Radar check timed out · Check route again");
                if (!EnemyClear(center,center))
                    return RejectOrHold(seat,now,toggle,"Enemy within 10 km safety margin · Flight refused");
                surveyed = true;
            }
            if (gps)
            {
                if (!PlanRoute(center, point, hull, accel))
                    return sourcesMissing ? RetrySurvey("Gravity sources unavailable") : RejectOrHold(seat, now, toggle, contacts.Count > 0
                        ? "No verified route around enemies and gravity wells" : "No verified planetary or gravity route");
                plannedMetres = RouteLength(center, point);
                SurveyGravity(center, point, gravity);
                if (!routeKnown) return RetrySurvey(gravityProblem+" · Check route again");
            }
            pilot = LocalCharacter();
            if (leavingPort!=null && CheckLift(leavingPort,seat,center,velocity,accel-g) is { } liftError)
                return RejectOrHold(seat,now,toggle,liftError);
            if (leavingPort==null && requestedDock != null && CheckDockEntry(requestedDock,seat,center,velocity,
                new Vector3D(body.AngularVelocity),accel-g,cruiseSpeed) is { } entryError)
            {
                Log.Write($"Dock {command.Action} blocked: {entryError}");
                return RejectOrHold(seat,now,toggle,entryError);
            }
            gravityRetry=default;
            nextGravity = now + 2000;
            CheckRoute(seat, point, center, gravity, arrivalGravity, accel, speed, cruiseSpeed, gps, requestedDock,leavingPort);
            pending = null;
            retrying = false;
            if (command.Action == "Sounds") return RejectOrHold(seat, now, toggle, "Sound blocks refreshed");
            if (manualInput || !FlightPlan.CanSustain(accel, g) || command.Action == "Escape" && !inGravity)
                return RejectOrHold(seat, now, toggle, manualInput ? "Center controls first" :
                    !FlightPlan.CanSustain(accel, g) ? "Insufficient thrust for current gravity" : "Escape Gravity requires gravity");
            if (gps && arrivalGravity is { } field && !FlightPlan.CanSustain(accel, field.Length()))
                return RejectOrHold(seat, now, toggle, "Insufficient arrival thrust · Flight refused");
            if (gps && !FlightPlan.CanSustain(accel, peakGravity.Length()))
                return RejectOrHold(seat, now, toggle, "Route gravity exceeds ship capability");
            if (gps && (command.Home || leavingPort!=null && launching) && survey is not { Warning: false })
                return RejectOrHold(seat, now, toggle, survey == null ? "No route estimate available" :
                    $"Check fuel and power · {survey.Fuel} · {survey.Power}");
            if (command.Walk && (!FlightGuard.CanWalk || pilot == null || !SameShip(seat) || !DampenersOn(seat)))
                return RejectOrHold(seat, now, toggle, "Walking unavailable · Check dampeners or fly seated");
            if (command.Action is "Check" or "CheckDock" or "CheckPlayer")
                return RejectOrHold(seat,now,toggle,contacts.Count > 0
                ? "Route estimate · 10 km enemy avoidance" :
                    leavingPort!=null ? "Route estimate · Unlock and clear the deck on engagement" :
                requestedDock is { LocalCheck:false } ? "Route estimate · Port clearance checked on approach" :
                requestedDock is { SearchApproach:true } ? "Approach obstructed · Search required on engagement" :
                requestedDock is { ApproachPath:not null } ? "Route estimate · Hull-checked docking approach" :
                requestedDock is { Lift:true } ? "Clear the deck first · Automatic" :
                requestedDock is { Resume:true } ? "Resume from current connector position" :
                "Route estimate · Live clearance checked on engagement");
            if (DateTimeOffset.UtcNow-command.IssuedUtc>TimeSpan.FromSeconds(3))
                return RejectOrHold(seat,now,toggle,"Departure request expired · Try again");
            launching = false;
            flight = ResolveAlerts(command);
            dock = requestedDock;
            shipWait=default;
            provisionalPort=null;
            nextPortPreview=0;
            nextShipCheck=0;
            localRoute = dock is { ApproachPath:not null } or { SearchApproach:true }
                ? new LocalRoute(dock.Approach,now) { Points=dock.ApproachPath?.Append(dock.Approach).ToArray() } : null;
            departure=leavingPort;
        brakingAxis=default;
        directionalBraking=false;
        steadyDescent=default;
        nextSurfacePreview=0;
            initialClearance=gps && speed<.5 && !guest;
            exitPoint=null;
            dockGap = dockOffset = null;
            obstacleAlerts.Reset();
            gridProgressTime = 0;
            bypassProbe = 0;
            controlledDepartureTurn=false;
            gridBrakeSince=0;
            gridBrakes=0;
            descentCorridor=0;
            physicalTurn = false;
            startAlertPending = command.Action!="Dock" || command.Dock?.NearGps!=true;
            yieldTurnUntil = 0;
            if (contacts.Count > 0)
            {
                Play(command.Hostile, flight.Sounds?.Hostile);
                nextWarning = now + 5000;
            }
            allowWalk = command.Walk;
            faultSent = arrivalPending = false;
            nextHitAlert = 0;
            if (!guest && simulationGrid != null && !string.IsNullOrEmpty(command.Attack))
                Volatile.Write(ref FlightGuard.Monitored, new(simulationGrid.Entity, seat.Grid.Entity));
            escaping = !gps;
            escapeDirection = Vector3D.Zero;
            sensorPlan = null;
            outboundSeconds = lastEscapeTick = nextScan = 0;
            surface = null;
            gridApproach = null;
            destination = gps ? point : null;
            Report("Checking flight corridor", force: true);
        }
        if (!Flying) return null;
        if (walkingSeat == null && now >= nextScan && SeatedPilotLost(seat))
            return Hold(seat, now, toggle, "Pilot separated · Braking", allowRecovery: false);
        if (!FlightPlan.CanSustain(accel, g))
            return Hold(seat, now, toggle, "Insufficient thrust for current gravity");
#if SE2_PLAYTEST
        if (meeting is { } contact && now>=nextMemberCheck &&
            TrackMember(contact,center,gravity,hull,accel,now) is { } reason)
            return Hold(seat,now,toggle,reason,allowRecovery:false);
#endif
        if (dock is { } tracking && now >= nextScan)
        {
            if (ValidateDock(seat,tracking,hull,departure) is { } lost)
                return Hold(seat,now,toggle,lost+" · Braking",allowRecovery:false);
            destination = tracking.Approach;
        }
        if (destination is { } gpsPoint && (now >= nextGravity || gravityRetry.Pending))
        {
            if (gravityRetry.Expired(now))
                return Hold(seat,now,toggle,"Gravity survey expired · Braking",allowRecovery:false);
            SurveyGravity(center,gpsPoint,gravity);
            if (!routeKnown)
            {
                Log.Write($"Autopilot {handled} · {gravityProblem}");
                if (!gravityRetry.Retry(now))
                    return Hold(seat,now,toggle,gravityProblem+" · Braking",allowRecovery:false);
                // A delayed source query never grants another frame of thrust.
                FlightGuard.Clear();
                cruise=default;
                EnsureDampeners(seat,true,now,toggle);
                if (dock!=null) dock.LastCheck=0;
                nextScan=0;
                Report("Rechecking gravity · Braking");
                return Vector3D.Zero;
            }
            gravityRetry=default;
            nextGravity=now+2000;
            if (!FlightPlan.CanSustain(accel, peakGravity.Length()))
                return Hold(seat, now, toggle, "Route gravity exceeds ship capability");
        }
        if (arrivalGravity is { } forecast && !FlightPlan.CanSustain(accel, forecast.Length()))
            return Hold(seat, now, toggle, "Insufficient arrival thrust");
        Vector3D LeavingArea() => ClearMargin(seat,now,toggle,center,velocity,new Vector3D(body.AngularVelocity),accel,accel-g,cruiseSpeed);
        if(exitPoint!=null && now<nextScan) return LeavingArea();
        if (now >= nextScan)
        {
            if (radarRetry.Expired(now))
                return Hold(seat, now, toggle, "Radar survey expired · Braking", allowRecovery:false);
            bool? observed = surveyed ? false : ObserveEnemies(seat, center, hull, now, radarRetry.BudgetMs);
            if (!observed.HasValue)
            {
                Log.Write($"Radar survey exceeded {radarRetry.BudgetMs} ms · neutral until verified");
                if (!radarRetry.Retry(now))
                    return Hold(seat, now, toggle, "Radar survey unavailable · Braking", allowRecovery:false);
                FlightGuard.Clear();
                cruise = default;
                EnsureDampeners(seat,true,now,toggle);
                nextScan = 0;
                if (dock != null) dock.LastCheck = 0;
                Report("Rechecking radar · Braking",force:true);
                return Vector3D.Zero;
            }
            if (radarRetry.Pending) Log.Write("Radar survey recovered · rechecking clearance");
            radarRetry = default;
            bool added = observed.Value;
            if (!EnemyClear(center, center))
                return Hold(seat, now, toggle, "Enemy within 10 km safety margin · Braking");
            if (destination is { } goal && contacts.Count > 0 &&
                (added || !EnemyClear(center, waypoint ?? (legs.TryPeek(out var viaPoint) ? viaPoint : ArrivalTarget ?? goal))))
            {
                if (!PlanRoute(center, goal, hull, accel)) return Hold(seat, now, toggle, "Enemy blocks route · Braking");
                localRoute=null;
                SurveyGravity(center, goal, gravity);
                if (!routeKnown || !FlightPlan.CanSustain(accel, peakGravity.Length()))
                    return Hold(seat, now, toggle, "Enemy detour unverified · Braking");
                plannedMetres = RouteLength(center, goal);
                if (survey != null) survey = survey with { Route = $"Replanned · {DescribeRoute()}",
                    Fuel = "Resources estimated at departure", Power = "", Warning = true, Seconds = null };
            }
        }
        if (departure is { } departing)
            return LeavePort(departing,seat,now,toggle,center,velocity,new Vector3D(body.AngularVelocity),accel,g,hull);
        while (legs.TryPeek(out var turn) && FlightPath.Reached(turn,center,checkpointSample,flyThrough ? speed : 0))
        {
            legs.Dequeue();
            checkpointSample = null;
            flyThrough = clearTurn = false;
            nextGravity=0;
            if (exitWell is { } exit && (turn - exit).LengthSquared() < .01) exitWell = null;
            waypoint = null;
            nextScan = 0;
        }
        checkpointSample = legs.Count>0 ? center : null;
        Vector3D target = legs.TryPeek(out var legTarget) ? legTarget : ArrivalTarget ?? destination ?? center;
        double? escapeEta = null;
        if (escaping)
        {
            if (inGravity)
            {
                escapeDirection = -gravity / g;
                outboundSeconds = 0;
            }
            else
            {
                if (escapeDirection.LengthSquared() < .99)
                    return Hold(seat, now, toggle, "Escape Gravity requires a starting point in gravity");
                if (lastEscapeTick > 0 && Vector3D.Dot(velocity, escapeDirection) > .5)
                    outboundSeconds += Math.Clamp(now - lastEscapeTick, 0, 250) / 1000d;
                escapeEta = Math.Clamp(preferences.AutopilotEscapeSeconds, 5, 180) - outboundSeconds;
                if (escapeEta <= 0)
                    return Hold(seat, now, toggle, "Gravity escape complete", normal: true);
            }
            lastEscapeTick = now;
            target = center + escapeDirection * 10000;
        }
        double remaining = (target - center).Length();
        bool gpsMission = flight?.Action=="Start" && dock==null && !escaping;
        bool canFit = gpsMission && !allowWalk && walkingSeat==null && legs.Count==0 &&
            destination is { } nearby && (nearby-center).Length()<=Math.Max(1500,hull*12);
        if ((dock!=null || gpsMission) && destination is { } markerGoal)
        {
            var aim = localRoute?.Aim ?? waypoint ?? target;
            if (dock is { Lift:true,LiftPoint:{ } lift }) aim=lift;
            else if (dock is { Final:true } finalDock)
                aim=center+finalDock.Position-finalDock.Ship.Port.WorldSpacePivotTransform.Position;
            if (WaitForTraffic(seat,now,toggle,center,aim,dock?.Position ?? markerGoal,hull) is { } waitingInput)
                return waitingInput;
        }
        if (localRoute is { } routing && legs.Count==0)
            return FollowLocal(routing,seat,now,toggle,center,velocity,new Vector3D(body.AngularVelocity),accel,gravity,hull,cruiseSpeed);
        if (dock is { Lift:true } lifting)
        {
            if (legs.Count != 0) return Hold(seat,now,toggle,"Deck departure route changed · Braking");
            return ClearDeck(lifting,seat,now,toggle,center,velocity,new Vector3D(body.AngularVelocity),accel,g);
        }
        if (dock is { } portRun && legs.Count == 0 && (portRun.Final || remaining < 3 || NearDock(portRun, speed)))
            return GuideDock(portRun, seat, now, toggle, center, velocity, new Vector3D(body.AngularVelocity), accel, g, hull);
        if (waypoint is { } detour && (detour - center).Length() < 8)
        {
            waypoint = null;
            nextScan = 0;
        }
        double reserve = escaping ? (accel-g)*.5 : FlightPlan.LocalBrake(accel, g, peakGravity.Length(),
            distanceToGravity, speed, cruiseSpeed);
        var track = speed>1 ? velocity/speed : Vector3D.Zero;
        bool transit = !escaping && destination is { } endPoint &&
            (endPoint-center).Length() > FlightPlan.FlyThroughDistance && ArrivalTarget==null;
        // Planetary GPS arrivals only. Keep other phases, guests and walking
        // flights on the original all-attitudes stopping envelope.
        var gridPose=data.GetWorldTransform().Orientation;
        var gridInverse=Quaternion.Inverse(gridPose);
        double peak=Math.Max(g,peakGravity.Length());
        var arrivalDown=arrivalGravity is { } arrivalField && arrivalField.LengthSquared()>.01
            ? Vector3D.Normalize(arrivalField) : Vector3D.Zero;
        // Aim at the local radial direction even before field entry so the
        // first gravity sample doesn't cause an attitude or brake discontinuity.
        var radialDown=destination is { } markerPoint && arrivalDown!=default
            ? ArrivalRadial(center,markerPoint) : default;
        var downAxis=inGravity ? gravity/g : radialDown;
        var localUp=Vector3D.Transform(-downAxis,gridInverse);
        var finalUp=Vector3D.Transform(-arrivalDown,gridInverse);
        var angularRate=new Vector3D(body.AngularVelocity);
        var availableLift=HoverLift.FromThrust(thrust.Regular.Positive,thrust.Regular.Negative,mass.Mass,peak);
        var brakes=DescentBrake.From(availableLift,
            HoverLift.FromThrust(thrust.Braking.Positive,thrust.Braking.Negative,mass.Mass,peak));
        bool descendingRoute=!guest && !allowWalk && walkingSeat==null && dock==null &&
            !escaping && flight?.Action=="Start" && legs.Count<=1 && exitWell==null &&
            remaining>0 && arrivalDown.LengthSquared()>.99 && Vector3D.Dot(downAxis,arrivalDown)>.98 &&
            DescentBrake.Descending((target-center)/remaining,arrivalDown) &&
            radialDown!=default && Vector3D.Dot(radialDown,downAxis)>.999;
        bool onCourse=descendingRoute && waypoint==null && speed>1 &&
            Vector3D.Dot(track,(target-center)/remaining)>.998;
        // Reacquire after a checkpoint turn. A single quiet gyro frame must
        // never grant more speed, even if it occurs right at the waypoint.
        bool stableDirection=steadyDescent.Observe(now,onCourse && DampenersOn(seat) &&
            (brakingAxis==default || Vector3D.Dot(localUp,brakingAxis)>.999),angularRate.LengthSquared());
        FlightPlan.Envelope Limits(Vector3D path)
        {
            if (escaping || guest) return new(reserve,reserve,0);
            var baseLimit=FlightPath.Envelope(center,path,gravity,peak,accel,surveyedFields,hull+3*cruiseSpeed);
            if (!stableDirection || Vector3D.Dot(track,path)<.998) return baseLimit;
            double measured=brakes.Available(Vector3D.Transform(-path,gridInverse),localUp,finalUp,peak);
            if (!(measured>0)) return baseLimit;
            return new(Math.Max(baseLimit.Near,measured),Math.Max(baseLimit.Far,measured),baseLimit.Boundary);
        }
        var motion = Limits(track);
        double brake = motion.Brake(speed);
        double stop = FlightPlan.StopSweep(speed, brake);
        if (stableDirection!=directionalBraking)
        {
            directionalBraking=stableDirection;
            nextScan=0;
            Log.Write($"GPS directional brake: steady={stableDirection}, speed={speed:F1}, brake={brake:F2}, stop={stop:F0}, peak={peak:F2}");
        }
        double lookAhead = FlightPath.Preview(speed, cruiseSpeed, motion.Brake(Math.Max(speed, Math.Min(speed+accel,cruiseSpeed))), accel);
        if (!inGravity && !escaping) lookAhead += FlightPath.SpaceLookAhead;
        double final = hull + Math.Clamp(preferences.AutopilotSurfaceClearance, 25, 500);
        double clearance = inGravity ? final :
            hull + Math.Clamp(preferences.AutopilotSpaceClearance, 50, 2000);
        double? berthDistance = dock != null && legs.Count == 0 ? remaining : null;
        if (berthDistance.HasValue)
            clearance = Math.Min(clearance,remaining <= Math.Max(250,4*DockGuidance.StandOff(hull))
                ? DockClearance(hull,remaining) : hull + Math.Max(4,remaining*.20));
        if (now >= nextScan)
        {
            corridorReason = null;
            var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
            var sensing = FlightScanPlan.Route(lookAhead,stop,hull,!inGravity && !escaping,berthDistance,clearance);
            sensorPlan = sensing;
            nextScan = sensing.NextSurvey(now,nextScan);
            if (berthDistance.HasValue && clearance + 3 > DockGuidance.StandOff(hull))
                bypassProbe = Math.Min(bypassProbe,sensing.LookAheadMeters);
            lookAhead = sensing.LookAheadMeters;
            if (physics == null || !double.IsFinite(clearance) || clearance > 5000)
                return Hold(seat, now, toggle, "Clearance unavailable · Braking");
            if (initialClearance && remaining>=3 && (exitPoint!=null ||
                !Clear(physics,seat.Grid,center,Vector3D.UnitY*.15,clearance)))
            {
                if (exitPoint==null && (canFit || dock!=null && legs.Count==0 && remaining<=1000))
                    return BeginLocal(destination!.Value,seat,now,toggle);
                var up=inGravity ? -gravity/g : Vector3D.UnitY;
                bool SafeExit(Vector3D leg)
                {
                    var end=center+leg;
                    return EnemyClear(center,end,Math.Max(1,leg.Length()/Math.Min(20,cruiseSpeed))) &&
                        !transitWells.Any(w=>!FlightPath.WellClear(w,center,end)) &&
                        !traffic.Any(t=>t.Crosses(center,leg,hull,speed,accel-g,Math.Min(20,cruiseSpeed),false)) &&
                        Clear(physics,seat.Grid,end,up*.15,clearance+5) &&
                        (leg.Length()<.1 || FreeTranslation(physics,seat,pilot,center,leg));
                }
                if(exitPoint==null)
                {
                    var exit=FlightPath.ClearanceExit((target-center)/remaining,up,clearance,SafeExit);
                    if(exit==null) return Hold(seat,now,toggle,"No clear departure from current position",allowRecovery:false);
                    exitPoint=center+exit.Value;
                    exitStarted=lastExitProgress=now;
                    bestExit=exit.Value.Length();
                    Log.Write($"GPS clearing initial margin: {bestExit:F1} m, radius={clearance:F1}");
                }
                else if(!SafeExit(exitPoint.Value-center))
                    return Hold(seat,now,toggle,"Departure path changed · Braking",allowRecovery:false);
                if(speed>.2 && !FreeTranslation(physics,seat,pilot,center,velocity/speed*stop))
                    return Hold(seat,now,toggle,"Departure braking path obstructed",allowRecovery:false);
                nextScan=now+100;
                return LeavingArea();
            }
            initialClearance=false;
            // Retire just the last planetary approach marker when we can
            // verify the actual hover leg in advance. The ordinary target,
            // moving traffic and stopping sweeps still run on this same tick.
            if (descendingRoute && inGravity && legs.Count==1 && waypoint==null && surface==null &&
                remaining<=Math.Max(8000,stop+3*speed+final) && now>=nextSurfacePreview &&
                destination is { } surfaceGps)
            {
                nextSurfacePreview=now+500;
                var preview=FindSurface(physics,center,surfaceGps,final,arrivalGravity,hull);
                if (preview is { Rock:false } &&
                    DescentBrake.StraightArrival(target-center,preview.Target-center,downAxis) &&
                    EnemyClear(center,preview.Target) &&
                    !transitWells.Any(w=>!FlightPath.WellClear(w,center,preview.Target)) &&
                    Clear(physics,seat.Grid,center,target-center,final))
                {
                    // Resolve an occupied hover site before cutting the corner.
                    var direct=Clear(physics,seat.Grid,center,preview.Target-center,final)
                        ? preview : AlternateHover(preview,surfaceGps,arrivalDown);
                    if (direct!=null && DescentBrake.StraightArrival(target-center,direct.Target-center,downAxis))
                    {
                        surface=direct;
                        legs.Dequeue();
                        checkpointSample=null;
                        flyThrough=clearTurn=transit=false;
                        target=direct.Target;
                        remaining=(target-center).Length();
                        nextGravity=0;
                        Log.Write($"GPS verified continuous descent · remaining={remaining:F0} m, hover offset={(target-preview.Target).Length():F1} m");
                    }
                }
            }
            if (dock == null && destination is { } gps && legs.Count == 0 && surface == null &&
                (gridApproach != null || remaining <= Math.Max(inGravity ? 0 : 12000,
                    FlightPlan.ArrivalSurveyRange(lookAhead, speed, clearance, final))))
            {
                // Recheck the actual GPS on every scan. A departing station must
                // not leave an invisible stopping point in otherwise empty space.
                var previousApproach = gridApproach;
                gridApproach = null;
                surface = FindSurface(physics, center, gps, final, arrivalGravity, hull);
                var toGps = gps - center;
                if (surface == null && !inGravity && toGps.LengthSquared() >= 9)
                {
                    var scan = Scan(physics, seat.Grid, center, toGps, clearance, null, surveyGrid: true);
                    if (!scan.Available)
                        return Hold(seat, now, toggle, "Destination clearance unavailable · Braking");
                    if (scan.GridRange is { } range)
                    {
                        // Sight is only for selecting the destination viewpoint. It
                        // never substitutes for the hull-sized flight/braking casts.
                        bool Visible(Vector3D point)
                        {
                            var ray = gps-point;
                            if (!EnemyClear(point,point) || transitWells.Any(w=>w.Blocks(point,point))) return false;
                            return Clear(physics,seat.Grid,point,Vector3D.Normalize(ray)*12,clearance) &&
                                Clear(physics,seat.Grid,point,ray,.25);
                        }
                        bool Reachable(Vector3D point) => (point-center).LengthSquared()<9 ||
                            Clear(physics,seat.Grid,center,point-center,clearance);
                        gridApproach = FlightPath.GridView(center,gps,clearance,range,previousApproach,Visible,Reachable);
                        if (gridApproach==null && canFit) return BeginLocal(gps,seat,now,toggle);
                        if (gridApproach == null)
                            return Hold(seat,now,toggle,"No clear view of destination grid · Braking");
                        if (previousApproach != gridApproach)
                            Log.Write($"GPS grid viewpoint: marker gap={(gps-gridApproach.Value).Length():F1} m, radius={clearance:F1} m, sight clear.");
                    }
                }
                target = ArrivalTarget ?? gps;
                remaining = (target - center).Length();
                if (gridApproach != null)
                {
                    // Do not chase successively changing stand-off points around
                    // the destination forever. Allow for slow, wide lateral turns.
                    if (gridProgressTime == 0 || remaining < bestGridRange - 1)
                    {
                        gridProgressTime = now;
                        bestGridRange = remaining;
                    }
                    else if (now-gridProgressTime > 1000*Math.Max(20, 4*clearance/Math.Max(5, speed)))
                        return canFit ? BeginLocal(gps,seat,now,toggle) : Hold(seat,now,toggle,"No progress around destination grid · Braking");
                }
                else
                {
                    gridProgressTime = 0;
                    if (surface != null && Vector3D.Dot(target - center, toGps) <= 0 && canFit)
                        return BeginLocal(gps,seat,now,toggle);
                    if (surface != null && Vector3D.Dot(target - center, toGps) <= 0)
                        return Hold(seat, now, toggle, "Already inside approach margin");
                }
            }
            Approach? AlternateHover(Approach nominal,Vector3D marker,Vector3D down)
            {
                var up = -Vector3D.Normalize(down);
                foreach (var offset in FlightPath.HoverOffsets(up,final))
                {
                    var candidate = Vector3D.Dot(up,offset)>1
                        ? nominal with { Target = nominal.Target+offset }
                        : FindSurface(physics,center,marker+offset,final,down,hull);
                    if (candidate==null || candidate.Body!=nominal.Body || candidate.Rock ||
                        !EnemyClear(center,candidate.Target) ||
                        transitWells.Any(w=>!FlightPath.WellClear(w,center,candidate.Target)) ||
                        !Clear(physics,seat.Grid,candidate.Target,up*.15,final) ||
                        !Clear(physics,seat.Grid,center,candidate.Target-center,final)) continue;
                    return candidate;
                }
                return null;
            }
            if (surface is { Rock:false } site && destination is { } marker &&
                arrivalGravity is { } down && down.LengthSquared()>.0001 &&
                !Clear(physics,seat.Grid,site.Target,Vector3D.UnitY*.15,final))
            {
                var nominal = FindSurface(physics,center,marker,final,down,hull);
                if (nominal==null) return Hold(seat,now,toggle,"Hover surface unavailable · Braking");
                var alternative=AlternateHover(nominal,marker,down);
                if (alternative==null && canFit) return BeginLocal(marker,seat,now,toggle);
                if (alternative==null) return Hold(seat,now,toggle,"No clear hover position near GPS · Braking");
                surface=alternative;
                target=surface.Target;
                remaining=(target-center).Length();
                waypoint=null;
                Log.Write($"GPS alternate hover · offset={(target-nominal.Target).Length():F1} m");
            }
            if (surface != null && !Clear(physics, seat.Grid, center, Vector3D.UnitY * .15, final))
                return canFit ? BeginLocal(destination!.Value,seat,now,toggle) : Hold(seat,now,toggle,"Surface margin lost · Braking");
            // A departure from inside a catalog bound must move away and
            // pass an independent hull sweep before ignoring the starting overlap.
            var rocks = new Dictionary<DEntity, FlightZone>();
            if (sensing.AsteroidMeters > 0)
            {
                if (AppDomain.CurrentDomain.GetData("KrazyIvan.SE2OCS.Asteroids.1") is not
                    Func<Vector3D,double,(DEntity,Vector3D,double)[]> catalog)
                    return Hold(seat, now, toggle, "Asteroid survey unavailable · Braking");
                foreach (var (bodyId, position, radius) in catalog(center, sensing.AsteroidMeters))
                    if (bodyId != surface?.Body)
                        rocks[bodyId] = FlightPath.Rock(position, radius, clearance);
            }
            bool Inside(DEntity id) => rocks.TryGetValue(id, out var rock) &&
                (center-rock.Center).LengthSquared() < rock.Radius*rock.Radius;
            bool leaving = rocks.Keys.Any(Inside);
            bool CheckLeg(Vector3D leg, bool stopping)
            {
                var end = center + leg;
                corridorReason = null;
                corridorGap = null;
                measuredGrid = false;
                if (!EnemyClear(center,end)) corridorReason = "Enemy exclusion zone";
                else if (transitWells.Any(w => !FlightPath.WellClear(w,center,end))) corridorReason = "Gravity exclusion zone";
                else if (rocks.Values.Any(w => !FlightPath.WellClear(w,center,end))) corridorReason = "Asteroid inside flight path";
                if (corridorReason != null) return false;
                foreach (var grid in traffic)
                    if (grid.Crosses(center, leg, clearance, speed, stopping ? brake : accel, cruiseSpeed, stopping))
                    {
                        corridorReason = "Moving grid crossing flight path";
                        return false;
                    }
                if ((surface != null || leaving) && !Clear(physics, seat.Grid, center, leg,
                    surface != null ? final : Math.Min(final,clearance))) return false;
                return Scan(physics, seat.Grid, center, leg, clearance, surface?.Body,
                    departing: leaving ? Inside : null).Clear;
            }
            bool Corridor(Vector3D leg) => CheckLeg(leg, false);
            // Long flights can first see the back of the receiving grid here.
            // Brake in the measured corridor before attempting a lateral move.
            if (dock is { Final:false } && legs.Count==0 && remaining>=3 &&
                remaining<=Math.Max(250,4*DockGuidance.StandOff(hull)) && !Corridor(target-center))
                return BeginLocal(target,seat,now,toggle);
            if (!EnemyClear(center, center + velocity * (stop / Math.Max(speed, .1)), speed / brake + 1))
                return Hold(seat, now, toggle, "Enemy closing · Braking");
            // A near-grid stop is a neutral braking phase, not a new
            // launch. Keep all guards active while coming to rest, then
            // replan from the measured position. Never thrust into a hit.
            bool stopBlocked=speed>1 && !CheckLeg(velocity/speed*stop,true);
            if (stopBlocked && measuredGrid && !escaping && !inGravity && gridBrakeSince==0 &&
                gridBrakes<2 && (waypoint.HasValue || dock!=null || gpsMission) && ArrivalTarget==null)
            {
                gridBrakeSince=now;
                gridBrakes++;
                Log.Write($"GPS stopping to replan grid departure: speed={speed:F1}, sweep={stop:F1}");
            }
            if (gridBrakeSince!=0 && (!stopBlocked || measuredGrid) && now-gridBrakeSince<15000)
            {
                controlledDepartureTurn=true;
                if (speed>.2)
                {
                    FlightGuard.Clear();
                    cruise=default;
                    EnsureDampeners(seat,true,now,toggle);
                    nextScan=now;
                    Report("Braking to replan around grid",targetSpeed:0);
                    return Vector3D.Zero;
                }
                gridBrakeSince=0;
                waypoint=null;
                bypassProbe=0;
            }
            if (stopBlocked)
            {
                if (canFit && (measuredGrid || corridorReason is "Asteroid inside flight path" or "Terrain inside clearance"))
                    return BeginLocal(destination!.Value,seat,now,toggle);
                Log.Write($"GPS brake: {corridorReason}, speed={speed:F1}, stop={stop:F0}, brake={brake:F2}, hull={hull:F1}, sweep radius={clearance:F1}.");
                return Hold(seat, now, toggle, (corridorReason ?? "Obstacle ahead") + " · Braking");
            }

            if (canFit && ArrivalTarget!=null && remaining<3 &&
                !(flight?.Dock?.NearGps==true && (destination!.Value-center).Length()<=500))
                return BeginLocal(destination!.Value,seat,now,toggle);
            if (!escaping && remaining < 3 && legs.Count == 0)
                return Arrive(seat, now, toggle);
            corridorGap = null;
            // The first probe is along the intended route. Later probes test alternatives.
            // Gravity and enemy exclusion zones are not physical obstacle callouts.
            bool firstProbe=true, blocked=false;
            double? directGridGap=null;
            string? directBlock = null;
            bool Probe(Vector3D leg)
            {
                bool clear=Corridor(leg);
                if (firstProbe && !clear)
                {
                    directBlock = corridorReason;
                    if(measuredGrid) directGridGap=corridorGap;
                    blocked = directBlock is not ("Enemy exclusion zone" or "Gravity exclusion zone");
                }
                firstProbe=false;
                return clear;
            }
            bool Wide(Vector3D leg)
            {
                if (directGridGap is not { } gap) return true;
                var pad=FlightPlan.GridPad(gap,speed);
                return Clear(physics,seat.Grid,center,leg,clearance+pad);
            }
            var plan = FlightPath.NextCourse(center, target, waypoint, lookAhead, stop,
                speed, inGravity ? -gravity/g : Vector3D.UnitY, ArrivalTarget != null, rocks.Values, Probe, inGravity || escaping ? 0 : bypassProbe,Wide);
            physicalTurn = plan.Waypoint.HasValue && (plan.Rock.Radius>0 || blocked);
            bypassProbe = plan.Probe;
            if (plan.Failure != null)
            {
                if (canFit || dock!=null && legs.Count==0 && remaining<=1000)
                    return BeginLocal(destination!.Value,seat,now,toggle);
                Log.Write($"GPS route blocked: {plan.Failure}, direct={directBlock ?? "asteroid"}, remaining={remaining:F0} m, clearance={clearance:F1} m.");
                return Hold(seat, now, toggle, plan.Failure + " · Braking");
            }
            if (plan.Waypoint == null && waypoint.HasValue)
                Log.Write($"GPS rejoin: clear for {plan.Probe:F0} m, remaining {remaining:F0} m.");
            if (plan.Waypoint is { } viaPoint && (waypoint == null || now >= nextBypassLog))
            {
                nextBypassLog = now+2000;
                var rock=plan.Rock;
                Log.Write($"GPS turn: {(rock.Radius>0 ? "asteroid" : "corridor")}, " +
                    $"direct={directBlock ?? "asteroid"}, approach={ArrivalTarget != null}, probe={plan.Probe:F0} m, steer={(viaPoint-center).Length():F0} m, remaining={remaining:F0} m, " +
                    $"rock bound gap={(rock.Radius>0 ? (rock.Center-center).Length()-rock.Radius+clearance-hull : -1):F0} m.");
            }
            waypoint = plan.Waypoint;
            turnLimit = double.PositiveInfinity;
            if (!waypoint.HasValue) controlledDepartureTurn=false;
            else if (directGridGap is { } near && near<Math.Max(1600,stop+2*speed+100) && speed<120)
                controlledDepartureTurn=true;
            descentCorridor=inGravity && !waypoint.HasValue && !escaping && dock==null && legs.Count==0 &&
                (speed<=1 || Corridor(track*plan.Probe)) ? plan.Probe : 0;
            // A high-thrust ship can outrun its own turn. Only meter the
            // throttle while the actual track still leads into an obstacle.
            if (waypoint != null && (speed <= 1 ||
                !Corridor(velocity / speed * Math.Max(stop, plan.Probe))))
            {
                double gap = plan.Rock.Radius > 0
                    ? (plan.Rock.Center - center).Length() - plan.Rock.Radius
                    : corridorGap ?? (waypoint.Value - center).Length();
                turnLimit = !inGravity && !escaping && plan.Rock.Radius <= 0 && measuredGrid && corridorGap.HasValue
                    ? FlightPlan.GridTurnLimit(gap, brake, speed)
                    : FlightPlan.TurnLimit(gap, brake);
            }
            if (controlledDepartureTurn && directGridGap is { } distance)
            {
                turnLimit=Math.Min(turnLimit,FlightPlan.GridTurnLimit(distance,brake,speed));
                nextScan=Math.Min(nextScan,now+80);
            }
            clearTurn=false;
            flyThrough=false;
            if (transit && ArrivalTarget==null && double.IsPositiveInfinity(turnLimit) && remaining>1)
            {
                var course = Vector3D.Normalize((waypoint ?? target)-center);
                double lead = Math.Max(stop,lookAhead);
                // Extend actual and intended hull corridors beyond the checkpoint.
                // Never assume the velocity changes at the waypoint itself.
                // On long straight legs the planner has already cleared the
                // course. Check extra rays only for a turn or short checkpoint.
                bool courseKnown = waypoint==null && plan.Probe>=lead;
                clearTurn = (courseKnown || Corridor(course*lead)) &&
                    (speed<=1 || (courseKnown && (track-course).Length()*lead<.1) || Corridor(track*lead));
                if (clearTurn && speed>1 && Vector3D.Dot(track,course)<.9999)
                {
                    var middle=track+course;
                    clearTurn=middle.LengthSquared()>.1 && Corridor(Vector3D.Normalize(middle)*lead);
                }
                flyThrough = clearTurn && legs.Count>0 && waypoint==null;
            }
        }

        if (!escaping && remaining < 3 && legs.Count==0)
        {
            nextScan = 0;
            return Vector3D.Zero;
        }
        var segment = (waypoint ?? target) - center;
        double length = segment.Length();
        var heading = segment / length;
        bool pass = transit && flyThrough && legs.Count>0 && waypoint==null;
        double run = pass ? (destination!.Value-center).Length() : remaining;
        if (berthDistance.HasValue)
            run=FlightPlan.BerthRun(run,clearance,DockGuidance.StandOff(hull));
        var planLimits = Limits(heading);
        double desiredSpeed = planLimits.Speed(run,cruiseSpeed,pass || !escaping && legs.Count==0);
        if (descendingRoute && surface is { Rock:false } && waypoint==null && remaining<1000)
        {
            var fallback=FlightPath.Envelope(center,heading,gravity,peak,accel,surveyedFields,hull+3*cruiseSpeed);
            desiredSpeed=DescentBrake.ApproachLimit(desiredSpeed,speed,remaining,
                fallback.Speed(remaining,cruiseSpeed,true));
        }
        if (waypoint!=null && !(transit && clearTurn))
            desiredSpeed=FlightPlan.TurnSpeed(desiredSpeed,speed,turnLimit);
        if (transit && clearTurn && speed>5 && desiredSpeed>=speed-.5 && Vector3D.Dot(track,heading)<.99999)
            heading = FlightPath.CruiseTurn(track,heading,speed,Math.Max(.2,accel-g)*.85);
        reportedBrake=brake;
        reportedLeg=remaining;
        if (inGravity && !guest && !allowWalk && walkingSeat==null && waypoint==null &&
            FlightGuard.CanFall && simulationGrid is { } descending && DampenersOn(seat) &&
            FlightGuidance.GravityCoast(gravity,heading,velocity,desiredSpeed,remaining,
                Math.Min(brake,reserve),descentCorridor))
        {
            cruiseVelocity=velocity;
            FlightGuard.Fall(descending,velocity);
            nextScan=Math.Min(nextScan,now+90);
            Report("Gravity descent · Coasting",targetSpeed:desiredSpeed);
            return Vector3D.Zero;
        }
        double along = Vector3D.Dot(velocity, heading);
        // Coast only at the selected speed on a verified straight course. The
        // grid-scoped order expires even if the pilot exits or OCS stops.
        bool coasting = !guest && FlightGuard.CanGlide && waypoint == null && ArrivalTarget == null &&
            FlightGuidance.SpaceCoast(heading,velocity,g,desiredSpeed,cruiseSpeed,remaining,stop,
                escaping ? double.PositiveInfinity : distanceToGravity);
        if (!EnsureDampeners(seat, true, now, toggle)) return Vector3D.Zero;
        if (startAlertPending)
        {
            startAlertPending = false;
            if (contacts.Count == 0 || flight?.Hostile == null || flight.Started != flight.Hostile)
                Play(flight?.Started, flight?.Sounds?.Started);
        }
        switch (obstacleAlerts.Update(now,physicalTurn,waypoint.HasValue,contacts.Count>0,speed,along))
        {
            case Ocs.Flight.DetourCue.Routing: Play(flight?.Routing,flight?.Sounds?.Routing,Ocs.Flight.DetourCue.Routing); break;
            case Ocs.Flight.DetourCue.Rejoined: Play(flight?.Rejoined,flight?.Sounds?.Rejoined,Ocs.Flight.DetourCue.Rejoined); break;
        }
        double routeMeters = legs.Count == 0 ? remaining : RouteLength(center, destination!.Value);
        if (waypoint is { } via) routeMeters += length + (target - via).Length() - remaining;
        double eta = FlightPlan.TravelSeconds(routeMeters,Math.Max(0,along),cruiseSpeed,planLimits.Near);
        string phase = waypoint != null ? "Avoiding obstacle" : surface?.Rock == true ? "Asteroid approach" : surface != null ? "Surface approach" : gridApproach != null ? "Grid approach" : coasting ? "Coasting" : inGravity ? "GPS flight · Gravity" : "GPS flight · Space";
        if (!coasting && waypoint == null && legs.Count > 0) phase = exitWell.HasValue ? "GPS flight · Leaving gravity well" :
            $"Route · {legs.Count + 1} legs remaining";
        // CanTurn reserves lift and braking on the weakest of all six
        // directions, covering the whole roll as well as its endpoint.
        bool liftSteering=false;
        bool rapidBrake=onCourse && waypoint==null && !initialClearance && exitPoint==null &&
            preferences.AutopilotFaceTravel && now>=yieldTurnUntil && DampenersOn(seat) &&
            Vector3D.Dot(track,downAxis)>.94 && Vector3D.Dot(track,heading)>.998;
        if (!rapidBrake || speed<=desiredSpeed+.5) brakingAxis=default;
        if (rapidBrake &&
            FlightGuidance.CanTurn(accel,g,reserve) &&
            (serverData.TryGet<MaxTorqueData>(out var availableTorque) || data.TryGet(out availableTorque)) &&
            availableTorque.MaxTorque>0)
        {
            if (brakingAxis==default && stableDirection && DescentBrake.RapidBrake(speed,desiredSpeed))
            {
                var best=brakes.BestAxis(localUp);
                var rotationBudget=FlightPath.Envelope(center,track,gravity,peak,accel,surveyedFields,hull+3*cruiseSpeed);
                if (availableLift.CanHold(best) && availableLift.CanHold(localUp) &&
                    DescentBrake.WorthTurning(speed,desiredSpeed,remaining,brake,
                        brakes.Available(best,best,best,peak),rotationBudget.Brake(speed)))
                {
                    brakingAxis=best;
                    nextScan=0;
                    Log.Write($"GPS preparing lift axis {best} at {remaining:F0} m for rapid braking, speed={speed:F1}, target={desiredSpeed:F1}");
                }
            }
            if (brakingAxis!=default && availableLift.CanHold(brakingAxis))
            {
                var aim=brakingAxis;
                if (Vector3D.Dot(localUp,aim)<-.9999)
                    aim=availableLift.Plan(localUp,aim).Aim;
                if (availableLift.SafeArc(localUp,aim))
                {
                    var rate=HoverRecovery.Rate(aim,localUp,Vector3D.Transform(angularRate,gridInverse),out var angle);
                    var seatRate=Vector3D.Transform(Vector3D.Transform(rate,gridPose),
                        Quaternion.Inverse(seat.Entity.Data.GetWorldTransform().Orientation));
                    turn=HoverRecovery.CockpitTurn(seatRate,angle);
                    steeringEnabled=liftSteering=true;
                    cruise=default;
                }
            }
        }
        if (!liftSteering) brakingAxis=default;
        if (!liftSteering && preferences.AutopilotFaceTravel && (walkingSeat == null || FlightGuard.CanRotate) && now >= yieldTurnUntil &&
            FlightGuidance.CanTurn(accel, g, reserve) && (length > 8 || speed > 1))
        {
            var orientation = seat.Entity.Data.GetWorldTransform().Orientation;
            var inverse = Quaternion.Inverse(orientation);
            // Look along actual motion once established. Use the next clear
            // leg when launching or reversing, never the distant GPS chord.
            var travel = speed > 1 && along > 0 ? velocity / speed : heading;
            steeringEnabled = true;
            turn = cruise.Aim(Vector3D.Transform(travel, inverse),
                Vector3D.Transform(new Vector3D(body.AngularVelocity), inverse),
                inGravity ? Vector3D.Transform(-gravity / g, inverse) : Vector3D.Zero);
            if (walkingSeat != null && cruise.Upright)
            {
                var rate = new Vector3D(turn.Pitch, -turn.Yaw, -turn.Roll);
                walkRate = (Vector3)Vector3D.Transform(Vector3D.Transform(rate, orientation),
                    Quaternion.Inverse(data.GetWorldTransform().Orientation));
            }
        }
        else cruise = default;
        var requested = coasting ? Vector3D.Zero : FlightGuidance.Drive(heading, velocity, desiredSpeed);
        var targetVelocity = heading * desiredSpeed;
        if (!guest && desiredSpeed == cruiseSpeed && simulationGrid is { } cruiseGrid && FlightGuard.CanGlide &&
            (coasting || (inGravity || waypoint==null) && FlightGuidance.CanGlide(targetVelocity, velocity)))
        {
            cruiseVelocity = targetVelocity;
            driftOrder=coasting;
            if (walkingSeat == null) FlightGuard.Glide(cruiseGrid, cruiseVelocity, coasting);
            requested = FlightGuidance.CruiseTrim(requested, targetVelocity, velocity);
            if (requested == Vector3D.Zero) trimSamples++;
        }
        // Capture short excursions between status writes without smoothing the
        // physics readings, polling from the UI or increasing the file rate.
        minimumSpeed = speedSamples == 0 ? speed : Math.Min(minimumSpeed, speed);
        maximumSpeed = speedSamples == 0 ? speed : Math.Max(maximumSpeed, speed);
        speedSamples++;
        if (!coasting && dock != null && waypoint == null && legs.Count == 0) phase = "Flying to docking approach";
        Report(escaping ? inGravity ? "Escape Gravity · Climbing" : $"Escape Gravity · Beyond gravity · {phase}" : phase,
            etaSeconds: escaping ? escapeEta : eta, targetSpeed: desiredSpeed);
        if (coasting) return Vector3D.Zero;
        if (walkingSeat != null)
        {
            var axes = Vector3D.Transform(requested, Quaternion.Inverse(data.GetWorldTransform().Orientation)) / accel;
            return axes / Math.Max(1, axes.Length());
        }
        var local = Vector3D.Transform(requested, Quaternion.Inverse(seat.Entity.Data.GetWorldTransform().Orientation)) / accel;
        double scale = Math.Max(1, Math.Max(Math.Abs(local.X), Math.Max(Math.Abs(local.Y), Math.Abs(local.Z))));
        return new Vector3D(local.X, -local.Z, local.Y) / scale;
    }

    private Vector3D? RejectOrHold(CubeBlockComponent seat, long now, Action toggle, string reason)
    {
        pending = null;
        retrying=false;
        if (Active) return Hold(seat, now, toggle, reason, allowRecovery: false);
        if (launching) flightFailure = reason;
        Report(reason, force: true);
        return null;
    }

    private Vector3D Arrive(CubeBlockComponent seat, long now, Action toggle)
    {
        arrivalPending = true;
        return Hold(seat, now, toggle, surface?.Rock == true ? "Asteroid approach complete" : surface != null ? "Surface approach complete" :
            gridApproach != null ? "Grid clearance reached" : flight?.Action=="Player" ? "Player rendezvous" : "GPS arrival", normal: true);
    }

    private Vector3D Hold(CubeBlockComponent seat, long now, Action toggle, string reason, bool normal = false,
        bool allowRecovery = true)
    {
        FlightGuard.Clear();
        bool wasFlying = Flying;
        EndRecovery();
        recover = wasFlying && allowRecovery && dock == null && departure==null && exitPoint==null;
        dock = departure = null;
        if (!normal) { flightFailure = reason; Interrupted(); }
        destination = waypoint = null;
        escaping = false;
        cancelling = false;
        braking = true;
        stopReason = reason;
        EnsureDampeners(seat, true, now, toggle);
        Report(reason);
        return Vector3D.Zero;
    }

    private Vector3D ArrivalRadial(Vector3D center,Vector3D gps)
    {
        Vector3D radial=default;
        foreach (var field in surveyedFields)
        {
            if (!field.Blocks(center,gps)) continue;
            if (radial!=default || (gps-field.Center).Length()>=field.Radius) return default;
            radial=field.Center-center;
        }
        return radial.LengthSquared()>1 ? Vector3D.Normalize(radial) : default;
    }

    private static double MinAxis(Vector3 value) => Math.Min(Math.Abs(value.X), Math.Min(Math.Abs(value.Y), Math.Abs(value.Z)));

    private bool EnsureDampeners(CubeBlockComponent seat, bool on, long now, Action toggle)
    {
        if (DampenersOn(seat) == on) return true;
        if (now >= nextToggle)
        {
            nextToggle = now + 350;
            toggle();
        }
        return false;
    }

    private static bool DampenersOn(CubeBlockComponent seat) => seat.Grid.Data.Has<DampeningData>() &&
        !seat.Grid.Data.Has<RelativeDampeningData>() && !seat.Grid.Data.Has<RelativeDampeningClientData>();

    private bool ReadSettings()
    {
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(OptionsPath) > TimeSpan.FromSeconds(3)) return false;
            using var file = File.Open(OptionsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (JsonSerializer.Deserialize<Settings>(file) is not { } options ||
                options.ProcessId != Environment.ProcessId) return false;
            preferences = options;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    private static string? SeatKey(CubeBlockComponent seat)
    {
        var save = Sessions.Client?.SessionComponents.TryGet<GameSaveInfoSessionComponent>() ??
            Sessions.Server?.SessionComponents.TryGet<GameSaveInfoSessionComponent>();
        int gridId = GridHelper.GetGridId(seat.Grid.Data);
        var cell = seat.AABB.Min;
        Guid world=save?.PersistentID ?? Guid.Empty;
#if SE2_PLAYTEST
        world=Sessions.WorldKey(world);
#endif
        return world==Guid.Empty || gridId < 0 ? null : $"{world:N}/{gridId}/{cell.X},{cell.Y},{cell.Z}";
    }

    private void ReadCommand(CubeBlockComponent seat, bool rover)
    {
        try
        {
            var age = DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(CommandPath);
            if (age < TimeSpan.Zero || age > TimeSpan.FromSeconds(3)) return;
            using var file = File.Open(CommandPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var command = JsonSerializer.Deserialize<Command>(file);
            if (command == null || command.Id == handled || command.IssuedUtc > DateTimeOffset.UtcNow ||
                DateTimeOffset.UtcNow - command.IssuedUtc > TimeSpan.FromSeconds(3)) return;
            if (command.ProcessId != Environment.ProcessId || command.SeatId != SeatKey(seat)) return;
            handled = command.Id;
            pending = null;
            readinessAttempts=0;
            wakeUntil=0;
            expectedLock=null;
            retryAfter=0;
            retrying=false;
            reportedBrake=reportedLeg=null;
            flightFailure = null;
            launching = command.Action is "Start" or "Escape" or "Dock" or "Player";
            seatId = command.SeatId;
            bool memberAction=false;
#if SE2_PLAYTEST
            memberAction=command.Action is "Player" or "CheckPlayer";
#endif
            if ((memberAction || command.Action is "Check" or "Start" or "Escape" or "Sounds" or "Dock" or "CheckDock") && !Active && walkingSeat == null)
            {
                notice = null;
                survey = null;
                speakers = [];
#if SE2_PLAYTEST
                meeting=null;
                nextMemberCheck=0;
#endif
                if (command.Dock?.NearGps==true && (command.Action is not ("Start" or "Check") ||
                    command.Walk && !FlightGuard.CanWalk || command.Home || Sessions.Server==null || string.IsNullOrWhiteSpace(command.Dock.Ship) ||
                    command.Dock.Station!=""))
                {
                    Report("GPS docking requires a seated local pilot and a selected ship connector",force:true);
                    return;
                }
                if (rover || Sessions.Server == null && !GuestCommand(command,seat) || memberAction && (command.Walk || command.Dock!=null))
                {
                    string why=rover ? "Flight unavailable for a rover" :
                        command.Action is "Dock" or "CheckDock" or "Sounds" ? "This action requires the Play Test host" :
                        "Multiplayer flight requires the active pilot seat";
                    if (launching) flightFailure=why;
                    Report(why,force:true);
                    return;
                }
                if (double.IsFinite(new Vector3D(command.X, command.Y, command.Z).LengthSquared()))
                    pending = command;
            }
            else if (Active && command.Action is "Stop" or "Cancel")
            {
                Interrupt(command.Action == "Stop");
            }
            else if (!Active && command.Action is "Stop" or "Cancel")
                Report("Autopilot cancelled before departure",force:true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void Report(string text, bool force = false, double? etaSeconds = null, double? targetSpeed = null)
    {
        long now = Environment.TickCount64;
        if (seatId == null || !force && status == text && (!Active || now < nextStatus)) return;
        if (force || status!=text) Log.Write($"Autopilot {handled} · {text} · active={Active} · failure={flightFailure ?? "-"}");
        status = text;
        nextStatus = now + 500;
        pendingReport = JsonSerializer.Serialize(new { SeatId = seatId, Status = text, Active=Active || DeparturePending, Failure = flightFailure,
                FlightSensors = Flying ? sensorPlan : null,
            BrakingMps2=Flying ? reportedBrake : null, LegMeters=Flying ? reportedLeg : null,
            ThroughCheckpoint=Flying && flyThrough && legs.Count>0,
#if SE2_PLAYTEST
            Member=meeting?.Key, MemberName=meeting?.Name, PlayerClearance=meeting?.Radius,
#endif
                Docking = dock != null, DockShipKey = dock?.Ship.Item.Key, DockStationKey = dock?.Station.Item.Key,
                DockTarget = dock?.Station.Item.Name, DockGap = dock == null ? null : dockGap, DockOffset = dock == null ? null : dockOffset,
                Survey = survey, Speakers = speakers, Notice = contacts.Count > 0 && Active
                    ? $"Enemy contacts {contacts.Count} · 10 km exclusion" : notice, Walking = walkingSeat != null,
                CanWalk = FlightGuard.CanWalk, CanAlert = FlightGuard.CanAlert, CanChooseAudio = LocalCue != null, Command = handled,
                EtaSeconds = etaSeconds, ProcessId = Environment.ProcessId,
                TargetSpeed = targetSpeed, SpeedSamples = speedSamples, NeutralCruiseSamples = trimSamples,
                CruiseAvailable = Sessions.Server!=null && FlightGuard.CanGlide, CruiseBrakeReleases = FlightGuard.Glides,
                ZeroGravityCoast=Flying && driftOrder, GravityCoastAvailable=FlightGuard.CanFall,
                MinSpeed = speedSamples == 0 ? (double?)null : minimumSpeed,
                MaxSpeed = speedSamples == 0 ? (double?)null : maximumSpeed,
                UprightCruise = Flying && steeringEnabled && cruise.Upright && now >= yieldTurnUntil,
                RecoveryErrorDegrees = recover && turnStarted != 0 ? (double?)recoveryError : null,
                FacingErrorDegrees = Flying && steeringEnabled && walkingSeat == null &&
                    now >= yieldTurnUntil ? (double?)turn.Error : null });
        speedSamples = trimSamples = 0;
        nextReportAttempt = now;
        reportDeadline = now + 2000;
        RetryReport();
    }

    // A reader can briefly block the atomic rename. The final cancellation
    // has no following control tick, so retry the newest snapshot from Poll.
    // Never sleep in the input callback or re-execute a flight command.
    internal void RetryReport()
    {
        if (pendingReport == null) return;
        long now = Environment.TickCount64;
        if (now < nextReportAttempt) return;
        if (now > reportDeadline)
        {
            pendingReport = null;
            Log.Write("Autopilot status file remained unavailable for two seconds.");
            return;
        }
        try
        {
            Directory.CreateDirectory(Folder);
            var staging = StatusPath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(staging, pendingReport);
            File.Move(staging, StatusPath, overwrite: true);
            pendingReport = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            nextReportAttempt = now + 75;
        }
    }

    private static Approach? FindSurface(IPhysics physics, Vector3D center, Vector3D gps, double radius,
        Vector3D? destinationGravity, double hull)
    {
        var delta = gps - center;
        double distance = delta.Length();
        if (distance < .1) return null;
        // Probe vertically at the marker in gravity. A slope's normal can
        // otherwise move the hover point sideways or leave it far below 250 m.
        bool planetary = destinationGravity is { } field && field.LengthSquared() > .0001;
        var direction = planetary ? Vector3D.Normalize(destinationGravity.GetValueOrDefault()) : delta / distance;
        var origin = gps - direction * (planetary ? radius : Math.Min(distance, radius));
        // Only promote a voxel hit near the GPS itself. Never use a grid,
        // an unrelated intervening asteroid, or an unverified distant surface.
        var args = RayCastArgs.CreateFromTo(origin, gps + direction * radius);
        using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS arrival survey");
        physics.CastRay(hits, in args, CollisionPreset.Bodies);
        SweepQueryHit? first = null;
        foreach (var hit in hits)
            if (hit.Fraction is >= 0 and <= 1 && (first == null || hit.Fraction < first.Value.Fraction) &&
                physics.TryGetEntityLayer(hit.Body, out var layer) && layer == StringId.Get("Voxels"))
                first = hit;
        if (first is not { } ground || !double.IsFinite(ground.Position.LengthSquared()) ||
            (ground.Position - gps).Length() > radius + 1) return null;
        if (!planetary)
        {
            // A marker must be on the actual rock. A sphere sweep to that
            // specific rock finds the first approach-side protrusion, including
            // an oblique or far-side GPS. Never subtract the hull twice.
            var sphereArgs = new SphereColliderArgs((float)Math.Max(hull + FlightPath.RockArrival, radius+FlightPlan.ArrivalBuffer));
            using var sphere = physics.Colliders.AllocateSphere(in sphereArgs);
            var approach = new ColliderCastArgs(new WorldTransform(center, Quaternion.Identity), (Vector3)delta, sphere);
            try
            {
                using var contacts = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS asteroid arrival");
                physics.CastCollider(contacts, in approach, CollisionPreset.Bodies);
                double fraction = double.PositiveInfinity;
                foreach (var hit in contacts)
                    if (hit.Body == ground.Body && hit.Fraction is >= 0 and <= 1)
                        fraction = Math.Min(fraction, hit.Fraction);
                if (!double.IsFinite(fraction)) return null;
                return new(ground.Body, center + direction * FlightPlan.RockApproachDistance(fraction,distance), true);
            }
            finally { approach.Dispose(); }
        }
        var normal = new Vector3D(ground.Normal.X, ground.Normal.Y, ground.Normal.Z);
        if (!double.IsFinite(normal.LengthSquared()) || normal.LengthSquared() < .5) return null;
        normal = Vector3D.Normalize(normal);
        if (Vector3D.Dot(normal, direction) > 0) normal = -normal;
        var up = -direction;
        return new(ground.Body, ground.Position + up * FlightPlan.SurfaceHeight(radius));
    }

    private string? corridorReason;
    private double? corridorGap;
    private bool measuredGrid;
    private long lastCorridorLog;
    private bool Clear(IPhysics physics, CubeGridComponent own, Vector3D center, Vector3D travel, double radius,
        DEntity? destinationBody = null) =>
        Scan(physics, own, center, travel, radius, destinationBody).Clear;

    private readonly record struct ClearanceScan(bool Available, bool Clear, double? GridRange = null);

    private ClearanceScan Scan(IPhysics physics, CubeGridComponent own, Vector3D center, Vector3D travel, double radius,
        DEntity? destinationBody, bool surveyGrid = false,
        Func<DEntity,bool>? departing = null)
    {
        double? gridRange = null;
        if (Sessions.Client is not { } client || travel.LengthSquared() < .01)
        {
            corridorReason ??= "Clearance check unavailable";
            return default;
        }
        try
        {
            var sphereArgs = new SphereColliderArgs((float)radius);
            using var sphere = physics.Colliders.AllocateSphere(in sphereArgs);
            var args = new ColliderCastArgs(new WorldTransform(center, Quaternion.Identity), (Vector3)travel, sphere);
            try
            {
                // The sweep begins inside our hull. Filter the actual pilot and
                // grid bodies in SE2 before interpreting any initial overlap.
                args.IgnoredEntities = new Keen.VRage.Library.Memory.Buffer<DEntity>(2,
                    Keen.VRage.Library.Memory.Allocator.Pool, "OCS flight self filter");
                args.IgnoredEntities.Add(own.Entity.DEntity);
                if (pilot != null && Live(pilot) && pilot.Scene == client.Scene)
                    args.IgnoredEntities.Add(pilot.DEntity);
                using var hits = Keen.VRage.Library.Memory.Buffer.Inline4<SweepQueryHit>("OCS GPS flight");
                physics.CastCollider(hits, in args, CollisionPreset.Bodies);
                bool blocked = false;
                bool gridsOnly = true;
                foreach (var hit in hits)
                {
                    if (hit.Body == own.Entity.DEntity || destinationBody == hit.Body) continue;
                    var entity = Entity.TryGetFromDataEntity((Scene: client.Scene, Entity: hit.Body));
                    if (pilot != null && entity == pilot || departing?.Invoke(hit.Body) == true) continue;
                    var grid = entity?.TryGet<CubeGridComponent>() ?? entity?.TryGet<CubeBlockComponent>()?.Grid;
                    if (grid?.Entity == own.Entity) continue;
                    // Treat every external hit, including an unresolved or
                    // already overlapping body, as blocked regardless of fraction.
                    if (surveyGrid)
                    {
                        // Cast results need not be ordered. Only a survey containing
                        // exclusively confirmed destination contacts can set a target.
                        // The normal sweeps still check the entire shortened route.
                        if (grid == null || FlightPlan.GridApproachDistance(travel.Length(), radius, hit.Fraction,
                            (hit.Position - (center + travel)).Length()) is not { } distance)
                            return new(true, false);
                        // SE2 can report a slightly different contact fraction
                        // when we sweep the shortened segment. Also bound the
                        // endpoint by the measured face along the flight axis.
                        double face = Vector3D.Dot(hit.Position-center,Vector3D.Normalize(travel));
                        distance = Math.Min(distance, Math.Max(0,face-radius-FlightPlan.ArrivalBuffer));
                        gridRange = Math.Min(gridRange ?? distance, distance);
                        continue;
                    }
                    blocked = true;
                    if (grid == null || !(hit.Fraction is >= 0 and <= 1)) gridsOnly = false;
                    if (hit.Fraction is >= 0 and <= 1)
                        corridorGap = Math.Min(corridorGap ?? double.PositiveInfinity, hit.Fraction * travel.Length());
                    string layer = physics.TryGetEntityLayer(hit.Body, out var kind) ? kind.ToString() : "unknown";
                    corridorReason ??= grid != null ? "Grid inside clearance" :
                        kind == StringId.Get("Voxels") ? "Terrain inside clearance" : $"Clearance blocked ({layer})";
                    long now = Environment.TickCount64;
                    if (now - lastCorridorLog >= 2000)
                    {
                        lastCorridorLog = now;
                        Log.Write($"GPS clearance: layer={layer}, body={hit.Body}, own={own.Entity.DEntity}, " +
                            $"grid={(grid == null ? "none" : GridHelper.GetGridId(grid.Data).ToString())}, " +
                            $"radius={radius:F1} m, sweep={travel.Length():F1} m, fraction={hit.Fraction:G5}, " +
                            $"distance={(hit.Position - center).Length():F1} m, resolved={entity != null}.");
                    }
                }
                if (blocked) { measuredGrid = gridsOnly; return new(true, false); }
                return new(true, gridRange == null, gridRange);
            }
            finally { args.Dispose(); }
        }
        catch (Exception error)
        {
            corridorReason ??= "Collision check failed";
            Log.Write($"GPS flight collision query unavailable: {error.Message}");
            return default;
        }
    }
}
