namespace VkbHosasControl;

internal sealed partial class GridFloorPlan
{
    internal static readonly PlanBlock EntryDoor = new("ecf1470e-7eb7-4ec3-933b-3df820fb31a0","Sliding Door",1,0,2.5m,.5m,2.5m);
    internal string FullArmor=>Plan.Armor?.Floor==true?FullHeavy:FullLight;
    internal const string FullLight="6f209028-b561-4d9e-a1c8-ab9994b0a7e4",FullHeavy="1ea2cc57-1060-4bb3-beda-2e5659a3a297";
    internal int AutoDoors,WindowCount,Windows;
    internal string? AccessError;
    internal int Left=>Math.Min(0,LockRoom?.X??0);
    internal int NorthEdge=>Math.Min(0,LockRoom?.Z??0);
    internal int Bottom=>LockRoom is {} a?Math.Max(Z,a.Z+a.W):Z;
    internal int Right=>Math.Max(X+Docks.Select(d=>d.L).DefaultIfEmpty().Max(),LockRoom is {} a?a.X+a.L:0);
    internal readonly List<(int X,int Z)> Pads=[];
    internal readonly List<(int X,int Z,int EndX,int EndZ)> Paths=[];
    internal readonly List<Piece> LockParts=[];
    internal readonly Dictionary<Room,HashSet<(int X,int Z)>> RouteCells=[];
    internal readonly Dictionary<Room,string[]> Obstructions=[];
    internal Walkway? LockRoom;
    internal (int X,int Z,int Dx,int Dz)? EntrancePoint;
    private int CountOf(string kind)=>BuildPlan.Blocks.Where(b=>b.Group==kind).Sum(b=>b.Count);
    internal static bool WallPart(string group)=>group is "Door" or "Gate" or "Window";

    internal IEnumerable<Footprint> Editable()
    {
        foreach(var e in Equipment())if(e.Group!="Dock")yield return e;
        foreach(var e in Staged)yield return e;
        var indices=new Dictionary<string,int>();
        foreach(var w in Walls)
        foreach(var d in w.Openings)
        {
            int index=indices.GetValueOrDefault(d.Block.Id);
            indices[d.Block.Id]=index+1;
            yield return new(d.Block,w.X+(w.Vertical?0:d.Start),w.Z+(w.Vertical?d.Start:0),
                w.Vertical?1:d.Span,w.Vertical?d.Span:1,Category(d.Block.Name),Plan.Moves==null?index:d.Index,w.Vertical?1:0);
        }
    }
    internal bool WallFits(Wall w,Footprint e)=>WallFits(w,e,Walls,Docks);
    internal static bool WallFits(Wall w,Footprint e,IReadOnlyList<Wall> walls,IReadOnlyList<Footprint> docks)
    {
        if(!WallPart(e.Group) || e.Group=="Gate" && !w.Outer || w.Vertical!=(e.Turn%2!=0))return false;
        int start=w.Vertical?e.Z-w.Z:e.X-w.X, end=start+(w.Vertical?e.W:e.L);
        if((w.Vertical?e.X!=w.X:e.Z!=w.Z) || start<(w.Outer?1:0) || end>w.Length-(w.Outer?1:0))return false;
        if(docks.Any(d=>d.Overlaps(e.X+1,e.Z,e.L,e.W)))return false;
        return !walls.Any(other=>other.Vertical!=w.Vertical && e.Overlaps(other.X-(other.Vertical?0:1),
            other.Z-(other.Vertical?1:0),other.Vertical?1:other.Length+2,other.Vertical?other.Length+2:1));
    }
    private string? LoadEdits()
    {
        const string invalid="These placements no longer match the project. Reset the layout.";
        if(BuildPlan.Moves is not {Length:<=4096} changes || BuildPlan.LayoutBlocks==null)return invalid;
        var items=BuildPlan.Blocks.ToDictionary(b=>b.Id);
        var seen=new HashSet<(string,int)>();
        if(changes.Length!=BuildPlan.Blocks.Where(b=>!RoutePart(b.Id) && b.Group!="Dock").Sum(b=>b.Count))
            return invalid;
        foreach(var m in changes)
        {
            if(m==null || m.Staged || !items.TryGetValue(m.Id,out var block) || m.Index<0 || m.Index>=block.Count ||
                !seen.Add((m.Id,m.Index)) || m.Turn is <0 or >3 || m.X<0 || m.X>=X || m.Z<0 || m.Z>=Z)return invalid;
            string group=block.Group;
            if(group=="Dock"||RoutePart(m.Id))return invalid;
            int l=Tiles(block.Length),w=WallPart(group)?1:Tiles(block.Width);
            if(m.Turn%2==1)(l,w)=(w,l);
            var item=new Footprint(block,m.X,m.Z,l,w,group,m.Index,m.Turn);
            if(WallPart(group))
            {
                var wall=Walls.FirstOrDefault(a=>WallFits(a,item));
                if(wall==null)return "Snap doors and windows to a straight wall away from corners.";
                int start=wall.Vertical?m.Z-wall.Z:m.X-wall.X;
                if(wall.Openings.Any(d=>start<d.Start+d.Span && start+Tiles(block.Length)>d.Start))
                    return "Two wall openings overlap.";
                wall.Openings.Add(new(block,start,Tiles(block.Length),Tiles(block.Height),group=="Gate",m.Index));
                if(group=="Window")Windows++;
                else if(group=="Door"){if(wall.Outer)ExteriorDoors++;else InnerDoors++;}
            }
            else
            {
                if(PlacementIssue(item,placed) is {} error)return error;
                placed.Add(item);
            }
        }
        return null;
    }

    // Prefer a gap that leads straight from the door into both adjacent rooms.
    private int Entrance(Wall wall,int start,int end,int span,int middle)
    {
        if(BuildPlan.Blocks.Sum(b=>b.Count)>4096)return middle;
        var nearby=Rooms.Where(r=>r.Z==wall.Z+1 || r.Z+r.Depth==wall.Z).ToArray();
        if(nearby.Length==0)return middle;
        var blocked=Equipment().Where(e=>nearby.Any(r=>e.X>=r.X && e.X<r.X+r.Span &&
            e.Z<Math.Max(wall.Z,r.Lane+Gap) && e.Z+e.W>Math.Min(wall.Z,r.Lane))).ToArray();
        int width=Math.Min(span,Math.Min(3,Gap)), offset=(span-width)/2;
        return blocked.SelectMany(e=>new[]{e.X-wall.X-width-offset,e.X+e.L-wall.X-offset})
            .Concat([middle,start,end-span]).Where(p=>p>=start && p<=end-span &&
               !blocked.Any(e=>e.X<wall.X+p+offset+width && e.X+e.L>wall.X+p+offset))
            .OrderBy(p=>Math.Abs(p-middle)).FirstOrDefault(middle);
    }


    // Keep wall coordinates in the same 0.5 m deck grid used for SE2 placement.
    private HashSet<(int X,int Z)>? customFloor;
    private string? LoadWalls(WallLine[] edits,ArmorSpec armor)
    {
        if(Plan.Moves==null || edits.Length>2048 || (long)X*Z>1000000)
            return "Custom walls need a smaller plan or fewer wall sections.";
        customFloor=[];
        foreach(var strip in Deck)
        for(int z=strip.Z;z<strip.Z+strip.Depth;z++)
        for(int x=strip.Left;x<strip.Right;x++)customFloor.Add((x,z));
        Walls.Clear();
        foreach(var line in edits)
        {
            var (x,z,length,vertical,side)=line;
            if(length<1 || length>(vertical?Z:X) || side is not ("Interior" or "North" or "South" or "West" or "East"))
                return "Invalid wall section.";
            for(int n=0;n<length;n++)
                if(!customFloor.Remove((x+(vertical?0:n),z+(vertical?n:0))))
                    return "Keep walls on the deck without overlapping another wall.";
            bool heavy=side switch {"North"=>armor.North,"East"=>armor.East,"South"=>armor.South,
                "West"=>armor.West,_=>armor.Interior};
            Walls.Add(new(x,z,length,vertical,side,heavy));
        }
        return null;
    }

    // A partition can split a room or join rooms into an L. Treat doorways as
    // closed for naming rooms, then open them for the walking clearance check.
    private void RebuildRooms()
    {
        var available=new HashSet<(int X,int Z)>(customFloor!);
        var bridge=Rooms.First(r=>r.Name=="Bridge");
        var seat=(bridge.X+bridge.Span/2,bridge.Z+bridge.Depth/2);
        var groups=new List<Room>();
        var pending=new Queue<(int X,int Z)>();
        foreach(var start in customFloor!)
        {
            if(!available.Remove(start))continue;
            var cells=new HashSet<(int X,int Z)>{start};
            pending.Enqueue(start);
            void TryAdd(int x,int z)
            {
                if(!available.Remove((x,z)))return;
                cells.Add((x,z));
                pending.Enqueue((x,z));
            }
            while(pending.TryDequeue(out var cell))
            {
                var (x,z)=cell;
                TryAdd(x-1,z);TryAdd(x+1,z);TryAdd(x,z-1);TryAdd(x,z+1);
            }
            var items=placed.Where(p=>cells.Contains((p.X,p.Z))).ToArray();
            string name=items.Any(e=>e.Group=="Bridge") || (cells.Contains(seat) && !placed.Any(p=>p.Group=="Bridge"))?
                "Bridge":items.GroupBy(e=>e.Group).OrderByDescending(g=>g.Count()).FirstOrDefault()?.Key??"Room";
            int l=cells.Min(c=>c.X),r=cells.Max(c=>c.X),t=cells.Min(c=>c.Z),b=cells.Max(c=>c.Z);
            groups.Add(new(name,[],r-l+1,b-t+1){X=l,Z=t,Span=r-l+1,Depth=b-t+1,Lane=(t+b)/2-1,Cells=cells});
        }
        Rooms.Clear();
        Rooms.AddRange(groups);
    }

    private string? RestoreRoute(WalkLine[] lines)
    {
        if(Plan.Moves==null || lines.Length>4096 || lines.Sum(l=>Math.Abs((long)l.X-l.EndX)+Math.Abs((long)l.Z-l.EndZ))>100000)
            return "Walking route is too long.";
        Paths.Clear();
        AddEntrancePath();
        foreach(var (x,z,u,v) in lines)
        {
            if(x!=u && z!=v || Math.Min(x,u)<0 || Math.Min(z,v)<0 || Math.Max(x,u)>=X || Math.Max(z,v)>=Z)
                return "Keep the walking route on the deck.";
            for(int i=Math.Min(x,u);i<=Math.Max(x,u);i++)
            for(int j=Math.Min(z,v);j<=Math.Max(z,v);j++)
                if(!Deck.Any(s=>i>=s.Left && i<s.Right && j>=s.Z && j<s.Z+s.Depth))
                    return "Keep the walking route on the deck.";
            Paths.Add((x,z,u,v));
        }
        return null;
    }

    private void AddEntrancePath()
    {
        if(EntrancePoint is not {} entry)return;
        int x=entry.X+1-(entry.Dx>0?2:0),z=entry.Z+1-(entry.Dz>0?2:0);
        int depth=LockRoom==null?1:7;
        Paths.Add((x,z,x+entry.Dx*depth,z+entry.Dz*depth));
    }

    private void FinishBuilding()
    {
        foreach(var wall in Walls.Where(w=>w.Outer))
        {
            var d=wall.Openings.FirstOrDefault(o=>!o.Gate && !o.Window);
            if(d==null)continue;
            int dx=wall.Side=="East"?1:wall.Side=="West"?-1:0;
            int dz=wall.Side=="South"?1:wall.Side=="North"?-1:0;
            int x=wall.X+(wall.Vertical?0:d.Start),z=wall.Z+(wall.Vertical?d.Start:0);
            EntrancePoint=(x+(wall.Vertical?0:(d.Span-3)/2),z+(wall.Vertical?(d.Span-3)/2:0),dx,dz);
            if(Plan.Airlock)BuildLock(x,z,dx,dz,d);
            break;
        }
        if(Plan.Airlock && LockRoom==null)PlacementError??="Airlock needs a clear outside personnel door.";
        if(Plan.Platform>0)BuildPads();
        if(Plan.Platform<0)PlacementError="Platform height cannot be negative.";
        if(PlacementError!=null)Issues.Add(PlacementError);
        if(Plan.Enclosed && Walk)
        {
            // Preserve the intended route across manual edits. A fresh search through
            // the edited furniture could silently reroute around a blocked corridor.
            GridFloorPlan? original=null;
            if(Plan.LayoutBlocks is {} basis && Plan.Moves!=null && Plan.FloorSections==null)
                original=new(Plan with {Blocks=basis,LayoutBlocks=null,Moves=null,WallLines=null,WalkLines=null,RoofSections=null,Platform=0,Airlock=false});
            AccessError=TraceAccess(original??this);
            if((original!=null || Plan.FloorSections!=null) && AccessError!=null)
            {
                Paths.Clear();
                AccessError=TraceAccess(null);
                if(AccessError!=null && original!=null)
                {
                    Paths.Clear();
                    Paths.AddRange(original.Paths);
                }
            }
            if(AccessError!=null)Issues.Add(AccessError);
        }
        if(Plan.WalkLines is {} lines && RestoreRoute(lines) is {} issue)
        {
            PlacementError=issue;Issues.Add(issue);
        }
        if(Plan.Moves!=null && Paths.Count!=0)FindObstructions();
    }
    private void BuildLock(int x,int z,int dx,int dz,Opening door)
    {
        const int depth=6;
        bool vertical=dx!=0;
        int span=door.Span;
        int x0=x+(vertical?(dx>0?1:-depth):-1),z0=z+(vertical?-1:(dz>0?1:-depth));
        int l=vertical?depth:span+2,w=vertical?span+2:depth;
        if(span>64 || door.Height>64 || Deck.Any(s=>x0<s.Right && x0+l>s.Left && z0<s.Z+s.Depth && z0+w>s.Z) ||
           Docks.Any(d=>d.Overlaps(x0,z0,l,w)))
        {PlacementError="Move the entrance to a clear exterior wall to fit the airlock.";return;}
        LockRoom=new(x0,z0,l,w);
        var armor=Plan.Armor??new();
        void Tile(int tx,int y,int tz,bool heavy)
        {
            LockParts.Add(new(heavy?Heavy:Light,"Airlock shell",tx,y,tz));
            if(heavy)HeavyCount++;else LightCount++;
        }
        for(int i=1;i<=depth;i++)
        for(int t=-1;t<=span;t++)
        {
            int tx=x+dx*i+(vertical?0:t),tz=z+dz*i+(vertical?t:0);
            Tile(tx,0,tz,armor.Floor);Tile(tx,door.Height+1,tz,armor.Roof);
            if(t==-1 || t==span)
                for(int y=1;y<=door.Height;y++)Tile(tx,y,tz,vertical?(t<0?armor.North:armor.South):(t<0?armor.West:armor.East));
        }
        LockParts.Add(new(door.Block.Id,door.Block.Name,x+dx*depth,1,z+dz*depth,vertical?1:span,
            door.Height,vertical?span:1,vertical?1:0));
    }

    // Deck strips include both convex and re-entrant corners of stepped footprints.
    private void BuildPads()
    {
        if(Plan.Platform>100){PlacementError="Use 0–100 full blocks for platform height.";return;}
        var strips=Deck.ToList();
        if(LockRoom is {} room)strips.Add(new(room.X,room.X+room.L,room.Z,room.W));
        bool Inside(int x,int z)=>strips.Any(s=>x>=s.Left && x<s.Right && z>=s.Z && z<s.Z+s.Depth);
        var corners=strips.SelectMany(s=>new[]{(s.Left,s.Z),(s.Right,s.Z),(s.Left,s.Z+s.Depth),(s.Right,s.Z+s.Depth)}).Distinct();
        foreach(var (x,z) in corners)
        {
            var quadrants=new[]{(-1,-1),(1,-1),(-1,1),(1,1)};
            var inside=quadrants.Where(p=>Inside(x+Math.Min(p.Item1,0),z+Math.Min(p.Item2,0))).ToArray();
            if(inside.Length is not (1 or 3))continue;
            var (dx,dz)=inside.Length==1?inside[0]:quadrants.Except(inside).Single();
            if(inside.Length==3){dx=-dx;dz=-dz;}
            int px=x+(dx<0?-5:0),pz=z+(dz<0?-5:0);
            if(Pads.Any(p=>Math.Abs(px-p.X)<5 && Math.Abs(pz-p.Z)<5))continue;
            bool clear=false;
            for(int radius=0;radius<=5 && !clear;radius++)
            for(int step=0;step<=radius && !clear;step++)
            {
                int ax=px+dx*step,az=pz+dz*(radius-step);
                if(Pads.Any(p=>Math.Abs(ax-p.X)<5 && Math.Abs(az-p.Z)<5))continue;
                clear=true;
                for(int i=ax;i<ax+5 && clear;i++)
                for(int j=az;j<az+5;j++)
                    if(!Inside(i,j)||Junctions.Contains((i,-1,j))){clear=false;break;}
                if(clear)Pads.Add((ax,az));
            }
            if(!clear)PlacementError="A support conflicts with the floor or conveyors. Try overhead routing or a wider deck.";
        }
    }

    // Search positions for a 1.5 m square, never crossing a diagonal corner.
    // Each displayed segment is part of a route from the exterior door.
    private void FindObstructions()
    {
        var cells=new HashSet<(int X,int Z)>();
        foreach(var (x,z,endX,endZ) in Paths)
            for(int i=Math.Min(x,endX)-1;i<=Math.Max(x,endX)+1;i++)
            for(int j=Math.Min(z,endZ)-1;j<=Math.Max(z,endZ)+1;j++)cells.Add((i,j));
        var blocked=new HashSet<(int X,int Z)>();
        if(Plan.WalkLines!=null || Plan.WallLines!=null)
            foreach(var w in Walls)
            for(int i=0;i<w.Length;i++)
            {
                var tile=(w.X+(w.Vertical?0:i),w.Z+(w.Vertical?i:0));
                if(cells.Contains(tile) && !w.Openings.Any(o=>!o.Window && o.Height>=4 && i>=o.Start && i<o.Start+o.Span))
                    blocked.Add(tile);
            }
        foreach(var room in Rooms)
        {
            var section=cells.Where(c=>room.Contains(c.X,c.Z)).ToHashSet();
            if(section.Count==0)continue;
            var blockers=new List<string>();
            foreach(var e in placed)
            {
                if(!room.Contains(e.X,e.Z))continue;
                if(section.Any(c=>e.Overlaps(c.X,c.Z,1,1)))
                    blockers.Add($"{e.Block.Name} #{e.Index+1}");
            }
            if(Junctions.Any(c=>c.Y is >0 and <=4 && section.Contains((c.X,c.Z))))blockers.Add("Conveyor riser");
            if(blocked.Count!=0 && section.Any(c=>blocked.Contains((c.X+1,c.Z)) || blocked.Contains((c.X-1,c.Z)) ||
               blocked.Contains((c.X,c.Z+1)) || blocked.Contains((c.X,c.Z-1))))blockers.Add("Wall or window");
            if(blockers.Count==0)continue;
            Obstructions[room]=blockers.ToArray();
            RouteCells[room]=section;
        }
    }

    private string? TraceAccess(GridFloorPlan? reference)
    {
        if(EntrancePoint is not {} entry)return "No personnel entrance connects to the deck.";
        if((long)X*Z>1000000 || BuildPlan.Blocks.Sum(b=>b.Count)>30000)
            return "Walking paths not verified on this oversized estimate.";
        var floor=new bool[X*Z];
        foreach(var strip in Deck)
            for(int z=strip.Z;z<strip.Z+strip.Depth;z++)
                Array.Fill(floor,true,z*X+strip.Left,strip.Right-strip.Left);
        foreach(var wall in Walls)
        for(int i=0;i<wall.Length;i++)
        {
            int x=wall.X+(wall.Vertical?0:i),z=wall.Z+(wall.Vertical?i:0);
            floor[z*X+x]=wall.Openings.Any(d=>!d.Window && d.Height>=4 && i>=d.Start && i<d.Start+d.Span);
        }
        foreach(var b in (reference?.Equipment()??[]).Where(b=>b.Group!="Dock"))
            for(int z=b.Z;z<b.Z+b.W;z++)Array.Fill(floor,false,z*X+b.X,b.L);
        foreach(var (x,y,z) in reference?.Junctions??[])
            if(y is >0 and <=4 && x>=0 && x<X && z>=0 && z<Z)floor[z*X+x]=false;
        int FromDoor(int x,int z,int dx,int dz)=>(z-(dz>0?2:0))*X+x-(dx>0?2:0);
        int start=FromDoor(entry.X,entry.Z,entry.Dx,entry.Dz);
        int[] parent=new int[floor.Length];
        var open=new Queue<int>();
        void Visit(int n,int last)
        {
            if(n<0 || n>=floor.Length-2*X || n%X>=X-2 || parent[n]!=0)return;
            for(int j=n;j<=n+2*X;j+=X)
                if(!floor[j] || !floor[j+1] || !floor[j+2])return;
            parent[n]=last+1;
            open.Enqueue(n);
        }
        Visit(start,start);
        if(open.Count==0)return "Equipment or a wall blocks the entrance.";
        while(open.TryDequeue(out int n))
        {
            Visit(n+X,n); Visit(n-X,n);
            Visit(n-1,n); Visit(n+1,n);
        }
        var drawn=new HashSet<int>{start};
        void Trace(int end)
        {
            int n=end;
            while(drawn.Add(n))
            {
                int prev=parent[n]-1;
                Paths.Add((n%X+1,n/X+1,prev%X+1,prev/X+1));
                n=prev;
            }
        }
        AddEntrancePath();
        foreach(var r in Rooms)
        {
            int best=-1,score=int.MaxValue;
            for(int z=r.Z;z<r.Z+r.Depth-2;z++)
            for(int x=r.X;x<r.X+r.Span-2;x++)
            {
                if(parent[z*X+x]==0 || !r.Contains(x+1,z+1))continue;
                int cost=Math.Abs(z-r.Lane)*2+Math.Abs(x+1-r.X-r.Span/2);
                if(cost<score){best=z*X+x;score=cost;}
            }
            if(best<0)return $"No clear 1.5 m walking path from the entrance to {(r.Name=="Bridge"?"the control room":r.Name)}.";
            Trace(best);
        }
        foreach(var w in Walls)
        foreach(var d in w.Openings.Where(d=>!d.Window && !d.Gate))
        {
            int mid=d.Start+(d.Span-3)/2;
            int x=w.X+(w.Vertical?0:mid),z=w.Z+(w.Vertical?mid:0);
            int a=FromDoor(x,z,w.Vertical?1:0,w.Vertical?0:1);
            int b=FromDoor(x,z,0,0);
            bool reachA=a>=0 && a<parent.Length && parent[a]!=0, reachB=b>=0 && b<parent.Length && parent[b]!=0;
            if(d.Span<3 || !w.Outer && (!reachA || !reachB) || !reachA && !reachB)
                return "A door lacks 1.5 m clearance. Move the door or nearby equipment.";
            Trace(reachA?a:b);
        }
        return null;
    }
}
