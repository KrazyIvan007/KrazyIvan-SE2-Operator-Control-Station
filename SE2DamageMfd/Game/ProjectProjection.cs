#if !SE2_PLAYTEST
using System.Diagnostics;
using System.Text.Json;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Simulation.GameSystems.BlockPlacement;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Game.Components.Models;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using SE2Core;
using VkbHosasControl;
using Piece=VkbHosasControl.GridFloorPlan.Piece;
namespace SE2DamageMfd.Game;

// Build only clipboard data. SE2 handles the user's subsequent paste, placement checks and welding.
internal sealed class ProjectProjection
{
    private static ProjectProjection? active;
    private static long next;
    private readonly Dictionary<string,(PrefabDefinition Prefab,CubeBlockDefinition Block)> definitions=new();
    private readonly GridFloorPlan layout;
    private readonly Session session;
    private readonly GridBuilder builder;
    private readonly ProjectionRequest request;
    private readonly long expires=Environment.TickCount64+39000;
    private readonly IEnumerator<Piece> pieces;

    private Vector3I min=new(int.MaxValue),max=new(int.MinValue);
    private int count;
    private (int Height,int Depth,int Left)? corner;
    private RelativeTransform cornerTransform;
    private CubeBlockDefinition? cornerBlock;
    private ProjectProjection(ProjectionRequest r,Session client)
    {
        session=client; request=r;
        var p=r.Plan;
        if(p.LayoutBlocks is {Length:>300} || p.LayoutBlocks!=null && (p.Moves==null || p.LayoutBlocks.Any(b=>b.Count is <1 or >30000 ||
               b.Length is <=0 or >256 || b.Width is <=0 or >256 || b.Height is <=0 or >256) || p.LayoutBlocks.Sum(b=>b.Count)>30000) ||
            p.Platform is <0 or >100 || p.Blocks.Length>300 ||
            p.Blocks.Length==0 && !(p.LayoutSet && p.LayoutBlocks!=null && p.Moves is {Length:0}) ||
            p.Length is <=0 or >256 || p.Width is <=0 or >256 || p.Height is <=0 or >256 ||
            p.Aisle is <0 or >100 || p.LayoutSeed<0 || p.Blocks.Any(b=>b.Count is <1 or >30000||b.Length is <=0 or >256||
                b.Width is <=0 or >256||b.Height is <=0 or >256) || p.Blocks.Sum(b=>b.Count)>30000)
            throw new InvalidOperationException("Invalid projection dimensions or count.");
        var f=new GridFloorPlan(p);
        if(f.CopyIssue() is string error)throw new InvalidOperationException(error);
        builder=new GridBuilder(Sessions.Server!,null!);
        layout=f;
        pieces=f.Pieces().GetEnumerator();
    }
    private (PrefabDefinition Prefab,CubeBlockDefinition Block) Resolve(string id)
    {
        if(definitions.TryGetValue(id,out var def))return def;
        if(!DefinitionManager.Instance.TryGetDefinition<PrefabDefinition>(Guid.Parse(GridFloorPlan.Prefabs[id]),out var prefab) ||
           prefab.Composition.TryGetDefinition<CubeBlockComponent,CubeBlockDefinition>() is not {} block)
            throw new InvalidOperationException("A required block is unavailable in this SE2 build.");
        return definitions[id]=(prefab,block);
    }

    private (PrefabDefinition Prefab,Vector3I Pos,IntegerOrientation Rotation) Locate(Piece b)
    {
        var (prefab,block)=Resolve(b.Id);
        var rot=b.Turn switch
        {
            0=>IntegerOrientation.Identity,
            1=>new IntegerOrientation(Base6Directions.Direction.Right,Base6Directions.Direction.Up),
            2=>new IntegerOrientation(Base6Directions.Direction.Backward,Base6Directions.Direction.Up),
            // The adapter's small port faces forward in its prefab.
            3=>new IntegerOrientation(Base6Directions.Direction.Left,Base6Directions.Direction.Up),
            5=>new IntegerOrientation(Base6Directions.Direction.Up,Base6Directions.Direction.Forward),
            4=>new IntegerOrientation(Base6Directions.Direction.Down,Base6Directions.Direction.Forward),
            _=>throw new InvalidOperationException("Unknown projection rotation.")
        };
        var t=RelativeTransform.Identity;
        t.Orientation=rot.GetQuaternion();
        var (box,_)=block.ComputeBlockBoundsAndRotation(t);
        var size=box.Max-box.Min+Vector3I.One;
        if(size.X<=0 || size.Y<=0 || size.Z<=0 || size.X>b.L*2 || size.Y>b.H*2 || size.Z>b.W*2)
            throw new InvalidOperationException($"{b.Name} needs {size.X*.25:0.##} × {size.Z*.25:0.##} × {size.Y*.25:0.##} m. Check block dimensions.");
        var start=new Vector3I(b.X*2+(b.L*2-size.X)/2,b.Y*2,b.Z*2+(b.W*2-size.Z)/2);
        if(b.Port is {} port)
        {
            // Center in whole half-metre cells, including odd spare widths.
            start.X=b.X*2+((b.L*2-size.X)/4)*2;
            start.Z=b.Z*2+((b.W*2-size.Z)/4)*2;
            if(GridFloorPlan.Category(b.Name)=="Dock")start.X=b.X*2;
            CheckPort(b,port,prefab,start-box.Min,rot);
        }
        if(b.Id is GridFloorPlan.Conveyor or GridFloorPlan.Adapter &&
           (size.X!=b.L*2 || size.Y!=b.H*2 || size.Z!=b.W*2))
            throw new InvalidOperationException($"{b.Name} no longer matches the planned fitting.");
        if(GridFloorPlan.Category(b.Name)=="Dock")start.X=b.X*2;
        // SE2 stores a paste pivot as a real block's child transform, in metres.
        // Choose a corner on the lowest course, even on stepped or raised foundations.
        var key=(start.Y,start.Z,start.X);
        if(corner==null || key.CompareTo(corner.Value)<0)
        {
            corner=key; cornerBlock=block;
            cornerTransform=new RelativeTransform(.25f*(start-box.Min),rot.GetQuaternion());
        }
        min=Vector3I.Min(min,start);max=Vector3I.Max(max,start+size-Vector3I.One);
        return (prefab,start-box.Min,rot);
    }

    private void CheckPort(Piece piece,GridFloorPlan.Mount port,PrefabDefinition prefab,Vector3I position,IntegerOrientation rotation)
    {
        // The vanilla catalog supplies the mount even on servers without rendering dummies.
        // If model data is available, verify it before replacing the player's clipboard.
        var model=prefab.Composition.TryGetDefinition<ModelComponent,ModelComponentDefinition>();
        if(model==null || model.Dummies.IsDefaultOrEmpty)return;
        var dummy=model.Dummies.FirstOrDefault(d=>string.Equals(d.Name,port.Port,StringComparison.OrdinalIgnoreCase));
        if(dummy==null)
        {
            if(model.Dummies.Any(d=>d.Name?.Contains("Conveyor",StringComparison.OrdinalIgnoreCase)==true))
                throw new InvalidOperationException($"No matching {piece.Name} port. Check the installed block variant.");
            return;
        }
        var at=Vector3.Transform(dummy.GetMatrix().Translation,rotation.GetQuaternion())*4+(Vector3)position;
        // Quarter-metre cell centres have integer coordinates. Port faces are halfway between cells.
        float x=2*port.X+.5f, y=2*port.Y+.5f, z=2*port.Z+.5f;
        if(port.Port=="SmallConveyor_Back_01")x+=1;
        else if(port.Port is "ConveyorLeft" or "ConveyorRight")
        {
            var (dx,dz)=GridFloorPlan.RotateOffset(port.Port=="ConveyorLeft"?1:-1,0,piece.Turn);
            x+=dx;z+=dz;
        }
        else y+=layout.Overhead?-1:1;
        if(Math.Abs(at.X-x)>.25f || Math.Abs(at.Y-y)>.25f || Math.Abs(at.Z-z)>.25f ||
           Math.Abs(dummy.Scale.X-(port.Wide?1.5f:.5f))>.1f)
            throw new InvalidOperationException($"{piece.Name} {port.Port} does not align with the conveyor. Check block dimensions.");
    }

    private string? Advance()
    {
        long start=Stopwatch.GetTimestamp();
        while(Stopwatch.GetElapsedTime(start).TotalMilliseconds<2)
        {
            if(!pieces.MoveNext())
            {
                var grid=builder.CompileObjectBuilder();
                var bundle=new EntityBundle();
                bundle.Add(grid,default,true);
                var data=new BlockPlacerEntityBundle(bundle,new BoundingBoxI(min,max)) {PivotBlock=cornerBlock!,PivotTransform=cornerTransform};
                if(bundle.Roots!=1 || data.GetRoot()!=grid) throw new InvalidOperationException("SE2 rejected the grid root.");
                var clipboard=session.SessionComponents.Get<ClipboardSessionComponent>();
                clipboard.Store(data);
                if(!clipboard.Has<BlockPlacerEntityBundle>())throw new InvalidOperationException("Clipboard did not accept the grid.");
                string network=layout.Junctions.Count==0?"":$" including {layout.Junctions.Count:N0} junctions and {layout.Adapters} adapters";
                return $"Copied {count:N0} blocks{network}. Press Ctrl+V to place. Survival uses a weldable projection. Creative builds immediately.";
            }
            if(++count>30000)throw new InvalidOperationException("Projection exceeds 30,000 blocks with conveyors.");
            var (def,pos,rot)=Locate(pieces.Current);
            builder.AddBlock(pos,rot,def);
        }
        return null;
    }
    internal static void Tick(long now,string telemetry)
    {
        if(active==null && now<next)return;
        next=now+500;
        string folder=Path.GetDirectoryName(telemetry)!;
        string path=Path.Combine(folder,active?.request.FileNameForPlan()??ProjectionRequest.FileName(Environment.ProcessId,true));
        if(active==null && !File.Exists(path))
            path=Path.Combine(folder,ProjectionRequest.FileName(Environment.ProcessId,false));
        Guid token=active?.request.Token??default;
        try
        {
            if(active==null&&!File.Exists(path))return;
            var client=Sessions.Client;
            var id=(client?.SessionComponents.TryGet<GameSaveInfoSessionComponent>()??Sessions.Server?.SessionComponents.TryGet<GameSaveInfoSessionComponent>())?.PersistentID;
            if(active==null)
            {
                var file=new FileInfo(path);
                if(file.Length>512000||file.LastWriteTimeUtc<DateTime.UtcNow.AddSeconds(-6)){file.Delete();return;}
                var r=JsonSerializer.Deserialize<ProjectionRequest>(File.ReadAllBytes(path));
                file.Delete();
                if(r==null||r.Token==Guid.Empty||r.ProcessId!=Environment.ProcessId)return;
                token=r.Token;
                if(Sessions.Server==null||client==null||r.World!=id||id==Guid.Empty)throw new InvalidOperationException("Open the original Single Player save first.");
                active=new(r,client);
            }
            if(!ReferenceEquals(client,active.session)||id!=active.request.World||Sessions.Server==null||now>=active.expires)
                throw new InvalidOperationException("Session changed or copy expired.");
            if(active.Advance() is string message)Finish(message);
        }
        catch(Exception ex)
        {
            Log.Write("Project projection: "+ex);
            Finish("Projection stopped. "+ex.Message);
        }
        void Finish(string message)
        {
            active?.pieces.Dispose();active=null;
            if(token==Guid.Empty)return;
            try
            {
                File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(new ProjectionReply(token,message)));
                File.Move(path+".tmp",path+".reply",true);
            }
            catch(IOException){ }
            catch(UnauthorizedAccessException){ }
        }
    }
}
#endif
