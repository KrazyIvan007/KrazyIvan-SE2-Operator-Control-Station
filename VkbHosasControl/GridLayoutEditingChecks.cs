using System.IO;
using System.Text.Json;
using System.Windows;
using static VkbHosasControl.GridFloorPlan;

namespace VkbHosasControl;
internal partial class GridLayoutWindow
{

    private void CheckBuildingTools(Action<Window> render)
    {
        Width=MinWidth; Height=MinHeight;
        EquipmentClick(this,new());
        EquipmentSearch.Text="Battery";
        UpdateLayout();render(this);
        if(!PlaceEquipment.IsEnabled || !EquipmentPanel.IsVisible || EquipmentChoices.SelectedItem==null)
            throw new InvalidDataException("Catalog unavailable.");
        FootprintClick(this,new());
        UpdateLayout();render(this);
        if(!FootprintPanel.IsVisible || EquipmentPanel.IsVisible || ResizeDeck.ActualWidth<80)
            throw new InvalidDataException("Check the minimum editor width.");
        RestoreDraft(new GridPlan("Editor checks",30,24,10,[],Shape:0,RoofStyle:0,ClearAisles:true),null);
        UpdateLayout();
        void StartBlock(string name)
        {
            EquipmentClick(this,new());
            EquipmentSearch.Text=name;
            EquipmentChoices.SelectedItem=catalog!.Blocks.Values.First(b=>b.Name.Replace(',','.')==name);
            PlacementClick(this,new());
            UpdateLayout();
            if(pending==null)throw new InvalidDataException("No placement preview for "+name);
        }
        StartBlock("Battery 2.5 m");
        var spot=AtCursor(pending!,Center(9,10));
        PreviewBlock(spot,true);
        if(ghost==null || DropIssue(spot,true)!=null)throw new InvalidDataException("No valid battery preview.");
        Place(spot,true);
        if(Selected?.Block.Id!=spot.Block.Id || pending!=null || ghost!=null || Plan.LayoutSet || Copy.IsEnabled)
            throw new InvalidDataException("New equipment was not selected in a draft. "+Selection.Text);
        var originalSpot=Selected!;
        Place(originalSpot with {X=Layout.Right+3});
        UpdateLayout();
        var parked=new GridFloorPlan(JsonSerializer.Deserialize<GridPlan>(JsonSerializer.Serialize(Plan))!);
        if(parked.Staged.Count!=1 || !StageNotice.Text.Contains("1 staged") || parked.Pieces().Any(p=>p.Id==spot.Block.Id) ||
            new GridFloorPlan(parked.BuildPlan).Pieces().Any(p=>p.Id==spot.Block.Id))
            throw new InvalidDataException("Staged equipment reached the clipboard.");
        Place(Selected! with {X=0});
        if(Layout.Staged.Count!=1 || Selected?.X!=0 || Layout.Pieces().Any(p=>p.Id==spot.Block.Id))
            throw new InvalidDataException("Wall-crossing equipment reached the clipboard.");
        Place(originalSpot);
        if(Layout.Staged.Count!=0 || Layout.Pieces().Count(p=>p.Id==spot.Block.Id)!=1)
            throw new InvalidDataException("Equipment did not return to the layout.");
        for(int n=0;n<3;n++)UndoClick(this,new());
        StartBlock("Battery 2.5 m");
        var before=Plan;
        Place(spot,true);
        if(pending==null || Plan!=before)throw new InvalidDataException("Occupied placement was accepted.");
        Place(AtCursor(pending,Center(25,10)),true);
        if(Plan.Blocks.Single(b=>b.Id==spot.Block.Id).Count!=2)throw new InvalidDataException("Block count was not updated.");
        UndoClick(this,new());
        if(Plan!=before)throw new InvalidDataException("Addition undo failed.");
        EntranceLock.IsChecked=true;
        AirlockClick(this,new());
        if(Layout.LockRoom==null || Layout.LockParts.Count==0 || !Plan.Airlock)throw new InvalidDataException("Entrance airlock missing.");
        var locked=Plan;
        FootprintClick(this,new());
        DeckLength.Text="bad";
        ResizeClick(this,new());
        if(Plan!=locked || ResizeHint.Text.Length==0)throw new InvalidDataException("Invalid size accepted.");
        DeckLength.Text="34";DeckWidth.Text="28";DeckHeight.Text="12";
        ResizeClick(this,new());UpdateLayout();
        if(Layout.X!=68 || Layout.Z!=56 || Layout.Y!=24 || Layout.LockRoom==null || Layout.PlacementError!=null ||
            !displayed.Any(e=>e.Key==spot.Key && e.X==spot.X && e.Z==spot.Z) || Layout.Walls.Single(w=>w.Side=="South").Openings.Count!=1)
            throw new InvalidDataException("Resize lost an opening or placement. "+ResizeHint.Text+" "+Hint.Text);
        var resized=Plan;
        StartBlock("Battery 2.5 m");
        CancelPlacement();
        if(Plan!=resized || pending!=null)throw new InvalidDataException("Placement cancellation changed the draft.");
        UseClick(this,new());
        var restored=new GridFloorPlan(JsonSerializer.Deserialize<GridPlan>(JsonSerializer.Serialize(Plan))!);
        if(!Copy.IsEnabled || restored.CopyIssue()!=null || !restored.Pieces().SequenceEqual(Layout.Pieces()))
            throw new InvalidDataException("Applied layout failed to round trip. "+restored.CopyIssue());
        UndoClick(this,new());
        if(Plan!=locked)throw new InvalidDataException("Resize undo failed.");
        UndoClick(this,new());
        if(Plan!=before || Layout.LockRoom!=null || EntranceLock.IsChecked==true)throw new InvalidDataException("Airlock undo failed.");
        StartBlock("Refinery");
        Place(AtCursor(pending!,Center(33,22)),true);
        if(pending!=null || Layout.NeedY<17)throw new InvalidDataException("New equipment needs more headroom. "+Selection.Text);
        FootprintClick(this,new());
        Rebuild.IsChecked=true;
        DeckLength.Text="48";DeckWidth.Text="48";DeckHeight.Text="18";
        ResizeClick(this,new());
        if(Plan.Moves!=null || Layout.X!=96 || Layout.Equipment().Count()!=2)throw new InvalidDataException("Rebuild failed. "+ResizeHint.Text);
        RestoreDraft(resized,null);
        UpdateLayout();
        ChooseTool(WallsTool);
        BeginLine(Center(15,13),startNewWall:false);
        FinishLine(Center(15,19));
        if(Plan.WallLines==null)throw new InvalidDataException("No hand-drawn wall.");
        FootprintClick(this,new());
        DeckLength.Text="38";DeckWidth.Text="30";
        ResizeClick(this,new());
        if(Layout.X!=76 || Layout.Z!=60 || Layout.LockRoom==null || !Layout.Walls.Any(w=>w.X==15 && w.Z==13) ||
            Layout.PlacementError!=null || Layout.Walls.All(w=>w.Z!=59 || w.Side!="South" || w.Openings.Count!=1))
            throw new InvalidDataException("Custom walls or entrance lost during resize. "+ResizeHint.Text);
        RestoreDraft(resized,null);
        FootprintClick(this,new());
        EncloseDeck.IsChecked=false;EnclosureClick(this,new());
        ResizeClick(this,new());
        if(Plan.Enclosed || Plan.Airlock || EntranceLock.IsEnabled || Roof.IsEnabled)throw new InvalidDataException("Open deck conversion.");
        UndoClick(this,new());
        if(Plan!=resized || !EntranceLock.IsEnabled)throw new InvalidDataException("Undo open deck.");
    }

    internal static void CheckHistory(ProjectCatalog catalog,GridLayoutHistory recent,GridPlan original,Action<Window> render)
    {
        var restore=recent.Entries.Single(item=>item.Plan.Name==original.Name);
        if(!restore.Saved || new GridLayoutHistory([]).Entries.Length!=0)
            throw new InvalidDataException("Recent layouts were lost on reopen or crossed profiles.");
        var start=new GridPlan("Open platform",18,12,6,[],Enclosed:false,Shape:0,Platform:3);
        var editor=new GridLayoutWindow(start,revisions:recent,source:catalog)
            { ShowActivated=false,Left=-3300,Top=20,WindowStartupLocation=WindowStartupLocation.Manual };
        var undo=System.Windows.Input.ApplicationCommands.Undo;
        try
        {
            editor.Show();editor.UpdateLayout();
            if(!undo.InputGestures.OfType<System.Windows.Input.KeyGesture>().Any(g=>g.Key==System.Windows.Input.Key.Z &&
               g.Modifiers==System.Windows.Input.ModifierKeys.Control))
                throw new InvalidDataException("Ctrl+Z is missing.");
            editor.RecentClick(editor,new());
            editor.RecentList.IsDropDownOpen=false;
            editor.RecentList.SelectedItem=restore;editor.UpdateLayout();
            render(editor);
            editor.RecallClick(editor,new());editor.UpdateLayout();
            if(editor.Plan.LayoutSet || editor.Copy.IsEnabled || !editor.Use.IsEnabled || !editor.Roof.IsEnabled ||
                editor.armor.Count!=8 || !editor.Layout.Pieces().SequenceEqual(new GridFloorPlan(original).Pieces()) ||
                !editor.Layout.Paths.SequenceEqual(new GridFloorPlan(original).Paths))
                throw new InvalidDataException("Recalled layout must be an accurate, unapplied draft.");
            if(!undo.CanExecute(null,editor.RandomLayout))throw new InvalidDataException("Undo unavailable away from map.");
            undo.Execute(null,editor.RandomLayout);
            if(editor.Plan.Name!=start.Name || editor.Plan.Platform!=3 || editor.Plan.Enclosed || editor.Roof.IsEnabled ||
                editor.armor.Count!=1 || editor.Undo.IsEnabled)
                throw new InvalidDataException("Undo failed to restore the previous open deck.");
            editor.RecentClick(editor,new());
            editor.RecentList.SelectedItem=restore;editor.RecallClick(editor,new());
            editor.RandomizeClick(editor,new());
            if(editor.Plan.LayoutSeed==original.LayoutSeed)throw new InvalidDataException("Random layout was unchanged.");
            undo.Execute(null,editor.RandomLayout);
            if(editor.Plan.LayoutSeed!=original.LayoutSeed || editor.Plan.WallLines==null)
                throw new InvalidDataException("Undo after randomization failed.");
            editor.ResetClick(editor,new());
            editor.Undo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if(editor.Plan.WallLines==null || editor.Plan.WalkLines==null)
                throw new InvalidDataException("Undo after reset lost the custom walls or routes.");
            editor.Shape.SelectedIndex=editor.Shape.SelectedIndex==1?2:1;
            undo.Execute(null,editor.Shape);
            if(editor.Shape.SelectedIndex!=original.Shape+1 || editor.Plan.WallLines==null)
                throw new InvalidDataException("Footprint undo lost the custom walls.");
            var states=new List<GridPlan>();
            for(int i=0;i<22;i++)
            {
                states.Add(editor.Plan);
                editor.armor[0].SelectedIndex=1-editor.armor[0].SelectedIndex;
            }
            if(editor.history.Count!=20 || editor.Undo.Content.ToString()!="Undo (20)")throw new InvalidDataException("Undo cap failed.");
            for(int i=21;i>=2;i--)
            {
                if(i%2==0)undo.Execute(null,editor.Routing);
                else editor.Undo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(editor.Plan!=states[i])throw new InvalidDataException($"Incorrect state at undo {22-i}.");
            }
            if(editor.Undo.IsEnabled || undo.CanExecute(null,editor.Shape))throw new InvalidDataException("Undo exceeded 20 actions.");
            editor.CheckBuildingTools(render);
        }
        finally {editor.Close();}
        if(new GridLayoutHistory([original]).Entries.Single().Recorded!=null)
            throw new InvalidDataException("Existing saved project should be available without inventing a timestamp.");
        for(int i=0;i<12;i++)recent.Record(original with {LayoutSeed=i},i%2==1);
        if(!recent.Entries.Select(r=>r.Plan.LayoutSeed).SequenceEqual(Enumerable.Range(2,10).Reverse()))
            throw new InvalidDataException("Recent layouts must keep the latest ten in order.");
    }

    internal void CheckDrawing()
    {
        // Exercise the same start, preview and release handlers used by the map.
        void Drag(int x,int z,int u,int v)
        {
            BeginLine(Center(x,z),startNewWall:false);
            PreviewLine(Center(u,v));
            FinishLine(Center(u,v));
            UpdateLayout();
        }
        ChooseTool(WallsTool);
        var old=Layout.Walls.Count;
        var r=Layout.Rooms.First(b=>b.Name=="Cargo");
        int x=r.X+1,z=r.Z+2;
        Drag(x,z,x,z+4);
        if(Layout.Walls.Count!=old+1 || Plan.WallLines==null)throw new InvalidDataException("Draw wall failed. "+Selection.Text);
        Drag(x,z+2,x-1,z+2);
        if(Layout.Walls[^1].X!=x-1 || !Layout.Pieces().Any(p=>p.Name=="Interior wall" && p.X==x-1 && p.Z==z))
            throw new InvalidDataException($"Move wall failed at {x},{z}. Last wall {Layout.Walls[^1].X},{Layout.Walls[^1].Z}, selected {wallIndex}. {Selection.Text}");
        var menu=EditingMenu(Center(x-1,z));
        ((System.Windows.Controls.MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        if(Layout.Walls.Count!=old)throw new InvalidDataException("Delete wall failed.");
        UndoClick(this,new());
        if(Layout.Walls.Count!=old+1)throw new InvalidDataException("Undo lost the wall.");
        var wall=Layout.Walls.First(w=>w.Vertical && !w.Outer && w.Openings.Count==1 && w.X==r.X-1);
        var door=wall.Openings.Single();
        var before=Layout.InnerDoors;
        Drag(wall.X,wall.Z+door.Start,wall.X-1,wall.Z+door.Start);
        if(!Layout.Walls.Any(w=>w.X==wall.X-1 && w.Vertical && w.Openings.Count==1))
            throw new InvalidDataException("Opening did not move with wall. "+Selection.Text);
        ChangeWall(Layout.Walls.FindIndex(w=>w.X==wall.X-1 && w.Vertical),null);
        if(Layout.InnerDoors!=before-1)throw new InvalidDataException("Door left behind after deleting wall.");
        UndoClick(this,new());UndoClick(this,new());
        ChooseTool(PathTool);
        var run=segments.Where(s=>s.Z==s.EndZ && s.EndX-s.X>=5).MaxBy(s=>s.EndX-s.X);
        int mid=(run.X+run.EndX)/2;
        Drag(mid,run.Z,mid,run.Z+1);
        if(Plan.WalkLines==null || !Layout.Paths.Any(s=>s.X==run.X && s.Z==run.Z+1 && s.EndX==run.EndX))
            throw new InvalidDataException("Path drag failed. "+Selection.Text);
        AutoPathClick(this,new());
        if(Plan.WalkLines!=null)throw new InvalidDataException("Auto route failed.");
        UndoClick(this,new());
        if(Plan.WalkLines==null || Plan.LayoutSet)throw new InvalidDataException("Undo failed to recover the custom route.");
        var corner=Center(r.X+1,r.Z+1);
        ChooseTool(FloorTool);
        AutoExterior.IsChecked=false;
        PaintArea(corner,corner,false);
        ChooseTool(RoofTool);
        PaintArea(corner,corner,false);
        if(Plan.FloorSections==null || Plan.RoofSections==null || Plan.WalkLines==null)
            throw new InvalidDataException("Unable to prepare edited layers for profile round trip. "+Selection.Text);
        CheckNetwork(Plan);
    }
    private void CheckSurfaceTools(Action<Window> render)
    {
        void Brush(int x,int z,int u,int v,bool add=false)
        {
            BrushClick(add?PaintAdd:PaintRemove,new());
            origin=Center(x,z);
            var end=Center(u,v);
            drawing=true;PreviewArea(end);
            if(tilePreview==null)throw new InvalidDataException("No tile preview.");
            EndDrag();
            PaintArea(origin,end,addingTiles);
            UpdateLayout();
        }
        void CheckPieces()
        {
            var request=new ProjectionRequest(Guid.NewGuid(),Guid.NewGuid(),12,Plan with {LayoutSet=true});
            var copy=JsonSerializer.Deserialize<ProjectionRequest>(JsonSerializer.Serialize(request))!;
            var layout=new GridFloorPlan(copy.Plan);
            var pieces=layout.Pieces().ToArray();
            if(layout.CopyIssue()!=null || !pieces.SequenceEqual(Layout.Pieces()) ||
               pieces.Length!=layout.Structure().Sum(b=>b.Count)+layout.Plan.Blocks.Sum(b=>b.Count) ||
               copy.FileNameForPlan()!="projection-tiles-12.json")
                throw new InvalidDataException("Surface changes lost in projection or estimate. "+layout.CopyIssue());
        }
        var plan=new GridPlan("Research outpost",20,22,7,[
            new("25adb83e-3ad5-464f-86b7-fe425bb85c19","Battery 2.5 m",2),
            new("6a443a3d-b647-401d-91a9-5c0d4bf24c9a","Control seat 2.5 m",1)],
            Shape:0,RoofStyle:0,ClearAisles:true);
        RestoreDraft(plan,null);
        ChooseTool(FloorTool);
        UpdateLayout();
        var total=Layout.Area;
        var equipment=displayed.First(e=>e.Group=="Batteries");
        Brush(equipment.X,equipment.Z,equipment.X,equipment.Z);
        if(Layout.Area!=total || !Selection.Text.Contains(equipment.Block.Name))throw new InvalidDataException("Unprotected equipment.");
        AutoExterior.IsChecked=false;
        int wallTiles=Layout.Walls.Sum(w=>w.Length);
        Brush(8,6,3,2);
        if(Layout.Area!=total-30 || Layout.RoofArea!=total || Layout.Walls.Sum(w=>w.Length)!=wallTiles ||
           Layout.Pieces().Any(p=>p.Name=="Floor" && p.X>=3 && p.X<=8 && p.Z>=2 && p.Z<=6))
            throw new InvalidDataException("Floor cut failed. "+Selection.Text);
        CheckPieces();
        RebuildExteriorClick(this,new());
        if(Layout.Walls.Sum(w=>w.Length)<=wallTiles)throw new InvalidDataException("Perimeter did not follow cut. "+Selection.Text);
        CheckPieces();
        UndoClick(this,new());
        if(Layout.Walls.Sum(w=>w.Length)!=wallTiles)throw new InvalidDataException("Undo failed to restore walls.");
        AutoExterior.IsChecked=true;
        Brush(3,2,8,6,true);
        if(Layout.Area!=total || Layout.Walls.Sum(w=>w.Length)!=wallTiles)throw new InvalidDataException("Floor fill failed.");
        Brush(0,0,6,7);
        if(Layout.Area!=total-56 || !Layout.Walls.Any(w=>w.Side=="North" && w.Z==8))
            throw new InvalidDataException("Automatic perimeter failed. "+Selection.Text);
        CheckPieces();
        Width=MinWidth; Height=MinHeight;UpdateLayout();render(this);
        FootprintClick(this,new());
        DeckLength.Text="24";
        ResizeClick(this,new());UpdateLayout();
        if(Layout.X!=48 || Layout.Area!=total-56 || Layout.RoofArea!=total)
            throw new InvalidDataException("Resizing changed the hand-drawn footprint. "+ResizeHint.Text);
        CheckPieces();
        UndoClick(this,new());
        UndoClick(this,new());
        Width=1100; Height=795;
        foreach(bool glass in new[]{false,true})
        {
            RestoreDraft(plan with {RoofStyle=1,Armor=new(GlassRoof:glass)},null);
            ChooseTool(RoofTool);UpdateLayout();
            Brush(9,4,20,2);
            if(Layout.Area!=total || Layout.RoofArea!=total-36 || Layout.Pieces().Any(p=>
                (p.Name=="Roof" || p.Name=="Roof frame" || p.Name.EndsWith("roof glass")) &&
                p.X<21 && p.X+p.L>9 && p.Z<5 && p.Z+p.W>2))
                throw new InvalidDataException("Roof cut failed. "+Selection.Text);
            CheckPieces();
            if(glass)render(this);
            Brush(9,2,20,4,true);
            if(Layout.RoofArea!=total)throw new InvalidDataException("Cannot refill roof.");
            UndoClick(this,new());
            if(Layout.RoofArea!=total-36)throw new InvalidDataException("Roof undo failed.");
        }
        RestoreDraft(plan,null);ChooseTool(RoomsTool);UpdateLayout();
        var room=Layout.Rooms.Single(r=>r.Name=="Batteries");
        var old=Layout.Pieces().ToArray();
        SelectRoom(Center(room.X+1,room.Z+1));UpdateLayout();render(this);
        if(!DeleteRoom.IsEnabled)throw new InvalidDataException("Missing room preview.");
        DeleteRoomClick(this,new());
        if(Layout.Rooms.Count!=1 || Layout.Area>=total || Layout.RoofArea!=Layout.Area ||
           Plan.Blocks.Any(b=>b.Group=="Batteries") || Layout.Occupants(Layout.Rooms[0])!=1 ||
           !Layout.Walls.Any(w=>w.Side=="North" && w.Z==room.Z+room.Depth))
            throw new InvalidDataException("Room deletion lost its shared wall or contents. "+Selection.Text);
        CheckPieces();
        System.Windows.Input.ApplicationCommands.Undo.Execute(null,Map);
        if(!old.SequenceEqual(Layout.Pieces()))throw new InvalidDataException("Ctrl+Z failed to restore room.");
        RestoreDraft(plan with {Enclosed=false,Blocks=[new("8650fd30-ad93-4e19-85b6-887c401a8111","Cargo container",2)]},null);
        ChooseTool(FloorTool);UpdateLayout();
        var ports=Layout.Ports.Values.OrderBy(p=>p.X).ToArray();
        int middle=(ports[0].X+ports[1].X)/2;
        Brush(middle,ports[0].Z-1,middle,ports[0].Z+1);
        if(Layout.Area!=total-3 || Layout.RouteError!=null || Layout.Junctions.Any(j=>j.X==middle && Math.Abs(j.Z-ports[0].Z)<=1))
            throw new InvalidDataException("Conveyors did not go around the floor cut. "+Selection.Text);
        CheckNetwork(Plan);
        CheckPieces();
        RestoreDraft(plan with {Blocks=[..plan.Blocks,new("d52316f5-0b71-4088-bd18-f86ae3d77914",
            "Connector 1.5 m",1,0,1.5m,1.5m,1.5m)]},null);
        ChooseTool(FloorTool);UpdateLayout();
        var dock=Layout.Docks.Single();
        Brush(3,dock.Z,4,dock.Z+1);
        if(Layout.Area!=total-4 || Layout.Docks.Single()!=dock)
            throw new InvalidDataException("An interior floor cut moved the exterior connector. "+Selection.Text);
        CheckPieces();
    }

    private void CheckMenuBackground(Footprint item)
    {
        var menu=EditingMenu(new(left+(item.X+item.L*.5)*scale,top+(item.Z+item.W*.5)*scale));
        menu.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),
            (int)Math.Ceiling(menu.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(menu);
        // Sample inside each row's left padding, where the native icon strip used to show.
        byte[] pixel=new byte[4];
        foreach(System.Windows.Controls.MenuItem row in menu.Items)
        {
            var at=row.TranslatePoint(new System.Windows.Point(5,row.ActualHeight/2),menu);
            image.CopyPixels(new Int32Rect((int)at.X,(int)at.Y,1,1),pixel,4,0);
            if(pixel[3]!=255 || pixel[1]>100)
                throw new InvalidDataException($"Light or missing menu background behind {row.Header}.");
        }
    }

    private void CheckEditor(GridPlan sample,Action<Window> render)
    {
        System.Windows.Controls.MenuItem Command(Footprint item,string name)
        {
            var menu=EditingMenu(new(left+(item.X+item.L*.5)*scale,top+(item.Z+item.W*.5)*scale));
            return menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(m=>m.Header.ToString()==name);
        }
        void Invoke(Footprint item,string name)
        {
            var command=Command(item,name);
            if(!command.IsEnabled)throw new InvalidDataException(name+" unavailable for "+item.Group);
            command.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        }
        var raised=sample with {Platform=2,Airlock=true,LayoutSet=true,Blocks=[..sample.Blocks,
            new("32dcc512-4923-4c57-b46d-e9de82eab7b8","Window Flat 2.5 m",1,0,2.5m,.5m,2.5m)]};
        foreach(var shape in new[]{0,1,2})
        foreach(bool pitch in new[]{false,true})
        {
            var glass=raised with {Shape=shape,RoofStyle=pitch?1:0,Armor=new(GlassRoof:true),Overhead=shape!=2};
            var roof=new GridFloorPlan(glass);
            CheckNetwork(glass);
            var plates=roof.Pieces().Where(p=>p.Name is "Roof frame" or "Flat roof glass" or "Sloped roof glass").ToArray();
            if(!roof.Panes.Any() || roof.Panes.Any(p=>p.Id==FlatPane && p.Turn!=5) ||
               pitch && (!roof.Panes.Any(p=>p.Turn==0) || !roof.Panes.Any(p=>p.Turn==2)) ||
               !pitch && roof.Panes.Any(p=>p.Id!=FlatPane) ||
               roof.Panes.Any(p=>!Prefabs.ContainsKey(p.Id)) || plates.Any(p=>p.Y+p.H>roof.Y))
                throw new InvalidDataException("Invalid glass roof orientations or materials.");
            var covered=new HashSet<(int,int)>();
            foreach(var p in plates)
                for(int i=p.X;i<p.X+p.L;i++)
                for(int j=p.Z;j<p.Z+p.W;j++)covered.Add((i,j));
            if(covered.Count!=roof.Area || covered.Any(p=>!roof.Deck.Any(s=>p.Item1>=s.Left && p.Item1<s.Right &&
                p.Item2>=s.Z && p.Item2<s.Z+s.Depth)))throw new InvalidDataException("Glass footprint gap or overhang.");
        }
        var reserved=raised with {Blocks=raised.Blocks.Select(b=>Category(b.Name)=="Reactors"?
            b with {SpaceOnly=true}:b).Append(new PlanBlock("recovery/sample","Recovered machinery",1)).ToArray()};
        var footprint=new GridFloorPlan(reserved);
        if(footprint.ReservedCount!=2 || footprint.Equipment().Count(p=>p.Block.Reserved)!=2 ||
           footprint.Pieces().Any(piece=>reserved.Blocks.Any(b=>b.Reserved && b.Id==piece.Id)))
            throw new InvalidDataException("Reserved equipment missing from the plan or included in the build.");
        CheckNetwork(reserved);
        var small=new GridFloorPlan(new GridPlan("Small sloped roof",8,9,7,[],RoofStyle:1,Armor:new(GlassRoof:true)));
        if(!small.Panes.Any(p=>p.Id==ShortSlope))throw new InvalidDataException("Short glass slope missing.");
        RestoreDraft(raised,null);
        ChooseTool(RoomsTool);
        UpdateLayout();
        foreach(var r in Layout.Rooms.ToArray())
        {
            var oldPieces=Layout.Pieces().ToArray();
            SelectRoom(Center(r.X+1,r.Z+1));
            DeleteRoomClick(this,new());
            if(Plan.FloorSections==null || Layout.Rooms.Count!=5 || Layout.PlacementError!=null)
                throw new InvalidDataException($"Deleting {r.Name} failed. "+Selection.Text);
            CheckNetwork(Plan);
            UndoClick(this,new());
            if(!Layout.Pieces().SequenceEqual(oldPieces))throw new InvalidDataException("Room undo lost a part.");
        }
        ChooseTool(ItemsTool);
        Update(raised,true);UpdateLayout();
        armor[1].SelectedIndex=2;UpdateLayout();
        if(!Layout.Glass || !ShowGlass.IsVisible || !Layout.Panes.Any() || Plan.LayoutSet)
            throw new InvalidDataException("Glass selection failed.");
        render(this);
        armor[1].SelectedIndex=1;
        if(Layout.Glass || ShowGlass.IsVisible || Layout.Panes.Any())throw new InvalidDataException("Glass overlay stayed on.");
        Update(raised,true);UpdateLayout();
        if(Layout.AccessError!=null || Layout.Pads.Count<4 || Layout.LockRoom==null || Layout.Pieces().Min(b=>b.Y)!=-10 ||
            Layout.Windows!=1 || Layout.Paths.Count==0 || !Copy.IsEnabled)
            throw new InvalidDataException("Missing platform, airlock, window or walk route. "+Hint.Text);
        CheckNetwork(raised);
        render(this);
        var block=displayed.First(b=>b.Group=="Batteries");
        CheckMenuBackground(block);
        selected=block.Key;
        var room=Layout.Rooms.Single(r=>r.Name=="Batteries");
        var move=block with {Z=room.Lane-2};
        Place(move);
        if(Layout.Obstructions.Count!=1 || !Layout.Obstructions.Keys.Any(r=>r.Name=="Batteries") ||
           Layout.Obstructions.Values.Single().All(name=>!name.Contains("Battery")) || Plan.LayoutSet)
            throw new InvalidDataException("Walking warning must be confined to the obstructed room. "+Selection.Text);
        UseClick(this,new());UpdateLayout();
        if(!Copy.IsEnabled || !Hint.Text.Contains("does not block"))throw new InvalidDataException("Custom layout unexpectedly blocked. "+Hint.Text);
        var restored=new GridFloorPlan(JsonSerializer.Deserialize<GridPlan>(JsonSerializer.Serialize(Plan))!);
        if(restored.Obstructions.Count!=1 || !restored.Pieces().Any(p=>p.Id==move.Block.Id && p.X==move.X && p.Z==move.Z))
            throw new InvalidDataException("Edited placement lost after reload.");
        if(Layout.RouteCells.Count!=1 || !Map.Children.OfType<System.Windows.Shapes.Path>().Any(p=>
           p.StrokeDashArray is {Count:>0} && p.ToolTip is System.Windows.Controls.TextBlock t &&
           t.Text.Contains("Battery") && t.Text.Contains("does not block")))
            throw new InvalidDataException("Missing room outline or blocker tooltip.");
        render(this);
        var reactor=displayed.First(b=>b.Group=="Reactors");
        var reactorRoom=Layout.Rooms.Single(r=>r.Name=="Reactors");
        selected=reactor.Key;
        Place(reactor with {Z=reactorRoom.Lane});
        if(Layout.Obstructions.Count!=2 ||
           Layout.Obstructions.Any(w=>w.Value.Any(v=>!v.Contains(w.Key.Name=="Reactors"?"Reactor":"Battery"))))
            throw new InvalidDataException("Warnings leaked across room boundaries.");
        Invoke(move,"Rotate left 90°");
        if(Selected?.Turn!=(move.Turn+3)%4 || Layout.Obstructions.Count!=2)
            throw new InvalidDataException("Left rotation or room warnings failed.");
        Invoke(Selected,"Rotate right 90°");
        if(Selected?.Turn!=move.Turn || Layout.Obstructions.Count!=2)
            throw new InvalidDataException("Right rotation or room warnings failed.");
        UndoClick(this,new());UndoClick(this,new());
        selected=block.Key;
        Place(block);
        if(Layout.Obstructions.Count!=1 || Layout.Obstructions.Keys.Single().Name!="Reactors")
            throw new InvalidDataException("Clearing the battery route lost the reactor warning.");
        UndoClick(this,new());UndoClick(this,new());
        UndoClick(this,new());
        if(Layout.Obstructions.Count!=0)throw new InvalidDataException("Undo retained stale route warning.");
        var opening=displayed.First(b=>b.Group=="Window");
        foreach(var initial in new[]{opening,displayed.First(b=>b.Group=="Door")})
        {
            if(Command(initial,"Rotate left 90°").IsEnabled || Command(initial,"Rotate right 90°").IsEnabled)
                throw new InvalidDataException("Opening rotation should follow its wall.");
            var target=Layout.Walls.Where(w=>w.Vertical!=(initial.Turn%2!=0) && w.Outer)
                .SelectMany(w=>Enumerable.Range(0,w.Length).Select(i=>Snap(initial,w.X+(w.Vertical?0:i),w.Z+(w.Vertical?i:0))))
                .First(p=>p.Turn!=initial.Turn && DropIssue(p,false)==null);
            Place(target);
            if(Selected?.Turn!=target.Turn || Selected.X!=target.X || Selected.Z!=target.Z)
                throw new InvalidDataException("Wall drag failed. "+Selection.Text);
            UndoClick(this,new());
        }
        var original=displayed.Length;
        var dest=Enumerable.Range(room.X,room.Span).Select(x=>block with {X=x})
            .First(b=>DropIssue(b,true)==null);
        Place(dest,true);
        if(displayed.Length!=original+1 || Plan.Blocks.Single(b=>b.Id==block.Block.Id).Count!=5)
            throw new InvalidDataException("Duplicate lost its quantity.");
        DeleteSelected();
        if(displayed.Length!=original || Plan.Blocks.Single(b=>b.Id==block.Block.Id).Count!=4)
            throw new InvalidDataException("Deletion lost its quantity.");
        clipboard=block;
        Paste(new System.Windows.Point(left+(dest.X+dest.L*.5)*scale,top+(dest.Z+dest.W*.5)*scale));
        if(displayed.Length!=original+1 || Selected?.X!=dest.X)throw new InvalidDataException("Copy/paste failed.");
        UndoClick(this,new());
        ResetClick(this,new());
        var assembler=displayed.First(b=>b.Group=="Assembly");
        selected=assembler.Key;
        for(int i=0;i<4;i++)
        {
            Invoke(Selected!,"Rotate right 90°");
            if(Selected?.Turn!=(assembler.Turn+i+1)%4)throw new InvalidDataException("Rotation failed. "+Selection.Text);
            var piece=Layout.Pieces().First(p=>p.Id==assembler.Block.Id && p.X==assembler.X && p.Z==assembler.Z);
            if(piece.Turn!=Selected.Turn || piece.Port==null)throw new InvalidDataException("Rotated port or projection lost.");
            CheckNetwork(Plan);
        }
    }
}
