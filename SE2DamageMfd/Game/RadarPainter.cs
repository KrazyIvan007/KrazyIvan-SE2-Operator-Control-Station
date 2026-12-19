using System.Globalization;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Ocs.Lcd;
using Tint = Keen.VRage.Library.Mathematics.ColorSRGB;
using V = Keen.VRage.Library.Mathematics.Vector2;

namespace SE2DamageMfd.Game;

// Draw in LCD pixels using the same local axes as the desktop Radar. No
// screenshot, video conversion, disk-backed frames or extra contact discovery.
internal sealed partial class RadarPainter
{
    private static readonly Tint Surface = Rgb(0x010306), Plane = Rgb(0x040E18), Ring = Rgb(0x317A90),
        Axis = Rgb(0x193C50), Accent = Rgb(0x83E7FD), Ink = Rgb(0xDEF2FF);
    private readonly List<(float X, float Y, float W, float H)> labels = [];
    private readonly List<(V Point,Tint Color,string Text)> captions = [];
    private float width,height,unit,cx,cy,rx,ry;
    private int grids, ores;
    private static Tint Rgb(int n) => new((byte)(n >> 16),(byte)(n >> 8),(byte)n,(byte)255);

    private static Tint Color(LcdRadarView settings,string key,int fallback)
    {
        if (settings.Colors?.GetValueOrDefault(key) is { Length:7 or 9 } value && value[0]=='#' &&
            int.TryParse(value.AsSpan(value.Length-6), NumberStyles.HexNumber, CultureInfo.InvariantCulture,out int rgb))
            return Rgb(rgb);
        return Rgb(fallback);
    }

    internal int Draw(IDrawBatch batch, Font? font, int w, int h, LcdRadarView settings,
        RadarReport? radar,Frame frame,float phase)
    {
        if (w <= 0 || h <= 0) return 0;
        width=w; height=h;
        unit=Math.Max(.35f,Math.Min(w/512f,h/384f));
        cx=w*.5f; cy=h*.52f;
        rx=Math.Min(w*.45f,h*.81f); ry=Math.Min(h*.31f,rx*.5f);
        labels.Clear(); captions.Clear();
        grids=ores=0;
        Box(batch,0,0,w,h,Surface);
        V center=new(cx,cy);
        Ellipse(batch,center,rx,ry,Plane,0);
        Line(batch,new(cx-rx,cy),new(cx+rx,cy),Axis,unit);
        Line(batch,new(cx,cy-ry),new(cx,cy+ry),Axis,unit);
        for (int i=1;i<=4;i++)
            Ellipse(batch,center,rx*i/4,ry*i/4,i==4 ? Accent : Ring,(i==4?1.7f:1)*unit);
        float angle = MathF.Tau*phase;
        Line(batch,center,new(cx+rx*MathF.Cos(angle),cy+ry*MathF.Sin(angle)),Accent,1.6f*unit);
        if (radar != null)
        {
            // Paint important contacts last. Give them label priority in the reverse pass.
            for (int pass=0;pass<3;pass++)
            foreach (var contact in radar.Contacts)
            {
                bool ore=contact.Kind=="Ore";
                if ((contact.LockedTarget ? 2 : ore ? 0 : 1) != pass) continue;
                int kind=ore?8:contact.Relation switch { "Friendly"=>1, "Hostile"=>4, _=>2 };
                if (!contact.LockedTarget && ((settings.Contacts | 4) & kind)==0) continue;
                double x=contact.X*radar.Range,y=contact.Y*radar.Range,z=contact.Z*radar.Range;
                if (!double.IsFinite(x+y+z) || x*x+y*y+z*z > (double)settings.Range*settings.Range) continue;
                var color = contact.LockedTarget ? (contact.HasSeatedPlayer ? Color(settings,"LockedPlayer",0xFF52BD) : Color(settings,"Locked",0xFFE65B)) :
                    contact.HasSeatedPlayer ? Color(settings,"Player",0xC989FF) : kind switch
                    {
                        1=>Color(settings,"Friendly",0x76F5A6), 4=>Color(settings,"Hostile",0xFF6776),
                        8=>Color(settings,"Ore",0xDE8249), _=>Color(settings,"Neutral",0xEDF7FC)
                    };
                if (ore) ores++; else grids++;
                string? label=null;
                if (contact.LockedTarget || (settings.Details & kind)!=0)
                {
                    label=contact.Name;
                    if (!ore)
                    {
                        string size = contact.LengthMeters is >0 and var length ?
                            (length < 26 ? "S" : length < 90 ? "M" : "L") : "";
                        string players=contact.PlayerNames is {Length:>0} names ? " "+string.Join(", ",names) : "";
                        label=$"{label} {size}{(contact.Static==true?"-St":"-Sh")}{players}".Trim();
                    }
                }
                Mark(batch,x,y,z,settings.Range,ore?1:0,color,label,contact.LockedTarget);
            }
            if (settings.ShowRadio && settings.Frequencies is { Length:>0 } selected &&
                frame.Radio is { AntennaEnabled:true } radio)
                foreach (var contact in radio.Contacts)
                    if (selected.Contains(contact.Id))
                        Navigation(batch,radar,settings,contact.X,contact.Y,contact.Z,contact.Name,2);
            if (settings.ShowGps && frame.Gps is { } gps)
                foreach (var point in gps.Points)
                    if (point.Visible) Navigation(batch,radar,settings,point.X,point.Y,point.Z,point.Name,3);
        }
        Triangle(batch,center,8*unit,Surface);
        Triangle(batch,center,6*unit,Accent);
        if (font != null && font.EmSizePx>0)
        {
            float inset=Math.Max(w*.045f,15*unit);
            string title="RADAR   /   "+Distance(settings.Range);
            string speed=radar?.SpeedMetersPerSecond is double v && double.IsFinite(v) && v>=0 ? $"{v:0.0} m/s" : "— m/s";
            float titleWidth=font.MeasureString(title.AsSpan()).X*19/font.EmSizePx;
            float speedWidth=font.MeasureString(speed.AsSpan()).X*19/font.EmSizePx;
            float scale=Math.Min(unit,(w-2*inset)/(titleWidth+speedWidth+18));
            Text(batch,font,new(inset,15*unit),Accent,title,19*scale);
            Text(batch,font,new(w-inset-speedWidth*scale,15*unit),Ink,speed,19*scale);
            Text(batch,font,new(inset,h-35*unit),Ink,radar==null?"ACQUIRING":$"{grids} GRID{(grids==1?"":"S")}   /   {ores} ORE",15*unit);
            for(int i=captions.Count-1;i>=0 && labels.Count<14;i--)
                Caption(batch,font,captions[i]);
        }
        return grids+ores;
    }

    private static string Distance(double m) => m<1000 ? $"{m:0} m" : $"{m/1000:0.#} km";

    private void Navigation(IDrawBatch batch, RadarReport radar,LcdRadarView settings,
        double x,double y,double z,string name,int shape)
    {
        if (radar.Right==null || radar.Backward==null || radar.Up==null) return;
        x-=radar.WorldPosition.X; y-=radar.WorldPosition.Y; z-=radar.WorldPosition.Z;
        if (!double.IsFinite(x+y+z)) return;
        double Project(WorldPosition axis)=>x*axis.X+y*axis.Y+z*axis.Z;
        double right=Project(radar.Right), back=Project(radar.Backward);
        double range=Math.Max(settings.Range,Math.Sqrt(right*right+back*back));
        Mark(batch,right,back,Project(radar.Up),range,shape,shape==2?Rgb(0x35A8FF):Rgb(0xD6DCE4),
            $"{name}  {Distance(Math.Sqrt(x*x+y*y+z*z))}",false);
    }

    private void Mark(IDrawBatch batch,double x,double y,double z,double range,int shape,Tint color,string? caption,bool locked)
    {
        float px=cx+(float)(x/range)*rx, py=cy+(float)(y/range)*ry;
        float lift=(float)Math.Clamp(z/range,-1,1)*ry*1.7f;
        if (Math.Abs(lift)>.000001f) lift=MathF.CopySign(Math.Max(10*unit,Math.Abs(lift)),lift);
        float top=44*unit,bottom=height-42*unit;
        if (bottom <= top) return;
        float room=Math.Max(unit,lift>=0?py-top:bottom-py);
        float my=Math.Clamp(py-(shape==1?room*MathF.Tanh(lift/room):lift),top,bottom);
        V pos=new(px,my);
        if (MathF.Abs(my-py)>unit)
        {
            Line(batch,new(px,py),pos,color,unit);
            Box(batch,px-1.8f*unit,py-1.8f*unit,3.6f*unit,3.6f*unit,color);
        }
        float size=6*unit;
        if (locked) Ellipse(batch,pos,11*unit,11*unit,Accent,2*unit);
        switch (shape)
        {
            case 1: Ellipse(batch,pos,size,size,color,2*unit); break;
            case 2: Box(batch,px-size,my-size,2*size,2*size,color); break;
            case 3: Polygon(batch,[new(px,my-size),new(px+size,my),new(px,my+size),new(px-size,my)],color); break;
            default: Triangle(batch,pos,size,color); break;
        }
        if (!string.IsNullOrWhiteSpace(caption)) captions.Add((pos,color,caption));
    }

    private void Caption(IDrawBatch batch,Font font,(V Point,Tint Color,string Text) item)
    {
        float size=14*unit,pad=3*unit;
        string caption=item.Text.Replace('\n',' ').Replace('\r',' ');
        float max=width*.41f;
        int count=Math.Min(42,caption.Length);
        float length=font.MeasureString(caption.AsSpan(0,count)).X*size/font.EmSizePx;
        if (length>max) count=Math.Max(1,(int)(count*max/length)-1);
        if (count<caption.Length) caption=caption[..count]+"…";
        float w=font.MeasureString(caption.AsSpan()).X*size/font.EmSizePx+pad*2,h=size*1.5f;
        float left=item.Point.X+10*unit;
        if (left+w>width-pad) left=Math.Max(pad,item.Point.X-10*unit-w);
        float y=item.Point.Y-h*.5f;
        foreach(var box in labels)
            if (left<box.X+box.W && left+w>box.X && y<box.Y+box.H && y+h>box.Y) return;
        labels.Add((left,y,w,h));
        Box(batch,left,y,w,h,Surface);
        Text(batch,font,new(left+pad,y+pad),item.Color,caption,size);
    }

    private static void Text(IDrawBatch b,Font font,V pos,Tint ink,string text,float size) =>
        b.DrawSubstring(font,pos,ink,text.AsSpan(),size/font.EmSizePx,true,null);

    private static void Line(IDrawBatch b,V a,V c,Tint ink,float thickness) =>
        b.DrawLine(a,c,ink,Math.Max(1,thickness),default,1,true);

    private static void Triangle(IDrawBatch b,V p,float r,Tint color) =>
        Polygon(b,[new(p.X,p.Y-r),new(p.X+r*.86f,p.Y+r*.6f),new(p.X-r*.86f,p.Y+r*.6f)],color);

    private static void Box(IDrawBatch b,float x,float y,float w,float h,Tint color) =>
        Polygon(b,[new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h)],color);

    private static void Polygon(IDrawBatch b,ReadOnlySpan<V> points,Tint color)
    {
        Span<QuadraticBezier2> path=stackalloc QuadraticBezier2[points.Length];
        for(int i=0;i<points.Length;i++) path[i]=new(points[i],points[(i+1)%points.Length]);
        b.DrawFill(path,color,null,true);
    }

    private static void Ellipse(IDrawBatch b,V center,float x,float y,Tint color,float thickness)
    {
        Span<QuadraticBezier2> path=stackalloc QuadraticBezier2[12];
        BuildRing(path,center,x,y);
        if (thickness==0) b.DrawFill(path,color,null,true);
        else b.DrawPath(path,color,Math.Max(thickness,1),true);
    }

    internal static void BuildRing(Span<QuadraticBezier2> path,V center,float x,float y)
    {
        float step=MathF.Tau/path.Length;
        float tangent=1/MathF.Cos(step*.5f);
        V Point(float angle,float k=1) => new(center.X+x*k*MathF.Cos(angle),center.Y+y*k*MathF.Sin(angle));
        V first=Point(0),start=first;
        for(int i=0;i<path.Length;i++)
        {
            V end=i+1==path.Length ? first : Point((i+1)*step);
            path[i]=new() { From=start, To=end, Control=Point((i+.5f)*step,tangent) };
            start=end;
        }
    }
}
