namespace VkbHosasControl;


internal sealed record PlanBlock(string Id, string Name, int Count, decimal Watts = 0, decimal Length=2.5m, decimal Width=2.5m, decimal Height=2.5m,bool SpaceOnly=false)
{
    // A reserved footprint is still physical space for fit and access checks.
    internal bool Reserved=>SpaceOnly || Id.StartsWith("recovery/",StringComparison.OrdinalIgnoreCase);
    internal string Group
    {
        get
        {
            string group=GridFloorPlan.Category(Name);
            return Reserved && (GridFloorPlan.WallPart(group) || group=="Dock")?"Reserved space":group;
        }
    }
}
internal sealed record BlockMove(string Id,int Index,int X,int Z,int Turn,bool Staged=false);
internal readonly record struct WallLine(int X,int Z,int Length,bool Vertical,string Side);
internal readonly record struct WalkLine(int X,int Z,int EndX,int EndZ);
internal sealed record GridPlan(string Name, decimal Length, decimal Width, decimal Height, PlanBlock[] Blocks,
    bool Template = false, bool IncludeOptional = true, bool Enclosed=true, decimal Aisle=1.5m, int LayoutSeed=0, ArmorSpec? Armor=null, int Shape=-1, int RoofStyle=-1,
    bool LayoutSet=false, bool? Overhead=null, BlockMove[]? Moves=null, bool? ClearAisles=null, int Platform=0, bool Airlock=false, PlanBlock[]? LayoutBlocks=null,
    WallLine[]? WallLines=null,WalkLine[]? WalkLines=null,
    GridFloorPlan.Strip[]? FloorSections=null,GridFloorPlan.Strip[]? RoofSections=null);


// The planner works in half-metre tiles. Wall ends have one owner, including at corners.
internal sealed record ArmorSpec(bool Floor=false,bool Roof=false,bool Interior=false,
    bool North=false,bool East=false,bool South=false,bool West=false,bool GlassRoof=false);
internal sealed partial class GridFloorPlan
{
    internal const string Light="b49f7878-a363-403e-aa6e-49156ad4496a", Heavy="479db6fa-2e77-48ac-9199-75c7c648510f";
    internal const string Conveyor="ee3823e2-5f68-48a7-8a81-f555c6c48ed3";
    internal record Run(PlanBlock Item,int Columns,int Rows,int L,int W);
    internal record Room(string Name, Run[] Runs,int L,int W)
    {
        internal int X,Z,Span,Depth,Split,North,South,Lane;
        internal HashSet<(int X,int Z)>? Cells;
        internal bool Contains(int x,int z)=>Cells?.Contains((x,z))??(x>=X && x<X+Span && z>=Z && z<Z+Depth);
        // Pick the gap closest to half depth, without splitting a row of equipment.
        internal void Arrange(int gap)
        {
            int total=Runs.Sum(r=>r.Rows*(r.W+gap)), depth=0, rows=0, first=0;
            foreach(var run in Runs)
            {
                int step=run.W+gap;
                int n=Math.Clamp((total/2-depth+step/2)/step,0,run.Rows);
                int at=depth+n*step;
                if(Math.Abs(total-2L*at)<Math.Abs(total-2L*first))
                    (Split,first)=(rows+n,at);
                depth+=run.Rows*step;
                rows+=run.Rows;
            }
            North=Math.Max(0,first-gap);
            South=Math.Max(0,total-first-gap);
        }
    }
    internal record Wall(int X,int Z,int Length,bool Vertical,string Side,bool Heavy)
    {
        internal List<Opening> Openings=new();
        internal bool Outer=>Side!="Interior";
    }
    internal record Opening(PlanBlock Block,int Start,int Span,int Height,bool Gate,int Index=0)
    {
        internal bool Window=>Category(Block.Name)=="Window";
    }
    internal record Footprint(PlanBlock Block,int X,int Z,int L,int W,string Group,int Index=0,int Turn=0)
    {
        internal (string Id,int Index) Key=>(Block.Id,Index);
        internal bool Overlaps(int x,int z,int l,int w)=>X<x+l && X+L>x && Z<z+w && Z+W>z;
    }
    internal readonly record struct Walkway(int X,int Z,int L,int W);
    private readonly List<Footprint> placed=[];
    // Plan is the editable estimate. BuildPlan is the exact clipboard input.
    internal readonly GridPlan BuildPlan;
    internal readonly List<Footprint> Staged=[];
    internal bool IsStaged(Footprint item)=>stagedKeys.Contains(item.Key);
    private readonly HashSet<(string Id,int Index)> stagedKeys=[];

    private GridPlan SeparateStaged(GridPlan plan)
    {
        if(plan.Moves is not {Length:<=4096} moves || !moves.Any(m=>m is {Staged:true}))return plan;
        var waiting=moves.Where(m=>m is {Staged:true}).ToLookup(m=>m.Id);
        var blocks=plan.Blocks.Select(b=>b with {Count=b.Count-waiting[b.Id].Count()}).ToArray();
        var index=new Dictionary<string,int>();
        var installed=new List<BlockMove>();
        foreach(var m in moves)
        {
            if(m==null)return plan;
            if(!m.Staged)
            {
                int i=index.GetValueOrDefault(m.Id);
                installed.Add(m with {Index=i});
                index[m.Id]=i+1;
            }
        }
        foreach(var block in blocks)
        {
            int i=block.Count;
            foreach(var move in waiting[block.Id])
            {
                if(i<0 || move.Turn is <0 or >3 || move.X is <-10000000 or >10000000 ||
                   move.Z is <-10000000 or >10000000 || RoutePart(block.Id))
                    return plan;
                int l=Tiles(block.Length),w=WallPart(block.Group)?1:Tiles(block.Width);
                if((move.Turn&1)!=0)(l,w)=(w,l);
                var item=new Footprint(block,move.X,move.Z,l,w,block.Group,i++,move.Turn);
                Staged.Add(item);
                stagedKeys.Add(item.Key);
            }
        }
        if(Staged.Count+installed.Count!=moves.Length)return plan;
        return plan with {Blocks=blocks.Where(b=>b.Count>0).ToArray(),Moves=installed.ToArray()};
    }
    internal string? PlacementError;
    internal int ReservedCount=>Plan.Blocks.Where(b=>b.Reserved).Sum(b=>b.Count);
    internal int Occupants(Room r)=>Plan.Moves==null?r.Runs.Sum(run=>run.Item.Count):
        placed.Count(e=>r.Contains(e.X,e.Z));
    private bool Walk=>Plan.ClearAisles!=false;
    internal int Gap=>Math.Max(Walk && Plan.Enclosed?3:0,Tiles(Plan.Aisle));
    internal readonly List<Room> Rooms=[];
    internal readonly List<Wall> Walls=[];
    internal record Strip(int Left,int Right,int Z,int Depth);
    internal List<Strip> Deck=[];
    // Null in a saved plan means the original generated outline. An empty roof
    // is an explicit edit. Keep the two layers independent even after resizing.
    internal List<Strip> RoofDeck=[];
    internal long RoofArea=>RoofDeck.Sum(d=>(long)(d.Right-d.Left)*d.Depth);
    internal bool EditedSurfaces=>Plan.FloorSections!=null || Plan.RoofSections!=null;
    private bool ValidSections(Strip[] sections)
    {
        if(Plan.Moves==null || sections.Length>4096 || (long)X*Z>1000000)return false;
        var used=new bool[X*Z];
        foreach(var s in sections)
        {
            if(s==null || s.Left<0 || s.Right<=s.Left || s.Right>X || s.Z<0 || s.Depth<=0 || s.Depth>Z-s.Z)return false;
            for(int z=s.Z;z<s.Z+s.Depth;z++)
            for(int x=s.Left;x<s.Right;x++)
            {
                if(used[z*X+x])return false;
                used[z*X+x]=true;
            }
        }
        return true;
    }
    internal int Shape,Rise;
    internal int Top(int z)=>Y-1-Rise+(Glass?0:Math.Min(Rise,Math.Min(z,Z-1-z)/3));
    internal long Area=>Deck.Sum(d=>(long)(d.Right-d.Left)*d.Depth);
    internal List<Footprint> Docks=[];
    internal int X,Z,Y,NeedX,NeedZ,NeedY,DoorCount,GateCount,ExteriorDoors,InnerDoors;
    internal long LightCount,HeavyCount;
    internal bool Fits,HasCargo;
    internal readonly List<(int X,int Z,int EndX,int EndZ)> Routes=[];
    internal readonly List<string> Issues=[];
    internal readonly GridPlan Plan;
    internal static int Tiles(decimal metres)=>(int)decimal.Ceiling(2*metres);
    internal static string Category(string name)
    {
        var n=name.ToLowerInvariant().Replace(" ","");
        if(n.Contains("window")||n.Contains("glasspanel"))return "Window";
        if(n.Contains("hangar")||n.Contains("gate"))return "Gate";
        if(n.Contains("door")||n.Contains("hatch"))return "Door";
        if(n.Contains("connector"))return "Dock";
        if(n.Contains("lcd") || n.Contains("screen"))return "Bridge";
        if(n.Contains("cargo")||n.Contains("storage")||n.Contains("container"))return "Cargo";
        if(n.Contains("assembl"))return "Assembly";
        if(n.Contains("refiner"))return "Refining";
        if(n.Contains("batter"))return "Batteries";
        if(n.Contains("reactor"))return "Reactors";
        if(n.Contains("tank"))return "Tanks";
        if(n.Contains("thruster"))return "Thrusters";
        if(n.Contains("conveyor"))return "Conveyors";
        if(n.Contains("cockpit")||n.Contains("seat"))return "Bridge";
        return name;
    }
    internal static bool Pipe(string group)=>group is "Cargo" or "Assembly" or "Refining" or "Reactors" or "Tanks" or "Dock";
    internal GridFloorPlan(GridPlan plan,bool sizeOnly=false)
    {
        Plan=plan;
        plan=BuildPlan=SeparateStaged(plan);
        var spec=plan.Armor??new();
        int border=plan.Enclosed?1:0, gap=Gap, margin=plan.Enclosed?Math.Max(1,gap):Walk?1:0;
        var groups=(plan.LayoutBlocks??plan.Blocks).Where(b=>!RoutePart(b.Id)).GroupBy(b=>b.Group).ToDictionary(g=>g.Key,g=>g.ToArray());
        groups.Remove("Door",out var doors); groups.Remove("Gate",out var gates);
        groups.Remove("Window",out var windows);
        doors??=[]; gates??=[];windows??=[];
        groups.Remove("Dock",out var docks);docks??=[];
        int dockSpan=docks.Sum(b=>(Tiles(b.Length)+1)*b.Count);
        // The original dock span determines the room geometry. Mounted
        // connectors themselves follow the current list, even after removal.
        if(plan.LayoutBlocks!=null)docks=plan.Blocks.Where(b=>b.Group=="Dock").ToArray();
        DoorCount=CountOf("Door");GateCount=CountOf("Gate");WindowCount=CountOf("Window");
        int seed=plan.LayoutSeed;
        var rng=new Random(seed);
        bool production=docks.Length>0||plan.Blocks.Any(b=>!b.Reserved && Pipe(b.Group) && b.Group!="Cargo");
        HasCargo=plan.Blocks.Any(b=>!b.Reserved && b.Group=="Cargo");
        if (production && !HasCargo) Issues.Add("Add a cargo container to include storage in the network.");
        bool network=plan.Blocks.Where(b=>!b.Reserved && Pipe(b.Group)).Sum(b=>b.Count)>1;
        groups.TryAdd("Bridge",[]);
        Room Pack(string name)
        {
            var blocks=groups[name];
            var runs=blocks.Select(b=>
            {
                int l=Tiles(b.Length),w=Tiles(b.Width);
                int cols=Math.Clamp((int)Math.Ceiling(Math.Sqrt(b.Count*(double)(w+gap)/(l+gap))),1,b.Count);
                if(name=="Bridge" && b.Name.Contains("LCD",StringComparison.OrdinalIgnoreCase))cols=Math.Min(4,b.Count);
                return new Run(b,cols,(b.Count+cols-1)/cols,l,w);
            }).ToArray();
            if(name=="Bridge")runs=runs.OrderByDescending(r=>r.Item.Name.Contains("LCD",StringComparison.OrdinalIgnoreCase)).ToArray();
            else if(seed!=0) rng.Shuffle(runs);
            int l=runs.Select(r=>r.Columns*(r.L+gap)-gap).DefaultIfEmpty(0).Max();
            int w=Math.Max(0,runs.Sum(r=>r.Rows*(r.W+gap))-gap);
            return new(name,runs,Math.Max(name=="Bridge"?10:0,l)+2*margin,
                Math.Max(name=="Bridge"?10:0,w)+2*margin);
        }
        var bands=new List<Room[]>();
        void Band(IEnumerable<string> names)
        {
            var a=names.Where(groups.ContainsKey).Select(Pack).ToArray();
            if(a.Length==0)return;
            if((seed&1)!=0)Array.Reverse(a);
            if(Walk)foreach(var room in a)room.Arrange(gap);
            bands.Add(a);
        }
        // The cargo bank stays between the two production departments in either direction.
        string[] industry=["Refining","Cargo","Assembly"],power=["Reactors","Batteries","Tanks"];
        Band(industry);Band(power);
        var other=groups.Keys.Except(industry).Except(power).ToArray();
        if(seed!=0) rng.Shuffle(other);
        foreach(var batch in other.Chunk(Math.Max(3,(int)Math.Ceiling(Math.Sqrt(other.Length)))))Band(batch);
        if(seed!=0 && bands.Count>1)
        {
            // Move the two related rows together so a reshuffle never separates them.
            if((seed&2)!=0 && bands.Count>2) bands.Reverse();
            if((seed&4)!=0 && bands.Count>=2)
            {
                int i=(seed&2)!=0 && bands.Count>2?bands.Count-2:0;
                (bands[i],bands[i+1])=(bands[i+1],bands[i]);
            }
        }
        int BandDepth(Room[] band)
        {
            int depth=band.Max(r=>r.W);
            if(!Walk)return depth;
            return Math.Max(depth,band.Max(r=>r.North)+band.Max(r=>r.South)+gap+2*margin);
        }
        int between=plan.Enclosed?1:gap;
        int longest=gates.Concat(doors).Concat(windows).Select(b=>Tiles(b.Length)).DefaultIfEmpty(0).Max();
        NeedX=Math.Max(longest+4,bands.Select(a=>a.Sum(r=>r.L)+(a.Length-1)*between).DefaultIfEmpty(0).Max()+2*border);
        NeedZ=Math.Max(longest+4,bands.Sum(BandDepth)+Math.Max(0,bands.Count-1)*between+2*border);
        NeedZ=Math.Max(NeedZ,dockSpan+2);
        int narrowest=bands.Count==0?-1:Enumerable.Range(0,bands.Count).MinBy(i=>bands[i].Sum(r=>r.L+between));
        Shape=bands.Count<2?0:plan.Shape<0?(seed/16)%3:plan.Shape;
        if(Shape!=0 && bands.All(a=>a.Sum(r=>r.L)+(a.Length-1)*between+2*border>=NeedX-1))NeedX+=Math.Max(4,NeedX/5);
        int totalZ=sizeOnly?NeedZ:Math.Max(NeedZ,Tiles(plan.Width));
        bool pitched=plan.Enclosed && (plan.RoofStyle==1 || plan.RoofStyle<0&&(seed&128)!=0);
        Rise=!pitched?0:Glass?GlassRise(totalZ):Math.Min(8,(totalZ-1)/6);
        // Keep space above equipment and personnel doors for a large-port adapter and a junction.
        // Manual edits keep the original room layout, but new equipment still needs headroom.
        NeedY=Math.Max(5,plan.Blocks.Where(b=>!RoutePart(b.Id)).Select(b=>Tiles(b.Height)).DefaultIfEmpty().Max())
            +1+border+Rise+(network && Overhead ? 2 : 0);
        if(sizeOnly)return;
        X=Math.Max(NeedX,Tiles(plan.Length));Z=Math.Max(NeedZ,Tiles(plan.Width));Y=Math.Max(NeedY,Tiles(plan.Height));
        Fits=X/2m<=plan.Length && Z/2m<=plan.Width && Y/2m<=plan.Height;
        if(!Fits)Issues.Add($"Allow {X/2m:0.#} × {Z/2m:0.#} × {Y/2m:0.#} m for this plan.");
        int z=border, extra=Z-(bands.Sum(BandDepth)+Math.Max(0,bands.Count-1)*between+2*border);
        int previousLeft=0,previousRight=X;
        bool Outside(string side)=>side switch {"North"=>spec.North,"South"=>spec.South,"East"=>spec.East,_=>spec.West};
        void Horizontal(int left,int right,int row,string side)
        {
            if(right>left)Walls.Add(new(left,row,right-left,false,side,side=="Interior"?spec.Interior:Outside(side)));
        }
        for(int i=0;i<bands.Count;i++)
        {
            var band=bands[i]; int depth=BandDepth(band)+extra/bands.Count+(i<extra%bands.Count?1:0);
            int spare=X-2*border-band.Sum(r=>r.L)-(band.Length-1)*between;
            int cut=Shape==0?0:Math.Min(spare,X/3);
            if(Shape==1 && i!=narrowest)cut=0;
            if(Shape==2)cut-=cut%2;
            int left=Shape==2?cut/2:((seed&8)!=0 || dockSpan>0?cut:0),right=X-(cut-left);
            spare-=cut;
            if(i==0 && plan.Enclosed)
            {
                Horizontal(left,right,0,"North");Deck.Add(new(left,right,0,1));
            }
            if(i>0 && plan.Enclosed)
            {
                int start=Math.Min(left,previousLeft),end=Math.Max(right,previousRight);
                int sharedLeft=Math.Max(left,previousLeft),sharedRight=Math.Min(right,previousRight);
                string side=left<previousLeft?"North":"South";
                Horizontal(start,sharedLeft+1,z-1,left==previousLeft?"West":side);
                Horizontal(sharedLeft+1,sharedRight-1,z-1,"Interior");
                Horizontal(sharedRight-1,end,z-1,right==previousRight?"East":right>previousRight?"North":"South");
                Deck.Add(new(start,end,z-1,1));
            }
            Deck.Add(new(left,right,z,depth));
            if(plan.Enclosed)
            {
                Walls.Add(new(left,z,depth,true,"West",spec.West));
                Walls.Add(new(right-1,z,depth,true,"East",spec.East));
            }
            int x=left+border;
            for(int j=0;j<band.Length;j++)
            {
                var r=band[j]; r.X=x;r.Z=z;r.Depth=depth;
                r.Span=r.L+spare/band.Length+(j<spare%band.Length?1:0);
                if(Walk)
                {
                    r.Lane=z+(depth+band.Max(t=>t.North)-band.Max(t=>t.South)-gap)/2;
                }
                Rooms.Add(r);
                x+=r.Span;
                if(plan.Enclosed && j<band.Length-1)Walls.Add(new(x,z,depth,true,"Interior",spec.Interior));
                x+=between;
            }
            z+=depth;
            if(!plan.Enclosed&&i<bands.Count-1&&gap>0) Deck.Add(new(0,X,z,gap));
            z+=between;
            previousLeft=left;previousRight=right;
        }
        if(bands.Count==0)
        {
            Deck.Add(new(0,X,0,Z));
            if(plan.Enclosed)
            {
                Horizontal(0,X,0,"North");
                Walls.Add(new(0,1,Z-2,true,"West",spec.West));Walls.Add(new(X-1,1,Z-2,true,"East",spec.East));
            }
        }
        if(plan.Enclosed)
        {
            Horizontal(previousLeft,previousRight,Z-1,"South");
            if(bands.Count>0)Deck.Add(new(previousLeft,previousRight,Z-1,1));
        }
        var generatedDeck=Deck;
        if(plan.Enclosed)RoofDeck=Deck;
        if(plan.RoofSections is {} ceiling)
        {
            if(!plan.Enclosed || !ValidSections(ceiling))
            {Issues.Add(PlacementError="Check the roof sections against the building dimensions.");return;}
            RoofDeck=ceiling.ToList();
        }
        if(plan.FloorSections is {} floor)
        {
            if(plan.WallLines==null || !ValidSections(floor))
            {Issues.Add(PlacementError="Check the floor sections against the building dimensions.");return;}
            Deck=floor.ToList();
        }
        int dockZ=1;
        // An interior cut splits deck strips on paper even if the east wall
        // hasn't changed. Keep original dock positions on intact stretches.
        bool[]? east=null;
        if(plan.FloorSections!=null && docks.Length>0)
        {
            east=new bool[Z];
            foreach(var s in Deck.Where(s=>s.Right==X))Array.Fill(east,true,s.Z,s.Depth);
        }
        foreach(var item in docks)
            for(int n=0;n<item.Count && Docks.Count<512;n++)
            {
                int span=Tiles(item.Length);
                var section=generatedDeck.FirstOrDefault(d=>d.Depth>=span && Math.Max(d.Z,dockZ)+span<=d.Z+d.Depth && d.Right==X);
                if(section==null && east==null)break;
                int preferred=section==null?dockZ:docks.Length==1 && item.Count==1?section.Z+(section.Depth-span)/2:Math.Max(dockZ,section.Z);
                if(east!=null)
                {
                    int run=0,best=-1;
                    for(int row=dockZ;row<Z;row++)
                    {
                        run=east[row]?run+1:0;
                        int start=row+1-span;
                        if(run>=span && (best<0 || Math.Abs(preferred-start)<Math.Abs(preferred-best)))best=start;
                    }
                    if(best<0)break;
                    preferred=best;
                }
                dockZ=preferred;
                Docks.Add(new(item,X,dockZ,Tiles(item.Width),span,"Dock",n,1));dockZ+=span+1;
            }
        if(Docks.Count<docks.Sum(b=>b.Count))Issues.Add("Increase the east wall length to fit every docking connector.");
        if(plan.WallLines is {} walls && LoadWalls(walls,spec) is {} problem)
        {
            PlacementError=problem;Issues.Add(problem);return;
        }
        if(plan.Moves!=null)PlacementError=LoadEdits();
        else if(plan.Enclosed)PlaceDoors(doors,gates,windows);
        else if(DoorCount+GateCount+WindowCount>0)Issues.Add("Open plans have no walls. Doors, windows and gates are unplaced.");
        if(PlacementError!=null){Issues.Add(PlacementError);return;}
        if(customFloor!=null)RebuildRooms();
        void Armor(bool heavy,long count){if(heavy)HeavyCount+=count;else LightCount+=count;}
        Armor(spec.Floor,Area);
        if(Glass)BuildGlassRoof();
        else if(plan.Enclosed)Armor(spec.Roof,RoofArea);
        foreach(var w in Walls)
        {
            long height=(Top(w.Z)-1L)*w.Length;
            if(!Glass && w.Vertical && Rise>0)
            {
                height=(Y-2L)*w.Length;
                for(int q=0;q<Rise*3;q++)
                {
                    if(q>=w.Z && q<w.Z+w.Length)height-=Rise-q/3;
                    if(Z-1-q>=w.Z && Z-1-q<w.Z+w.Length)height-=Rise-q/3;
                }
            }
            Armor(w.Heavy,height-w.Openings.Sum(o=>(long)o.Height*o.Span));
        }
        // A second tile below a roof step joins adjacent courses face to face.
        foreach(int seam in RoofSteps())
        {
            foreach(var strip in RoofDeck.Where(d=>d.Z<=seam && seam<d.Z+d.Depth))
            {
                int clear=strip.Right-strip.Left;
                foreach(var wall in Walls)
                {
                    if(wall.Vertical && seam>=wall.Z && seam<wall.Z+wall.Length && wall.X>=strip.Left && wall.X<strip.Right)clear--;
                    if(!wall.Vertical && wall.Z==seam)
                        clear-=Math.Max(0,Math.Min(wall.X+wall.Length,strip.Right)-Math.Max(wall.X,strip.Left));
                }
                Armor(spec.Roof,clear);
            }
        }
        if(network)
        {
            if(plan.Blocks.Where(b=>!RoutePart(b.Id)).Sum(b=>b.Count)>4096)
                RouteError="Conveyor routing supports up to 4,096 equipment blocks.";
            else Connect();
            if(RouteError!=null)Issues.Add(RouteError);
        }
        FinishBuilding();
    }
    internal IEnumerable<int> RoofSteps()
    {
        if(Glass)yield break;
        for(int i=1;i<=Rise;i++)
        {
            yield return i*3;
            if(Z-1-i*3!=i*3)yield return Z-1-i*3;
        }
    }
    internal IEnumerable<Footprint> Equipment()
    {
        foreach(var dock in Docks)yield return dock;
        if(Plan.Moves!=null)
        {
            foreach(var e in placed)yield return e;
            yield break;
        }
        int gap=Gap;
        foreach(var room in Rooms)
        {
            int margin=Plan.Enclosed?Math.Max(1,gap):1;
            int row=0,z=Walk?room.Z+margin:room.Z+(room.Depth-room.Runs.Sum(r=>r.Rows*(r.W+gap))+gap)/2;
            foreach(var r in room.Runs)
            {
                int left=room.X+(room.Span-r.Columns*(r.L+gap)+gap)/2;
                for(int i=0;i<r.Item.Count;i++)
                {
                    if(i%r.Columns==0 && Walk && row==room.Split)
                        z=room.Z+room.Depth-margin-room.South;
                    int x=left+i%r.Columns*(r.L+gap);
                    int turn=Walk?(row<room.Split?2:0):r.Item.Name.Contains("LCD",StringComparison.OrdinalIgnoreCase)?2:0;
                    yield return new(r.Item,x,z,r.L,r.W,room.Name,i,turn);
                    if((i+1)%r.Columns==0 || i+1==r.Item.Count){z+=r.W+gap;row++;}
                }
            }
        }
    }

    internal bool OnDeck(Footprint e)
    {
        if(customFloor!=null)
        {
            if(e.X<0 || e.Z<0 || e.X+e.L>X || e.Z+e.W>Z)return false;
            for(int z=e.Z;z<e.Z+e.W;z++)
            for(int x=e.X;x<e.X+e.L;x++)
                if(!customFloor.Contains((x,z)))return false;
            return true;
        }
        return Rooms.Any(r=>e.X>=r.X && e.X+e.L<=r.X+r.Span && e.Z>=r.Z && e.Z+e.W<=r.Z+r.Depth);
    }
    internal string? PlacementIssue(Footprint e,IReadOnlyList<Footprint> equipment)
    {
        if(!OnDeck(e))return "A wall or the edge of the deck overlaps "+e.Block.Name+".";
        if(equipment.Any(p=>p.Key!=e.Key && p.Overlaps(e.X,e.Z,e.L,e.W)))
            return "That space is occupied.";
        return null;
    }

    private void PlaceDoors(PlanBlock[] doors,PlanBlock[] gates,PlanBlock[] windows)
    {
        // Do not put openings at a T junction or across a corner.
        var slots=new List<(Wall W,int Start,int End)>();
        foreach(var w in Walls)
        {
            int start=w.Outer?1:0;
            var joints=Walls.Where(q=>w.Vertical!=q.Vertical && (w.Vertical?
                w.X>=q.X-1 && w.X<=q.X+q.Length:w.Z>=q.Z-1 && w.Z<=q.Z+q.Length))
                .Select(q=>w.Vertical?q.Z-w.Z:q.X-w.X).Where(p=>p>=0 && p<w.Length).Distinct().Order();
            foreach(var p in joints.Append(w.Length-(w.Outer?1:0)))
            {
                if(p>start)slots.Add((w,start,p));
                start=p+1;
            }
        }
        bool Add(PlanBlock item,bool outside,bool gate,bool onlyEmpty=false)
        {
            int span=Tiles(item.Length);
            var fit=slots.Where(s=>(!onlyEmpty||s.W.Openings.Count==0) && s.W.Outer==outside && s.End-s.Start>=span && !(Docks.Count>0&&s.W.Side=="East"))
                .OrderBy(s=>s.W.Openings.Count).ThenByDescending(s=>Walk && ExteriorDoors==0 && s.W.Z==Z-1).ThenByDescending(s=>s.End-s.Start).FirstOrDefault();
            if(fit.W==null)return false;
            slots.Remove(fit);
            int pos=(fit.Start+fit.End-span)/2;
            if(Walk && fit.W.Vertical && Rooms.FirstOrDefault(r=>r.Z==fit.W.Z && r.Depth==fit.W.Length) is {} room)
                pos=Math.Clamp(room.Lane-room.Z+(Gap-span)/2,fit.Start,fit.End-span);
            if(Walk && !fit.W.Vertical && !gate && Category(item.Name)=="Door")
                pos=Entrance(fit.W,fit.Start,fit.End,span,pos);
            fit.W.Openings.Add(new(item,pos,span,Tiles(item.Height),gate));
            if(pos-1>fit.Start)slots.Add((fit.W,fit.Start,pos-1));
            if(pos+span+1<fit.End)slots.Add((fit.W,pos+span+1,fit.End));
            return true;
        }
        if(doors.Length>0 && Add(doors[0],true,false))ExteriorDoors++;
        if(Walk && ExteriorDoors==0 && Add(EntryDoor,true,false)){ExteriorDoors++;AutoDoors++;}
        if(ExteriorDoors==0) Issues.Add("Add a personnel door for exterior access.");
        int placed=0;
        foreach(var b in gates.OrderByDescending(b=>b.Length))
            for(int i=0;i<b.Count && placed<512 && Add(b,true,true);i++)placed++;
        if(placed<GateCount)Issues.Add($"{GateCount-placed} gate(s) need more outside wall space.");
        foreach(var b in doors)
            for(int i=b==doors[0]?ExteriorDoors:0;i<b.Count && InnerDoors<512 && Add(b,false,false);i++)InnerDoors++;
        if(InnerDoors+ExteriorDoors<DoorCount)Issues.Add($"{DoorCount-InnerDoors-ExteriorDoors} personnel door(s) need more shared wall space.");
        if(Walk)while(InnerDoors<512 && Walls.Any(w=>!w.Outer && w.Openings.Count==0) &&
            Add(EntryDoor,false,false,onlyEmpty:true)){InnerDoors++;AutoDoors++;}
        foreach(var item in windows)
            for(int i=0;i<item.Count && Windows<512 && Add(item,true,false);i++)Windows++;
        if(Windows<WindowCount)Issues.Add("Some windows need a longer wall.");
        if(Walls.Any(w=>!w.Outer && w.Openings.Count==0))Issues.Add("Some partitions lack a door. Check room access.");
    }
    internal IEnumerable<PlanBlock> Structure()
    {
        if(LightCount is >0 and <=int.MaxValue)yield return new(Light,"Light armor 0.5 m",(int)LightCount);
        if(HeavyCount is >0 and <=int.MaxValue)yield return new(Heavy,"Heavy armor 0.5 m",(int)HeavyCount);
        foreach(var panels in Panes.GroupBy(b=>b.Id))
        {
            var p=panels.First();
            yield return new(p.Id,p.Name+(p.Id==LongSlope?" 5 m":" 2.5 m"),panels.Count(),0,p.L/2m,p.W/2m,p.H/2m);
        }
        if(AutoDoors>0)yield return EntryDoor with {Count=AutoDoors};
        if(LockRoom!=null)yield return EntryDoor with {Id=LockParts[^1].Id,Name="Airlock outer door"};
        if(Pads.Count>0)yield return new(FullArmor,"Platform supports 2.5 m",Pads.Count*Plan.Platform);
        foreach(var part in AutoParts())yield return part;
    }
}
