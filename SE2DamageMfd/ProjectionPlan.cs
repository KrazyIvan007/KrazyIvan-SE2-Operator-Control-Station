namespace VkbHosasControl;
internal sealed record ProjectionRequest(Guid Token,Guid World,int ProcessId,GridPlan Plan)
{
    // A pre-editor plugin would ignore the new fields and fill the cutouts.
    internal static string FileName(int pid,bool surfaces)=>(surfaces?"projection-tiles-":"projection-")+pid+".json";
    internal string FileNameForPlan()=>FileName(ProcessId,Plan.FloorSections!=null || Plan.RoofSections!=null);
}
internal sealed record LiveCost(Dictionary<string,decimal> Required,Dictionary<string,decimal> Optional);
internal sealed record ProjectCosts(int ProcessId,Guid World,Dictionary<string,LiveCost> Items);
internal sealed record ProjectionReply(Guid Token,string Message);
internal sealed partial class GridFloorPlan
{
    // Recipe IDs need not identify one unique prefab. Accept only explicit variants.
    internal static readonly Dictionary<string,string> Prefabs=new(StringComparer.OrdinalIgnoreCase)
    {
        [FullLight]="2eacbbf2-d8fb-4a78-91dc-7b492517ef97",
        [FullHeavy]="d4915136-8884-4cf8-9480-f5c98a76c8cf",
        [FlatPane]="ab164863-ffb2-4abc-8ac9-0268b68f8c26", // WindowFlat250
        [ShortSlope]="3a45338b-3c1d-4918-9324-e16474a66a5f", // WindowSlope250
        [LongSlope]="d8b56c12-6267-488a-8daa-9f13b6e86e06", // WindowSlopeLong500
        ["0def3318-b144-4c5c-9c00-f6e6c99a1c83"]="e7eb8f7b-b5b6-462b-b5f9-72ffc15d2297", // WindowFlat125
        [Light]="632d7385-12b9-47a6-802a-a610d0cbd1e0",
        [Heavy]="aa7cb050-c0d6-4311-8ee8-fdc96600b1a2",
        [Conveyor]="034682b5-9119-4498-9124-048da3d386b2",
        [Adapter]="3c749676-a4e4-479f-b1ea-8de50d09e3c6",
        ["99e6f4b8-f9f6-4b44-86ae-6b078555e56b"]="3dbc1840-4e08-4829-b921-1d6c87e57848",
        ["bd053051-8dac-460e-b207-069dedc2156b"]="b7f9c8e2-c576-4b8a-91be-eec2e10925a6",
        ["b6f93dad-50b7-4011-bad8-261432d96567"]="aee00883-775f-4c44-914b-72978e63dbbd",
        ["6a443a3d-b647-401d-91a9-5c0d4bf24c9a"]="a029b001-36b5-4508-b05b-0223662d91a5", // ControlSeat250
        ["d52316f5-0b71-4088-bd18-f86ae3d77914"]="c5d67afb-8335-4699-a14f-f40d1a2fe557", // Connector150
        ["8e919422-87d7-4c3f-92f5-56d67273f6a9"]="5695efd8-95ee-41da-b3c1-8f52cc94c1e2", // LCDFlat250
        ["7c07ebdd-2e13-4a98-9a70-216f09423289"]="57fca627-b35e-4e42-a3de-ec803a0df0f2", // LCDWide500
        ["976f1eb3-1293-45c3-be3a-fd06755bac33"]="f1d1956d-3d3a-45b2-be6e-f459c99b26f9", // Assembler500
        ["18b8c2c1-ca7f-4f20-8968-5fce39da6203"]="9d0a4105-1e47-474a-b538-9df7911c9d42", // Refinery750
        ["1639a863-106d-4007-82a4-c52d4df8505c"]="a17bf3a3-8ffc-4543-925e-3c59ffb18c1b", // CargoContainer150
        ["8650fd30-ad93-4e19-85b6-887c401a8111"]="51e6d0e7-6f67-4d22-8204-7b45453dbd1b", // CargoContainer250
        ["9c93effb-6b06-4dae-a762-f51633fa8245"]="421ce14a-8450-45e2-a3ae-86735ae7c4c4", // CargoContainer750
        ["54f38d97-9a6e-48ad-a036-beea022f77c3"]="9044593f-24f8-48d2-b6f8-8285c6e2766b", // Reactor250
        ["d5ed6f22-a376-4c48-adfb-ecb543b89775"]="6759e93d-5061-4a2c-ac3a-916ab467d680", // Reactor750
        ["659de8a1-1218-4b7b-93b7-2e5c3db1d1c2"]="7046873e-c9fe-408c-96c8-53a7f0e62bcd", // Battery150
        ["25adb83e-3ad5-464f-86b7-fe425bb85c19"]="b22450b6-ad1d-4902-a768-f54adb49516f", // Battery250
        ["ecf1470e-7eb7-4ec3-933b-3df820fb31a0"]="2e420bd1-8a02-4680-901d-14655204c043", // SlidingDoorNarrow250
    };
    internal sealed record Piece(string Id,string Name,int X,int Y,int Z,int L=1,int H=1,int W=1,int Turn=0,Mount? Port=null);
    internal string? CopyIssue()
    {
        if(Plan.FloorSections is {Length:0})return "Add a floor before copying to SE2.";
        if(BuildPlan.Moves==null && !BuildPlan.Blocks.Any(b=>!RoutePart(b.Id) && b.Group is not ("Door" or "Gate")))
            return "Add equipment first.";
        if(PlacementError!=null)return PlacementError;
        if(Plan.Moves==null && AccessError!=null)return AccessError;
        if(!Plan.LayoutSet)return "Choose Blueprint/Layout Editor, then Apply Layout or Save Layout before copying to SE2.";
        if(BuildPlan.Blocks.FirstOrDefault(b=>!b.Reserved && (!Prefabs.ContainsKey(b.Id) || b.Id is ShortSlope or LongSlope)) is {} unknown)return $"No verified projection variant for {unknown.Name}.";
        if(RouteError!=null)return RouteError;
        if(BuildPlan.Blocks.Where(b=>b.Id==Conveyor).Sum(b=>b.Count)>Junctions.Count ||
           BuildPlan.Blocks.Where(b=>b.Id==Adapter).Sum(b=>b.Count)>Adapters)
            return "Remove extra manual conveyor parts. The editor calculates the required quantities.";
        long count=LightCount+HeavyCount+Panes.Count+BuildPlan.Blocks.Where(b=>!b.Reserved && !RoutePart(b.Id)).Sum(b=>b.Count)+Junctions.Count+Adapters+AutoDoors+(LockRoom==null?0:1)+(long)Pads.Count*Plan.Platform;
        int height=Y+Math.Max(Plan.Platform*5,Junctions.Count>0&&!Overhead?1:0);
        if(count>30000 || Math.Max(Right-Left,Math.Max(height,Bottom-NorthEdge))>512)
            return "This experimental copy supports up to 30,000 blocks and 256 m per axis.";
        if(Plan.Enclosed && Plan.Moves==null && ExteriorDoors==0)return "Add an exterior sliding door first.";
        if(DoorCount+GateCount+WindowCount+AutoDoors!=Walls.Sum(w=>w.Openings.Count) || Docks.Count!=BuildPlan.Blocks.Where(b=>b.Group=="Dock").Sum(b=>b.Count))
            return "Resolve unplaced doors, windows and connectors before copying.";
        return null;
    }

    internal IEnumerable<Piece> Pieces()
    {
        var spec=Plan.Armor??new();
        foreach(var (x,z) in Pads)
            for(int n=1;n<=Plan.Platform;n++)yield return new(FullArmor,"Platform support",x,-5*n,z,5,5,5);
        foreach(var piece in LockParts)yield return piece;
        foreach(var b in Equipment())
        {
            // Also runs inside SE2. Never resolve a prefab for a reserved footprint.
            if(b.Block.Reserved)continue;
            yield return new(b.Block.Id,b.Block.Name,b.X,1,b.Z,b.L,Tiles(b.Block.Height),b.W,b.Turn,
                Ports.TryGetValue((b.X,b.Z),out var port)?port:null);
        }
        var wallCells=new HashSet<(int,int)>();
        foreach(var wall in Walls)
        {
            for(int i=0;i<wall.Length;i++)
            {
                int x=wall.X+(wall.Vertical?0:i),z=wall.Z+(wall.Vertical?i:0);
                if(!wallCells.Add((x,z)))throw new InvalidOperationException("Overlapping wall corners.");
                var d=wall.Openings.FirstOrDefault(o=>o.Start<=i&&o.Start+o.Span>i);
                int sill=d?.Window==true?Math.Min(2,Math.Max(0,Y-Rise-2-d.Height)):0;
                if(d!=null && d.Start==i)yield return new(d.Block.Id,d.Block.Name,x,1+sill,z,wall.Vertical?1:d.Span,d.Height,wall.Vertical?d.Span:1,wall.Vertical?1:0);
                for(int y=1;y<=sill;y++)yield return new(wall.Heavy?Heavy:Light,wall.Side+" sill",x,y,z);
                for(int y=sill+(d?.Height??0)+1;y<Top(z);y++)
                    if(!penetrations.Contains((x,y,z)))yield return new(wall.Heavy?Heavy:Light,wall.Side+" wall",x,y,z);
            }
        }
        var steps=RoofSteps().ToHashSet();
        foreach(var strip in Deck)
        for(int z=strip.Z;z<strip.Z+strip.Depth;z++)
        for(int x=strip.Left;x<strip.Right;x++)
            if(!penetrations.Contains((x,0,z)))yield return new(spec.Floor?Heavy:Light,"Floor",x,0,z);
        if(!Glass)
        foreach(var strip in RoofDeck)
        for(int z=strip.Z;z<strip.Z+strip.Depth;z++)
        for(int x=strip.Left;x<strip.Right;x++)
        {
            yield return new(spec.Roof?Heavy:Light,"Roof",x,Top(z),z);
            if(steps.Contains(z)&&!wallCells.Contains((x,z))) yield return new(spec.Roof?Heavy:Light,"Roof",x,Top(z)-1,z);
        }
        if(Glass)foreach(var piece in GlassPieces())yield return piece;
        if(RouteError!=null)throw new InvalidOperationException(RouteError);
        foreach(var p in Ports.Values.Where(p=>p.Wide))
            yield return new(Adapter,"Conveyor adapter",p.X-1,p.Y,p.Z-1,3,1,3,Overhead?5:4);
        foreach(var p in Junctions)yield return new(Conveyor,"Conveyor junction",p.X,p.Y,p.Z);
    }
}
