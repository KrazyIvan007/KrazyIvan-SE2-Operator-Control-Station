using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Ocs.Lcd;
using Tint = Keen.VRage.Library.Mathematics.ColorSRGB;
using V = Keen.VRage.Library.Mathematics.Vector2;
using Point3 = SE2DamageMfd.Game.GroundStaticPoint;

namespace SE2DamageMfd.Game;

internal sealed partial class RadarPainter
{
    private static readonly Tint Port = Rgb(0x62FF93), Gold = Rgb(0xFFE65B);
    private static readonly int[] Relief = [0x14243B,0x16354E,0x184556,0x205B60,0x326F72,0x4C8388,0x719BA2,0x94B2BC];
    // Worker geometry and submitted sprites have independent budgets. Reserve room
    // for a full nearby hull even in dense terrain and adjoining station grids.
    private const int WorldFaces=12288, TotalFaces=WorldFaces+8192;
    private static readonly int[][] BoxFaces =
        [[0,1,3,2],[4,6,7,5],[0,4,5,1],[2,3,7,6],[0,2,6,4],[1,5,7,3]];
    private static readonly int[][] ShipColors =
        [[0xA9C4E1,0x829FC2,0x546D90],[0x75E0C3,0x49B9A4,0x327D74],[0x81BBE5,0x649BC4,0x3E719A]];

    private readonly record struct Vertex(V P, double Z, double H);
    private readonly record struct Face(Vertex A,Vertex B,Vertex C,Vertex D,int Count,Tint Ink,double Sort);
    private readonly record struct Symbol(V P,Tint Ink,bool Connector);
    private sealed class Scene
    {
        internal readonly TopoSurface Raster = new();
        internal readonly RockRaster Rocks = new();
        internal bool ShowRocks;
        internal readonly List<Face> Faces = new(768);
        internal readonly List<Symbol> Markers = new(64);
        internal int W,H,Interval;
        internal V? Ship,Target,Base;
        internal readonly TopoShip.View Hull = new();
        internal float MarkerScale;
        internal string Mode="",Title="",Status="";
        internal GroundFlight? Flight;
        internal bool Safe, Dock;
    }

    private Scene front = new(), back = new();
    private Task? projecting;
    internal string TopoMode => $"{front.Mode}, sprites {front.Raster.Count}";

    internal void DrawTopo(IDrawBatch batch,Font? font,int w,int h,LcdRadarView settings,
        LcdTopoView view,GroundRadarReport? report)
    {
        if (w<=0 || h<=0) return;
        // Only completed projections reach the render queue. Keep one job per LCD and
        // discard intermediate snapshots instead of building up latency.
        if (projecting is { IsCompleted:true } ready)
        {
            projecting = null;
            ready.GetAwaiter().GetResult();
            (front,back) = (back,front);
        }
        if (report != null && projecting == null)
        {
            var destination = back;
            projecting = Task.Run(() => ProjectScene(destination,w,h,settings,view,report));
        }
        PaintTopo(batch,font,w,h);
    }

    // Reuse the completed projection on a native repaint. Never schedule another scan or swap in a pending scene here.
    internal void PaintTopo(IDrawBatch batch,Font? font,int w,int h)
    {
        float u = Math.Max(.32f,Math.Min(w/512f,h/384f));
        Box(batch,0,0,w,h,Surface);
        if (front.W != w || front.H != h)
        {
            if (font is { EmSizePx: > 0 }) Text(batch,font,new(.05f*w,.45f*h),Accent,"ACQUIRING TOPO",18*u);
            return;
        }
        if (NativeLcdImages.SolidSprite() is { } sprite)
            front.Raster.Draw(batch,sprite);
        else if (font is { EmSizePx: > 0 })
            Text(batch,font,new(.05f*w,.45f*h),Accent,"LOADING MAP",18*u);
        float pulse=(Environment.TickCount64%1600)/1600f;
        if (front.Ship is { } p)
        {
            if (front.Dock)
            {
                if (front.Target is { } goal)
                {
                    Line(batch,p,goal,Port,1.5f*u);
                    Ellipse(batch,goal,8*u,8*u,Port,2*u);
                    Ellipse(batch,goal,3*u,3*u,Port,0);
                }
                Polygon(batch,[new(p.X,p.Y-6*u),new(p.X+6*u,p.Y),new(p.X,p.Y+6*u),new(p.X-6*u,p.Y)],Ink);
                Ellipse(batch,p,(11-4*pulse)*u,(11-4*pulse)*u,Port,u);
            }
            else
            {
                if (front.Base is { } bottom)
                {
                    Line(batch,bottom,p,Ink,u);
                    Ellipse(batch,bottom,4*u,2*u,Ink,u);
                }
                float unit=u*front.MarkerScale;
                V Point(System.Numerics.Vector2 v) => p+new V(v.X,v.Y)*(36*unit);
                V Edge(System.Numerics.Vector2 v) => p+new V(v.X,v.Y)*(40*unit);
                foreach (var face in front.Hull.Faces)
                    Polygon(batch,[Edge(face.A),Edge(face.B),Edge(face.C),Edge(face.D)],Surface);
                foreach (var face in front.Hull.Faces)
                    Polygon(batch,[Point(face.A),Point(face.B),Point(face.C),Point(face.D)],Rgb(face.Color));
                var bow=front.Hull.Bow;
                if (bow.Length()>.12f)
                {
                    V dir=new V(bow.X,bow.Y)*(unit/bow.Length());
                    V side=new(-dir.Y,dir.X);
                    Line(batch,p+dir*20-side*4,p+dir*25,Surface,4*u);
                    Line(batch,p+dir*20+side*4,p+dir*25,Surface,4*u);
                    Line(batch,p+dir*20-side*4,p+dir*25,Ink,2*u);
                    Line(batch,p+dir*20+side*4,p+dir*25,Ink,2*u);
                }
            }
        }
        Box(batch,0,0,w,40*u,Surface);
        Box(batch,0,h-38*u,w,38*u,Surface);
        if (font is not { EmSizePx: > 0 }) return;
        Text(batch,font,new(w*.045f,12*u),Accent,front.Title,18*u);
        if (front.Safe) Text(batch,font,new(w*.52f,14*u),Port,"(SAFE ZONE)",14*u);
        Text(batch,font,new(w*.045f,h-30*u),Ink,front.Status,15*u);
        if (front.Flight is { } flight)
        {
            Horizon(batch,flight,new(w-55*u,59*u),u);
            if (flight.GravityG is { } g && double.IsFinite(g) && g>0)
            {
                Box(batch,w-95*u,94*u,82*u,21*u,Plane);
                Text(batch,font,new(w-88*u,96*u),Ink,g<.01 ? "<0.01 g" : $"{g:0.00} g",14*u);
            }
        }
    }

    private static void Horizon(IDrawBatch b,GroundFlight attitude,V center,float u)
    {
        float r=32*u, roll=(float)((attitude.BankDegrees??0)*Math.PI/180);
        V dir=new(MathF.Cos(roll),-MathF.Sin(roll)), down=new(-dir.Y,dir.X);
        float offset=(float)Math.Clamp(attitude.PitchDegrees/45,-.93,.93);
        float span=MathF.Sqrt(1-offset*offset)*r;
        var point=center+down*(offset*r);
        Ellipse(b,center,r,r,Plane,0);
        Ellipse(b,center,r,r,Ring,1.5f*u);
        Line(b,point-dir*span,point+dir*span,Accent,2*u);
        Line(b,new(center.X-19*u,center.Y),new(center.X-5*u,center.Y),Gold,2*u);
        Line(b,new(center.X+5*u,center.Y),new(center.X+19*u,center.Y),Gold,2*u);
        Ellipse(b,center,2*u,2*u,Gold,0);
    }



    private static void ProjectScene(Scene scene,int w,int h,LcdRadarView settings,LcdTopoView view,GroundRadarReport data)
    {
        scene.Faces.Clear();
        scene.Markers.Clear();
        scene.Ship=scene.Target=scene.Base=null;
        scene.W=w; scene.H=h;
        scene.Safe=data.InSafeZone;
        var dock=data.Docking is { Range:>0 } d && view.ShowDock(d.Automatic) ? d : null;
        scene.Dock=dock!=null;
        bool planet=dock==null && data.Altitude.HasValue && data.Size is >=2 and <=33 && data.Heights.Length==data.Size*data.Size;
        scene.Mode=dock!=null ? (view.Manual ? "manual docking" : "auto docking") : planet ? "terrain" : "space";
        int meters=view.RangeFor(data is { Altitude:null, Flight:null });
        scene.Title=dock!=null ? $"DOCKING   /   {Distance(dock.Range)}" : $"TOPO   /   {Distance(meters)}";
        scene.Flight=dock==null ? data.Flight : null;
        scene.Interval=planet ? 20 : 3;
        var rocks=dock?.Voxels ?? (dock==null ? data.SpaceVoxels : null) ?? [];
        var grids=dock?.Grids ?? data.StaticGrids ?? [];
        double limit=dock?.Range ?? data.Range;
        double yaw=dock!=null ? view.DockYaw : view.Yaw+(planet?data.Heading:0);
        double tilt=dock!=null ? view.DockPitch : planet ? Math.Clamp(Math.Asin(.8)+view.Tilt,.34,Math.PI/2) :
            Math.Clamp(Math.Asin(.65)+view.Tilt,-Math.PI/2,Math.PI/2);
        double cos=Math.Cos(yaw),sin=Math.Sin(yaw),up=Math.Cos(tilt),depth=Math.Sin(tilt);
        double halfW=w*.45,halfH=h*.373;
        double scale=Math.Min(halfW,halfH)/Math.Max(1,limit);
        double spaceRange=Math.Min(meters,data.Range);
        if (!planet && dock==null) scale=view.MapZoom*Math.Min(halfW,halfH)/Math.Max(1,spaceRange);
        double low=double.PositiveInfinity,high=double.NegativeInfinity;
        void Height(double z) { if (double.IsFinite(z)) { low=Math.Min(low,z); high=Math.Max(high,z); } }
        if (planet)
        {
            foreach (var z in data.Heights) if (z.HasValue) Height(z.Value);
            depth=Math.Clamp(depth+Math.Clamp(data.Pitch,-.8,.8)*.09,.30,1);
            double extent=Math.Abs(cos)+Math.Abs(sin);
            scale=view.MapZoom*Math.Min(halfW,halfH/Math.Max(.45,depth+.10))/extent;
        }
        else foreach (var tile in rocks) foreach (var v in tile) Height(v.Elevation);
        if (!double.IsFinite(low)) low=high=0;
        double center=(low+high)/2,relief=Math.Max(planet?140:3,high-low);
        double altitude=data.GroundElevation+(data.Altitude??0);
        double lift=h*.35*up/Math.Max(relief,Math.Abs(altitude-center));
        double bank=planet?Math.Clamp(data.Roll,-.8,.8)*.14:0;

        void Fit(Point3? v)
        {
            if (v==null) return;
            double x=(v.X*cos-v.Y*sin)*limit,y=(v.X*sin+v.Y*cos)*limit*depth+v.Elevation*up;
            scale=Math.Min(scale,Math.Min(halfW/Math.Max(1,Math.Abs(x)),halfH/Math.Max(1,Math.Abs(y))));
        }
        if (dock!=null)
        {
            foreach (var v in dock.ShipBounds) Fit(v);
            Fit(dock.ShipConnector);
            Fit(dock.TargetConnector);
            scale*=view.Zoom;
        }
        double offsetX=0,offsetY=0;
        if (dock is { ShipConnector: { } ownPort, TargetConnector: { } otherPort } && view.Zoom>1)
        {
            double x=(ownPort.X+otherPort.X)*.5*limit, y=(ownPort.Y+otherPort.Y)*.5*limit;
            double height=(ownPort.Elevation+otherPort.Elevation)*.5;
            double factor=scale*(1-1/view.Zoom);
            offsetX=-(x*cos-y*sin)*factor;
            offsetY=((x*sin+y*cos)*depth+height*up)*factor;
        }
        Vertex Project(double x,double y,double z)
        {
            if (planet) { x-=data.ShipX; y-=data.ShipY; }
            double across=x*cos-y*sin, ahead=x*sin+y*cos;
            double dx=across*scale*(planet?1:limit);
            double dy=planet ? -ahead*depth*scale-(z-center)*lift : (-ahead*limit*depth-z*up)*scale;
            return new(new((float)(w*.5+dx-dy*bank+offsetX),(float)(h*.5+dy+dx*bank+offsetY)),ahead*limit*up-z*depth,z);
        }
        Vertex Map(Point3 v) => Project(v.X,v.Y,v.Elevation);
        scene.ShowRocks=!planet && (dock==null || dock.RockOrigin!=null) && data.Asteroids is {Length:>0};
        if (scene.ShowRocks)
        {
            double ratio=Math.Min(1,384d/Math.Max(w,h));
            var origin=dock?.RockOrigin is { } seat ? Map(seat).P : new V(w*.5f,h*.5f);
            scene.Rocks.Begin(Math.Clamp((int)(w*ratio),1,384),Math.Clamp((int)(h*ratio),1,384),
                origin.X*ratio,origin.Y*ratio,scale*ratio,dock == null ? spaceRange : Math.Min(dock.RockRadius,spaceRange),yaw,tilt,
                view.AsteroidStyle);
            foreach (var rock in data.Asteroids!) scene.Rocks.Add(rock.Points,rock.Indices,data.Range,rock.Partial);
        }
        bool Visible(V v) => v.X>=0 && v.X<=w && v.Y>=0 && v.Y<=h;
        void Add(Vertex a,Vertex b,Vertex c,Vertex last,int count,Tint ink,bool own=false)
        {
            if (!Visible(a.P) && !Visible(b.P) && !Visible(c.P) && !Visible(last.P) &&
                (Math.Min(Math.Min(a.P.X,b.P.X),Math.Min(c.P.X,last.P.X))>w ||
                 Math.Max(Math.Max(a.P.X,b.P.X),Math.Max(c.P.X,last.P.X))<0 ||
                 Math.Min(Math.Min(a.P.Y,b.P.Y),Math.Min(c.P.Y,last.P.Y))>h ||
                 Math.Max(Math.Max(a.P.Y,b.P.Y),Math.Max(c.P.Y,last.P.Y))<0)) return;
            float area=(b.P.X-a.P.X)*(c.P.Y-a.P.Y)-(c.P.X-a.P.X)*(b.P.Y-a.P.Y);
            if (!float.IsFinite(area) || Math.Abs(area)<.2 || scene.Faces.Count>=(own?TotalFaces:WorldFaces)) return;
            scene.Faces.Add(new(a,b,c,last,count,ink,
                (a.Z+b.Z+c.Z+(count==4?last.Z:0))/(count==4?4:3)-(own?1e7:0)));
        }
        void Terrain(Vertex a,Vertex b,Vertex c)
        {
            int band=(int)Math.Clamp((((a.H+b.H+c.H)/3-center)/relief+.5)*Relief.Length,0,Relief.Length-1);
            Add(a,b,c,c,0,Rgb(Relief[band]));
        }
        if (planet)
        {
            int size=data.Size;
            Span<Vertex> sampled=stackalloc Vertex[size*size];
            for (int i=0;i<sampled.Length;i++)
                if (data.Heights[i] is { } z)
                    sampled[i]=Project(2d*(i%size)/(size-1)-1,1-2d*(i/size)/(size-1),z);
            for (int row=0;row<size-1;row++)
            for (int col=0;col<size-1;col++)
            {
                int a=row*size+col,b=a+1,c=a+size,d2=c+1;
                if (!data.Heights[b].HasValue || !data.Heights[c].HasValue) continue;
                if (data.Heights[a].HasValue) Terrain(sampled[a],sampled[b],sampled[c]);
                if (data.Heights[d2].HasValue) Terrain(sampled[b],sampled[d2],sampled[c]);
            }
            foreach (var t in data.Contacts)
            {
                var point=Project(t.X,t.Y,t.Elevation).P;
                if (!Visible(point) || scene.Markers.Count>=96) continue;
                int kind=t.Relation.ToUpperInvariant() switch
                {
                    "HOSTILE" or "ENEMY" or "ENEMIES"=>4,
                    "FRIENDLY" or "FRIEND" or "ALLIED" or "ALLY" or "OWNER" or "FACTIONSHARE"=>1,
                    _=>2
                };
                bool show=t.Kind switch
                {
                    "GPS"=>settings.ShowGps,
                    "Radio"=>settings.ShowRadio && t.Id!=null && settings.Frequencies?.Contains(t.Id)==true,
                    "TerrainOpening"=>true,
                    "Ore"=>(settings.Contacts&8)!=0,
                    _=>kind==4 || (settings.Contacts&kind)!=0
                };
                if (show) scene.Markers.Add(new(point,t.Kind switch
                {
                    "Ore"=>Gold,"Radio"=>Accent,"TerrainOpening"=>Rgb(0xDCACFC),"GPS"=>Ink,
                    _=>kind==4?Color(settings,"Hostile",0xFF6776):Ink
                },false));
            }
        }
        else foreach (var tile in rocks)
        {
            if (scene.Faces.Count>=3072) break;
            if (dock==null && spaceRange<limit && tile.Any(v=>
                (v.X*v.X+v.Y*v.Y)*limit*limit+v.Elevation*v.Elevation>spaceRange*spaceRange)) continue;
            if (tile.Length==3) Terrain(Map(tile[0]),Map(tile[1]),Map(tile[2]));
            else if (tile.Length==1 && scene.Markers.Count<48 && Visible(Map(tile[0]).P))
                scene.Markers.Add(new(Map(tile[0]).P,Ring,false));
        }

        if (!planet && dock==null && (settings.Contacts&8)!=0)
            foreach (var contact in data.Contacts)
            {
                if (contact.Kind!="Ore" || scene.Markers.Count>=96 ||
                    (contact.X*contact.X+contact.Y*contact.Y)*limit*limit+contact.Elevation*contact.Elevation>spaceRange*spaceRange) continue;
                var p=Project(contact.X,contact.Y,contact.Elevation).P;
                if (Visible(p)) scene.Markers.Add(new(p,contact.Relation=="Sample" ? Rgb(0xFFB84C) : Rgb(0x76FFAD),false));
            }

        void Part(Point3[] part,int type)
        {
            if (part.Length is not (3 or 8)) return;
            bool own=type==2;
            Tint Shade(int idx)
            {
                int rgb=ShipColors[type][idx];
                if (!own) return Rgb(rgb);
                return new((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,(byte)((100-view.Transparency)*255/100));
            }
            if (part.Length==3)
            {
                Vertex a=Map(part[0]),b=Map(part[1]),c=Map(part[2]);
                double slope=Math.Abs(a.H-b.H)+Math.Abs(a.H-c.H);
                Add(a,b,c,c,3,Shade(slope<.01?0:1),own);
                return;
            }
            Span<Vertex> corners=stackalloc Vertex[8];
            for (int i=0;i<8;i++) corners[i]=Map(part[i]);
            for (int i=0;i<6;i+=2)
            {
                // Draw the nearer of each pair of opposing faces.
                int[] pair=BoxFaces[i];
                int[] face=corners[pair[0]].Z+corners[pair[2]].Z <= corners[7-pair[0]].Z+corners[7-pair[2]].Z
                    ? pair : BoxFaces[i+1];
                Add(corners[face[0]],corners[face[1]],corners[face[2]],corners[face[3]],4,Shade(i/2),own);
            }
        }
        foreach (var grid in grids)
        {
            var parts=dock!=null && grid.DockingParts is { Length:>0 } detailed ? detailed : grid.Parts;
            int type=grid.Mobile?1:0;
            if (scene.Faces.Count<WorldFaces)
            {
                if (parts is not { Length:>0 } || parts.Length>WorldFaces-scene.Faces.Count)
                    Part(grid.Corners,type);
                else foreach (var part in parts)
                {
                    if (scene.Faces.Count>=WorldFaces) break;
                    Part(part,type);
                }
            }
            foreach (var connector in grid.Connectors)
            {
                var p=Map(connector).P;
                if (Visible(p) && scene.Markers.Count<180) scene.Markers.Add(new(p,Port,true));
            }
        }
        if (dock!=null)
        {
            if (view.Transparency<100)
            {
                if (dock.ShipParts.Length==0) Part(dock.ShipBounds,2);
                else foreach (var part in dock.ShipParts)
                {
                    if (scene.Faces.Count>=TotalFaces) break;
                    Part(part,2);
                }
            }
            scene.Status=view.Manual ? "MANUAL   /   3 m CONTOURS" : "AUTO   /   3 m CONTOURS";
            if (dock.ShipConnector is { } ship && dock.TargetConnector is { } target)
            {
                scene.Ship=Map(ship).P;
                scene.Target=Map(target).P;
                double dx=(ship.X-target.X)*limit,dy=(ship.Y-target.Y)*limit,dz=ship.Elevation-target.Elevation;
                scene.Status=$"{(view.Manual?"MANUAL":"AUTO")}   /   PORT DISTANCE   {Math.Sqrt(dx*dx+dy*dy+dz*dz):0.00} m";
            }
        }
        else
        {
            scene.MarkerScale=(float)TopoShip.MarkerScale(view.MapZoom);
            scene.Hull.Update(data.ShipModel,view.Yaw,tilt,
                planet ? (data.Flight?.PitchDegrees??0)*Math.PI/180 : 0,
                planet ? (data.Flight?.BankDegrees??0)*Math.PI/180 : 0);
            scene.Ship=planet ? Project(data.ShipX,data.ShipY,altitude).P : new(w*.5f,h*.5f);
            if (planet) scene.Base=Project(data.ShipX,data.ShipY,data.GroundElevation).P;
            scene.Status=planet ? $"{data.Altitude:0} m AGL   /   20 m" : scene.ShowRocks && float.IsFinite(scene.Rocks.Closest) ?
                $"SPACE   /   {(data.Asteroids![0].Partial ? "PARTIAL" : "SURFACE")} ~{scene.Rocks.Closest:N0} m" : $"SPACE   /   {grids.Length} GRIDS";
            if (scene.Flight is { } flight)
            {
                string roll=flight.BankDegrees.HasValue ? $"{flight.BankDegrees:+0;-0;0}°" : "—";
                string speed=flight.Speed.HasValue ? $"    {flight.Speed:0.0} m/s" : "";
                scene.Status=$"{(flight.Altitude.HasValue?$"{flight.Altitude:0} m AGL    ":"")}P {flight.PitchDegrees:+0;-0;0}°    B {roll}{speed}";
            }
        }
        scene.Faces.Sort(static (a,b)=>b.Sort.CompareTo(a.Sort));
        scene.Raster.Render(scene);
    }
}
