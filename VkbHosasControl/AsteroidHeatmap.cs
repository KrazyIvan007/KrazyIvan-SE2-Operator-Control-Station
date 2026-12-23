using System.Numerics;
using Ocs.Lcd;

namespace VkbHosasControl;

// A detail scan is a snapshot. Build the field once in model space so it
// stays attached to the same rock through zoom, orbit and style changes.
internal sealed class AsteroidHeatmap
{
    internal readonly record struct Reading(Vector3 Position,float? OreFraction);
    internal RockRaster.SurfaceTint Surface { get; }
    internal Vector3[] Anchors { get; }
    private static readonly int[] Palette=BuildPalette();

    internal AsteroidHeatmap(float[] points,int[] indices,double extent,Reading[] readings)
    {
        int count=points.Length/3;
        var values=new Vector2[count];
        Surface=new(values,Palette);
        Anchors=new Vector3[readings.Length];
        if (count==0 || count>65536 || indices.Length>500000 || !double.IsFinite(extent) || extent<=0) return;
        var positions=new Vector3[count];
        for(int i=0;i<count;i++)
        {
            var p=new Vector3(points[3*i],points[3*i+1],(float)(points[3*i+2]/extent));
            positions[i]=p;
            // Small variations in the stone's lightness never affect the ore signal.
            values[i].Y=.042f*MathF.Sin(13*p.X+8*p.Y-17*p.Z)+.029f*MathF.Cos(35*p.Z+27*p.X)
                +.024f*MathF.Sin(59*p.Y-41*p.X+43*p.Z);
        }
        if (readings.Length==0) return;

        // Follow existing edges only. A deposit must not light a separate
        // moonlet or jump through a gap in a concave surface.
        var adjacent=new List<int>?[count];
        for(int k=0;k+2<indices.Length;k+=3)
        for(int j=0;j<3;j++)
        {
            int a=indices[k+j],b=indices[k+(j+1)%3];
            if ((uint)a>=count || (uint)b>=count) return;
            (adjacent[a]??=[]).Add(b);
            (adjacent[b]??=[]).Add(a);
        }
        var contacts=new float[count];
        var seen=new HashSet<Vector3>();
        var distance=new float[count];
        var queue=new PriorityQueue<int,float>();
        bool measured=readings.Any(r=>r.OreFraction is >=0 and <=1);
        const float radius=.43f;
        for(int n=0;n<readings.Length;n++)
        {
            var reading=readings[n];
            int anchor=-1;
            float best=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                if (adjacent[i]==null) continue;
                float d=Vector3.DistanceSquared(positions[i],reading.Position);
                if (d<best) { best=d; anchor=i; }
            }
            if (anchor<0) continue;
            Anchors[n]=positions[anchor];
            bool sampled=reading.OreFraction is >=0 and <=1;
            if (!sampled && (measured || !seen.Add(reading.Position))) continue;
            float peak=sampled ? MathF.Sqrt(reading.OreFraction.GetValueOrDefault()) : 1f/3;
            Array.Fill(distance,float.PositiveInfinity);
            distance[anchor]=0;
            queue.Enqueue(anchor,0);
            while(queue.TryDequeue(out int i,out float d))
            {
                if (d>distance[i]) continue;
                float fade=1-d*d/(radius*radius);
                float level=peak*fade*fade;
                // Detector contacts carry no material fraction. Show overlapping
                // signals separately, never add a detection to its own sample.
                if (!sampled) level=contacts[i]=Math.Min(1,contacts[i]+level);
                values[i].X=Math.Max(values[i].X,level);
                foreach(int next in adjacent[i]!)
                {
                    float step=d+Vector3.Distance(positions[i],positions[next]);
                    if (step>=radius || step>=distance[next]) continue;
                    distance[next]=step;
                    queue.Enqueue(next,step);
                }
            }
        }
    }

    private static int[] BuildPalette()
    {
        var colors=new int[256*256];
        Vector3 green=new(53,229,121),yellow=new(255,223,61),red=new(255,55,38);
        for(int row=0;row<256;row++)
        {
            float signal=row/255f;
            var hot=signal<.55f ? Vector3.Lerp(green,yellow,Math.Clamp((signal-.33f)/.22f,0,1))
                : Vector3.Lerp(yellow,red,Math.Clamp((signal-.55f)/.30f,0,1));
            for(int column=0;column<256;column++)
            {
                float light=column/255f;
                var stone=Vector3.Lerp(new(46,40,39),new(242,224,201),light);
                var rgb=Vector3.Lerp(stone,hot*(.67f+.33f*light),Math.Min(1,signal/.21f));
                colors[(row<<8)+column]=unchecked((int)0xff000000)|((int)rgb.X<<16)|((int)rgb.Y<<8)|(int)rgb.Z;
            }
        }
        return colors;
    }
}
