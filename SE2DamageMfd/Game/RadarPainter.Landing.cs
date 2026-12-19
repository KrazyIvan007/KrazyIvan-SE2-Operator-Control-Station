using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Ocs.Lcd;
using Tint = Keen.VRage.Library.Mathematics.ColorSRGB;
using V = Keen.VRage.Library.Mathematics.Vector2;

namespace SE2DamageMfd.Game;

internal sealed partial class RadarPainter
{
    private static (string Status,LandingPair? Pair,bool Merged) LandingCue(LcdLandingView view,LandingReport? sample)
    {
        if (sample == null || (sample.SelectedConnectorId ?? "") != (view.ConnectorId ?? ""))
            return ("ACQUIRING",null,false);
        var pair = sample.Pair(view.ConnectorId,view.NamedOnly);
        if (pair == null || pair.Distance > view.Range)
            return (!sample.Complete ? "SCANNING" :
                !string.IsNullOrEmpty(view.ConnectorId) && sample.Connectors?.Any(c=>c.Id==view.ConnectorId) != true
                    ? "CONNECTOR UNAVAILABLE" : "NO TARGET IN RANGE",null,false);
        if (!double.IsFinite(pair.Distance+pair.Ahead+pair.Up+pair.Right+pair.Pitch+pair.Yaw+pair.Roll))
            return ("ACQUIRING",null,false);
        if (pair.Locked) return ("LOCKED",pair,true);
        if (pair.Ready && LcdLandingView.Aligned(pair.PrecisionReady,pair.Right,pair.Up,pair.Pitch,pair.Yaw,pair.Roll))
            return ("READY TO LOCK",pair,true);
        return (pair.Ahead < -.05 ? "TARGET BEHIND" :
            pair.Ready && view.HighlightLockable ? "[LOCKABLE]" : "ALIGN",pair,false);
    }

    internal string DrawLanding(IDrawBatch batch, Font? font, int w, int h, LcdLandingView view, LandingReport? sample)
    {
        if (w <= 0 || h <= 0) return "NO SURFACE";
        var (status,pair,merged) = LandingCue(view,sample);
        bool wide = w >= h*1.28f;
        float scale = Math.Min(w/(wide?512f:320f),h/(wide?270f:398f));
        float left = (w-scale*(wide?512:320))*.5f, top = (h-scale*(wide?270:398))*.5f;
        V P(float x,float y) => new(left+x*scale,top+y*scale);
        void Stroke(float x,float y,float x2,float y2,Tint color,float stroke=1.5f) =>
            Line(batch,P(x,y),P(x2,y2),color,stroke*scale);
        void Label(string text,float x,float y,float size,float max,Tint color)
        {
            if (font == null || font.EmSizePx <= 0 || text.Length==0) return;
            float length = font.MeasureString(text.AsSpan()).X/font.EmSizePx;
            if (!(length>0)) return;
            size = Math.Min(size,max/length);
            Text(batch,font,P(x-length*size/2,y),color,text,size*scale);
        }
        Box(batch,0,0,w,h,Surface);
        float mid = wide ? 149 : 160;
        const float baseline = 120;
        Label("LANDING ASSIST",86,8,15,145,Accent);
        Label($"{view.Range} m",wide?465:274,8,15,65,Ink);
        Stroke(13,32,wide?499:307,32,Axis);
        if (pair == null)
        {
            Label(status,wide?256:160,wide?115:170,21,285,Ink);
            Label(!string.IsNullOrEmpty(view.ConnectorId) ? "SELECTED CONNECTOR" :
                view.NamedOnly ? "PARKING CONNECTORS" : "AUTOMATIC",wide?256:160,wide?147:202,14,260,Accent);
            return status;
        }
        Tint ship = Rgb(Convert.ToInt32(view.ShipColor[1..],16));
        Tint target = Rgb(Convert.ToInt32(view.TargetColor[1..],16));
        Tint aligned = Rgb(Convert.ToInt32(view.AlignedColor[1..],16));
        Tint amber = Rgb(0xFFE04D);
        if (!merged && pair.Ready && view.HighlightLockable) ship = target = amber;
        void RingAt(float x,float y,float r,Tint color)
        {
            Ellipse(batch,P(x,y),r*scale,r*scale,color,2.5f*scale);
            Stroke(x-r-8,y,x+r+8,y,color);
            Stroke(x,y-r-8,x,y+r+8,color);
        }
        RingAt(mid,baseline,47,merged ? aligned : ship);
        if (!merged)
        {
            // Same relative axes and scale as the desktop crosshairs. Project
            // the rim in the target connector's plane, including the roll tick.
            double gain = 126 / Math.Max(.25,Math.Abs(pair.Ahead)*.6);
            float x = mid+(float)Math.Clamp(pair.Right*gain,-87,87);
            float y = baseline-(float)Math.Clamp(pair.Up*gain,-32,32);
            if (pair.Face is not { } face) RingAt(x,y,35,target);
            else
            {
                V Project(double a,double b)
                {
                    double depth = a*face.RightDepth+b*face.UpDepth;
                    double r = 35/(1+.24*depth);
                    return P(x+(float)(r*(a*face.RightX+b*face.UpX)),y-(float)(r*(a*face.RightY+b*face.UpY)));
                }
                var prior = Project(1,0);
                for (int i=1;i<=32;i++)
                {
                    double angle = i*Math.Tau/32;
                    var next = Project(Math.Cos(angle),Math.Sin(angle));
                    Line(batch,prior,next,target,2.2f*scale);
                    prior = next;
                }
                Line(batch,Project(-1.13,0),Project(1.13,0),target,1.4f*scale);
                Line(batch,Project(0,-1.13),Project(0,1.13),target,1.4f*scale);
                Line(batch,Project(-.13,1.08),Project(.13,1.08),target,3*scale);
            }
        }
        Label(status,mid,200,17,260,merged?aligned:pair.Ahead < -.05 || pair.Ready && view.HighlightLockable ? amber : Ink);
        Label($"{pair.Distance:0.00} m",mid,224,25,255,Ink);
        if (wide) Stroke(299,45,299,250,Axis);
        else Stroke(13,265,307,265,Axis);
        void Gauge(int index,string name,double degrees)
        {
            float x = wide ? 347 : 61+99*index;
            float y = wide ? 76+69*index : 307;
            Ellipse(batch,P(x,y),26*scale,26*scale,Ring,1.5f*scale);
            Stroke(x-19,y,x+19,y,Axis);
            Stroke(x,y-19,x,y+19,Axis);
            float amount = (float)Math.Clamp(degrees/45,-1,1)*19;
            float radians = (float)(degrees*Math.PI/180);
            float dx = index==2 ? 18*MathF.Sin(radians) : index==1 ? amount : 0;
            float dy = index==2 ? -18*MathF.Cos(radians) : index==0 ? -amount : 0;
            Ellipse(batch,P(x+dx,y+dy),4*scale,4*scale,merged?aligned:Accent,0);
            float labelX = wide ? 437 : x, labelY = wide ? y-22 : y+32;
            Label(name,labelX,labelY,13,80,Accent);
            Label(Math.Abs(degrees)<.05 ? "0°" : $"{degrees:+0.0;-0.0}°",labelX,labelY+17,20,wide?106:88,Ink);
        }
        Gauge(0,"PITCH",pair.Pitch);
        Gauge(1,"YAW",pair.Yaw);
        Gauge(2,"ROLL",pair.Roll);
        return status;
    }
}
