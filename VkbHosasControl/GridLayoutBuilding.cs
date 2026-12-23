using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static VkbHosasControl.GridFloorPlan;
using XY=System.Windows.Point;

namespace VkbHosasControl;

internal partial class GridLayoutWindow
{
    private Footprint? pending;

    private void ClosePanels()
    {
        EquipmentPanel.Visibility=FootprintPanel.Visibility=Visibility.Collapsed;
    }
    private void ClosePanelClick(object sender,RoutedEventArgs e)
    {
        ClosePanels();
        Map.Focus();
    }
    private bool OpenPanel(Border panel)
    {
        if(copying)return false;
        bool open=panel.Visibility!=Visibility.Visible;
        ClosePanels();
        EndDrag();
        RecentPanel.Visibility=Visibility.Collapsed;
        if(open)panel.Visibility=Visibility.Visible;
        return open;
    }
    private void EquipmentClick(object sender,RoutedEventArgs e)
    {
        if(pending!=null){CancelPlacement();Map.Focus();return;}
        if(!OpenPanel(EquipmentPanel))return;
        FilterEquipment();
        EquipmentSearch.Focus();
        EquipmentSearch.SelectAll();
    }
    private void FilterEquipment(object? sender=null,TextChangedEventArgs? e=null)
    {
        string q=EquipmentSearch.Text.Trim();
        var available=catalog?.Blocks.Values.AsEnumerable()??[];
        var choices=available.Where(b=>!RoutePart(b.Id) &&
            (b.Name.Contains(q,StringComparison.OrdinalIgnoreCase) || b.Group.Contains(q,StringComparison.OrdinalIgnoreCase)))
            .OrderBy(b=>b.Name).ToArray();
        EquipmentChoices.ItemsSource=choices;
        EquipmentChoices.SelectedIndex=choices.Length>0?0:-1;
        UpdateChoice();
    }
    private PlanBlock? Choice()
    {
        if(EquipmentChoices.SelectedItem is not ProjectCatalog.Block block)return null;
        var item=Plan.Blocks.FirstOrDefault(b=>b.Id==block.Id)??GridProjectWindow.NewBlock(block.Id,block.Name);
        return block.RecoveryOnly?item with {SpaceOnly=true}:item;
    }
    private void EquipmentChanged(object sender,SelectionChangedEventArgs e)=>UpdateChoice();
    private void UpdateChoice()
    {
        var item=Choice();
        bool needsWall=item!=null && WallPart(item.Group) && Layout.Walls.Count==0;
        PlaceEquipment.IsEnabled=item!=null && !needsWall;
        PlaceEquipment.Content=item?.Group=="Dock"?"Add Connector":"Place on Map";
        BlockHint.Text=item==null?"No match. Try a block name or group.":
            needsWall?"Add a wall before placing an opening.":
            item.Group=="Dock"?"Attaches to the east edge of the deck.":
            item.Reserved?"Space only. Excluded from the build and resource totals.":
            WallPart(item.Group)?"Click a clear section of wall to place this opening.":
            $"{item.Length:0.##} × {item.Width:0.##} × {item.Height:0.##} m  ·  R rotates before placing.";
    }
    private void PlacementClick(object sender,RoutedEventArgs e)
    {
        if(copying || Choice() is not {} item || !PlaceEquipment.IsEnabled)return;
        if(item.Group=="Dock")
        {
            AddConnector(item);
            return;
        }
        ClosePanels();
        ChooseTool(ItemsTool);
        pending=new(item,0,0,Tiles(item.Length),WallPart(item.Group)?1:Tiles(item.Width),item.Group);
        AddEquipment.Content="Cancel Placement";
        Map.Cursor=Cursors.Cross;
        Map.Focus();
        ShowInstructions();
    }
    private void AddConnector(PlanBlock item)
    {
        PlanBlock[] Increment(PlanBlock[] blocks)=>blocks.Any(b=>b.Id==item.Id)
            ?blocks.Select(b=>b.Id==item.Id?b with {Count=b.Count+1}:b).ToArray():[..blocks,item with {Count=1}];
        var plan=Plan with {Blocks=Increment(Plan.Blocks),LayoutBlocks=Plan.LayoutBlocks is {} basis?Increment(basis):null};
        if(plan.Blocks.Length>300 || plan.Blocks.Sum(b=>b.Count)>4096)
        {BlockHint.Text="Use up to 300 block types and 4,096 items.";return;}
        var f=new GridFloorPlan(plan);
        if(f.PlacementError!=null || f.Docks.Count!=Layout.Docks.Count+1)
        {BlockHint.Text=f.PlacementError??"Make more room along the east wall.";return;}
        Update(plan);
    }
    private Footprint AtCursor(Footprint item,XY at)
    {
        double x=(at.X-left)/scale,z=(at.Y-top)/scale;
        if(WallPart(item.Group))return Snap(item,x,z);
        return item with {X=(int)Math.Round(x-item.L*.5),Z=(int)Math.Round(z-item.W*.5)};
    }
    private void CancelPlacement()
    {
        if(pending==null)return;
        pending=null;
        EndDrag();
    }
    private void PreviewBlock(Footprint next,bool adding)
    {
        ghost??=new System.Windows.Shapes.Rectangle { IsHitTestVisible=false,StrokeThickness=2,RadiusX=2,RadiusY=2 };
        if(ghost.Parent==null)Map.Children.Add(ghost);
        var error=DropIssue(next,adding);
        string color=error!=null?"#FF897F":ShouldStage(next)?"#FFBE61":"#81F5C0";
        ghost.Fill=Paint(color,.4);ghost.Stroke=Paint(color);
        Position(ghost,next);
        Selection.Text=error??(ShouldStage(next)?$"{next.Block.Name} · Staged · Excluded from Copy to SE2":pending!=null?$"Click to place {next.Block.Name}  ·  {Facing[next.Turn]}  ·  Esc cancels":
            (duplicate?"Copy   ·   ":"")+Describe(next));
    }

    private void AirlockClick(object sender,RoutedEventArgs e)
    {
        bool enabled=EntranceLock.IsChecked==true;
        EntranceLock.IsChecked=Plan.Airlock;
        if(copying || !Plan.Enclosed || enabled==Plan.Airlock)return;
        var plan=Plan with {Airlock=enabled};
        if(enabled && new GridFloorPlan(plan).LockRoom==null)
        {
            Hint.Text="Add a personnel door on a clear exterior wall before enabling the airlock.";
            return;
        }
        Update(plan);
    }
    private void FootprintClick(object sender,RoutedEventArgs e)
    {
        if(!OpenPanel(FootprintPanel))return;
        DeckLength.Text=(Layout.X/2m).ToString("0.#");
        DeckWidth.Text=(Layout.Z/2m).ToString("0.#");
        DeckHeight.Text=(Layout.Y/2m).ToString("0.#");
        EncloseDeck.IsChecked=Plan.Enclosed;
        RebuildPanel.Visibility=Plan.Moves!=null?Visibility.Visible:Visibility.Collapsed;
        EnclosureClick(sender,e);
        DeckLength.Focus();
        DeckLength.SelectAll();
    }
    private void EnclosureClick(object sender,RoutedEventArgs e)
    {
        bool conversion=EncloseDeck.IsChecked!=Plan.Enclosed;
        Rebuild.IsEnabled=!conversion;
        Rebuild.IsChecked=conversion;
        ResizeHint.Text=conversion?(Plan.Enclosed?"An open deck removes the roof, walls, doors, windows, gates and airlock.":"Enclosing the deck creates rooms and an entrance."):"";
    }
    private void ResizeClick(object sender,RoutedEventArgs e)
    {
        if(copying)return;
        static bool Size(TextBox box,out decimal value)=>decimal.TryParse(box.Text,
            System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.CurrentCulture,out value)
            && value is >=.5m and <=1000000m && value%.5m==0;
        if(!Size(DeckLength,out var length)||!Size(DeckWidth,out var width)||!Size(DeckHeight,out var height))
        {ResizeHint.Text="Enter positive sizes in steps of 0.5 m.";return;}
        if(length>Math.Max(256m,Layout.X/2m) || width>Math.Max(256m,Layout.Z/2m) || height>Math.Max(256m,Layout.Y/2m))
        {ResizeHint.Text="Copy to SE2 supports up to 256 m per axis. Use the planner for larger estimates.";return;}
        bool enclosed=EncloseDeck.IsChecked==true;
        var next=Plan with {Length=length,Width=width,Height=height,Enclosed=enclosed,Airlock=enclosed && Plan.Airlock};
        if(Rebuild.IsChecked==true)
        {
            var blocks=enclosed?next.Blocks:next.Blocks.Where(b=>!WallPart(b.Group)).ToArray();
            next=next with {Blocks=blocks,Moves=null,LayoutBlocks=null,WallLines=null,WalkLines=null,FloorSections=null,RoofSections=null,ClearAisles=true};
        }
        else if(next.Moves!=null && (Tiles(length)!=Layout.X || Tiles(width)!=Layout.Z))
        {
            if(!TryRefit(next,out next))
            {ResizeHint.Text="The edited walls no longer fit. Try another size or choose Rebuild rooms.";return;}
        }
        var f=new GridFloorPlan(next);
        if(f.PlacementError!=null || next.Moves==null && f.AccessError!=null)
        {
            ResizeHint.Text=next.Moves!=null?"Some edits no longer fit. Try another size or choose Rebuild rooms.":
                f.PlacementError??f.AccessError;
            return;
        }
        if(!f.Fits)
        {
            ResizeHint.Text=$"Allow at least {f.NeedX/2m:0.#} × {f.NeedZ/2m:0.#} × {f.NeedY/2m:0.#} m for this layout.";
            return;
        }
        if(next==Plan){ClosePanels();return;}
        RememberEdit();
        RestoreDraft(next with {Name=CurrentName},null,NamePrompt.IsVisible);
        Map.Focus();
    }

    // Preserve equipment coordinates. Openings follow their supporting wall.
    // An ambiguous change is left for the player to resolve or explicitly rebuild.
    private bool TryRefit(GridPlan resized,out GridPlan result)
    {
        result=resized;
        int x=Tiles(resized.Length),z=Tiles(resized.Width);
        if(Layout.EditedSurfaces)
        {
            // Leave new tiles empty for painting. Keep cutouts and existing doors fixed.
            if(Layout.Deck.Concat(Layout.RoofDeck).Any(s=>s.Right>x || s.Z+s.Depth>z))return false;
            result=resized with {FloorSections=Layout.Deck.ToArray(),
                RoofSections=resized.Enclosed?Layout.RoofDeck.ToArray():null,
                WallLines=Layout.Walls.Select(w=>new WallLine(w.X,w.Z,w.Length,w.Vertical,w.Side)).ToArray()};
            return true;
        }
        var moves=resized.Moves!.ToArray();
        if(resized.WallLines is {} custom)
        {
            if(Layout.Shape!=0)return false;
            var walls=new WallLine[custom.Length];
            for(int i=0;i<custom.Length;i++)
            {
                var wall=custom[i];
                int span=wall.Vertical?Layout.Z:Layout.X;
                int end=(wall.Vertical?wall.Z:wall.X)+wall.Length;
                int delta=wall.Vertical?z-Layout.Z:x-Layout.X;
                walls[i]=wall with {X=wall.X==Layout.X-1?x-1:wall.X,Z=wall.Z==Layout.Z-1?z-1:wall.Z,
                    Length=end>=span-1?wall.Length+delta:wall.Length};
            }
            resized=resized with {WallLines=walls};
        }
        var target=new GridFloorPlan(resized);
        if(Layout.Walls.Count!=target.Walls.Count)return false;
        var blocks=resized.Blocks.ToDictionary(b=>b.Id);
        for(int i=0;i<moves.Length;i++)
        {
            var move=moves[i];
            var block=blocks[move.Id];
            if(move.Staged || !WallPart(block.Group))continue;
            int index=Layout.Walls.FindIndex(w=>w.Openings.Any(o=>o.Block.Id==move.Id && o.Index==move.Index));
            if(index<0)return false;
            var before=Layout.Walls[index];
            var after=target.Walls[index];
            if(before.Vertical!=after.Vertical || before.Side!=after.Side)return false;
            int offset=before.Vertical?move.Z-before.Z:move.X-before.X;
            int space=after.Length-Tiles(block.Length)-(after.Outer?1:0);
            if(space<0)return false;
            offset=Math.Min(space,offset);
            moves[i]=move with {X=after.X+(after.Vertical?0:offset),Z=after.Z+(after.Vertical?offset:0)};
        }
        result=resized with {Moves=moves};
        return true;
    }
}
