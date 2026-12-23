namespace VkbHosasControl;

// Half-metre cells shared by the estimator, preview and SE2 clipboard builder.
// The first cell outside an equipment port is either a junction or the centre
// of a 3 x 3 x 1 adapter. Coordinates reference the installed vanilla variants.
internal sealed partial class GridFloorPlan
{
    internal const string Adapter="c77a5970-c51e-4e78-984b-9d9f10c4769e";
    internal static bool RoutePart(string id)=>id==Conveyor || id==Adapter;
    internal bool Overhead=>Plan.Overhead??Plan.Enclosed;
    internal int ServiceLevel=>Overhead ? Y-Rise-(Plan.Enclosed?2:1) : -1;
    internal string? RouteError;
    internal readonly record struct Mount(int X,int Y,int Z,string Port,bool Wide=false);
    internal readonly Dictionary<(int X,int Z),Mount> Ports=new();
    internal readonly HashSet<(int X,int Y,int Z)> Junctions=new();
    private readonly HashSet<(int X,int Y,int Z)> penetrations=new();
    internal int Adapters=>Ports.Values.Count(p=>p.Wide);
    internal IEnumerable<PlanBlock> AutoParts()
    {
        if(RouteError!=null)yield break;
        foreach(var (id,label,total) in new[]{(Conveyor,"Conveyor 0.5 m",Junctions.Count),(Adapter,"Conveyor adapter",Adapters)})
        {
            int missing=total-Plan.Blocks.Where(b=>b.Id==id).Sum(b=>b.Count);
            if(missing>0)yield return new(id,label,missing);
        }
    }

    internal static (int X,int Z) RotateOffset(int dx,int dz,int turn)=>turn switch
    {
        1=>(-dz,dx),2=>(-dx,-dz),3=>(dz,-dx),_=>(dx,dz)
    };
    private Mount? PortFor(Footprint e,Footprint[] equipment)
    {
        int x=e.X+e.L/2,z=e.Z+e.W/2;
        Mount Vertical(int dx,int height,int dz,string top,string bottom,bool wide)=>
            new(dx,Overhead?height+1:0,dz,Overhead?top:bottom,wide);
        // Round down to an entire service cell when centering a smaller model in a larger allowance.
        int Center(int origin,int span,int actual)=>origin+Math.Max(0,(span-actual)/2);
        // Rotate the actual prefab inside its allowance, then centre it using
        // the same whole-tile rounding as ProjectProjection.Locate.
        (int X,int Z) Port(int l,int w,int u,int v)
        {
            for(int i=0;i<e.Turn;i++) (u,v,l,w)=(w-1-v,u,w,l);
            return (Center(e.X,e.L,l)+u,Center(e.Z,e.W,w)+v);
        }
        Mount TopBottom(int l,int w,int u,int v,int height,string top,string bottom,bool wide)
        {
            var at=Port(l,w,u,v);
            return Vertical(at.X,height,at.Z,top,bottom,wide);
        }
        switch(e.Block.Id)
        {
            case "bd053051-8dac-460e-b207-069dedc2156b": // 0.5 m dock, rear port goes into the east wall
                return new(e.X-1,1,Center(e.Z,e.W,1),"SmallConveyor_Back_01");
            case "d52316f5-0b71-4088-bd18-f86ae3d77914": // Connector facing east. Keep the docking face clear.
                return Vertical(e.X,3,Center(e.Z,e.W,3)+1,"SmallConveyor_Top_01","SmallConveyor_Bottom_01",false);
            case "1639a863-106d-4007-82a4-c52d4df8505c": // The small cargo variant has side ports only.
                foreach(int side in new[]{-1,1})
                {
                    var at=Port(3,3,1+side*2,1);
                    if(!Rooms.Any(r=>r.Contains(at.X,at.Z)) ||
                        equipment.Any(b=>b.Key!=e.Key && b.Overlaps(at.X,at.Z,1,1)) ||
                        Ports.Values.Any(p=>p.X==at.X && p.Z==at.Z))continue;
                    return new(at.X,2,at.Z,side<0?"ConveyorLeft":"ConveyorRight");
                }
                return null;
            case "8650fd30-ad93-4e19-85b6-887c401a8111":
                return Vertical(Center(e.X,e.L,5)+2,5,Center(e.Z,e.W,5)+2,"ConveyorTop","ConveyorBottom",false);
            case "9c93effb-6b06-4dae-a762-f51633fa8245":
                return Vertical(Center(e.X,e.L,15)+7,15,Center(e.Z,e.W,15)+7,"ConveyorTop","ConveyorBottom",true);
            case "976f1eb3-1293-45c3-be3a-fd06755bac33":
                return TopBottom(5,10,2,7,10,"LargeConveyor_Top_01","LargeConveyor_Bottom_01",true);
            case "18b8c2c1-ca7f-4f20-8968-5fce39da6203":
                return TopBottom(10,10,7,7,15,"ConveyorTop","ConveyorBottom",true);
            case "54f38d97-9a6e-48ad-a036-beea022f77c3":
                return Vertical(Center(e.X,e.L,5)+2,5,Center(e.Z,e.W,5)+2,"ConveyorTop01","ConveyorBottom01",true);
            case "d5ed6f22-a376-4c48-adfb-ecb543b89775":
                return Vertical(Center(e.X,e.L,15)+7,15,Center(e.Z,e.W,15)+7,"LargeConveyor_Top_01","LargeConveyor_Bottom_01",true);
            default: return Vertical(x,Tiles(e.Block.Height),z,"","",false); // planning only, blocked by CopyIssue
        }
    }

    private void Connect()
    {
        const int limit=6000;
        int level=ServiceLevel,sign=Overhead?1:-1;
        var adapters=new HashSet<(int,int,int)>();
        var equipment=Equipment().ToArray();
        var points=equipment.Where(b=>!b.Block.Reserved && Pipe(b.Group)).OrderBy(b=>b.Group!="Cargo").ToArray();
        if(points.Length<2)return;
        foreach(var e in points)
        {
            if(PortFor(e,equipment) is not {} p)
            {
                RouteError=$"Leave at least 0.5 m beside {e.Block.Name} for a conveyor.";
                return;
            }
            if(p.Port=="SmallConveyor_Back_01" && !Plan.Enclosed &&
               equipment.Any(b=>p.X>=b.X && p.X<b.X+b.L && p.Z>=b.Z && p.Z<b.Z+b.W))
            {
                RouteError="Leave 0.5 m behind the small docking connector or use a 1.5 m connector.";
                return;
            }
            Ports.Add((e.X,e.Z),p);
            if(p.Wide)
            {
                for(int x=p.X-1;x<=p.X+1;x++)
                for(int z=p.Z-1;z<=p.Z+1;z++)
                    if(x<e.X || x>=e.X+e.L || z<e.Z || z>=e.Z+e.W || !adapters.Add((x,p.Y,z)))
                    {
                        RouteError=$"Check the dimensions of {e.Block.Name} for its adapter.";
                        return;
                    }
            }
            int start=p.Y+(p.Wide?sign:0);
            if(sign*(level-start)<0){RouteError=$"Increase height for {e.Block.Name}.";return;}
            for(int y=start;;y+=sign)
            {
                Junctions.Add((p.X,y,p.Z));
                if(Junctions.Count>limit){RouteError="Conveyor run exceeds 6,000 junctions.";return;}
                if(y==level)break;
            }
        }
        if(Plan.FloorSections!=null)
        {
            if(!RouteEditedDeck(Ports[(points[0].X,points[0].Z)],limit))return;
        }
        else RouteSpine(Ports[(points[0].X,points[0].Z)]);
        if(RouteError!=null)return;
        if(Routes.Sum(r=>(long)r.EndX-r.X+r.EndZ-r.Z)>limit)
        {RouteError="Conveyor run exceeds 6,000 junctions.";return;}
        foreach(var r in Routes)
            for(int x=r.X;x<=r.EndX;x++)
            for(int z=r.Z;z<=r.EndZ;z++)Junctions.Add((x,level,z));
        if(Junctions.Count>limit){RouteError="Conveyor run exceeds 6,000 junctions.";return;}
        if(Junctions.Overlaps(adapters)){RouteError="Conveyor fittings overlap. Allow more aisle space.";return;}

        // Only replace armor cells actually occupied by a conveyor or adapter.
        foreach(var c in Junctions.Concat(adapters))
        {
            var (x,y,z)=c;
            bool? heavy=null;
            if(y==0 && Deck.Any(s=>z>=s.Z && z<s.Z+s.Depth && x>=s.Left && x<s.Right))
                heavy=Plan.Armor?.Floor??false;
            else if(y>0 && Plan.Enclosed)
                heavy=Walls.FirstOrDefault(w=>w.Vertical ? x==w.X && z>=w.Z && z<w.Z+w.Length :
                    z==w.Z && x>=w.X && x<w.X+w.Length)?.Heavy;
            if(heavy.HasValue && penetrations.Add(c))
            {
                if(heavy.Value)HeavyCount--;else LightCount--;
            }
        }
    }

    private void RouteSpine(Mount root)
    {
        // Pick a spine inside every crossed deck strip, even for L and stepped floor plans.
        int first=Ports.Values.Min(p=>p.Z),last=Ports.Values.Max(p=>p.Z);
        var strips=Deck.Where(s=>s.Z<=last && s.Z+s.Depth>first).ToArray();
        int low=strips.Max(s=>s.Left)+1,high=strips.Min(s=>s.Right)-2;
        if(low>high){RouteError="Widen the footprint for a conveyor run.";return;}
        int spine=Math.Clamp(root.X,low,high);
        foreach(var row in Ports.Values.GroupBy(p=>p.Z))
        {
            int left=Math.Min(row.Min(p=>p.X),spine),right=Math.Max(row.Max(p=>p.X),spine);
            if(right>left)Routes.Add((left,row.Key,right,row.Key));
        }
        if(last>first)Routes.Add((spine,first,spine,last));
    }

    // A cutout can split a row into several runs. Trace a shared tree back
    // to cargo over occupied floor cells instead of crossing a missing span.
    private bool RouteEditedDeck(Mount root,int limit)
    {
        int stride=Right;
        var parent=new int[stride*Z];
        foreach(var s in Deck)
            for(int z=s.Z;z<s.Z+s.Depth;z++)Array.Fill(parent,-1,z*stride+s.Left,s.Right-s.Left);
        foreach(var dock in Docks)
            for(int z=dock.Z;z<dock.Z+dock.W;z++)Array.Fill(parent,-1,z*stride+dock.X,dock.L);
        var todo=new Queue<int>();
        int origin=root.Z*stride+root.X;
        if(parent[origin]==-1){parent[origin]=origin+1;todo.Enqueue(origin);}
        while(todo.TryDequeue(out int n))
        {
            void Visit(int i)
            {
                if(i<0 || i>=parent.Length || parent[i]!=-1)return;
                parent[i]=n+1;
                todo.Enqueue(i);
            }
            if(n%stride>0)Visit(n-1);
            if(n%stride+1<stride)Visit(n+1);
            Visit(n-stride);
            Visit(n+stride);
        }
        var joined=new HashSet<int>{origin};
        foreach(var p in Ports.Values)
        {
            int cell=p.Z*stride+p.X;
            if(parent[cell]<=0)
            {RouteError="The floor cut separates conveyor ports. Add a connected strip of floor.";return false;}
            while(!joined.Contains(cell))
            {
                int start=cell,step=parent[cell]-1-cell;
                do
                {
                    joined.Add(cell);
                    if(joined.Count>limit){RouteError="Conveyor run exceeds 6,000 junctions.";return false;}
                    cell+=step;
                }while(!joined.Contains(cell) && parent[cell]-1-cell==step);
                int a=Math.Min(start,cell),b=Math.Max(start,cell);
                Routes.Add((a%stride,a/stride,b%stride,b/stride));
            }
        }
        return true;
    }
}
