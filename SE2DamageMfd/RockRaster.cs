using System.Numerics;

namespace Ocs.Lcd;

// Identical orthographic projection and lighting on the desktop and cockpit.
// One depth buffer for the entire field keeps detached fragments separate.
internal sealed class RockRaster
{
    private int width,height,mode;
    private float sx,sy,scale,cs,sn,cp,sp,limit;
    private float[] z=[];
    // Only the interactive map needs to retain a per-pixel target. Zero means sky.
    private byte[] picks=[];
    private bool picking;
    private byte body;
    internal int Pick(double x, double y)
    {
        if (!picking || x < 0 || y < 0 || x >= 1 || y >= 1 || !double.IsFinite(x+y)) return -1;
        return picks[(int)(y*height)*width + (int)(x*width)] - 1;
    }
    internal double? DepthAt(double x,double y) =>
        Pick(x,y)>=0 && scale>0 ? z[(int)(y*height)*width+(int)(x*width)]/scale : null;

    // Read the final picking buffer so a closer body can occlude the selected
    // one. This also accounts for the range clip and the wireframe depth pass.
    internal (int X, int Y, int Width, int Height)? VisibleBounds(int id)
    {
        if (!picking || id is <0 or >=255) return null;
        byte value=(byte)(id+1);
        int left=width,top=height,right=-1,bottom=-1;
        for (int y=0;y<height;y++)
        {
            var row=picks.AsSpan(y*width,width);
            int first=row.IndexOf(value);
            if (first<0) continue;
            left=Math.Min(left,first);
            right=Math.Max(right,row.LastIndexOf(value));
            top=Math.Min(top,y);
            bottom=y;
        }
        return right<0 ? null : (left,top,right-left+1,bottom-top+1);
    }
    private Vector3[] p=[], normals=[];
    private float[] elevations=[];
    internal int[] Pixels {get;private set;}=[];
    internal float Closest {get;private set;}
    internal static readonly int[] Colors=Enumerable.Range(0,256).Select(i=>
    {
        float l=i/255f;
        int r=(int)(46+186*l),g=(int)(50+192*l),b=Math.Min(255,(int)(91+190*l));
        return (255<<24)|(r<<16)|(g<<8)|b;
    }).ToArray();

    internal void Begin(int w,int h,double cx,double cy,double pixelsPerMeter,
        double range,double yaw,double tilt,int style,bool enablePicking=false)
    {
        width=w; height=h; mode=style; sx=(float)cx; sy=(float)cy;
        scale=(float)pixelsPerMeter; limit=(float)range;
        cs=(float)Math.Cos(yaw); sn=(float)Math.Sin(yaw);
        cp=(float)Math.Cos(tilt); sp=(float)Math.Sin(tilt);
        if (Pixels.Length!=w*h) { Pixels=new int[w*h]; z=new float[w*h]; }
        picking=enablePicking;
        if (picking)
        {
            if (picks.Length!=w*h) picks=new byte[w*h];
            else Array.Clear(picks);
        }
        Array.Clear(Pixels);
        Array.Fill(z,float.PositiveInfinity);
        Closest=float.PositiveInfinity;
    }

    // Optional per-vertex signal and stone shading for the detailed scan only.
    internal sealed record SurfaceTint(Vector2[] Values, int[] Palette);
    internal void Add(float[] points, int[] indices, double feedRange, bool partial = false, int id = -1,
        SurfaceTint? tint = null)
    {
        body=id is >=0 and <255 ? (byte)(id+1) : (byte)0;
        int count=points.Length/3;
        if (count==0 || count>65536 || indices.Length>500000) return;
        if (p.Length<count)
        {
            p=new Vector3[count]; normals=new Vector3[count]; elevations=new float[count];
        }
        Array.Clear(normals,0,count);
        float range=(float)feedRange;
        bool visible=false;
        for(int i=0;i<count;i++)
        {
            float x=points[3*i]*range,y=points[3*i+1]*range,h=points[3*i+2];
            float d=x*x+y*y+h*h;
            if (!float.IsFinite(d)) return;
            if (d<=limit*limit) { visible=true; Closest=Math.Min(Closest,MathF.Sqrt(d)); }
            float ahead=x*sn+y*cs;
            p[i]=new(sx+(x*cs-y*sn)*scale,sy-(ahead*sp+h*cp)*scale,(ahead*cp-h*sp)*scale);
            elevations[i]=h;
        }
        if (!visible) return;
        for(int k=0;k+2<indices.Length;k+=3)
        {
            int a=indices[k],b=indices[k+1],c=indices[k+2];
            if ((uint)a>=count || (uint)b>=count || (uint)c>=count) return;
            if (mode==2)
            {
                Wire(p[a],p[b]); Wire(p[b],p[c]); Wire(p[c],p[a]);
                continue;
            }
            var normal=Vector3.Cross(p[b]-p[a],p[c]-p[a]);
            normals[a]+=normal; normals[b]+=normal; normals[c]+=normal;
        }
        if (mode==2 && !picking) return;
        if (mode!=2)
            for(int i=0;i<count;i++)
                if (normals[i].LengthSquared()>1e-12f) normals[i]=Vector3.Normalize(normals[i]);
        if (tint!=null && (tint.Values.Length!=count || tint.Palette.Length!=65536)) tint=null;
        for(int k=0;k+2<indices.Length;k+=3)
            Draw(indices[k],indices[k+1],indices[k+2],tint);
    }

    private static float Length2(Vector3 d)=>MathF.Sqrt(d.X*d.X+d.Y*d.Y);
    // The website strokes every triangle, including the back shell, with
    // translucent 0.8 px lines. Blend subpixel coverage, retaining a separate
    // depth pass for selection through the empty space between strands.
    private void Wire(Vector3 a,Vector3 b)
    {
        bool steep=Math.Abs(b.Y-a.Y)>Math.Abs(b.X-a.X);
        if (steep) { a=new(a.Y,a.X,a.Z); b=new(b.Y,b.X,b.Z); }
        if (a.X>b.X) (a,b)=(b,a);
        float span=b.X-a.X;
        if (span<1e-5f) return;
        int start=Math.Max(0,(int)MathF.Floor(a.X));
        int end=Math.Min((steep?height:width)-1,(int)MathF.Floor(b.X));
        float slope=(b.Y-a.Y)/span;
        float opacity=.8f*(43f/255)*MathF.Sqrt(1+slope*slope);
        float radius=limit*scale;
        for (int i=start;i<=end;i++)
        {
            float t=Math.Clamp((i+.5f-a.X)/span,0,1);
            float y=a.Y+t*(b.Y-a.Y)-.5f;
            float h=a.Z+t*(b.Z-a.Z);
            float x0=i+.5f-(steep?sy:sx), y0=y+.5f-(steep?sx:sy);
            if (x0*x0+y0*y0+h*h>radius*radius) continue;
            int j=(int)MathF.Floor(y);
            float ink=opacity*(Math.Min(i+1,b.X)-Math.Max(i,a.X));
            Blend(i,j,h,ink*(1-(y-j)));
            Blend(i,j+1,h,ink*(y-j));
        }

        void Blend(int i,int j,float h,float alpha)
        {
            int x=steep?j:i,y=steep?i:j;
            if ((uint)x>=width || (uint)y>=height || alpha<=0) return;
            int ix=y*width+x;
            // The cockpit raster packs opaque colors. Composite onto the dark
            // display surface here to use the same line weights in both views.
            int color=Pixels[ix]==0 ? 0x0d1824 : Pixels[ix];
            int BlendChannel(int shift,int target)
            {
                int value=(color>>shift)&255;
                return (int)(value+(target-value)*alpha+.5f);
            }
            Pixels[ix]=unchecked((int)0xff000000) | (BlendChannel(16,168)<<16) |
                (BlendChannel(8,189)<<8) | BlendChannel(0,224);
            if (picking && h<z[ix]) { z[ix]=h; picks[ix]=body; }
        }
    }

    private void Draw(int i,int j,int k,SurfaceTint? tint)
    {
        var a=p[i]; var b=p[j]; var c=p[k];
        var ab=b-a; var ac=c-a;
        float area=ab.X*ac.Y-ab.Y*ac.X;
        if (MathF.Abs(area)<.0001f) return;
        int left=Math.Max(0,(int)MathF.Floor(Math.Min(a.X,Math.Min(b.X,c.X))));
        int right=Math.Min(width-1,(int)MathF.Ceiling(Math.Max(a.X,Math.Max(b.X,c.X))));
        int top=Math.Max(0,(int)MathF.Floor(Math.Min(a.Y,Math.Min(b.Y,c.Y))));
        int bottom=Math.Min(height-1,(int)MathF.Ceiling(Math.Max(a.Y,Math.Max(b.Y,c.Y))));
        float inverse=1/area;
        float e1=Length2(ac)*MathF.Abs(inverse);
        float e2=Length2(ab)*MathF.Abs(inverse);
        for(int y=top;y<=bottom;y++)
        for(int x=left;x<=right;x++)
        {
            float u=((x+.5f-a.X)*ac.Y-(y+.5f-a.Y)*ac.X)*inverse;
            float v=(ab.X*(y+.5f-a.Y)-ab.Y*(x+.5f-a.X))*inverse;
            float t=1-u-v;
            if (u<-.00001f || v<-.00001f || t<-.00001f) continue;
            int ix=y*width+x;
            float depth=a.Z+u*ab.Z+v*ac.Z;
            if (depth>=z[ix]) continue;
            float dx=x+.5f-sx,dy=y+.5f-sy;
            if (dx*dx+dy*dy+depth*depth>limit*limit*scale*scale) continue;
            z[ix]=depth;
            if (picking) picks[ix]=body;
            if (mode==2) continue;
            var n=normals[i]*t+normals[j]*u+normals[k]*v;
            if (n.LengthSquared()<1e-9f) n=Vector3.UnitZ;
            n=Vector3.Normalize(n);
            if(n.Z>0) n=-n;
            float rim=1+n.Z;
            float light=.12f+.64f*Math.Max(0,-.45f*n.X-.63f*n.Y-.63f*n.Z)
                +.36f*rim*rim+.07f*n.X;
            if (mode==1)
            {
                float h=t*elevations[i]+u*elevations[j]+v*elevations[k];
                float step=Math.Max(1,limit*.03f);
                float band=MathF.Abs(h/step-MathF.Round(h/step));
                // Keep contour lines legible on small surfaces at wide detection ranges.
                float span=MathF.Abs(elevations[j]-elevations[i])*e1 + MathF.Abs(elevations[k]-elevations[i])*e2;
                float line=Math.Max(0,1-band/Math.Clamp(.75f*span/step,.055f,.23f));
                light=light*.77f+.56f*line;
            }
            if (tint!=null)
            {
                var values=tint.Values;
                var color=values[i]*t+values[j]*u+values[k]*v;
                int strength=Math.Clamp((int)(color.X*255),0,255);
                int shade=Math.Clamp((int)((light+color.Y)*255),0,255);
                Pixels[ix]=tint.Palette[(strength<<8)+shade];
            }
            else Pixels[ix]=Colors[Math.Clamp((int)(light*255),0,255)];
        }
    }
}
