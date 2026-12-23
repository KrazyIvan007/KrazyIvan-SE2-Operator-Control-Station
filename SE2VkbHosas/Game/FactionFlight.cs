using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2VkbHosas.Game;

internal sealed partial class GpsFlight
{
    private static bool GuestPilot(CubeBlockComponent seat)
    {
#if SE2_PLAYTEST
        return Sessions.Server==null && PlaytestRendezvous.Seated(seat);
#else
        return false;
#endif
    }

    private static bool GuestCommand(Command command,CubeBlockComponent seat) =>
        !command.Walk && command.Dock==null && command.Action is ("Check" or "Start" or "Escape" or "CheckPlayer" or "Player")
        && GuestPilot(seat);

#if SE2_PLAYTEST
    private sealed record Meeting(Guid Key,string Name,Vector3D LastPosition,Vector3D Aim,double Radius,long Updated);
    private Meeting? meeting;
    private long nextMemberCheck;

    // There is no user-supplied world coordinate on a player flight. Resolve the
    // current contact on the simulation thread and stop short of the person.
    private string? ApproachMember(Guid key,Vector3D center,double hull,long now,out Meeting? result)
    {
        result=null;
        if (!PlaytestRendezvous.Locate(key,out var name,out var position))
            return "Faction member unavailable · Check tracking and faction";
        var delta=center-position;
        var range=delta.Length();
        var radius=hull+Math.Clamp(preferences.AutopilotSpaceClearance,50,2000);
        if (!double.IsFinite(range)) return "Player position unavailable";
        if (range<=radius+8) return "Already within player clearance";
        var sources=GravitySources();
        if (sources.Count==0 || GravityAt(sources,position) is not { } gravity)
            return "Player gravity unavailable";
        Vector3D offset=delta/range;
        if (gravity.LengthSquared()>.0001)
        {
            // Approach the upper side of a surface contact, never the ground beneath them.
            offset=-Vector3D.Normalize(gravity);
            radius=Math.Max(radius,hull+Math.Max(250,preferences.AutopilotSurfaceClearance));
            if (range<=radius+8) return "Already within player clearance";
        }
        result=new(key,name,position,position+offset*radius,radius,now);
        return null;
    }

    private string? TrackMember(Meeting active,Vector3D center,Vector3D gravity,double hull,double accel,long now)
    {
        nextMemberCheck=now+150;
        if (!PlaytestRendezvous.Locate(active.Key,out _,out var position))
            return "Faction contact lost · Braking";
        // Allow the same three-metre arrival tolerance as the normal GPS controller.
        if ((position-center).Length()<=active.Radius && (center-active.Aim).Length()>=3)
            return "Player clearance reached · Braking";
        double moved=(position-active.LastPosition).Length();
        if (!double.IsFinite(moved) || moved>Math.Max(500, (now-active.Updated)*.45+100))
            return "Player position changed abruptly · Braking";
        if (moved<15 || now-active.Updated<500) return null;
        var error=ApproachMember(active.Key,center,hull,now,out var next);
        if (error!=null || next==null) return (error ?? "Player unavailable")+" · Braking";
        if (!PlanRoute(center,next.Aim,hull,accel)) return "Player route blocked · Braking";
        SurveyGravity(center,next.Aim,gravity);
        if (!routeKnown || !FlightPlan.CanSustain(accel,peakGravity.Length()))
            return "Player route gravity unverified · Braking";
        meeting=next;
        destination=next.Aim;
        plannedMetres=RouteLength(center,next.Aim);
        survey=null; // Departure estimates do not describe a moved destination.
        gridProgressTime=nextScan=0;
        physicalTurn=false;
        return null;
    }
#endif
}
