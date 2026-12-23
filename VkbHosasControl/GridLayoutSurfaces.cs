using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static VkbHosasControl.GridFloorPlan;
using XY=System.Windows.Point;

namespace VkbHosasControl;

internal partial class GridLayoutWindow
{
    private bool addingTiles;
    private Room? roomSelection;
    private Rectangle? tilePreview;
    private bool SurfaceTool=>tool==FloorTool || tool==RoofTool || tool==RoomsTool;
    private bool EditableSize=>(long)Layout.X*Layout.Z<=1000000;

    private void ConfigureSurfaces()
    {
        if(tool==RoofTool && !Plan.Enclosed)
        {
            tool=FloorTool;
            Selector.SetIsSelected(RoofTool,false);
            Selector.SetIsSelected(FloorTool,true);
        }
        RoofTool.IsEnabled=Plan.Enclosed;
        RoofTool.ToolTip=Plan.Enclosed?"Edit roof coverage independently of the floor.":"Choose Edit Footprint and enable Enclosed building first.";
        bool brush=tool==FloorTool || tool==RoofTool;
        bool rebuild=Plan.Enclosed && (tool==FloorTool || tool==WallsTool);
        SurfaceControls.Visibility=SurfaceTool || rebuild?Visibility.Visible:Visibility.Collapsed;
        PaintRemove.Visibility=PaintAdd.Visibility=brush?Visibility.Visible:Visibility.Collapsed;
        AutoExterior.Visibility=Plan.Enclosed && (tool==FloorTool || tool==RoomsTool)?Visibility.Visible:Visibility.Collapsed;
        RebuildExterior.Visibility=rebuild?Visibility.Visible:Visibility.Collapsed;
        DeleteRoom.Visibility=tool==RoomsTool?Visibility.Visible:Visibility.Collapsed;
        DeleteRoom.IsEnabled=roomSelection!=null;
        Selector.SetIsSelected(PaintAdd,addingTiles);
        Selector.SetIsSelected(PaintRemove,!addingTiles);
    }

    private void BrushClick(object sender,RoutedEventArgs e)
    {
        addingTiles=sender==PaintAdd;
        ConfigureSurfaces();
        ShowInstructions();
        Map.Focus();
    }

    private string SurfaceInstructions()
    {
        if(!EditableSize)return "Use a smaller footprint to edit individual tiles.";
        if(tool==RoomsTool)return roomSelection is {} r?
            $"{TitleFor(r.Name)}  ·  {Layout.Occupants(r)} items. Delete removes the highlighted floor, roof and contents.":
            "Click inside a room to preview deletion. Shared walls stay in place.";
        var layer=tool==FloorTool?"floor":"roof";
        var area=tool==FloorTool?Layout.Area:Layout.RoofArea;
        return $"{(addingTiles?"Add":"Remove")} {layer}  ·  {area/4m:N2} m² total. Click a tile or drag a rectangle. Esc cancels.";
    }

    private bool OnMap(XY at)
    {
        if(scale<=0 || !EditableSize)return false;
        var (x,z)=TileAt(at);
        return x>=0 && x<Layout.X && z>=0 && z<Layout.Z;
    }
    private Room? RoomAt(XY at)
    {
        if(!OnMap(at))return null;
        var (x,z)=TileAt(at);
        return Layout.Rooms.FirstOrDefault(r=>r.Contains(x,z));
    }
    private void SelectRoom(XY at)
    {
        var r=RoomAt(at);
        if(tool!=RoomsTool)ChooseTool(RoomsTool);
        roomSelection=r;
        Draw();
        Map.Focus();
    }
    private Strip Range(XY start,XY end)
    {
        var (x,z)=TileAt(start);
        var (u,v)=TileAt(end);
        u=Math.Clamp(u,0,Layout.X-1);
        v=Math.Clamp(v,0,Layout.Z-1);
        return new(Math.Min(x,u),Math.Max(x,u)+1,Math.Min(z,v),Math.Abs(z-v)+1);
    }

    private void ClearAreaPreview()
    {
        if(tilePreview!=null)Map.Children.Remove(tilePreview);
        tilePreview=null;
    }
    private void PreviewArea(XY at)
    {
        if(tool==RoomsTool){Map.Cursor=RoomAt(at)!=null?Cursors.Hand:Cursors.Arrow;return;}
        Map.Cursor=Cursors.Cross;
        if(!drawing || !OnMap(origin))return;
        var rect=Range(origin,at);
        if(tilePreview==null)
        {
            string color=addingTiles?"#70E6B1":"#FF9878";
            tilePreview=new(){IsHitTestVisible=false,Stroke=Paint(color),Fill=Paint(color,.36),StrokeThickness=1.5};
            Map.Children.Add(tilePreview);
        }
        Canvas.SetLeft(tilePreview,left+rect.Left*scale);
        Canvas.SetTop(tilePreview,top+rect.Z*scale);
        tilePreview.Width=(rect.Right-rect.Left)*scale;
        tilePreview.Height=rect.Depth*scale;
        Selection.Text=$"{(addingTiles?"Add":"Remove")} {(tool==FloorTool?"floor":"roof")}   ·   {(rect.Right-rect.Left)/2m:0.#} × {rect.Depth/2m:0.#} m   ·   Esc cancels";
    }

    private void DrawSurfaces()
    {
        if(!SurfaceTool)return;
        DeleteRoom.IsEnabled=roomSelection!=null;
        if(!EditableSize)return;
        void Overlay(IEnumerable<Strip> sections,string color,double opacity)
        {
            var outline=new GeometryGroup{FillRule=FillRule.Nonzero};
            foreach(var s in sections)
                outline.Children.Add(new RectangleGeometry(new Rect(left+s.Left*scale,top+s.Z*scale,(s.Right-s.Left)*scale,s.Depth*scale)));
            if(outline.Children.Count==0)return;
            var shape=outline.GetOutlinedPathGeometry();
            shape.Freeze();
            Map.Children.Add(new System.Windows.Shapes.Path{Data=shape,Fill=Paint(color,opacity),Stroke=Paint(color,.94),StrokeThickness=1.4,IsHitTestVisible=false});
        }
        if(tool==RoomsTool)
        {
            if(roomSelection!=null)Overlay(Sections(RoomMask(roomSelection)),"#FF876B",.34);
            return;
        }
        var boundary=new Rectangle{Width=scale*Layout.X,Height=scale*Layout.Z,IsHitTestVisible=false,
            Stroke=Paint("#86A5C0"),StrokeDashArray=[4,4],Fill=Paint("#081523",tool==RoofTool?.68:.12)};
        Canvas.SetLeft(boundary,left);Canvas.SetTop(boundary,top);Map.Children.Add(boundary);
        Overlay(tool==RoofTool?Layout.RoofDeck:Layout.Deck,tool==RoofTool?"#83CFFF":"#68E3CC",tool==RoofTool?.31:.12);
    }

    private bool[,] Mask(IEnumerable<Strip> strips)
    {
        var cells=new bool[Layout.X,Layout.Z];
        foreach(var s in strips)
        for(int z=s.Z;z<s.Z+s.Depth;z++)
        for(int x=s.Left;x<s.Right;x++)cells[x,z]=true;
        return cells;
    }
    // Coalesce neighboring rows with the same spans. A small hole in a large
    // floor takes four rectangles, independent of the floor's tile count.
    private static Strip[] Sections(bool[,] cells)
    {
        var result=new List<Strip>();
        var last=new Dictionary<(int,int),int>();
        for(int z=0;z<cells.GetLength(1);z++)
        for(int x=0;x<cells.GetLength(0);)
        {
            if(!cells[x,z]){x++;continue;}
            int start=x++;
            while(x<cells.GetLength(0) && cells[x,z])x++;
            if(last.TryGetValue((start,x),out int i) && result[i].Z+result[i].Depth==z)
                result[i]=result[i] with {Depth=result[i].Depth+1};
            else
            {
                last[(start,x)]=result.Count;
                result.Add(new(start,x,z,1));
            }
        }
        return result.ToArray();
    }

    private void PaintArea(XY start,XY end,bool add)
    {
        if(copying || !OnMap(start))return;
        bool roof=tool==RoofTool;
        var mask=Mask(roof?Layout.RoofDeck:Layout.Deck);
        var rect=Range(start,end);
        bool changed=false;
        for(int z=rect.Z;z<rect.Z+rect.Depth;z++)
        for(int x=rect.Left;x<rect.Right;x++)
        {
            changed|=mask[x,z]!=add;
            mask[x,z]=add;
        }
        if(!changed)return;
        if(roof)Commit(displayed.ToList(),null,roof:Sections(mask));
        else ApplyFloor(mask,Plan.Enclosed && AutoExterior.IsChecked==true);
    }

    // Include wall tiles belonging only to the selected room. Keep party walls
    // and their ends wherever a neighboring room still needs them.
    private bool[,] RoomMask(Room room)
    {
        var cut=new bool[Layout.X,Layout.Z];
        var neighbors=new bool[Layout.X,Layout.Z];
        foreach(var other in Layout.Rooms)
        {
            if(ReferenceEquals(other,room))continue;
            if(other.Cells is {} cells)
            {
                foreach(var c in cells)neighbors[c.X,c.Z]=true;
            }
            else
                for(int x=other.X;x<other.X+other.Span;x++)
                for(int z=other.Z;z<other.Z+other.Depth;z++)neighbors[x,z]=true;
        }
        for(int x=room.X;x<room.X+room.Span;x++)
        for(int z=room.Z;z<room.Z+room.Depth;z++)cut[x,z]=room.Contains(x,z);
        foreach(var w in Layout.Walls)
        for(int i=0;i<w.Length;i++)
        {
            int x=w.X+(w.Vertical?0:i),z=w.Z+(w.Vertical?i:0);
            bool touches=false,shared=false;
            for(int u=Math.Max(0,x-1);u<=Math.Min(Layout.X-1,x+1);u++)
            for(int v=Math.Max(0,z-1);v<=Math.Min(Layout.Z-1,z+1);v++)
            {
                touches|=room.Contains(u,v);
                shared|=neighbors[u,v];
            }
            cut[x,z]=touches && !shared;
        }
        return cut;
    }

    private void DeleteRoomClick(object sender,RoutedEventArgs e)
    {
        if(copying || !EditableSize || roomSelection is not {} room)return;
        var cut=RoomMask(room);
        var floor=Mask(Layout.Deck);
        var roof=Mask(Layout.RoofDeck);
        for(int x=0;x<Layout.X;x++)
        for(int z=0;z<Layout.Z;z++)
            if(cut[x,z])floor[x,z]=roof[x,z]=false;
        ApplyFloor(floor,Plan.Enclosed && AutoExterior.IsChecked==true,room,Plan.Enclosed?Sections(roof):null);
        Map.Focus();
    }

    private void RebuildExteriorClick(object sender,RoutedEventArgs e)
    {
        if(copying || !Plan.Enclosed)return;
        if(!EditableSize){Selection.Text="Use a smaller footprint to rebuild exterior walls.";return;}
        ApplyFloor(Mask(Layout.Deck),true);
        Map.Focus();
    }

    private void ApplyFloor(bool[,] floor,bool rebuild,Room? removed=null,Strip[]? roof=null)
    {
        var items=displayed.Where(e=>Layout.IsStaged(e) || removed==null || !removed.Contains(e.X,e.Z)).ToList();
        var lines=OutlineWalls(floor,rebuild);
        if(lines.Length>2048){Selection.Text="The outline needs too many wall sections. Simplify the edges.";return;}
        var walls=lines.Select(l=>new Wall(l.X,l.Z,l.Length,l.Vertical,l.Side,false)).ToList();
        var free=(bool[,])floor.Clone();
        foreach(var w in walls)
            for(int i=0;i<w.Length;i++)free[w.X+(w.Vertical?0:i),w.Z+(w.Vertical?i:0)]=false;
        foreach(var item in items.Where(i=>!Layout.IsStaged(i) && !WallPart(i.Group)))
        for(int x=item.X;x<item.X+item.L;x++)
        for(int z=item.Z;z<item.Z+item.W;z++)
            if(!free[x,z])
            {
                Selection.Text=$"Move {item.Block.Name} #{item.Index+1} clear of the cut or new wall first.";
                return;
            }
        int lost=items.RemoveAll(e=>!Layout.IsStaged(e) && WallPart(e.Group) && !walls.Any(w=>WallFits(w,e,walls,Layout.Docks)));
        bool dropLock=Plan.Airlock && !items.Any(e=>!Layout.IsStaged(e) && e.Group=="Door" && walls.Any(w=>w.Outer && WallFits(w,e,walls,Layout.Docks)));
        var before=Plan;
        // Keep manual paths unless a cut takes out part of one.
        bool CrossesCut(WalkLine line)
        {
            for(int z=Math.Min(line.Z,line.EndZ);z<=Math.Max(line.Z,line.EndZ);z++)
            for(int x=Math.Min(line.X,line.EndX);x<=Math.Max(line.X,line.EndX);x++)
                if(!floor[x,z])return true;
            return false;
        }
        bool reset=Plan.WalkLines?.Any(CrossesCut)==true;
        Commit(items,null,walls:lines,resetPath:reset,floor:Sections(floor),roof:roof,removeAirlock:dropLock);
        if(before==Plan)return;
        var changes=new List<string>();
        if(lost>0)changes.Add(lost==1?"1 opening removed":$"{lost} openings removed");
        if(dropLock)changes.Add("Airlock removed");
        if(reset)changes.Add("Walking path recalculated");
        if(changes.Count>0)Selection.Text=string.Join(" · ",changes)+". Ctrl+Z restores the edit.";
    }

    private WallLine[] OutlineWalls(bool[,] floor,bool rebuild)
    {
        int width=Layout.X,height=Layout.Z;
        var tiles=new (string? Side,bool Vertical)[width,height];
        foreach(var w in Layout.Walls)
        for(int i=0;i<w.Length;i++)
        {
            int x=w.X+(w.Vertical?0:i),z=w.Z+(w.Vertical?i:0);
            if(floor[x,z] && (!rebuild || !w.Outer))tiles[x,z]=(w.Side,w.Vertical);
        }
        bool Inside(int x,int z)=>x>=0 && z>=0 && x<width && z<height && floor[x,z];
        if(rebuild)
        for(int z=0;z<height;z++)
        for(int x=0;x<width;x++)
        {
            if(!floor[x,z])continue;
            if(!Inside(x,z-1))tiles[x,z]=("North",false);
            else if(!Inside(x,z+1))tiles[x,z]=("South",false);
            else if(!Inside(x-1,z))tiles[x,z]=("West",true);
            else if(!Inside(x+1,z))tiles[x,z]=("East",true);
        }
        var sections=new List<WallLine>();
        for(int z=0;z<height;z++)
        for(int x=0;x<width;x++)
        {
            var cell=tiles[x,z];
            if(cell.Side==null)continue;
            int dx=cell.Vertical?0:1,dz=cell.Vertical?1:0,n=0;
            while(x+dx*n<width && z+dz*n<height && tiles[x+dx*n,z+dz*n]==cell)
            {
                tiles[x+dx*n,z+dz*n]=default;
                n++;
            }
            sections.Add(new(x,z,n,cell.Vertical,cell.Side));
        }
        return sections.ToArray();
    }
}
