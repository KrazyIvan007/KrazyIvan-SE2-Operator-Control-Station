using Keen.VRage.Library.Mathematics;
using SE2VkbHosas;
using static SE2VkbHosas.ReleaseStability.Result;

static void Assert(bool valid, string message)
{
    if (!valid) throw new InvalidOperationException(message);
}
// Simulated release, with spin decaying after unlock.
var gate=new ReleaseStability();
int opened=-1;
for (int ms=0;ms<=1700;ms+=20)
{
    var outcome=gate.Observe(ms,0,ms<600?.08:.001);
    Assert(outcome!=Unsafe,"settling stopped too early");
    if (outcome==Stable){opened=ms;break;}
}
Assert(opened>=940 && opened<1200,"wait for a quiet release");
var stuck=new ReleaseStability();
for(int i=0;i<3000;i+=10) Assert(stuck.Observe(i,0,.03)==Waiting,"stuck");
Assert(stuck.Observe(3000,0,.03)==Unsafe,"continued rotation");
Assert(new ReleaseStability().Observe(5,1.1,.005)==Unsafe,"drifting");
Assert(new ReleaseStability().Observe(5,.05,double.NaN)==Unsafe,"bad gyro");
gate=new();
for(int ms=0;ms<600;ms+=20) Assert(gate.Observe(ms,0,0)==Waiting,"too early");
Assert(gate.Observe(600,0,0)==Stable,"clean release");
Assert(gate.Observe(810,0,0)==Waiting,"stale samples");
var x=Vector3D.UnitX; var y=Vector3D.UnitY; var z=Vector3D.UnitZ;
var recordedPivot=new Vector3D(-.07770,-.11604,-.19054);
Assert(DockHull.MovingOffPort(recordedPivot,y*76,y,0,true),"recorded initial port contact");
Assert(!DockHull.MovingOffPort(recordedPivot,y*76,y,.001,true),"a new hit ahead");
Assert(!DockHull.MovingOffPort(recordedPivot,y*76,y,0),"pre-release");
Assert(!DockHull.MovingOffPort(recordedPivot,-y*76,y,0,true),"return into receiver");
Assert(!DockHull.MovingOffPort(recordedPivot,x*76,y,0,true),"sideways");
Assert(!DockHull.MovingOffPort(y*.31,y*76,y,0,true),"excess distance");
Console.WriteLine("PASS drift, timeout, invalid gyro, fresh frames, existing contact only");
const double g=9.81,net=21.94,weak=10.78;
var axisList=new[]{x,y,z,-x,-y,-z};
double directional=0;
foreach(var up in axisList)
{
    var all=new Vector3D(weak,weak,weak);
    var plus=all+new Vector3D(Math.Max(up.X,0),Math.Max(up.Y,0),Math.Max(up.Z,0))*(net+g-weak);
    var minus=all+new Vector3D(Math.Max(-up.X,0),Math.Max(-up.Y,0),Math.Max(-up.Z,0))*(net+g-weak);
    var lift=new HoverLift(plus,minus,g);
    var model=DescentBrake.From(lift,new HoverLift(plus*1.2,minus*1.2,g));
    var aim=model.BestAxis(-up);
    Assert(aim==up,"wrong sign on braking axis");
    var flip=lift.Plan(-up,aim);
    Assert(flip.Valid && flip.Via!=null && lift.SafeArc(-up,flip.Aim) && lift.SafeArc(flip.Aim,up),"no verified flip");
    directional=model.Available(up,up,up,g);
    Assert(directional>10 && directional<=net*.5,"brake budget");
    Assert(model.Available(-up,up,up,g)<.5,"cannot assume other side");
    Assert(model.Available(up,-up,up,g)==0,"overlap or unverified field");
    Assert(model.Available(Vector3D.Zero,up,up,g)==0,"unknown travel direction");
    Assert(DescentBrake.From(lift,new HoverLift(all,all,g)).Available(up,up,up,g)<.5,"weaker dampeners");
    Assert(DescentBrake.StraightArrival(-up*5000,-up*5300,-up),"clear final leg");
    Assert(!DescentBrake.StraightArrival(up*80,-up*100,-up),"turn around");
    Assert(!DescentBrake.StraightArrival(-up*700,-up*900,up),"crossing a ridge");
    foreach(var lateral in axisList.Where(a=>Vector3D.Dot(a,up)==0))
    {
        Assert(!DescentBrake.StraightArrival(-up*70,-up*400+100*lateral,-up),"sharp corner");
        var oblique=Vector3D.Normalize(up+.25*lateral);
        Assert(model.Available(oblique,up,up,g)>0,"slightly oblique descent");
    }
}
Console.WriteLine("PASS six signed axes, thrust loss, off-axis and reversed courses");
var old=new FlightPlan.Envelope((weak-g)*.5,(weak-g)*.5,0);
var plan=new FlightPlan.Envelope(directional,directional,0);
Console.WriteLine($"20 km comparison {old.Speed(20000,300,true):F1} to {plan.Speed(20000,300,true):F1} m/s");
Assert(plan.Speed(20000,300,true)==300 && old.Speed(20000,300,true)<145,"cruise preservation");
int flights=0;
foreach(double limit in new[]{5,30,100,300})
foreach(double hover in new[]{250,393.5})
foreach(double hz in new[]{30,60,120})
{
    double altitude=20000, speed=limit, threshold=0, minimum=double.MaxValue;
    int ticks=0; bool verified=false; double prev=speed;
    while (altitude-hover>3 && ticks++<5000*hz)
    {
        double checkpoint=altitude-717;
        if(!verified && checkpoint<=8000) verified=DescentBrake.StraightArrival(-y*checkpoint,-y*(altitude-hover),-y);
        double distance=altitude-hover;
        double requested=plan.Speed(verified?distance:checkpoint,limit,verified);
        if(threshold==0 && requested<limit-.01) threshold=distance;
        if(altitude>600 && altitude<820) minimum=Math.Min(minimum,speed);
        Assert(requested<=limit && requested>=0,"speed setting");
        double command=FlightGuidance.Drive(-y,-y*speed,requested).Y;
        speed=Math.Max(0,speed-Math.Clamp(command,-weak,net)/hz);
        Assert(speed<=prev+.01,"unnecessary reacceleration");prev=speed;
        Assert(FlightPlan.StopSweep(speed,directional)<distance+hover-90,"terrain in brake sweep");
        altitude-=speed/hz;
    }
    Assert(altitude>=hover && altitude-hover<=3 && speed<=1.1,"missed hover");
    if(limit==300)Assert(threshold>4000 && threshold<5500 && minimum>40,"late braking or checkpoint stop");
    if(hz==60 && limit==300) Console.WriteLine($"300 m/s profile · target {hover} m, braking starts {threshold:F0} m before target, waypoint band minimum {minimum:F1} m/s, handoff {altitude:F1} m at {speed:F2} m/s");
    flights++;
}
Console.WriteLine($"PASS {flights} controlled descents (straight-line estimates, no game physics)");

// Regression from the 1.6.18 test flight. The last GPS leg was ~22 degrees
// off radial. During the last four seconds the gyro gate flickered.
var course=Vector3D.Normalize(-.926*y+.377*x);
Assert(DescentBrake.Descending(course,-y),"recorded oblique descent excluded");
Assert(!DescentBrake.Descending(x,-y) && !DescentBrake.Descending(y,-y),"climb/level flight");
Assert(DescentBrake.StraightArrival(course*7800,course*7800-y*323,-y),"clear oblique path");
Assert(!DescentBrake.StraightArrival(course*130,course*130-y*323,-y),"unsafe shortcut");
var latch=new DescentStability();
var changes=new (int Tick, bool Quiet)[]{(0,true),(149,false),(3654,true),
    (3670,false),(3686,true),(3703,false),(3720,true),(3736,false)};
foreach (var frame in changes)
    Assert(!latch.Observe(frame.Tick,frame.Quiet,0),"short pulse gave extra thrust");
var seen=changes.Length;
latch=default;
for(int i=0;i<800;i+=16) Assert(!latch.Observe(i,true,0),"premature directional boost");
Assert(latch.Observe(800,true,0),"steady heading should allow braking credit");
Assert(latch.Observe(815,true,.015*.015),"hysteresis");
Assert(!latch.Observe(830,true,.021*.021),"unsafe rotation");
for(int i=846;i<2500;i+=16) Assert(!latch.Observe(i,true,i%32==14?.00042:0),"chatter");
Assert(!latch.Observe(2510,true,double.NaN),"invalid gyro");
for(int i=2600;i<=3600;i+=20) latch.Observe(i,true,0);
Assert(latch.Ready && !latch.Observe(4000,true,0),"stale sample");
Assert(!latch.Observe(4010,false,0),"missed sensor");
double conservative=.49;
foreach(var (v,distance) in new[]{(2.6,328.61),(15.4,274.0),(16.4,270.0)})
{
    double fallback=FlightPlan.ApproachSpeed(distance,conservative);
    double limit=DescentBrake.ApproachLimit(66.54,v,distance,fallback);
    Assert(limit<=Math.Max(v,fallback) && limit<17 && FlightPlan.StopSweep(limit,conservative) < distance+45,"unexpected final sprint");
}
Assert(!DescentBrake.WorthTurning(300,300,30000,1,10,.8),"turn at cruise");
Assert(!DescentBrake.WorthTurning(140,138,29000,1,10,.8),"turn while on profile");
Assert(!DescentBrake.WorthTurning(50,10,500,2,10,1),"insufficient roll clearance");
Assert(!DescentBrake.WorthTurning(50,10,20000,9,10,2),"insufficient benefit");
Assert(DescentBrake.WorthTurning(100,30,7000,2,10,1),"urgent brake in open space");
Console.WriteLine($"PASS simulated 22° approach geometry, {seen} changing estimates, tight turns, settling, late speed limits, travel facing and urgent braking");
var realistic=new DescentBrake(new Vector3D(weak,weak,31.75),new Vector3D(weak,weak,weak));
var localUp=new Vector3D(.377,0,.926);
localUp=Vector3D.Normalize(localUp);
var measured=realistic.Available(z,localUp,localUp,g);
Assert(measured>10 && FlightPlan.ApproachSpeed(20000,measured)>300,"forward braking");
Console.WriteLine($"PASS estimated forward reserve {measured:F2} m/s² · steady 20 km model allows 300 m/s");

