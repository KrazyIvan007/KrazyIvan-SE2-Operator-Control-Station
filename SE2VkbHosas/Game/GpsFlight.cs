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
    private sealed record Command(Guid Id, string Action, string SeatId, DateTimeOffset IssuedUtc,
        double X, double Y, double Z, bool Walk = false, string? Arrival = null, string? Interrupted = null,
        string? Attack = null, int ProcessId = 0, string? Hostile = null, bool Home = false);
    private sealed record Settings(int ProcessId, int AutopilotSpaceClearance = 500,
        int AutopilotSurfaceClearance = 75, int AutopilotMaxSpeed = 100, int AutopilotEscapeSeconds = 30,
        bool AutopilotFaceTravel = true);
    private Guid handled;
    private string? flightFailure;
    private bool launching;
    private Vector3D? destination;
    private Vector3D? waypoint;
    private double bypassRange;
    private long nextBypassLog;
    private bool escaping;
    private Vector3D escapeDirection;
    private long lastEscapeTick;
    private double outboundSeconds;
    private bool braking, cancelling;
    private long nextRead, nextScan, nextToggle;
    private long nextStatus;
    private string? pendingReport;
    private long nextReportAttempt, reportDeadline;
    private int speedSamples, trimSamples;
    private double minimumSpeed, maximumSpeed;
    private Vector3D cruiseVelocity;
    private string status = "Ready";
    private string? seatId;
    private Settings preferences = new(0);
    private string stopReason = "STOP FLIGHT";
    private long nextProbe, nextGravity, nextSettings;
    private Vector3D? arrivalGravity;
    private sealed record Approach(DEntity Body, Vector3D Target, bool Rock = false);
    private Approach? surface;
    private Vector3D? gridApproach;
    private Vector3D? ArrivalTarget => surface?.Target ?? gridApproach;
    private Command? pending;
    private long lastControl;
    private FlightTurn turn;
    private CruiseAttitude cruise;
    private bool steeringEnabled;
    private long yieldTurnUntil;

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
        if (!Active) return;
        bool brakeAndLevel = stop && Flying;
        FlightGuard.Clear();
        EndRecovery();
        recover = brakeAndLevel;
        destination = waypoint = null;
        escaping = arrivalPending = false;
        braking = stop || walkingSeat != null;
        cancelling = !braking;
        stopReason = "STOP FLIGHT";
        turn = default;
        Report(braking ? "STOP FLIGHT · Braking" : "Cancelling · Enabling dampeners");
    }

    private bool Flying => destination.HasValue || escaping;
    internal bool Active => Flying || braking || cancelling;

    // Native cockpit callbacks are edge-driven on some builds. A stationary
    // ship must still receive a route check and a flight must keep steering.
    internal bool NeedsUpdate()
    {
        long now = Environment.TickCount64;
        if (Active) return now - lastControl >= 12;
        if (now < nextProbe) return false;
        nextProbe = now + 200;
        return DateTime.UtcNow - File.GetLastWriteTimeUtc(CommandPath) < TimeSpan.FromSeconds(3);
    }

    internal void Leave(CubeBlockComponent? seat, Action toggle)
    {
        if (Flying && allowWalk && seat != null && SameShip(seat) && DampenersOn(seat) && pilot != null)
        {
            walkingSeat = seat;
            FlightGuard.Begin();
            nextScan = 0;
            Report("Pilot aboard · Walking", force: true);
            return;
        }
        if (Active && seat != null && !DampenersOn(seat)) toggle();
        if (Active) Abort("Pilot left the seat · Autopilot stopped");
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
            if (pending != null || Flying && now >= nextSettings)
            {
                nextSettings = now + 400;
                if (!ReadSettings()) return RejectOrHold(seat, now, toggle, "OCS disconnected");
            }
        }
        if (!Active && pending == null) return null;
        if (manualInput && (Flying || braking))
        {
            EndRecovery();
            arrivalPending = false;
            destination = waypoint = null;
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
            if (arrivalPending && flight != null)
            {
                var goal = ArrivalTarget ?? new Vector3D(flight.X, flight.Y, flight.Z);
                if (data.TryGet<BoundingBoxData>(out var box) &&
                    (WorldTransform.Transform((Vector3D)box.BoundingBox.Center, data.GetWorldTransform()) - goal).Length() <= 8)
                    Play(flight.Arrival);
                else { stopReason = "Outside arrival tolerance"; Interrupted(); }
            }
            string outcome = recoveryResult;
            ResetFlight();
            Report($"{stopReason} · Stopped{outcome} · Dampeners on", force: true);
            return null;
        }
        // Local authority only. Joined clients cannot establish the braking margin.
        if (Sessions.Server == null || rover ||
            seat.Grid.Entity.TryGet<GridPhysicsComponent>()?.GridMotionType != BodyArgs.Motion.Dynamic)
            return RejectOrHold(seat, now, toggle, "Flight unavailable for this grid");

        if (pending != null) simulationGrid = FindSimulationGrid(seat.Grid);
        if (simulationGrid == null || !SameShip(seat))
            return RejectOrHold(seat, now, toggle, "Ship simulation unavailable");
        var serverData = simulationGrid.Data;
        if ((!serverData.TryGet<RigidBodyMassProperties>(out var mass) && !data.TryGet(out mass)) || mass.Mass <= 0 ||
            (!serverData.TryGet<MaxThrustData>(out var thrust) && !data.TryGet(out thrust)) ||
            !data.TryGet<BoundingBoxData>(out var bounds))
            return RejectOrHold(seat, now, toggle, "Waiting for flight capability data");

        var gravity = serverData.TryGet<GravityEffectData>(out var gravityData) || data.TryGet(out gravityData)
            ? new Vector3D(gravityData.GravitySum) : Vector3D.Zero;
        double g = gravity.Length();
        double accel = Math.Min(MinAxis(thrust.Regular.Positive), MinAxis(thrust.Regular.Negative)) / mass.Mass;
        bool inGravity = g > .01;
        var center = WorldTransform.Transform((Vector3D)bounds.BoundingBox.Center, data.GetWorldTransform());
        double hull = ((Vector3D)bounds.BoundingBox.Max - (Vector3D)bounds.BoundingBox.Min).Length() / 2;
        if (!double.IsFinite(hull + center.Length() + g + accel) || hull <= 0)
            return RejectOrHold(seat, now, toggle, "Waiting for ship bounds or thrust");
        double cruiseSpeed = Math.Clamp(preferences.AutopilotMaxSpeed, 5, 300);
        if (pending is { } command)
        {
            bool gps = command.Action is "Start" or "Check";
            var point = gps ? new Vector3D(command.X, command.Y, command.Z) : center;
            contacts.Clear();
            legs.Clear();
            transitWells.Clear();
            exitWell = null;
            arrivalGravity = null;
            peakGravity = gravity;
            nextWarning = 0;
            if (command.Action != "Sounds") ObserveEnemies(seat, center, hull, now);
            if (gps)
            {
                if (!PlanRoute(center, point, hull))
                    return RejectOrHold(seat, now, toggle, contacts.Count > 0
                        ? "No verified route around enemies and gravity wells" : "No verified planetary or gravity route");
                plannedMetres = RouteLength(center, point);
                SurveyGravity(center, point, gravity);
            }
            nextGravity = now + 2000;
            CheckRoute(seat, point, center, gravity, arrivalGravity, accel, speed, cruiseSpeed, gps);
            pending = null;
            pilot = LocalCharacter();
            if (command.Action == "Sounds") return RejectOrHold(seat, now, toggle, "Sound blocks refreshed");
            if (command.Action == "Check") return RejectOrHold(seat, now, toggle, !routeKnown
                ? "Gravity survey incomplete · Flight unavailable" : contacts.Count > 0
                ? "Route estimate · 10 km enemy avoidance" : "Route estimate · Loaded space only");
            if (manualInput || !FlightPlan.CanSustain(accel, g) || command.Action == "Escape" && !inGravity)
                return RejectOrHold(seat, now, toggle, manualInput ? "Center controls first" :
                    !FlightPlan.CanSustain(accel, g) ? "Insufficient thrust for current gravity" : "Escape Gravity requires gravity");
            if (gps && arrivalGravity is { } field && !FlightPlan.CanSustain(accel, field.Length()))
                return RejectOrHold(seat, now, toggle, "Insufficient arrival thrust · Flight refused");
            if (gps && !FlightPlan.CanSustain(accel, peakGravity.Length()))
                return RejectOrHold(seat, now, toggle, "Route gravity exceeds ship capability");
            if (gps && !routeKnown)
                return RejectOrHold(seat, now, toggle, "Gravity survey incomplete · Check route again");
            if (gps && command.Home && survey is not { Warning: false })
                return RejectOrHold(seat, now, toggle, survey == null ? "No route estimate available" :
                    $"Check fuel and power · {survey.Fuel} · {survey.Power}");
            if (command.Walk && (!FlightGuard.CanWalk || pilot == null || !SameShip(seat) || !DampenersOn(seat)))
                return RejectOrHold(seat, now, toggle, "Walking unavailable · Check dampeners or fly seated");
            launching = false;
            flight = command;
            if (contacts.Count > 0)
            {
                Play(command.Hostile);
                nextWarning = now + 5000;
            }
            allowWalk = command.Walk;
            faultSent = arrivalPending = false;
            nextHitAlert = 0;
            if (simulationGrid != null && !string.IsNullOrEmpty(command.Attack))
                Volatile.Write(ref FlightGuard.Monitored, new(simulationGrid.Entity, seat.Grid.Entity));
            escaping = !gps;
            escapeDirection = Vector3D.Zero;
            outboundSeconds = lastEscapeTick = nextScan = 0;
            surface = null;
            gridApproach = null;
            destination = gps ? point : null;
            Report("Checking flight corridor", force: true);
        }
        if (!Flying) return null;
        if (!FlightPlan.CanSustain(accel, g))
            return Hold(seat, now, toggle, "Insufficient thrust for current gravity");
        if (destination is { } gpsPoint && now >= nextGravity)
        {
            nextGravity = now + 2000;
            SurveyGravity(center, gpsPoint, gravity);
            if (!routeKnown) return Hold(seat, now, toggle, "Route gravity signal lost");
            if (!FlightPlan.CanSustain(accel, peakGravity.Length()))
                return Hold(seat, now, toggle, "Route gravity exceeds ship capability");
        }
        if (arrivalGravity is { } forecast && !FlightPlan.CanSustain(accel, forecast.Length()))
            return Hold(seat, now, toggle, "Insufficient arrival thrust");
        if (now >= nextScan)
        {
            bool added = ObserveEnemies(seat, center, hull, now);
            if (!EnemyClear(center, center))
                return Hold(seat, now, toggle, "Enemy within 10 km safety margin · Braking");
            if (destination is { } goal && contacts.Count > 0 &&
                (added || !EnemyClear(center, waypoint ?? (legs.TryPeek(out var viaPoint) ? viaPoint : ArrivalTarget ?? goal))))
            {
                if (!PlanRoute(center, goal, hull)) return Hold(seat, now, toggle, "Enemy blocks route · Braking");
                SurveyGravity(center, goal, gravity);
                if (!routeKnown || !FlightPlan.CanSustain(accel, peakGravity.Length()))
                    return Hold(seat, now, toggle, "Enemy detour unverified · Braking");
                plannedMetres = RouteLength(center, goal);
                if (survey != null) survey = survey with { Route = $"Replanned · {DescribeRoute()}",
                    Fuel = "Resources estimated at departure", Power = "", Warning = true, Seconds = null };
            }
        }
        while (legs.TryPeek(out var turn) && (turn - center).Length() < 8)
        {
            legs.Dequeue();
            if (exitWell is { } exit && (turn - exit).LengthSquared() < .01) exitWell = null;
            waypoint = null;
            nextScan = 0;
        }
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
        if (waypoint is { } detour && (detour - center).Length() < 8)
        {
            waypoint = null;
            nextScan = 0;
        }
        double brake = (accel - Math.Max(g, escaping ? g : peakGravity.Length())) * .5;
        double stop = FlightPlan.StopSweep(speed, brake);
        double lookAhead = FlightPath.Preview(speed, cruiseSpeed, brake, accel);
        if (now >= nextScan)
        {
            nextScan = now + 250;
            corridorReason = null;
            var physics = Sessions.Client?.SessionComponents.Components.OfType<IPhysics>().FirstOrDefault();
            double final = hull + Math.Clamp(preferences.AutopilotSurfaceClearance, 25, 500);
            double clearance = inGravity ? final :
                hull + Math.Clamp(preferences.AutopilotSpaceClearance, 50, 2000);
            if (physics == null || !double.IsFinite(clearance) || clearance > 5000)
                return Hold(seat, now, toggle, "Clearance unavailable · Braking");
            if (destination is { } gps && legs.Count == 0 && surface == null &&
                (gridApproach != null || remaining <= Math.Max(inGravity ? 0 : 12000,
                    FlightPlan.ArrivalSurveyRange(lookAhead, speed, inGravity ? clearance : hull + FlightPath.RockMargin, final))))
            {
                // Recheck the actual GPS on every scan. A departing station must
                // not leave an invisible stopping point in otherwise empty space.
                gridApproach = null;
                surface = FindSurface(physics, center, gps, final, arrivalGravity, hull);
                var toGps = gps - center;
                if (surface == null && !inGravity && toGps.LengthSquared() >= 9)
                {
                    var scan = Scan(physics, seat.Grid, center, toGps, clearance, null, surveyGrid: true);
                    if (!scan.Available)
                        return Hold(seat, now, toggle, "Destination clearance unavailable · Braking");
                    if (scan.GridRange is { } range)
                        gridApproach = center + Vector3D.Normalize(toGps) * range;
                }
                target = ArrivalTarget ?? gps;
                remaining = (target - center).Length();
                if (ArrivalTarget != null && Vector3D.Dot(target - center, toGps) <= 0)
                    return Hold(seat, now, toggle, "Already inside approach margin");
            }
            if (surface != null && !Clear(physics, seat.Grid, center, Vector3D.UnitY * .15, final))
                return Hold(seat, now, toggle, "Surface margin lost · Braking");
            // The pilot can launch near an asteroid. In that case the only
            // allowed escape from the 2 km zone is away from it, with a second
            // tight hull sweep even when the normal space margin overlaps it.
            var rocks = new Dictionary<DEntity, FlightZone>();
            if (!inGravity && !escaping)
            {
                if (AppDomain.CurrentDomain.GetData("KrazyIvan.SE2OCS.Asteroids.1") is not
                    Func<Vector3D,double,(DEntity,Vector3D,double)[]> catalog)
                    return Hold(seat, now, toggle, "Asteroid survey unavailable · Braking");
                foreach (var (bodyId, position, radius) in catalog(center, Math.Max(12000,lookAhead+3000+hull)))
                    if (bodyId != surface?.Body)
                        rocks[bodyId] = FlightPath.Rock(position, radius, hull);
            }
            bool Inside(DEntity id) => rocks.TryGetValue(id, out var rock) &&
                (center-rock.Center).LengthSquared() < rock.Radius*rock.Radius;
            bool leaving = rocks.Keys.Any(Inside);
            bool Corridor(Vector3D leg)
            {
                var end = center + leg;
                if (!EnemyClear(center,end) || transitWells.Any(w => !FlightPath.WellClear(w,center,end)) ||
                    rocks.Values.Any(w => !FlightPath.WellClear(w,center,end))) return false;
                if ((surface != null || leaving) && !Clear(physics, seat.Grid, center, leg, final)) return false;
                if (!Scan(physics, seat.Grid, center, leg, clearance, surface?.Body,
                    departing: leaving ? Inside : null).Clear) return false;
                // A loaded asteroid may gain a collider before its storage
                // is enumerated. Check the full rock margin independently.
                return inGravity || escaping || Scan(physics,seat.Grid,center,leg,hull+FlightPath.RockMargin,
                    surface?.Body, asteroidsOnly:true, departing:leaving ? Inside : null).Clear;
            }
            if (!EnemyClear(center, center + velocity * (stop / Math.Max(speed, .1)), speed / brake + 1))
                return Hold(seat, now, toggle, "Enemy closing · Braking");
            if (speed > 1 && !Corridor(velocity / speed * stop))
                return Hold(seat, now, toggle, "Obstacle ahead · Braking");

            if (!escaping && remaining < 3 && legs.Count == 0)
                return Arrive(seat, now, toggle);
            var plan = FlightPath.NextCourse(center, target, waypoint, bypassRange, lookAhead, stop,
                speed, inGravity ? -gravity/g : Vector3D.UnitY, ArrivalTarget != null, rocks.Values, Corridor);
            if (plan.Failure != null)
                return Hold(seat, now, toggle, plan.Failure + " · Braking");
            if (plan.Waypoint == null && waypoint.HasValue)
                Log.Write($"GPS rejoin: clear for {plan.Probe:F0} m, remaining {remaining:F0} m.");
            if (plan.Waypoint is { } viaPoint && (waypoint == null || now >= nextBypassLog))
            {
                nextBypassLog = now+2000;
                var rock=plan.Rock;
                Log.Write($"GPS turn: {(rock.Radius>0 ? "asteroid" : "corridor")}, " +
                    $"probe={plan.Probe:F0} m, steer={(viaPoint-center).Length():F0} m, remaining={remaining:F0} m, " +
                    $"rock bound gap={(rock.Radius>0 ? (rock.Center-center).Length()-rock.Radius+FlightPath.RockMargin : -1):F0} m.");
            }
            waypoint = plan.Waypoint;
            bypassRange = plan.Probe;
        }

        if (!escaping && remaining < 3)
        {
            nextScan = 0;
            return Vector3D.Zero;
        }
        var segment = (waypoint ?? target) - center;
        double length = segment.Length();
        var heading = segment / length;
        // Reserve controller response time on the final leg, including an
        // empty GPS in space. Cruise remains available outside the braking zone.
        double desiredSpeed = FlightPlan.LegSpeed(length, brake, cruiseSpeed,
            finalLeg: !escaping && legs.Count == 0 && waypoint == null);
        double along = Vector3D.Dot(velocity, heading);
        double lateral = (velocity - heading * along).Length();
        bool coasting = !allowWalk && ArrivalTarget == null && !inGravity && waypoint == null && remaining > lookAhead + stop &&
            along >= desiredSpeed - .35 && speed <= desiredSpeed + .35 && lateral < .15;
        if (!EnsureDampeners(seat, !coasting, now, toggle)) return Vector3D.Zero;
        double routeMeters = legs.Count == 0 ? remaining : RouteLength(center, destination!.Value);
        if (waypoint is { } via) routeMeters += length + (target - via).Length() - remaining;
        double eta = routeMeters / cruiseSpeed + Math.Max(0, cruiseSpeed - speed) / brake * .5;
        string phase = waypoint != null ? "Avoiding obstacle" : surface?.Rock == true ? "Asteroid approach" : surface != null ? "Surface approach" : gridApproach != null ? "Grid approach" : coasting ? "Coasting" : inGravity ? "GPS flight · Gravity" : "GPS flight · Space";
        if (waypoint == null && legs.Count > 0) phase = exitWell.HasValue ? "GPS flight · Leaving gravity well" :
            $"Route · {legs.Count + 1} legs remaining";
        // CanTurn reserves lift and braking on the weakest of all six
        // directions, covering the whole roll as well as its endpoint.
        if (preferences.AutopilotFaceTravel && (walkingSeat == null || FlightGuard.CanRotate) && now >= yieldTurnUntil &&
            FlightGuidance.CanTurn(accel, g, brake) && (length > 8 || speed > 1))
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
        // Coast only near cruise velocity with dampeners on. Ordinary space
        // coasting, waypoint braking and final deceleration retain their own logic.
        if (!coasting && desiredSpeed == cruiseSpeed && simulationGrid is { } cruiseGrid && FlightGuard.CanGlide &&
            FlightGuidance.CanGlide(targetVelocity, velocity))
        {
            cruiseVelocity = targetVelocity;
            if (walkingSeat == null) FlightGuard.Glide(cruiseGrid, cruiseVelocity);
            requested = FlightGuidance.CruiseTrim(requested, targetVelocity, velocity);
            if (requested == Vector3D.Zero) trimSamples++;
        }
        // Capture short excursions between status writes without smoothing the
        // physics readings, polling from the UI or increasing the file rate.
        minimumSpeed = speedSamples == 0 ? speed : Math.Min(minimumSpeed, speed);
        maximumSpeed = speedSamples == 0 ? speed : Math.Max(maximumSpeed, speed);
        speedSamples++;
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
        if (Active) return Hold(seat, now, toggle, reason, allowRecovery: false);
        if (launching) flightFailure = reason;
        Report(reason, force: true);
        return null;
    }

    private Vector3D Arrive(CubeBlockComponent seat, long now, Action toggle)
    {
        arrivalPending = true;
        return Hold(seat, now, toggle, surface?.Rock == true ? "Asteroid approach complete" : surface != null ? "Surface approach complete" :
            gridApproach != null ? "Grid clearance reached" : "GPS arrival", normal: true);
    }

    private Vector3D Hold(CubeBlockComponent seat, long now, Action toggle, string reason, bool normal = false,
        bool allowRecovery = true)
    {
        FlightGuard.Clear();
        bool wasFlying = Flying;
        EndRecovery();
        recover = wasFlying && allowRecovery;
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
        return save == null || save.PersistentID == Guid.Empty || gridId < 0 ? null :
            $"{save.PersistentID:N}/{gridId}/{cell.X},{cell.Y},{cell.Z}";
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
            flightFailure = null;
            launching = command.Action is "Start" or "Escape";
            seatId = command.SeatId;
            if (command.Action is "Check" or "Start" or "Escape" or "Sounds" && !Active && walkingSeat == null)
            {
                notice = null;
                survey = null;
                speakers = [];
                if (rover || Sessions.Server == null)
                {
                    if (launching) flightFailure = rover ? "Flight unavailable for a rover" : "Flight requires a local or hosted game";
                    Report(rover ? "Flight unavailable for a rover" : "Flight requires a local or hosted game", force: true);
                    return;
                }
                if (double.IsFinite(new Vector3D(command.X, command.Y, command.Z).LengthSquared()))
                    pending = command;
            }
            else if (Active && command.Action is "Stop" or "Cancel")
            {
                Interrupt(command.Action == "Stop");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private void Report(string text, bool force = false, double? etaSeconds = null, double? targetSpeed = null)
    {
        long now = Environment.TickCount64;
        if (seatId == null || !force && status == text && (!Active || now < nextStatus)) return;
        status = text;
        nextStatus = now + 500;
        pendingReport = JsonSerializer.Serialize(new { SeatId = seatId, Status = text, Active, Failure = flightFailure,
                Survey = survey, Speakers = speakers, Notice = contacts.Count > 0 && Active
                    ? $"Enemy contacts {contacts.Count} · 10 km exclusion" : notice, Walking = walkingSeat != null,
                CanWalk = FlightGuard.CanWalk, CanAlert = FlightGuard.CanAlert, Command = handled,
                EtaSeconds = etaSeconds, ProcessId = Environment.ProcessId,
                TargetSpeed = targetSpeed, SpeedSamples = speedSamples, NeutralCruiseSamples = trimSamples,
                CruiseAvailable = FlightGuard.CanGlide, CruiseBrakeReleases = FlightGuard.Glides,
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
    private long lastCorridorLog;
    private bool Clear(IPhysics physics, CubeGridComponent own, Vector3D center, Vector3D travel, double radius,
        DEntity? destinationBody = null) =>
        Scan(physics, own, center, travel, radius, destinationBody).Clear;

    private readonly record struct ClearanceScan(bool Available, bool Clear, double? GridRange = null);

    private ClearanceScan Scan(IPhysics physics, CubeGridComponent own, Vector3D center, Vector3D travel, double radius,
        DEntity? destinationBody, bool surveyGrid = false, bool asteroidsOnly = false,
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
                foreach (var hit in hits)
                {
                    if (hit.Body == own.Entity.DEntity || destinationBody == hit.Body) continue;
                    var entity = Entity.TryGetFromDataEntity((Scene: client.Scene, Entity: hit.Body));
                    if (pilot != null && entity == pilot || departing?.Invoke(hit.Body) == true) continue;
                    if (asteroidsOnly && (!physics.TryGetEntityLayer(hit.Body, out var rockLayer) ||
                        rockLayer != StringId.Get("Voxels") || entity?.TryGet<VoxelPlanetComponent>() != null)) continue;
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
                        gridRange = Math.Min(gridRange ?? distance, distance);
                        continue;
                    }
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
                    return new(true, false);
                }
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
