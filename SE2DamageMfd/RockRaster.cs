using System.Numerics;

namespace Ocs.Lcd;

// Identical orthographic projection and lighting on the desktop and cockpit.
// One depth buffer for the entire field keeps detached fragments separate.
internal sealed class RockRaster
{
    private int width,height,mode;
    private float sx,sy,scale,cs,sn,cp,sp,limit;
    private float[] z=[];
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
        double range,double yaw,double tilt,int style)
    {
        width=w; height=h; mode=style; sx=(float)cx; sy=(float)cy;
        scale=(float)pixelsPerMeter; limit=(float)range;
        cs=(float)Math.Cos(yaw); sn=(float)Math.Sin(yaw);
        cp=(float)Math.Cos(tilt); sp=(float)Math.Sin(tilt);
        if (Pixels.Length!=w*h) { Pixels=new int[w*h]; z=new float[w*h]; }
        Array.Clear(Pixels);
        Array.Fill(z,float.PositiveInfinity);
        Closest=float.PositiveInfinity;
    }

    internal void Add(float[] points, int[] indices, double feedRange, bool partial = false)
    {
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
            var normal=Vector3.Cross(p[b]-p[a],p[c]-p[a]);
            normals[a]+=normal; normals[b]+=normal; normals[c]+=normal;
        }
        for(int i=0;i<count;i++)
            if (normals[i].LengthSquared()>1e-12f) normals[i]=Vector3.Normalize(normals[i]);
        for(int k=0;k+2<indices.Length;k+=3)
            Draw(indices[k],indices[k+1],indices[k+2],k%6==0,partial);
    }

    private static float Length2(Vector3 d)=>MathF.Sqrt(d.X*d.X+d.Y*d.Y);
    private void Draw(int i,int j,int k,bool first,bool partial)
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
        float e0=Length2(c-b)*MathF.Abs(inverse);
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
            else if (mode==2)
            {
                // Exclude the internal diagonal of each surface-net quad.
                bool edge=t<.55f*e0 || ((first || partial) && v<.55f*e2) || ((!first || partial) && u<.55f*e1);
                light=edge ? .65f+light*.35f : light*.26f;
            }
            Pixels[ix]=Colors[Math.Clamp((int)(light*255),0,255)];
        }
    }
}
