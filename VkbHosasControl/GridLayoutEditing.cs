using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using static VkbHosasControl.GridFloorPlan;

namespace VkbHosasControl;

internal partial class GridLayoutWindow
{
    private (string Id,int Index)? selected;
    private Footprint[] displayed=[];
    private Footprint? Selected=>displayed.FirstOrDefault(b=>b.Key==selected);
    private const int UndoLimit=20;
    private readonly List<(GridPlan Plan,(string Id,int Index)? Selected,bool EditingName)> history=[];
    private Footprint? clipboard;
    private bool duplicate;
    private double scale,left,top;
    private System.Windows.Point origin;
    private Footprint? held;
    private Rectangle? ghost;
    private static readonly string[] Facing=["North","East","South","West"];

    private ContextMenu EditingMenu(System.Windows.Point point)
    {
        var item=tool==ItemsTool?At(point):null;
        selected=item?.Key;
        Draw();
        var menu=new ContextMenu{PlacementTarget=Map,Template=(ControlTemplate)FindResource("LayoutMenu"),
            HasDropShadow=true};
        void Add(string text,string gesture,bool enabled,System.Action click,string? hint=null)
        {
            var option=new MenuItem{Header=text,InputGestureText=gesture,IsEnabled=enabled,
                Style=(Style)FindResource("LayoutCommand"),ToolTip=hint};
            if(hint!=null)ToolTipService.SetShowOnDisabled(option,true);
            option.Click+=(_,_)=>click();
            menu.Items.Add(option);
        }
        if(SurfaceTool)
        {
            if(tool!=RoomsTool)
            {
                Add("Add tile","",true,()=>PaintArea(point,point,true));
                Add("Remove tile","",true,()=>PaintArea(point,point,false));
            }
            Add("Select room to delete","",RoomAt(point)!=null,()=>SelectRoom(point));
            return menu;
        }
        if(tool==WallsTool)
        {
            int index=WallAt(point);
            Add("Delete wall"+(index>=0 && Layout.Walls[index].Openings.Count>0?" and openings":""),"Del",index>=0,()=>ChangeWall(index,null));
            return menu;
        }
        if(tool==PathTool)
        {
            int index=SegmentAt(point);
            Add("Delete path section","",index>=0,()=>Commit(displayed.ToList(),null,path:segments.Where((_,i)=>i!=index).ToArray()));
            Add("Auto Route","",Plan.WalkLines!=null,()=>AutoPathClick(this,new()));
            return menu;
        }
        bool rotate=item!=null && !WallPart(item.Group);
        string? wallHint=item!=null && !rotate?"Drag this opening onto another wall to change its direction.":null;
        Add("Rotate left 90°","Shift+R",rotate,()=>RotateClick(RotateLeft,new()),wallHint);
        Add("Rotate right 90°","R",rotate,()=>RotateClick(RotateRight,new()),wallHint);
        Add("Copy","Ctrl+C",item!=null,()=>clipboard=item);
        Add("Paste","Ctrl+V",clipboard!=null,()=>Paste(point));
        Add("Delete","Del",item!=null,DeleteSelected);
        if(RoomAt(point)!=null)Add("Select room to delete","",true,()=>SelectRoom(point));
        return menu;
    }

    private void EnableEditing()
    {
        // Use the window's routed Undo command so Ctrl+Z also works from
        // controls outside the map. Text boxes retain their own undo stack.
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo,
            (_,e)=>{UndoClick(Undo,new());e.Handled=true;},
            (_,e)=>
            {
                e.CanExecute=history.Count>0 && held==null && !drawing && !copying &&
                    e.OriginalSource is not System.Windows.Controls.Primitives.TextBoxBase;
                e.Handled=true;
            }));
        Map.MouseRightButtonUp+=(_,e)=>
        {
            if(copying || held!=null || drawing)return;
            Map.Focus();
            if(pending!=null)CancelPlacement();
            else EditingMenu(e.GetPosition(Map)).IsOpen=true;
            e.Handled=true;
        };
        Map.MouseLeftButtonDown+=(_,e)=>
        {
            if(copying)return;
            Map.Focus();
            origin=e.GetPosition(Map);
            if(pending is {} block && scale>0)
            {
                Place(AtCursor(block,origin),true);
                e.Handled=true;
                return;
            }
            if(SurfaceTool)
            {
                if(tool==RoomsTool)SelectRoom(origin);
                else if(OnMap(origin))
                {
                    drawing=true;
                    Map.CaptureMouse();
                    PreviewArea(origin);
                }
                e.Handled=true;
                return;
            }
            if(tool!=ItemsTool)
            {
                BeginLine(origin,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                if(drawing)Map.CaptureMouse();
                e.Handled=true;
                return;
            }
            held=At(origin);
            duplicate=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            selected=held?.Key;
            Draw();
            if(held!=null)Map.CaptureMouse();
            e.Handled=true;
        };
        Map.MouseMove+=(_,e)=>
        {
            var at=e.GetPosition(Map);
            if(SurfaceTool){PreviewArea(at);return;}
            if(tool!=ItemsTool){PreviewLine(at);return;}
            if(pending is {} block && scale>0){PreviewBlock(AtCursor(block,at),true);return;}
            if(held==null || !Map.IsMouseCaptured)
            {
                Map.Cursor=At(at)==null?Cursors.Arrow:Cursors.SizeAll;
                return;
            }
            var next=Dragged(at);
            if(next==held && ghost==null)return;
            PreviewBlock(next,duplicate);
        };
        Map.MouseLeftButtonUp+=(_,e)=>
        {
            if(drawing && SurfaceTool)
            {
                var at=e.GetPosition(Map);
                EndDrag();
                PaintArea(origin,at,addingTiles);
                e.Handled=true;return;
            }
            if(drawing){FinishLine(e.GetPosition(Map));e.Handled=true;return;}
            if(held==null)return;
            var next=Dragged(e.GetPosition(Map));
            EndDrag();
            Place(next,duplicate);
            e.Handled=true;
        };
        Map.LostMouseCapture+=(_,_)=>EndDrag();
        Map.PreviewKeyDown+=(_,e)=>
        {
            if(pending is {} block)
            {
                if(e.Key==Key.Escape)CancelPlacement();
                else if(e.Key==Key.R && !WallPart(block.Group) && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
                {
                    pending=block with {L=block.W,W=block.L,Turn=(block.Turn+(Keyboard.Modifiers==ModifierKeys.Shift?3:1))%4};
                    if(scale>0)PreviewBlock(AtCursor(pending,Mouse.GetPosition(Map)),true);
                }
                else return;
            }
            else if(e.Key==Key.Escape && (held!=null || drawing))EndDrag();
            else if(tool==RoomsTool && e.Key==Key.Delete)DeleteRoomClick(this,new());
            else if(tool==RoomsTool && e.Key==Key.Escape){roomSelection=null;Draw();}
            else if(tool==WallsTool && !drawing && e.Key==Key.Delete && wallIndex>=0)ChangeWall(wallIndex,null);
            else if(tool!=ItemsTool)return;
            else if(held==null && e.Key==Key.Delete)DeleteSelected();
            else if(held==null && e.Key==Key.C && Keyboard.Modifiers==ModifierKeys.Control)clipboard=Selected;
            else if(held==null && e.Key==Key.V && Keyboard.Modifiers==ModifierKeys.Control)Paste(Mouse.GetPosition(Map));
            else if(e.Key==Key.R && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
                RotateClick(Keyboard.Modifiers==ModifierKeys.Shift?RotateLeft:RotateRight,new());
            else if(held==null && Selected is {} item && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                Place(item with {X=item.X+(e.Key==Key.Left?-1:e.Key==Key.Right?1:0),
                    Z=item.Z+(e.Key==Key.Up?-1:e.Key==Key.Down?1:0)});
            else return;
            e.Handled=true;
        };
    }

    private Footprint? At(System.Windows.Point p)
    {
        if(scale<=0)return null;
        double x=(p.X-left)/scale,z=(p.Y-top)/scale;
        return displayed.FirstOrDefault(b=>x>=b.X && x<b.X+b.L && z>=b.Z && z<b.Z+b.W);
    }
    private Footprint Dragged(System.Windows.Point at)
    {
        var item=held!;
        if((at-origin).Length<3)return item;
        if(WallPart(item.Group))return Snap(item,(at.X-left)/scale,(at.Y-top)/scale);
        return item with { X=item.X+(int)Math.Round((at.X-origin.X)/scale),
            Z=item.Z+(int)Math.Round((at.Y-origin.Y)/scale) };
    }
    private Footprint Snap(Footprint item,double x,double z)
    {
        int span=Tiles(item.Block.Length);
        if(x< -1 || z< -1 || x>Layout.X+1 || z>Layout.Z+1)
            return item with {X=(int)Math.Round(x-item.L*.5),Z=(int)Math.Round(z-item.W*.5)};
        var closest=Layout.Walls.Where(w=>w.Length>=span && (item.Group!="Gate" || w.Outer))
            .Select(w=>
            {
                int pos=Math.Clamp((int)Math.Round((w.Vertical?z-w.Z:x-w.X)-span*.5),0,w.Length-span);
                return item with { X=w.X+(w.Vertical?0:pos),Z=w.Z+(w.Vertical?pos:0),
                    L=w.Vertical?1:span,W=w.Vertical?span:1,Turn=w.Vertical?1:0 };
            }).MinBy(e=>Math.Pow(x-e.X-e.L*.5,2)+Math.Pow(z-e.Z-e.W*.5,2));
        return closest??item;
    }

    private void EndDrag()
    {
        drawing=false;
        held=null;
        pending=null;
        AddEquipment.Content="Add Equipment";
        Map.Cursor=Cursors.Arrow;
        ClearPreview();
        ClearAreaPreview();
        if(ghost!=null)Map.Children.Remove(ghost);
        ghost=null;
        if(Map.IsMouseCaptured)Map.ReleaseMouseCapture();
        ShowInstructions();
    }
    private void ClearEdits()
    {
        selected=null;
        EndDrag();
    }
    private void RotateClick(object sender,RoutedEventArgs e)
    {
        if(held!=null || Selected is not {} item || copying)return;
        if(WallPart(item.Group)){Selection.Text="Drag to a perpendicular wall to turn an opening.";return;}
        var next=item with {Turn=(item.Turn+(sender==RotateLeft?3:1))%4,L=item.W,W=item.L,
            X=item.X+(item.L-item.W)/2,Z=item.Z+(item.W-item.L)/2};
        Place(next);
        Map.Focus();
    }
    private void RememberEdit()
    {
        if(history.Count==UndoLimit)history.RemoveAt(0);
        history.Add((Plan with {Name=CurrentName},selected,NamePrompt.IsVisible));
    }
    private void UndoClick(object sender,RoutedEventArgs e)
    {
        if(held!=null || drawing || copying || history.Count==0)return;
        var previous=history[^1];
        history.RemoveAt(history.Count-1);
        RestoreDraft(previous.Plan,previous.Selected,previous.EditingName);
        Map.Focus();
    }
    private bool ShouldStage(Footprint item)
    {
        if(item.Group=="Dock")return item.X<Layout.X-1 || item.X>Layout.X+1 || item.Z<0 || item.Z>=Layout.Z;
        if(WallPart(item.Group))return !Layout.Walls.Any(w=>Layout.WallFits(w,item));
        return !Layout.OnDeck(item);
    }
    private string? DropIssue(Footprint next,bool adding)
    {
        if(displayed.Length+(adding?1:0)>4096)return "The interactive editor supports 4,096 items.";
        var others=adding?displayed:displayed.Where(p=>p.Key!=next.Key).ToArray();
        if(next.X is <-10000000 or >10000000 || next.Z is <-10000000 or >10000000)return "Move closer to the layout.";
        if(others.Any(p=>p.Overlaps(next.X,next.Z,next.L,next.W)))return "That space is occupied.";
        return null;
    }
    private void DeleteSelected()
    {
        if(Selected is not {} item || copying)return;
        Commit(displayed.Where(p=>p.Key!=item.Key).ToList(),null);
    }
    private void Paste(System.Windows.Point at)
    {
        if(clipboard is not {} source || copying)return;
        double x=(at.X-left)/scale,z=(at.Y-top)/scale;
        // Right-clicking an occupied item pastes into the closest free slot.
        for(int distance=0;distance<=Math.Max(12,Math.Max(source.L,source.W)+2) && distance<=48;distance++)
        for(int i=-distance;i<=distance;i++)
        foreach(int j in new[]{distance-Math.Abs(i),Math.Abs(i)-distance})
        {
            var next=WallPart(source.Group)?Snap(source,x+i,z+j):source with
                {X=(int)Math.Round(x-source.L*.5)+i,Z=(int)Math.Round(z-source.W*.5)+j};
            if(DropIssue(next,true)!=null)continue;
            Place(next,true);return;
        }
        Selection.Text="No free spot nearby. Right-click another position.";
    }
    private void Place(Footprint next,bool adding=false)
    {
        if(copying || !adding && (next==Selected || next.Key!=selected))return;
        if(DropIssue(next,adding) is {} error){Selection.Text=error;return;}
        if(adding)next=next with {Index=displayed.Count(p=>p.Block.Id==next.Block.Id)};
        var all=displayed.ToList();
        if(adding)all.Add(next);
        else all[all.FindIndex(p=>p.Key==next.Key)]=next;
        Commit(all,next);
    }
    private void Commit(List<Footprint> all,Footprint? focus,WallLine[]? walls=null,WalkLine[]? path=null,bool resetPath=false,
        Strip[]? floor=null,Strip[]? roof=null,bool removeAirlock=false)
    {
        if(displayed.Length>4096){Selection.Text="The editor supports up to 4,096 items.";return;}
        if(Plan.Moves==null && Layout.Walls.Sum(w=>w.Openings.Count)!=Layout.DoorCount+Layout.GateCount+Layout.WindowCount+Layout.AutoDoors)
        {Selection.Text="Place all openings before editing the layout.";return;}
        var edits=new List<BlockMove>();
        var counts=Layout.Docks.GroupBy(d=>d.Block.Id).ToDictionary(g=>g.Key,g=>g.Count());
        (string Id,int Index)? key=null;
        bool Waiting(Footprint part)=>part==focus?ShouldStage(part):Layout.IsStaged(part);
        foreach(var part in all.OrderBy(Waiting))
        {
            bool staged=Waiting(part);
            int index=counts.GetValueOrDefault(part.Block.Id);
            if(part.Group!="Dock" || staged)
            {
                edits.Add(new(part.Block.Id,index,part.X,part.Z,part.Turn,staged));
                if(part==focus)key=(part.Block.Id,index);
            }
            counts[part.Block.Id]=index+1;
        }
        var items=Plan.Blocks.Concat(all.Select(e=>e.Block)).DistinctBy(b=>b.Id)
            .Select(b=>RoutePart(b.Id)?b:b with {Count=counts.GetValueOrDefault(b.Id)})
            .Where(b=>b.Count>0).ToArray();
        if(items.Length>300){Selection.Text="Use up to 300 block types.";return;}
        var plan=Plan with {LayoutSet=false,Moves=edits.ToArray(),Blocks=items,LayoutBlocks=Plan.LayoutBlocks??Plan.Blocks,
            WallLines=walls??Plan.WallLines,WalkLines=resetPath?null:path??Plan.WalkLines,
            FloorSections=floor??Plan.FloorSections,RoofSections=roof??Plan.RoofSections,Airlock=Plan.Airlock&&!removeAirlock};
        var candidate=new GridFloorPlan(plan);
        if(candidate.PlacementError is {} issue){Selection.Text=issue;return;}
        if(focus?.Group=="Dock" && key==null && candidate.Docks.Count<=Layout.Docks.Count)
        {Selection.Text="Make more room on the east edge for this connector.";return;}
        Update(plan,focus:key);
        if(candidate.RouteError!=null)Selection.Text=candidate.RouteError;
    }

    private static string Describe(Footprint? item)=>item==null
        ?"Drag to move  ·  Ctrl+drag to copy  ·  R to rotate  ·  Right-click to edit"
        :$"{item.Block.Name} #{item.Index+1}{(item.Block.Reserved?" · Space only":"")}   ·   {Facing[item.Turn]}   ·   {item.X/2m:0.#}, {item.Z/2m:0.#} m";

    private void Position(FrameworkElement element,Footprint item)
    {
        element.Width=item.L*scale; element.Height=item.W*scale;
        Canvas.SetLeft(element,left+item.X*scale);
        Canvas.SetTop(element,top+item.Z*scale);
    }
    private void DrawAisles(double s,double x0,double z0)
    {
        if(Layout.Paths.Count==0)return;
        var route=new StreamGeometry();
        using(var draw=route.Open())
        {
            foreach(var r in Layout.Paths)
            {
                draw.BeginFigure(new(x0+(r.X+.5)*s,z0+(r.Z+.5)*s),false,false);
                draw.LineTo(new(x0+(r.EndX+.5)*s,z0+(r.EndZ+.5)*s),true,false);
            }
        }
        route.Freeze();
        void Stroke(double width,Brush color)=>Map.Children.Add(new System.Windows.Shapes.Path {
            Data=route,StrokeThickness=width,Stroke=color,StrokeStartLineCap=PenLineCap.Square,
            StrokeEndLineCap=PenLineCap.Square,IsHitTestVisible=false});
        Stroke(3*s,Paint("#55D5EB",.17));
        Stroke(Math.Max(1,s*.18),Paint("#73D9EB",.9));
    }
    private void DrawWarnings(double s,double x0,double z0)
    {
        // Only draw the outside edges of the route tiles that belong to this
        // room. Adjacent rooms never inherit each other's warning or tooltip.
        foreach(var (room,cells) in Layout.RouteCells)
        {
            var geometry=new StreamGeometry{FillRule=FillRule.Nonzero};
            using(var draw=geometry.Open())
            {
                foreach(var (x,z) in cells)
                {
                    double a=x0+s*x,b=z0+s*z;
                    draw.BeginFigure(new(a,b),true,true);
                    draw.LineTo(new(a+s,b),true,false);
                    draw.LineTo(new(a+s,b+s),true,false);
                    draw.LineTo(new(a,b+s),true,false);
                }
            }
            var area=new System.Windows.Shapes.Path {
                Data=geometry.GetOutlinedPathGeometry(.05,ToleranceType.Absolute),
                Fill=Paint("#FF9A3C",.25),Stroke=Paint("#FFAA52"),StrokeThickness=1.8,
                StrokeDashArray=[3,2],StrokeLineJoin=PenLineJoin.Round,
                ToolTip=new TextBlock{MaxWidth=350,TextWrapping=TextWrapping.Wrap,
                    Text=TitleFor(room.Name)+"  ·  1.5 m walking route impeded\n"+
                        string.Join("\n",Layout.Obstructions[room].Select(label=>"• "+label))+
                        "\nThis warning does not block Copy to SE2."}
            };
            ToolTipService.SetInitialShowDelay(area,200);
            ToolTipService.SetShowDuration(area,30000);
            Map.Children.Add(area);
        }
    }

    private void DrawEquipment(double s,double x0,double z0)
    {
        (scale,left,top)=(s,x0,z0);
        displayed=Layout.Editable().Take(4097).ToArray();
        var white=Paint("#F4FBFF");var background=Paint("#081B28");
        foreach(var item in displayed)
        {
            if(item.Key==selected)
            {
                var outline=new Rectangle{Stroke=white,StrokeThickness=2,IsHitTestVisible=false};
                Position(outline,item);Map.Children.Add(outline);
            }
            if(Layout.IsStaged(item))
            {
                var frame=new Rectangle{Fill=Paint("#FFB547",.20),Stroke=Paint("#FFBE61"),StrokeThickness=1.6,
                    StrokeDashArray=[3,2],ToolTip=item.Block.Name+" · Staged · Excluded from Copy to SE2"+
                    (item.Group=="Dock"?" · Drag to the east edge to attach":"")};
                Position(frame,item);Map.Children.Add(frame);
            }
            if(WallPart(item.Group))continue;
            // A front marker tucked against the facing edge keeps the conveyor port visible.
            var (dx,dz)=RotateOffset(0,-1,item.Turn);
            double span=(dx==0?item.W:item.L)*s;
            double size=Math.Clamp(Math.Min(item.L,item.W)*s*.24,3,7);
            double inset=Math.Max(0,span*.5-size-2);
            var centre=new System.Windows.Point(left+(item.X+item.L*.5)*s+dx*inset,top+(item.Z+item.W*.5)*s+dz*inset);
            System.Windows.Point P(double along,double across)=>new(centre.X+size*(along*dx-across*dz),centre.Y+size*(along*dz+across*dx));
            Map.Children.Add(new Polygon{Points=[P(1,0),P(-.75,.9),P(-.32,0),P(-.75,-.9)],
                IsHitTestVisible=false,Fill=white,Stroke=background,StrokeThickness=1,StrokeLineJoin=PenLineJoin.Round});
        }
        ShowInstructions();
        RotateLeft.IsEnabled=RotateRight.IsEnabled=Selected is {} active && !WallPart(active.Group);
    }
}
