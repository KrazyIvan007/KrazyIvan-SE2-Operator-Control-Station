using System.Numerics;

namespace Ocs.Lcd;

// A 216-byte occupancy map, in pilot right, forward, up order. Unlike docking
// geometry this is only an orientation cue and is deliberately legible at km ranges.
internal sealed record TopoShip(byte[] Cells)
{
    private const int N = 12, Bytes = N*N*N/8;

    // One modest step per doubling of map zoom. A readable cue, never a
    // collision boundary. Docking geometry retains its actual scale.
    internal static double MarkerScale(double zoom) =>
        double.IsFinite(zoom) && zoom > 0 ? 1 + Math.Clamp(Math.Log2(zoom), -2, 6) / 9 : 1;

    internal static TopoShip Build(IEnumerable<(Vector3 Low, Vector3 High)> boxes,
        IEnumerable<(Vector3 A,Vector3 B,Vector3 C)>? triangles=null)
    {
        byte[] mask = new byte[Bytes];
        static int Cell(float x) => Math.Clamp((int)((x+.5f)*N),0,N-1);
        foreach (var (low,high) in boxes)
        {
            // Nudge faces inwards so two adjacent boxes share one boundary.
            var a = low + (high-low)*.001f;
            var b = high - (high-low)*.001f;
            for (int z=Cell(a.Z);z<=Cell(b.Z);z++)
            for (int y=Cell(a.Y);y<=Cell(b.Y);y++)
            for (int x=Cell(a.X);x<=Cell(b.X);x++)
            {
                int bit = x+N*(y+N*z);
                mask[bit/8] |= (byte)(1<<(bit%8));
            }
        }
        // Sample faces at half-cell spacing. Filling their bounding boxes
        // turns even a single diagonal pane into a solid rectangular block.
        if(triangles!=null)
        foreach(var (a,b,c) in triangles)
        {
            float length=MathF.Max(Vector3.Distance(a,b),MathF.Max(Vector3.Distance(a,c),Vector3.Distance(b,c)));
            if(!float.IsFinite(length)) continue;
            int steps=Math.Clamp((int)MathF.Ceiling(length*N*2),1,N*4);
            for(int i=0;i<=steps;i++)
            for(int j=0;j<=steps-i;j++)
            {
                Vector3 p=a+((b-a)*i+(c-a)*j)/steps;
                int bit=Cell(p.X)+N*(Cell(p.Y)+N*Cell(p.Z));
                mask[bit/8]|=(byte)(1<<(bit%8));
            }
        }
        return new(mask);
    }

    // A small generic spacecraft while waiting for the first complete block scan.
    private static readonly TopoShip Standby = Build([
        (new(-.10f,-.4f,-.08f),new(.10f,.5f,.08f)),
        (new(-.32f,-.36f,-.08f),new(.32f,-.1f,.05f)),
        (new(-.06f,-.32f,.05f),new(.06f,.08f,.19f))]);

    internal readonly record struct Panel(Vector2 A,Vector2 B,Vector2 C,Vector2 D,int Color,float Depth);

    internal sealed class View
    {
        private byte[]? last;
        private (double,double,double,double) angles;
        internal List<Panel> Faces { get; } = new();
        internal Vector2 Bow { get; private set; }

        internal bool Update(TopoShip? model,double yaw,double tilt,double pitch,double bank)
        {
            var cells=model?.Cells is {Length:Bytes} data ? data : Standby.Cells;
            var key=(yaw,tilt,pitch,bank);
            if (angles==key && last!=null && cells.AsSpan().SequenceEqual(last)) return false;
            last=cells;
            angles=key;
            Faces.Clear();
            // Rotate hull into the horizon frame, then around the orbit camera.
            var matrix=Matrix4x4.CreateRotationY((float)bank)*Matrix4x4.CreateRotationX((float)pitch)*
                Matrix4x4.CreateRotationZ((float)yaw)*Matrix4x4.CreateRotationX((float)tilt);
            Vector3[] axis=[Vector3.TransformNormal(Vector3.UnitX,matrix),
                Vector3.TransformNormal(Vector3.UnitY,matrix),Vector3.TransformNormal(Vector3.UnitZ,matrix)];
            static Vector2 Screen(Vector3 v) => new(v.X,-v.Z);
            Bow=Screen(axis[1]);
            int[] stride=[1,N,N*N];
            bool Occupied(int i) => (cells[i>>3] & (1<<(i&7)))!=0;
            for (int d=0;d<3;d++)
            {
                if (Math.Abs(axis[d].Y)<.00001f) continue;
                int s=axis[d].Y<0 ? 1 : -1, u=(d+1)%3, v=(d+2)%3;
                // Reserve warm hues for ore. Keep the belly and stern distinct
                // when orbiting under the ship or viewing it end-on.
                int color=d==2 ? (s>0 ? 0xF1F7FF : 0x709BFF) :
                    d==1 ? (s>0 ? 0xB3D4FF : 0x3556CD) : (s>0 ? 0x4877FF : 0x6594FF);
                // Only the three camera-facing sides can contribute. Merge
                // contiguous exposed cells into strips before sending to an LCD.
                for (int layer=0;layer<N;layer++)
                for (int j=0;j<N;j++)
                {
                    int row=layer*stride[d]+j*stride[v];
                    bool Exposed(int i)
                    {
                        int bit=row+i*stride[u];
                        return Occupied(bit) && (layer+s<0 || layer+s>=N || !Occupied(bit+s*stride[d]));
                    }
                    for (int i=0;i<N;)
                    {
                        if (!Exposed(i)) { i++; continue; }
                        int begin=i++;
                        while (i<N && Exposed(i)) i++;
                        var a=(axis[d]*(layer+(s>0?1:0)-N/2)+axis[u]*(begin-N/2)+axis[v]*(j-N/2))/N;
                        var b=a+axis[u]*((i-begin)/(float)N);
                        var h=axis[v]/N;
                        Faces.Add(new(Screen(a),Screen(b),Screen(b+h),Screen(a+h),color,(a.Y+b.Y+h.Y)*.5f));
                    }
                }
            }
            Faces.Sort(static (a,b)=>b.Depth.CompareTo(a.Depth));
            return true;
        }
    }
}
