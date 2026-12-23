using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VkbHosasControl;
internal partial class GridLayoutWindow : Window
{
    internal GridPlan Plan {get;private set;}
    internal GridFloorPlan Layout {get;private set;}
    private readonly List<ComboBox> armor=[];
    private bool updating,copying,initializing=true;
    private readonly Action<GridFloorPlan>? accept;
    private readonly Func<Window,string>? saveProject;
    private readonly GridLayoutHistory recent;
    private readonly ProjectCatalog? catalog;
    private static SolidColorBrush Paint(string color, double opacity=1) =>
        new((Color)ColorConverter.ConvertFromString(color)){Opacity=opacity};
    private static string TitleFor(string name)=>name=="Bridge"?"Control room":name;
    private static string Tint(string group)=>group switch
    {
        "Cargo"=>"#79DAAF","Assembly"=>"#78C9FF","Refining"=>"#BFA5FF","Reactors"=>"#FFB38A",
        "Batteries"=>"#F3D17D","Tanks"=>"#71DDDD",_=>"#ABC2EA"
    };
    internal GridLayoutWindow(GridPlan plan,Action<GridFloorPlan>? acceptLayout=null,Func<Window,string>? save=null,
        GridLayoutHistory? revisions=null,ProjectCatalog? source=null)
    {
        InitializeComponent();
        accept=acceptLayout;
        recent=revisions??new GridLayoutHistory([]);
        catalog=source;
        Plan=plan;Layout=new(plan);
        saveProject=save;
        ShowPlanName(plan);
        ProjectName.TextChanged+=(_,_)=>Use.IsEnabled=CanApply && (!Plan.LayoutSet || CurrentName!=Plan.Name);
        Shape.ItemsSource=new[]{"Random footprint","Rectangle","L shape","Stepped polygon"};
        Roof.ItemsSource=new[]{"Random roof","Flat roof","Stepped pitched roof"};
        ConfigureControls(plan,Layout.Overhead);
        Routing.SelectionChanged+=(_,_)=>{if(!updating)Update(Plan with { Overhead=Routing.SelectedIndex==0 });};
        Shape.SelectionChanged+=(_,_)=>{if(!updating)Update(Plan with { Shape=Shape.SelectedIndex-1 });};
        Roof.SelectionChanged+=(_,_)=>{if(!updating)Update(Plan with { RoofStyle=Roof.SelectedIndex-1 });};
        ApplyArmor(null);
        initializing=false;
        EnableEditing();
        ChooseTool(ItemsTool);
        Map.SizeChanged+=(_,_)=>Draw();
        Pipes.Click+=(_,_)=>Draw();
        ShowGlass.Click+=(_,_)=>Draw();
    }
    private void ShowPlanName(GridPlan plan,bool editingName=false)
    {
        Heading.Text=plan.Name;
        bool prompt=editingName || plan.Name.Length==0;
        Heading.Visibility=prompt?Visibility.Collapsed:Visibility.Visible;
        NamePrompt.Visibility=prompt?Visibility.Visible:Visibility.Collapsed;
        ProjectName.Text=plan.Name;
    }

    private void ConfigureControls(GridPlan plan,bool overhead)
    {
        updating=true;
        Shape.SelectedIndex=plan.Shape+1;
        Roof.SelectedIndex=plan.RoofStyle+1;
        Roof.IsEnabled=plan.Enclosed;
        ((ComboBoxItem)Routing.Items[0]).Content=plan.Enclosed?"Near ceiling":"Overhead";
        Routing.SelectedIndex=overhead?0:1;
        Choices.Children.Clear();
        armor.Clear();
        var a=plan.Armor??new();
        Add("Floor",a.Floor);
        if(plan.Enclosed)
        {
            Add("Roof",a.Roof); Add("Interior walls",a.Interior);
            Add("Outside walls",a.North);
            Add("   North",a.North);Add("   East",a.East);Add("   South",a.South);Add("   West",a.West);
        }
        void Add(string label,bool heavy)
        {
            var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
            var box=new ComboBox {ItemsSource=label=="Roof"?new[]{"Light","Heavy","Glass"}:new[]{"Light","Heavy"},
                SelectedIndex=label=="Roof" && a.GlassRoof?2:heavy?1:0,Width=97,Height=28};
            if(label=="Roof")box.ToolTip="Glass uses SE2 window panels with light armor framing. Choose Flat or Sloped above.";
            if(label=="Outside walls")
            {
                box.ItemsSource=null;
                box.Items.Add("Light");box.Items.Add("Heavy");
                box.Items.Add(new ComboBoxItem{Content="Mixed",IsEnabled=false});
                box.SelectedIndex=heavy?1:0;
            }
            armor.Add(box);DockPanel.SetDock(box,Dock.Right);row.Children.Add(box);
            row.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});Choices.Children.Add(row);
            box.SelectionChanged+=(_,_)=>{if(!updating)ApplyArmor(box);};
        }
        if(plan.Enclosed)SyncExterior();
        updating=false;
    }
    private void SyncExterior()
    {
        bool mixed=armor.Skip(4).Any(b=>b.SelectedIndex!=armor[4].SelectedIndex);
        armor[3].SelectedIndex=mixed?2:armor[4].SelectedIndex;
        ((TextBlock)((DockPanel)armor[3].Parent).Children[1]).Text="Outside walls";
        armor[3].ToolTip=mixed?"Mixed armor. Choose Light or Heavy to change all four walls.":"Change all four outside walls.";
    }
    private void ApplyArmor(ComboBox? changed)
    {
        updating=true;
        bool IsHeavy(int i)=>armor[i].SelectedIndex==1;
        var a=Plan.Armor??new();
        if(Plan.Enclosed)
        {
            if(changed==armor[3])foreach(var box in armor.Skip(4))box.SelectedIndex=armor[3].SelectedIndex;
            SyncExterior();
            a=new(IsHeavy(0),IsHeavy(1),IsHeavy(2),IsHeavy(4),IsHeavy(5),IsHeavy(6),IsHeavy(7),GlassRoof:armor[1].SelectedIndex==2);
        }
        else a=a with { Floor=IsHeavy(0) };
        updating=false;
        Update(Plan with {Armor=a});
    }
    private void RandomizeClick(object sender,RoutedEventArgs e)
    {
        for(int attempt=0;attempt<12;attempt++)
        {
            int next=(Random.Shared.Next(1,1000000)<<1)|((Plan.LayoutSeed&1)^1);
            var plan=Plan with {LayoutSeed=next,ClearAisles=true,Moves=null,LayoutBlocks=null,WallLines=null,WalkLines=null,FloorSections=null,RoofSections=null,LayoutSet=false};
            var candidate=new GridFloorPlan(plan);
            if(candidate.AccessError!=null || candidate.PlacementError!=null)continue;
            Update(plan);
            return;
        }
        Hint.Text="No clear alternate layout found. Check the door size and floor space.";
    }
    private void ResetClick(object sender,RoutedEventArgs e)
    {
        Update(Plan with {LayoutSeed=0,ClearAisles=true,Moves=null,LayoutBlocks=null,WallLines=null,WalkLines=null,FloorSections=null,RoofSections=null});
    }
    private bool CanApply=>!copying && Layout.PlacementError==null && (Plan.Moves!=null || Layout.AccessError==null);
    private string CurrentName=>NamePrompt.Visibility==Visibility.Visible?ProjectName.Text.Trim():Plan.Name;
    private void SaveLayoutClick(object sender,RoutedEventArgs e)
    {
        if(!CanApply || saveProject==null)return;
        if(CurrentName.Length==0)
        {
            Hint.Text="Enter a project name above to save this layout.";
            ProjectName.Focus();
            return;
        }
        if(!Plan.LayoutSet || CurrentName!=Plan.Name)ApplyCurrent();
        Hint.Text=saveProject(this);
        RefreshRecent();
    }
    private void UseClick(object sender,RoutedEventArgs e)
    {
        if(!CanApply)return;
        ApplyCurrent();
        Hint.Text+=recent.Record(Plan,false);
        RefreshRecent();
    }
    private void ApplyCurrent()
    {
        Update(Plan with {Name=CurrentName,Length=Layout.X/2m,Width=Layout.Z/2m,Height=Layout.Y/2m,
            Overhead=Layout.Overhead,LayoutSet=true},true);
        accept?.Invoke(Layout);
    }
    private void RefreshRecent()
    {
        RecentPanel.Visibility=Visibility.Collapsed;
        RecentButton.IsEnabled=recent.Entries.Length>0;
        RecentButton.ToolTip=RecentButton.IsEnabled?"Recall one of the last 10 applied or saved layouts in this profile.":
            "Apply or save a layout to see it here.";
    }
    private void RecentClick(object sender,RoutedEventArgs e)
    {
        if(copying || recent.Entries.Length==0)return;
        if(RecentPanel.IsVisible){CloseRecentClick(sender,e);return;}
        ClosePanels();
        CancelPlacement();
        RecentList.ItemsSource=recent.Entries;
        RecentList.SelectedIndex=0;
        RecentPanel.Visibility=Visibility.Visible;
        RecentList.Focus();
        RecentList.IsDropDownOpen=true;
    }
    private void CloseRecentClick(object sender,RoutedEventArgs e)
    {
        RecentList.IsDropDownOpen=false;
        RecentPanel.Visibility=Visibility.Collapsed;
        Map.Focus();
    }
    private void RecallClick(object sender,RoutedEventArgs e)
    {
        if(copying || drawing || held!=null || RecentList.SelectedItem is not LayoutRevision revision)return;
        var plan=catalog?.ApplyRestrictions(revision.Plan)??revision.Plan;
        RememberEdit();
        CloseRecentClick(sender,e);
        RestoreDraft(plan,null);
        if(CanApply)Hint.Text="Recalled as a draft. Apply Layout updates the planner. Undo returns to the previous layout.";
    }
    private void RestoreDraft(GridPlan plan,(string Id,int Index)? selection,bool editingName=false)
    {
        ClearEdits();
        selected=selection;
        ShowPlanName(plan,editingName);
        Update(plan with {LayoutSet=false,Template=false},restoring:true);
    }
    private void Update(GridPlan plan,bool accepted=false,bool restoring=false,(string Id,int Index)? focus=null)
    {
        if(!initializing && !accepted && !restoring && plan!=Plan)
        {
            RememberEdit();
            if(plan.Shape!=Plan.Shape || plan.LayoutSeed!=Plan.LayoutSeed)
            {
                ClearEdits();
                plan=plan with {Moves=null,LayoutBlocks=null,WallLines=null,WalkLines=null,FloorSections=null,RoofSections=null,ClearAisles=true};
            }
            else if(plan.Moves!=Plan.Moves)selected=focus;
            plan=plan with {LayoutSet=false};
        }
        CancelPlacement();
        ClosePanels();
        Layout=new(plan);Plan=plan; var f=Layout;
        roomSelection=null;
        ConfigureSurfaces();
        EntranceLock.IsChecked=plan.Airlock && plan.Enclosed;
        EntranceLock.IsEnabled=plan.Enclosed;
        EntranceLock.ToolTip=plan.Enclosed?"Add an airlock and a second door outside the entrance.":
            "Choose Edit Footprint and enable Enclosed building to add an airlock.";
        if(restoring)ConfigureControls(plan,f.Overhead);
        Undo.Content=history.Count==0?"Undo":$"Undo ({history.Count})";
        Undo.IsEnabled=history.Count>0 && !copying;
        if(initializing)RefreshRecent();
        ShowGlass.Visibility=f.Glass?Visibility.Visible:Visibility.Collapsed;
        bool glassOptions=Roof.Items.Count==3 && (Roof.Items[2] as string)=="Sloped glass roof";
        if(glassOptions!=f.Glass)
        {
            updating=true;
            Roof.ItemsSource=new[]{"Random roof","Flat roof",f.Glass?"Sloped glass roof":"Stepped pitched roof"};
            Roof.SelectedIndex=plan.RoofStyle+1;
            updating=false;
        }
        Dimensions.Text=$"{(plan.Enclosed?"Enclosed":"Open")}   /   {f.X/2m:0.#} × {f.Z/2m:0.#} × {f.Y/2m:0.#} m   /   {f.Area/4m:N1} m²   /   "+(!plan.Enclosed?"No roof":f.Glass?$"{(f.Rise==0?"Flat":"Sloped")} glass roof · {f.Panes.Count} panels":f.Rise==0?"Flat roof":"Pitched roof");
        Variant.Text=plan.Moves!=null?"Custom layout":plan.LayoutSeed==0?"Original layout":"Layout "+plan.LayoutSeed;
        Counts.Text=$"{f.LightCount:N0} light  ·  {f.HeavyCount:N0} heavy\n{f.ExteriorDoors} entrance  ·  {f.InnerDoors} interior doors  ·  {f.Walls.Sum(w=>w.Openings.Count(o=>o.Gate))} gates";
        if(f.Glass)Counts.Text+=$"\n{f.Panes.Count(p=>p.Id==GridFloorPlan.FlatPane)} flat · {f.Panes.Count(p=>p.Id!=GridFloorPlan.FlatPane)} sloped glass panels";
        if(f.Pads.Count>0)Counts.Text+=$"\n{f.Pads.Count} supports  ·  {plan.Platform*2.5m:0.#} m lift";
        if(f.LockRoom!=null)Counts.Text+="\nAirlock with outer door";
        if(f.AutoDoors>0)Counts.Text+=$"\n{f.AutoDoors} automatic access doors";
        if(f.ReservedCount>0)Counts.Text+=$"\n{f.ReservedCount} space only · omitted from build and costs";
        if(f.Windows>0)Counts.Text+=$"\n{f.Windows} windows";
        Warnings.Text=string.Join("\n",f.Issues);
        if(f.Obstructions.Count>0)
            Warnings.Text=string.Join("\n",f.Issues.Append("Impeded route · "+string.Join(", ",f.Obstructions.Keys.Select(r=>TitleFor(r.Name)))));
        Pipes.IsEnabled=f.RouteError==null && f.Junctions.Count>0;
        RouteInfo.Text=f.RouteError??(Pipes.IsEnabled?
            $"{f.Junctions.Count:N0} junctions · {f.Adapters:N0} adapters\n"+(f.Overhead?"Runs above equipment.":"Allow 0.5 m below the floor."):
            "Add two or more conveyor-capable blocks to connect them.");
        Legend.Children.Clear();
        foreach(var room in f.Rooms)
            Legend.Children.Add(new TextBlock{Text=$"■  {TitleFor(room.Name)}  {(f.Occupants(room)==0?"· reserved":"× "+f.Occupants(room))}",Foreground=Paint(Tint(room.Name)),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,0)});
        var reason=ProjectionClient.Configure(Copy,f,copying);
        Use.IsEnabled=CanApply && (!Plan.LayoutSet || CurrentName!=Plan.Name);
        SaveLayout.IsEnabled=CanApply && saveProject!=null;
        Hint.Text=f.PlacementError??(plan.Moves==null && f.AccessError!=null?f.AccessError:
            f.AccessError!=null?"Custom layout · "+f.AccessError+" This warning does not block Copy to SE2.":
            f.Obstructions.Count>0 && (reason==null || !plan.LayoutSet) ?
                "Orange dashes mark impeded routes. Hover to see what blocks the path. This warning does not block Copy to SE2." :
            reason==null?"Layout applied. Copy to SE2 replaces the game’s grid clipboard.":
            !Plan.LayoutSet && !copying?"Choose Apply Layout or Save Layout before copying to SE2."+(reason.StartsWith("Choose Blueprint")?"":" "+reason):reason);
        if(!Plan.LayoutSet)Copy.ToolTip=Hint.Text;
        Draw();
    }
    private void Draw()
    {
        var f=Layout;
        double width=Map.ActualWidth,height=Map.ActualHeight;
        if(width<90||height<90||f.X==0)return;
        Map.Children.Clear();
        int west=f.Left,north=f.NorthEdge,east=f.Right+Math.Max(12,f.X/5),south=f.Bottom;
        foreach(var item in f.Staged)
        {
            west=Math.Min(west,item.X-2);north=Math.Min(north,item.Z-2);
            east=Math.Max(east,item.X+item.L+2);south=Math.Max(south,item.Z+item.W+2);
        }
        int total=east-west,depth=south-north;
        double s=Math.Min((width-72)/total,(height-75)/depth),ox=(width-total*s)/2-west*s,oy=(height-depth*s)/2-north*s;
        StageNotice.Text=(f.Staged.Count==0?"":$"{f.Staged.Count} staged · ")+
            "Equipment outside the footprint or crossing walls won’t be copied to SE2.";
        StageNotice.Foreground=Paint(f.Staged.Count>0?"#FFBE61":"#AFC6D9");
        StageNotice.ToolTip=f.Staged.Count==0?null:string.Join("\n",f.Staged.GroupBy(e=>e.Block.Name).Take(20).Select(g=>$"{g.Count()} × {g.Key}"));
        void Put(FrameworkElement e,double x,double z)
        {Canvas.SetLeft(e,ox+x*s);Canvas.SetTop(e,oy+z*s);Map.Children.Add(e);}
        void Label(double x,double z,string text,string hex,double space=1000,double size=12)
        {
            var caption=new TextBlock{Text=text,FontSize=size,FontWeight=FontWeights.SemiBold,Foreground=Paint(hex)};
            caption.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            if(caption.DesiredSize.Width>space)return;
            Put(caption,x-caption.DesiredSize.Width/(2*s),z-caption.DesiredSize.Height/(2*s));
        }
        void Box(double x,double z,double w,double h,string color,double alpha=1,string? title=null,double inset=0)
        {
            var shape=new Rectangle{Width=Math.Max(.3,w*s-inset*2),Height=Math.Max(.3,h*s-inset*2),Fill=Paint(color,alpha),ToolTip=title};
            if(inset>0){shape.Stroke=Paint(color,.8);shape.RadiusX=shape.RadiusY=Math.Min(3,s*.25);}
            Put(shape,x+inset/s,z+inset/s);
        }
        Box(f.Right+2,0,east-f.Right-2,south,"#193044",.54,"Drag equipment here to keep it in the plan without copying it to SE2.");
        Label((east+f.Right+2)*.5,-22/s,"STAGING","#C3D8E6",(east-f.Right)*s,10);
        foreach(var strip in f.Deck) Box(strip.Left,strip.Z,strip.Right-strip.Left,strip.Depth,"#12273A");
        int step=1;
        while(step*s<13) step*=2;
        foreach(var strip in f.Deck)
        {
            for(int i=step;i<strip.Right;i+=step)if(i>=strip.Left)Box(i,strip.Z,.7/s,strip.Depth,"#396078",.38);
            for(int i=((strip.Z+step-1)/step)*step;i<strip.Z+strip.Depth;i+=step)Box(strip.Left,i,strip.Right-strip.Left,.7/s,"#396078",.38);
        }
        if(f.Rise>0) foreach(int row in f.RoofSteps())
            foreach(var strip in f.RoofDeck.Where(a=>a.Z<=row&&row<a.Z+a.Depth))Box(strip.Left,row,strip.Right-strip.Left,1/s,"#A7BCDD",.18);
        if(Plan.WallLines==null)foreach(var r in f.Rooms)Box(r.X,r.Z,r.Span,r.Depth,Tint(r.Name),.045,r.Name);
        if(f.LockRoom is {} air)
        {
            Box(air.X,air.Z,air.L,air.W,"#A0B5CA",1,"Airlock walls");
            Box(air.X+1,air.Z+1,air.L-2,air.W-2,"#18394E");
            var door=f.LockParts[^1];
            Box(door.X,door.Z,door.L,door.W,"#FFD181",1,"Airlock exterior door");
            Label(air.X+air.L*.5,air.Z+air.W*.5,"AIR", "#ECF8FF",air.L*s,10);
        }
        foreach(var pad in f.Pads)Box(pad.X,pad.Z,5,5,"#97AEFC",.23,$"Support · {f.Plan.Platform*2.5m:0.#} m",1);
        if(f.Glass && ShowGlass.IsChecked==true && s>=1)
        {
            var panes=new GeometryGroup();
            foreach(var panel in f.Panes)
                panes.Children.Add(new RectangleGeometry(new Rect(ox+panel.X*s,oy+panel.Z*s,panel.L*s,panel.W*s)));
            panes.Freeze();
            Map.Children.Add(new System.Windows.Shapes.Path{Data=panes,Fill=Paint("#72D6EF",.065),
                Stroke=Paint("#90EAFE",.27),StrokeThickness=.8,IsHitTestVisible=false});
        }
        DrawAisles(s,ox,oy);
        int limit=0;
        foreach(var e in f.Equipment())
        {
            if(++limit>4096) {Warnings.Text=string.Join("\n",f.Issues.Append("Showing the first 4,096 equipment footprints."));break;}
            var color=e.Block.Reserved?"#F3BE75":Tint(e.Group);
            if(e.Block.Reserved)
            {
                var outline=new Rectangle{Width=e.L*s,Height=e.W*s,Stroke=Paint(color),StrokeThickness=1.4,
                    StrokeDashArray=[2,2],IsHitTestVisible=false};
                Put(outline,e.X,e.Z);
            }
            Box(e.X,e.Z,e.L,e.W,color,.31,$"{e.Block.Name}{(e.Block.Reserved?" · Space only · excluded from copy and costs":"")}  ·  {e.Block.Length} × {e.Block.Width} × {e.Block.Height} m",Math.Min(s/6,1.5));
        }
        foreach(var wall in f.Walls)
        {
            Box(wall.X,wall.Z,wall.Vertical?1:wall.Length,wall.Vertical?wall.Length:1,wall.Heavy?"#EDF4FF":"#809FB9",1,wall.Side+" wall");
            foreach(var d in wall.Openings)
            {
                int x=wall.X+(wall.Vertical?0:d.Start), z=wall.Z+(wall.Vertical?d.Start:0);
                string color=d.Window?"#7DE8FF":d.Gate?"#FFA197":"#FFD181";
                int w=wall.Vertical?1:d.Span,h=wall.Vertical?d.Span:1;
                Box(x,z,w,h,"#081520");
                Box(x+.14,z+.14,w-.28,h-.28,color,1,d.Block.Name+" · "+wall.Side);
                if(wall.Outer && !d.Window && (d.Gate || f.LockRoom==null))
                {
                    string text=d.Gate?"GATE":"IN";
                    Label(x+w*.5+(wall.Vertical?(x==0?-18:18)/s:0),z+h*.5+(wall.Vertical?0:(z==0?-13:13)/s),text,color,75,10);
                }
            }
        }
        if(Pipes.IsChecked==true && Pipes.IsEnabled)
        {
            double t=2.2/s;
            foreach(var r in f.Routes)Box(r.X+.5-t/2,r.Z+.5-t/2,r.EndX-r.X+t,r.EndZ-r.Z+t,"#7DF2B6");
            foreach(var p in f.Ports.Values)
                Put(new Ellipse{Width=8,Height=8,Stroke=Paint("#091725"),StrokeThickness=1.5,Fill=Paint("#7DF2B6"),
                    ToolTip=p.Wide?"Large port adapter":"Conveyor junction"},p.X+.5-4/s,p.Z+.5-4/s);
        }
        foreach(var r in f.Rooms)
        {
            int count=f.Occupants(r);
            if(r.Cells is {} cells)
            {
                var center=cells.MinBy(c=>Math.Abs(c.X-r.X-r.Span/2)+2*Math.Abs(c.Z-r.Z-1));
                if(r.Depth*s>=18)Label(center.X+.5,center.Z+.5,TitleFor(r.Name).ToUpperInvariant(),Tint(r.Name),r.Span*s-4,10.5);
                continue;
            }
            bool header=(Plan.Enclosed&&Math.Max(1,f.Gap)*s>17)||r.Name=="Bridge";
            if(r.Name=="Bridge" && count==0)
            {
                Label(r.X+r.Span*.5,r.Z+r.Depth*.5,"CONTROL ROOM",Tint(r.Name),r.Span*s-2,Math.Clamp((r.Span*s-2)/8.6,8,13));
                continue;
            }
            if(r.Depth*s>=18 && (header||count==0)) Label(r.X+r.Span*.5,count==0?r.Z+r.Depth*.5:r.Z+10/s,
                TitleFor(r.Name).ToUpperInvariant()+(count==0||r.Name=="Bridge"?"":"  ×"+count),Tint(r.Name),r.Span*s-4,10.5);
        }
        foreach(var d in f.Docks) Label(d.X+d.L*.5,d.Z-10/s,"DOCK","#9BDDFF",52,10);
        Label(f.X*.5,f.NorthEdge-28/s,$"N    /    {f.X/2m:0.#} m","#C2D6E5");
        Label(f.X*.5,f.Bottom+26/s,$"S    /    {f.Z/2m:0.#} m deep","#C2D6E5");
        Label(-16/s,-10/s,"W","#B0C5DA"); Label(f.X+16/s,-10/s,"E","#B0C5DA");
        DrawEquipment(s,ox,oy);
        DrawWarnings(s,ox,oy);
        DrawTools();
        DrawSurfaces();
    }
    private async void CopyClick(object sender,RoutedEventArgs e)
    {
        if(ProjectionClient.Configure(Copy,Layout,copying) is string reason){Hint.Text=reason;return;}
        copying=true;RecentButton.IsEnabled=Recall.IsEnabled=Undo.IsEnabled=SaveLayout.IsEnabled=Use.IsEnabled=false;Hint.Text=ProjectionClient.Configure(Copy,Layout,true);
        try{var target=Layout;var result=await ProjectionClient.Copy(target);Hint.Text=target==Layout?result:"Previous layout • "+result;}
        catch(Exception ex){Hint.Text="Could not prepare hologram. "+ex.Message;}
        finally{copying=false;RefreshRecent();Recall.IsEnabled=true;Undo.IsEnabled=history.Count>0;ProjectionClient.Configure(Copy,Layout,false);Use.IsEnabled=CanApply && (!Plan.LayoutSet || CurrentName!=Plan.Name);SaveLayout.IsEnabled=CanApply && saveProject!=null;}
    }
    private static void CheckNetwork(GridPlan plan)
    {
        var f=new GridFloorPlan(plan with {LayoutSet=true});
        if(f.CopyIssue() is string message)throw new InvalidOperationException(message);
        var pieces=f.Pieces().ToArray();
        if(f.Junctions.Count==0 || f.Ports.Count!=f.Equipment().Count(p=>!p.Block.Reserved && GridFloorPlan.Pipe(p.Group)) ||
           f.Junctions.Count!=pieces.Count(b=>b.Id==GridFloorPlan.Conveyor) ||
           f.Adapters!=pieces.Count(b=>b.Id==GridFloorPlan.Adapter) ||
           pieces.Length!=plan.Blocks.Where(b=>!b.Reserved).Sum(b=>b.Count)+f.Structure().Sum(b=>b.Count))
            throw new InvalidDataException("Conveyor count does not match the projected blocks.");
        var occupied=new HashSet<(int,int,int)>();
        foreach(var b in pieces)
            for(int x=b.X;x<b.X+b.L;x++)
            for(int y=b.Y;y<b.Y+b.H;y++)
            for(int z=b.Z;z<b.Z+b.W;z++)
                if(!occupied.Add((x,y,z)))throw new InvalidDataException($"Overlap at {x}, {y}, {z} in {b.Name}.");
        var cells=f.Junctions.ToHashSet();
        var pending=new Stack<(int X,int Y,int Z)>();
        pending.Push(cells.First());
        while(pending.TryPop(out var cell))
        {
            if(!cells.Remove(cell))continue;
            var (x,y,z)=cell;
            pending.Push((x+1,y,z));pending.Push((x-1,y,z));pending.Push((x,y+1,z));
            pending.Push((x,y-1,z));pending.Push((x,y,z+1));pending.Push((x,y,z-1));
        }
        if(cells.Count!=0 || f.Ports.Values.Any(p=>string.IsNullOrEmpty(p.Port) ||
            !f.Junctions.Contains((p.X,p.Y+(p.Wide?(f.Overhead?1:-1):0),p.Z))))
            throw new InvalidDataException("Incomplete connection to the conveyor network.");
    }

    internal static void Check(GridPlan plan,GridPlan equipped,Action<Window> render)
    {
        var w=new GridLayoutWindow(plan,save:_=>"Test project saved."){ShowActivated=false,Left=-3200,Top=20,WindowStartupLocation=WindowStartupLocation.Manual};
        try
        {
            w.Show();w.UpdateLayout();
            GridProjectWindow.CheckTabOrder(w.ResetLayout,w.RandomLayout,w.ItemsTool,w.PathTool,w.WallsTool,w.FloorTool,w.RoofTool,w.RoomsTool,w.AddEquipment,w.EditFootprint,w.Shape,w.Roof,w.EntranceLock,w.Routing,w.Pipes,w.armor[0]);
            if(!w.Layout.Rooms.Any(r=>r.Name=="Bridge"&&r.Runs.Length==0)) throw new InvalidOperationException("No control room");
            w.armor[3].SelectedIndex=1;w.armor[4].SelectedIndex=0;
            if(w.Plan.Armor is not {South:true,East:true,West:true,North:false})throw new InvalidOperationException("Independent exterior armor");
            if(w.Copy.IsEnabled || !w.Hint.Text.Contains("Apply Layout"))throw new InvalidOperationException("Preview copied before selection.");
            w.UseClick(w,new());
            if(!w.Copy.IsEnabled)throw new InvalidOperationException(w.Hint.Text);
            w.Routing.SelectedIndex=1;
            if(w.Copy.IsEnabled || w.Plan.LayoutSet || w.Layout.Overhead)throw new InvalidOperationException("Placement failed to invalidate copy.");
            w.Routing.SelectedIndex=0;
            var sample=equipped with {Shape=1,RoofStyle=1};
            w.Shape.SelectedIndex=2;w.Roof.SelectedIndex=2;
            w.armor[3].SelectedIndex=0;w.armor[4].SelectedIndex=1;
            w.Update(sample);w.UseClick(w,new());w.UpdateLayout();render(w);
            if(w.Layout.CopyIssue() is string error || w.Layout.Docks.Count!=1 || w.Layout.Rooms.Single(a=>a.Name=="Bridge").Runs.Length!=2)
                throw new InvalidOperationException("Projection catalog or control room fixture failed. "+w.Layout.CopyIssue());
            w.CheckEditor(sample,render);
            w.CheckSurfaceTools(render);
            foreach(bool overhead in new[]{true,false})
            {
                CheckNetwork(sample with {Overhead=overhead});
                CheckNetwork(equipped with {Overhead=overhead,Shape=2,RoofStyle=0,
                    Blocks=[..equipped.Blocks,new(GridFloorPlan.Conveyor,"Conveyor 0.5 m",3),new(GridFloorPlan.Adapter,"Conveyor adapter",1)]});
                CheckNetwork(new("Small ports",15,15,6,[
                    new("1639a863-106d-4007-82a4-c52d4df8505c","Cargo container 1.5 m",2,0,1.5m,1.5m,1.5m),
                    new("bd053051-8dac-460e-b207-069dedc2156b","Connector 0.5 m",1,0,.5m,.5m,.5m),
                    new("ecf1470e-7eb7-4ec3-933b-3df820fb31a0","Sliding Door",1,0,2.5m,.5m,2.5m)],Overhead:overhead));
                CheckNetwork(new("Open deck",20,20,10,[
                    new("9c93effb-6b06-4dae-a762-f51633fa8245","Cargo container 7.5 m",1,0,7.5m,7.5m,7.5m),
                    new("d5ed6f22-a376-4c48-adfb-ecb543b89775","Reactor 7.5 m",1,0,7.5m,7.5m,7.5m)],Enclosed:false,Overhead:overhead));
            }
            for(int seed=0;seed<256;seed+=5)
            {
                var f=new GridFloorPlan(plan with {LayoutSeed=seed,Overhead=seed%2==0,Blocks=[..plan.Blocks,new("gate","Hangar Door",1,0,3,.5m,3)]});
                if(f.AccessError!=null || f.Paths.Count==0)throw new InvalidDataException($"Route {seed} · {f.AccessError}");
                var pieces=f.Pieces().ToArray();
                if(pieces.LongCount(b=>b.Id==GridFloorPlan.Light)!=f.LightCount ||
                    pieces.LongCount(b=>b.Id==GridFloorPlan.Heavy)!=f.HeavyCount ||
                    pieces.Select(b=>(b.X,b.Y,b.Z)).Distinct().Count()!=pieces.Length)
                    throw new InvalidOperationException($"Projected shell mismatch at layout {seed}");
                var areas=f.Equipment().ToArray();
                if(f.ExteriorDoors!=1||f.InnerDoors!=5 ||f.Walls.Where(a=>a.Outer).Sum(a=>a.Openings.Count(b=>b.Gate))!=1||
                    f.Walls.Where(a=>!a.Outer).Any(a=>a.Openings.Any(b=>b.Gate))||f.Routes.Count==0||areas.Length!=14||
                    areas.Any(b=>b.X<1||b.Z<1||b.X+b.L>=f.X||b.Z+b.W>=f.Z)||
                    areas.Any(b=>areas.Any(a=>a!=b&&a.X<b.X+b.L&&b.X<a.X+a.L&&a.Z<b.Z+b.W&&b.Z<a.Z+a.W))||
                    f.Rooms.Single(a=>a.Name=="Cargo").Z!=f.Rooms.Single(a=>a.Name=="Refining").Z)
                    throw new InvalidOperationException("Floor layout separation or opening failed");
            }
        }
        finally{w.Close();}
    }
}
