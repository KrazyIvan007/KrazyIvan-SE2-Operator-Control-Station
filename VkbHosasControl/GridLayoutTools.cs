using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using static VkbHosasControl.GridFloorPlan;
using XY=System.Windows.Point;

namespace VkbHosasControl;

internal partial class GridLayoutWindow
{
    private Button? tool;
    private bool drawing;
    private int wallIndex=-1,segmentIndex=-1;
    private readonly List<Line> preview=[];
    private WalkLine[] segments=[];

    private void ToolClick(object sender,RoutedEventArgs e)
    {
        ChooseTool((Button)sender);
        Map.Focus();
    }

    private void ChooseTool(Button next)
    {
        EndDrag();
        selected=null;
        roomSelection=null;
        wallIndex=-1;
        tool=next;
        ConfigureSurfaces();
        foreach(var button in new[]{ItemsTool,PathTool,WallsTool,FloorTool,RoofTool,RoomsTool})
            Selector.SetIsSelected(button,button==tool);
        RotateLeft.Visibility=RotateRight.Visibility=tool==ItemsTool?Visibility.Visible:Visibility.Collapsed;
        AutoPath.Visibility=tool==PathTool?Visibility.Visible:Visibility.Collapsed;
        Draw();
    }
    private void ShowInstructions()
    {
        Selection.Text=pending is {} block?$"Click to place {block.Block.Name}  ·  Esc cancels":
            SurfaceTool?SurfaceInstructions():
            tool==WallsTool?"Drag to draw or move a wall. Shift+drag starts on a wall. Right-click to delete.":
            tool==PathTool?"Drag a line sideways to bend it. Drag from empty space to draw a section. Right-click to remove it.":
            Describe(Selected);
    }
    private void AutoPathClick(object sender,RoutedEventArgs e)
    {
        if(!copying && Plan.WalkLines!=null)Commit(displayed.ToList(),null,resetPath:true);
    }

    private (int X,int Z) TileAt(XY p)=>((int)Math.Floor((p.X-left)/scale),(int)Math.Floor((p.Y-top)/scale));
    private XY Center(int x,int z)=>new(left+(x+.5)*scale,top+(z+.5)*scale);
    private int WallAt(XY p)
    {
        var (x,z)=TileAt(p);
        return Layout.Walls.FindIndex(w=>w.Vertical?x==w.X && z>=w.Z && z<w.Z+w.Length:
            z==w.Z && x>=w.X && x<w.X+w.Length);
    }
    private int SegmentAt(XY p)
    {
        double best=Math.Max(scale*.85,4);
        int hit=-1;
        for(int i=0;i<segments.Length;i++)
        {
            var (x,z,u,v)=segments[i];
            var a=Center(x,z);var b=Center(u,v);
            double distance=(p-new XY(Math.Clamp(p.X,a.X,b.X),Math.Clamp(p.Y,a.Y,b.Y))).Length;
            if(distance<best){best=distance;hit=i;}
        }
        return hit;
    }

    // The automatic route consists of half-metre steps. Collapse straight runs
    // into drag handles but keep every branch and corner as a fixed junction.
    private WalkLine[] Runs()
    {
        var edges=new HashSet<WalkLine>();
        var junctions=new Dictionary<(int,int),int>();
        foreach(var (x,z,u,v) in Layout.Paths.Skip(Layout.EntrancePoint==null?0:1))
        {
            int dx=x==u?0:1,dz=z==v?0:1;
            int a=Math.Min(x,u),b=Math.Min(z,v);
            while(a<Math.Max(x,u) || b<Math.Max(z,v))
            {
                if(edges.Add(new(a,b,a+dx,b+dz)))
                {
                    junctions[(a,b)]=junctions.GetValueOrDefault((a,b))+1;
                    junctions[(a+dx,b+dz)]=junctions.GetValueOrDefault((a+dx,b+dz))+1;
                }
                a+=dx;b+=dz;
            }
        }
        // Leave a full half-width on either side of a doorway. Dragging one room's
        // aisle then reconnects on this side instead of shifting the crossing.
        foreach(var wall in Layout.Walls)
        foreach(var door in wall.Openings.Where(d=>!d.Window))
        for(int offset=door.Start;offset<door.Start+door.Span;offset++)
        {
            void Pin(int side)
            {
                var tile=wall.Vertical?(wall.X+side,wall.Z+offset):(wall.X+offset,wall.Z+side);
                if(junctions.ContainsKey(tile))junctions[tile]=-1;
            }
            Pin(-2);
            Pin(2);
        }
        var runs=new List<WalkLine>();
        foreach(var (x,z,u,v) in edges)
        {
            int dx=u-x,dz=v-z;
            if(junctions[(x,z)]==2 && edges.Contains(new(x-dx,z-dz,x,z)))continue;
            int a=u,b=v;
            while(junctions[(a,b)]==2 && edges.Contains(new(a,b,a+dx,b+dz))){a+=dx;b+=dz;}
            runs.Add(new(x,z,a,b));
        }
        return runs.ToArray();
    }

    private void DrawTools()
    {
        if(!drawing){wallIndex=-1;ClearPreview();}
        if(tool!=PathTool)return;
        AutoPath.IsEnabled=Plan.WalkLines!=null;
        segments=Runs();
        foreach(var (x,z,u,v) in segments)
        {
            var a=Center(x,z); var b=Center(u,v);
            Map.Children.Add(new Line{X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,Stroke=Paint("#7CEAFF"),StrokeThickness=2,IsHitTestVisible=false});
            if((a-b).Length<14)continue;
            var grip=new Rectangle{Width=8,Height=8,RadiusX=2,RadiusY=2,Fill=Paint("#9EF1FF"),Stroke=Paint("#082030"),IsHitTestVisible=false};
            Canvas.SetLeft(grip,(a.X+b.X)/2-4);
            Canvas.SetTop(grip,(a.Y+b.Y)/2-4);
            Map.Children.Add(grip);
        }
    }
    private void ClearPreview()
    {
        foreach(var l in preview)Map.Children.Remove(l);
        preview.Clear();
    }
    private void Preview(WalkLine segment,string color)
    {
        var a=Center(segment.X,segment.Z);var b=Center(segment.EndX,segment.EndZ);
        var line=new Line{X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,IsHitTestVisible=false,Stroke=Paint(color,.85),
            StrokeThickness=Math.Max(3,tool==PathTool?scale*3:scale),
            StrokeStartLineCap=System.Windows.Media.PenLineCap.Square,StrokeEndLineCap=System.Windows.Media.PenLineCap.Square};
        preview.Add(line);Map.Children.Add(line);
    }
    private void BeginLine(XY start,bool startNewWall)
    {
        if(scale<=0)return;
        origin=start;
        drawing=true;
        wallIndex=tool==WallsTool && !startNewWall?WallAt(start):-1;
        segmentIndex=tool==PathTool?SegmentAt(start):-1;
        PreviewLine(start);
    }
    private void PreviewLine(XY at)
    {
        if(!drawing)
        {
            int i=tool==PathTool?SegmentAt(at):-1;
            Map.Cursor=tool==WallsTool?(WallAt(at)>=0?Cursors.SizeAll:Cursors.Cross):
                i>=0?(segments[i].X==segments[i].EndX?Cursors.SizeWE:Cursors.SizeNS):Cursors.Cross;
            return;
        }
        ClearPreview();
        if(tool==WallsTool)
        {
            var (x,z,n,vertical,_)=ProposedWall(at);
            Preview(new(x,z,x+(vertical?0:n-1),z+(vertical?n-1:0)),"#8AFFBC");
            Selection.Text=$"{(wallIndex<0?"New wall":"Move wall")}   ·   {n/2m:0.#} m   ·   Esc to cancel";
        }
        else foreach(var line in ProposedPath(at))Preview(line,"#6AE9FF");
    }
    private void FinishLine(XY at)
    {
        int wall=wallIndex,segment=segmentIndex;
        bool moved=(at-origin).Length>=3;
        EndDrag();
        if(!moved)
        {
            if(wall>=0)
            {
                var w=Layout.Walls[wall];
                Preview(new(w.X,w.Z,w.X+(w.Vertical?0:w.Length-1),w.Z+(w.Vertical?w.Length-1:0)),"#8AFFBC");
                Selection.Text="Wall selected. Delete also removes its attached doors and windows.";
            }
            return;
        }
        if(tool==WallsTool)ChangeWall(wall,ProposedWall(at));
        else
        {
            var change=ProposedPath(at);
            if(change.Length==0)return;
            Commit(displayed.ToList(),null,path:[..segments.Where((_,i)=>i!=segment),..change]);
        }
    }
    private WalkLine[] ProposedPath(XY at)
    {
        var (x,z)=TileAt(origin);var (u,v)=TileAt(at);
        if(segmentIndex<0)
        {
            if(u==x && v==z)return [];
            return [Math.Abs(u-x)>=Math.Abs(v-z)?new(x,z,u,z):new(x,z,x,v)];
        }
        var s=segments[segmentIndex];
        int dx=s.X==s.EndX?u-x:0,dz=s.Z==s.EndZ?v-z:0;
        if(dx==0 && dz==0)return [];
        // A dogleg reconnects both ends, including any adjoining branches.
        int a=s.X+dx,b=s.Z+dz,c=s.EndX+dx,d=s.EndZ+dz;
        return [new(s.X,s.Z,a,b),new(a,b,c,d),new(c,d,s.EndX,s.EndZ)];
    }

    private WallLine ProposedWall(XY at)
    {
        var (x,z)=TileAt(origin);var (u,v)=TileAt(at);
        if(wallIndex>=0)
        {
            var w=Layout.Walls[wallIndex];
            return new(w.X+u-x,w.Z+v-z,w.Length,w.Vertical,w.Side);
        }
        bool vertical=Math.Abs(u-x)<Math.Abs(v-z);
        return vertical?new(x,Math.Min(z,v),Math.Abs(v-z)+1,true,"Interior"):
            new(Math.Min(x,u),z,Math.Abs(u-x)+1,false,"Interior");
    }

    private void ChangeWall(int index,WallLine? change)
    {
        if(copying || index<0 && change==null || index>=Layout.Walls.Count)return;
        var walls=Layout.Walls.Select(w=>new WallLine(w.X,w.Z,w.Length,w.Vertical,w.Side)).ToList();
        var items=displayed.ToList();
        if(change is {} line)
        {
            // Let the user start or end against another wall without duplicating its corner.
            if(index<0)
            {
                if(line.Length<2)return;
                bool Occupied(int n)=>WallAt(Center(line.X+(line.Vertical?0:n),line.Z+(line.Vertical?n:0)))>=0;
                if(Occupied(line.Length-1))line=line with {Length=line.Length-1};
                if(Occupied(0))line=line with {Length=line.Length-1,X=line.X+(line.Vertical?0:1),Z=line.Z+(line.Vertical?1:0)};
                if(line.Length<1)return;
            }
            bool Outside(int x,int z)=>!Layout.Deck.Any(s=>x>=s.Left && x<s.Right && z>=s.Z && z<s.Z+s.Depth);
            string SideAt(int n)
            {
                int x=line.X+(line.Vertical?0:n),z=line.Z+(line.Vertical?n:0);
                return line.Vertical?(Outside(x-1,z)?"West":Outside(x+1,z)?"East":"Interior"):
                    Outside(x,z-1)?"North":Outside(x,z+1)?"South":"Interior";
            }
            string side=SideAt(0);
            if(!Layout.Plan.Enclosed || Enumerable.Range(0,line.Length).Any(n=>SideAt(n)!=side))side="Interior";
            change=line with {Side=side};
        }
        if(index<0)walls.Add(change!.Value);
        else
        {
            var old=walls[index];
            if(change==old)return;
            bool Attached(Footprint f)=>!Layout.IsStaged(f) && WallPart(f.Group) && f.Overlaps(old.X,old.Z,old.Vertical?1:old.Length,old.Vertical?old.Length:1);
            if(change is {} updated)
            {
                items=items.Select(f=>Attached(f)?f with {X=f.X+updated.X-old.X,Z=f.Z+updated.Z-old.Z}:f).ToList();
                walls[index]=updated;
            }
            else
            {
                items.RemoveAll(f=>Attached(f));
                walls.RemoveAt(index);
            }
        }
        Commit(items,null,walls.ToArray());
    }
}
