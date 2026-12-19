using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using SE2Core;
using Tint = Keen.VRage.Library.Mathematics.ColorSRGB;
using Texture = Keen.VRage.Library.Utils.ResourceHandle<Keen.VRage.Core.Render.TextureAsset>;
using V = Keen.VRage.Library.Mathematics.Vector2;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    // A single, constant white texel source for the sprite batcher. No per-frame
    // texture upload, catalogue entry, game asset change or modification of a user image.
    private static readonly Guid SolidId = new("38bb3a88-1fa3-43f8-b3df-45cf0a3ca937");
    private static Texture? solid;
    private static long nextSolidAttempt;
    internal static ResourceHandle? SolidSprite()
    {
        if (solid.HasValue) return (ResourceHandle)solid.Value;
        if (Environment.TickCount64<nextSolidAttempt) return null;
        nextSolidAttempt=Environment.TickCount64+10000;
        try
        {
            const int side=4;
            string dir=Path.Combine(ImageDirectory,"Clips","Frames");
            string path=Path.Combine(dir,$"{SolidId:N}.dds");
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(dir);
                using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                using var writer = new BinaryWriter(stream);
                uint[] header = [0x20534444,124,0x100F,side,side,4*side,0,1,
                    0,0,0,0,0,0,0,0,0,0,0,32,4,0x30315844,0,0,0,0,0,0x1000,0,0,0,0,91,3,0,1,3];
                foreach (var field in header) writer.Write(field);
                for (int i=0;i<side*side;i++) writer.Write(uint.MaxValue);
            }
            if (ReadSize(path)!=(side,side) || Register(SolidId,videoFrame:true) is not { } texture)
                throw new InvalidDataException("Solid sprite did not register.");
            localImages[texture]=(side,side);
            try
            {
                if (!PrepareForDisplay(texture)) throw new InvalidOperationException("Sprite unavailable.");
                solid=texture;
                return (ResourceHandle)texture;
            }
            finally { localImages.TryRemove(texture,out _); }
        }
        catch (Exception e)
        {
            Log.Write($"LCD Topo sprite unavailable: {e.Message}");
            return null;
        }
    }
}

internal sealed partial class RadarPainter
{
    // SE2 stores every DrawFill in a finite curve/band page. A cave or a dense
    // grid can exhaust it. Composite faces on the worker and send the visible
    // colors as a bounded set of runs through the ordinary texture sprite batch.
    private sealed class TopoSurface
    {
        internal const int Budget=2304;
        private const int Side=384;
        private readonly Tint[] pixels = new Tint[Side*Side];
        private readonly int[] previous = new int[Side];
        private struct Run
        {
            internal int X,Y,End,Bottom;
            internal Tint Color;
        }
        private readonly Run[] runs=new Run[Budget];
        internal int Count;
        private int columns,rows;
        private float sx,sy;

        internal void Render(Scene scene)
        {
            float ratio=Math.Min(1f,Side/(float)Math.Max(scene.W,scene.H));
            columns=Math.Clamp((int)(scene.W*ratio),1,Side);
            rows=Math.Clamp((int)(scene.H*ratio),1,Side);
            sx=columns/(float)scene.W;
            sy=rows/(float)scene.H;
            Array.Clear(pixels,0,columns*rows);
            if (scene.ShowRocks && scene.Rocks.Pixels.Length==columns*rows)
            {
                // Quantize before packing so smooth shading stays inside the sprite budget.
                for (int i=0;i<columns*rows;i++)
                {
                    int color=scene.Rocks.Pixels[i];
                    if (color!=0) pixels[i]=Rgb(color & 0xF0F0F0);
                }
            }
            foreach (var f in scene.Faces)
            {
                Fill(f.A.P,f.B.P,f.C.P,f.Ink);
                if (f.Count==4) Fill(f.A.P,f.C.P,f.D.P,f.Ink);
                if (f.Count==0) Contour(f,scene.Interval);
            }
            foreach (var marker in scene.Markers)
            {
                var p=Grid(marker.P);
                int r=Math.Clamp(Math.Min(columns,rows)/80,2,5);
                for (int y=-r;y<=r;y++)
                for (int x=-r;x<=r;x++)
                {
                    int dx=(int)p.X+x,dy=(int)p.Y+y;
                    if ((uint)dx>=columns || (uint)dy>=rows || x*x+y*y>r*r) continue;
                    pixels[dy*columns+dx]=x*x+y*y>(r-1)*(r-1)?Surface:marker.Ink;
                }
            }
            // Keep the full view under pressure. Repack at a coarser spacing
            // rather than discarding the last rows or growing the command list.
            for (int step=1;!Pack(step);step*=2) { }
        }

        private V Grid(V p)=>new(p.X*sx,p.Y*sy);

        private void Fill(V a,V b,V c,Tint color)
        {
            a=Grid(a); b=Grid(b); c=Grid(c);
            if (a.Y>b.Y) (a,b)=(b,a);
            if (b.Y>c.Y) (b,c)=(c,b);
            if (a.Y>b.Y) (a,b)=(b,a);
            int start=Math.Clamp((int)MathF.Ceiling(a.Y-.5f),0,rows);
            int end=Math.Clamp((int)MathF.Ceiling(c.Y-.5f),0,rows);
            static float At(V p,V q,float y)=>p.X+(q.X-p.X)*((y-p.Y)/(q.Y-p.Y));
            for (int y=start;y<end;y++)
            {
                float line=y+.5f, x1=At(a,c,line), x2=line<b.Y ? At(a,b,line) : At(b,c,line);
                int left=Math.Clamp((int)MathF.Ceiling(Math.Min(x1,x2)-.5f),0,columns);
                int right=Math.Clamp((int)MathF.Ceiling(Math.Max(x1,x2)-.5f),0,columns);
                if (right>left) pixels.AsSpan(y*columns+left,right-left).Fill(color);
            }
        }

        private void Contour(Face f,int interval)
        {
            var a=f.A; var b=f.B; var c=f.C;
            if (a.H>b.H) (a,b)=(b,a);
            if (b.H>c.H) (b,c)=(c,b);
            if (a.H>b.H) (a,b)=(b,a);
            static V At(Vertex l,Vertex r,double z)=>l.P+(r.P-l.P)*(float)((z-l.H)/(r.H-l.H));
            double z=(Math.Floor(a.H/interval)+1)*interval;
            for (int n=0;n<6 && z<c.H;n++,z+=interval)
            {
                var p=Grid(At(a,c,z));
                var delta=Grid(z<=b.H?At(a,b,z):At(b,c,z))-p;
                int count=Math.Clamp((int)MathF.Ceiling(Math.Max(Math.Abs(delta.X),Math.Abs(delta.Y))),1,Side*2);
                for (int i=0;i<=count;i++)
                {
                    var q=p+delta*(i/(float)count);
                    if (q.X>=0 && q.X<columns && q.Y>=0 && q.Y<rows)
                        pixels[(int)q.Y*columns+(int)q.X]=Rgb(0x70B5BA);
                }
            }
        }

        private static bool Same(Tint a,Tint b)=>a.R==b.R && a.G==b.G && a.B==b.B && a.A==b.A;
        private bool Pack(int step)
        {
            Count=0;
            Array.Fill(previous,-1);
            for (int y=0;y<rows;y+=step)
            {
                for (int x=0;x<columns;)
                {
                    var color=pixels[y*columns+x];
                    int start=x;
                    do x+=step; while (x<columns && Same(pixels[y*columns+x],color));
                    if (color.A==0) continue;
                    int prior=previous[start];
                    if (prior>=0 && runs[prior].End==x && runs[prior].Bottom==y && Same(color,runs[prior].Color))
                        runs[prior].Bottom+=step;
                    else
                    {
                        if (Count>=Budget) return false;
                        previous[start]=Count;
                        runs[Count++]=new Run { X=start,Y=y,End=x,Bottom=y+step,Color=color };
                    }
                }
            }
            return true;
        }

        internal void Draw(IDrawBatch batch,ResourceHandle image)
        {
            for (int i=0;i<Count;i++)
            {
                ref readonly var r=ref runs[i];
                var bounds=new BoundingBox2(new(MathF.Round(r.X/sx),MathF.Round(r.Y/sy)),
                    new(MathF.Round(Math.Min(columns,r.End)/sx),MathF.Round(Math.Min(rows,r.Bottom)/sy)));
                batch.DrawImage(image,bounds,r.Color,true,null,null);
            }
        }
    }
}
