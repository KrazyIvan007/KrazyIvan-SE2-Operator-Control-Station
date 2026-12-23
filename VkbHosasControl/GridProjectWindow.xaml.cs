using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private async void ProjectClick(object sender, RoutedEventArgs e)
    {
        const string key = "GridProjects";
        var button = (Button)sender;
        button.IsEnabled=false;
        try
        {
            var catalog=(await ProjectCatalog.Current).ForSession();
            var owner=profile;
            var file=selectedProfilePath;
            var plans=owner.Data[key]?.Deserialize<GridPlan[]>() ?? [];
            void Store(string field,JsonNode node)
            {
                if (!ReferenceEquals(profile,owner) || file!=selectedProfilePath) throw new InvalidOperationException("Profile changed. Reopen the planner.");
                Profile.SaveField(Profile.Active,file,field,node);
                owner.Data[field]=node;
            }
            var recent=new GridLayoutHistory(plans,owner.Data[GridLayoutHistory.Key],
                revisions=>Store(GridLayoutHistory.Key,JsonSerializer.SerializeToNode(revisions)!));
            var planner = new GridProjectWindow(catalog,plans,updated=>Store(key,JsonSerializer.SerializeToNode(updated)!),recent)
                { Owner=this };
            TrackWorkspaceDialog(planner);
            planner.ShowDialog();
        }
        catch(Exception ex) { SetStatus("Could not open project manager. "+ex.Message); }
        finally { button.IsEnabled=true; }
    }
}

internal partial class GridProjectWindow : Window
{
    private sealed record Entry(GridPlan Plan) { public string Title => (Plan.Template ? "Template · " : "")+Plan.Name; }
    private sealed record Edit(PlanBlock Block, TextBox Qty, TextBox L, TextBox W, TextBox H, TextBox Power, CheckBox Reserve, Button Remove);
    private readonly ProjectCatalog catalog;
    private readonly Action<GridPlan[]> save;
    private GridPlan[] saved;
    private readonly GridLayoutHistory recent;
    private readonly List<Edit> edits = new();
    private bool changing, dirty, layoutSet, copying;
    private bool? overhead;
    private BlockMove[]? moves;
    private PlanBlock[]? layoutBlocks;
    private WallLine[]? wallLines;
    private GridFloorPlan.Strip[]? floorSections,roofSections;
    private WalkLine[]? walkLines;
    private bool clearAisles=true;
    private int seed,shape=-1,roof=-1;
    private ArmorSpec armor=new();
    private void BridgeClick(object sender,RoutedEventArgs e)
    {
        bool added=false;
        foreach(var (id,count,l,w,h) in new[]{
            ("6a443a3d-b647-401d-91a9-5c0d4bf24c9a",1,2.5m,2.5m,2.5m),
            ("8e919422-87d7-4c3f-92f5-56d67273f6a9",2,2.5m,.5m,2.5m),
            ("d52316f5-0b71-4088-bd18-f86ae3d77914",1,1.5m,1.5m,1.5m)})
        {
            if(edits.Count>=300 || !catalog.Blocks.TryGetValue(id,out var block) || edits.Any(e=>e.Block.Id==id))continue;
            Row(new(id,block.Name,count,0,l,w,h));added=true;
        }
        if(Building.SelectedIndex==0 && !edits.Any(e=>GridFloorPlan.Category(e.Block.Name)=="Door"))
        {
            const string slidingDoor="ecf1470e-7eb7-4ec3-933b-3df820fb31a0";
            if(edits.Count>=300 || !catalog.Blocks.TryGetValue(slidingDoor,out var door))
            {
                if(added)Changed(false);
                Notice.Text=edits.Count>=300?"No room for an exterior door. Remove a block type first.":"Sliding door unavailable. Add a personnel door from the catalog.";
                return;
            }
            Row(new(slidingDoor,door.Name,1,0,2.5m,.5m,2.5m));
            added=true;
        }
        if(added)Changed(false);
        Notice.Text=added?"Added missing equipment. Check room access and cargo routes in Blueprint/Layout Editor.":"No additional matching blocks available.";
    }
    private void PreviewClick(object sender,RoutedEventArgs e)
    {
        if(Draft() is not { } plan)return;
        var editor=Editor(plan);
        if (Owner is MainWindow main) main.TrackWorkspaceDialog(editor);
        editor.ShowDialog();
    }
    private GridLayoutWindow Editor(GridPlan plan)=>new(plan,AcceptLayout,SaveFromEditor,recent,catalog){Owner=this};
    private string SaveFromEditor(Window editor)
    {
        Save(false,editor);
        return Notice.Text;
    }
    private void AcceptLayout(GridFloorPlan layout)
    {
        // A recalled layout may belong to a different project, including a
        // different building type, aisle width, platform, power or block sizes.
        LoadPlan(layout.Plan with {Length=layout.X/2m,Width=layout.Z/2m,Height=layout.Y/2m,
            LayoutSet=true,Overhead=layout.Overhead,Template=false});
        dirty=true;
        Notice.Text="Layout applied. Save the project to keep it in this profile.";
    }
    private async void CopyClick(object sender,RoutedEventArgs e)
    {
        if(copying)return;
        var layout=Draft() is {} plan?new GridFloorPlan(plan):null;
        if(ProjectionClient.Configure(Copy,layout,false)!=null || layout==null)
        {
            Notice.Text=Copy.ToolTip.ToString();
            return;
        }
        copying=true;
        Preview.IsEnabled=false;
        CopyStatus.Text=ProjectionClient.Configure(Copy,layout,true);
        try
        {
            var result=await ProjectionClient.Copy(layout);
            Notice.Text=layoutSet?result:"Previous layout · "+result;
        }
        catch(Exception ex){Notice.Text="Could not prepare hologram. "+ex.Message;}
        finally
        {
            copying=false;
            string message=Notice.Text;
            Refresh();
            Notice.Text=message;
        }
    }
    private static GridPlan Blank => new("",20,15,7.5m,[]);
    public GridProjectWindow(ProjectCatalog source,GridPlan[] plans,Action<GridPlan[]> persist,GridLayoutHistory? history=null)
    {
        InitializeComponent();
        catalog=source;
        if(source.Live)RecipeSource.Text="Active save block recipes. Ore uses installed base recipes and full batches. Check actual yield bonuses.";
        saved=plans;
        recent=history??new GridLayoutHistory(plans);
        save=persist;
        Building.ItemsSource=new[]{"Enclosed","Open"};
        PlanName.TextChanged+=(_,_)=>Changed(false);
        foreach (var box in new[]{Long,Wide,High,Gap}) box.TextChanged+=(_,_)=>Changed();
        Platform.TextChanged+=(_,_)=>FoundationChanged();
        Airlock.SelectionChanged+=(_,_)=>FoundationChanged();
        Building.SelectionChanged+=(_,_) =>
        {
            Airlock.IsEnabled=Building.SelectedIndex==0;
            if(!Airlock.IsEnabled)Airlock.SelectedIndex=0;
            Furnish.Content=Building.SelectedIndex==0?"Add Control Seat, LCDs, Dock and Exterior Door":"Add Control Seat, LCDs and Dock";
            Changed();
        };
        Optional.Click+=(_,_)=>Changed(false);
        Search.TextChanged+=(_,_)=>Filter();
        Catalog.MouseDoubleClick+=(_,_)=>AddClick(Add,new());
        Closing+=(_,e)=>e.Cancel=!Discard();
        Filter();
        LoadList();
        LoadPlan(Blank);
    }

    private bool Discard()=>!dirty || MessageBox.Show(this,"Discard unsaved project changes?","Grid Project Manager",
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    private void Filter()
    {
        var q=Search.Text.Trim();
        var choices=catalog.Blocks.Values.Where(b=>b.Name.Contains(q,StringComparison.OrdinalIgnoreCase) ||
            b.Group.Contains(q,StringComparison.OrdinalIgnoreCase)).OrderBy(b=>b.Name).ToArray();
        Catalog.ItemsSource=choices;
        Catalog.SelectedIndex=choices.Length>0?0:-1;
        Add.IsEnabled=choices.Length>0 || q.Length>0;
        Add.Content=choices.Length>0?"Add Block":"Add Custom Block";
    }
    private void LoadList()
    {
        Saved.ItemsSource=saved.OrderBy(p=>p.Template).ThenBy(p=>p.Name).Select(p=>new Entry(p)).ToArray();
        Saved.SelectedIndex=saved.Length>0?0:-1;
    }
    private void NewClick(object sender,RoutedEventArgs e) { if (Discard()) LoadPlan(Blank); }
    private void OpenClick(object sender,RoutedEventArgs e)
    {
        if (Saved.SelectedItem is Entry entry && Discard()) LoadPlan(entry.Plan);
    }
    private void LoadPlan(GridPlan plan)
    {
        changing=true;
        plan=catalog.ApplyRestrictions(plan);
        layoutOrigin=plan.LayoutSet || plan.Moves!=null?new GridFloorPlan(plan):null;
        implicitDoors=0;
        shape=plan.Shape; roof=plan.RoofStyle;seed=plan.LayoutSeed;armor=plan.Armor??new();
        layoutSet=plan.LayoutSet;overhead=plan.Overhead;
        // Approved designs saved before the editor used centered equipment rows.
        clearAisles=plan.ClearAisles??!plan.LayoutSet;
        moves=plan.Moves;layoutBlocks=plan.LayoutBlocks;wallLines=plan.WallLines;walkLines=plan.WalkLines;
        floorSections=plan.FloorSections;roofSections=plan.RoofSections;
        Platform.Text=plan.Platform.ToString();Airlock.SelectedIndex=plan.Airlock && plan.Enclosed?1:0;
        PlanName.Text=plan.Name;
        Long.Text=plan.Length.ToString(); Wide.Text=plan.Width.ToString(); High.Text=plan.Height.ToString();
        Gap.Text=plan.Aisle.ToString(); Building.SelectedIndex=plan.Enclosed?0:1;
        Optional.IsChecked=plan.IncludeOptional;
        Lines.Children.Clear(); edits.Clear();
        if(Lines.Parent is ScrollViewer scroll)scroll.ScrollToTop();
        foreach (var block in plan.Blocks) Row(block);
        changing=dirty=false;
        Refresh();
        Notice.Text=plan.Template?"Template loaded. Save project to keep a separate estimate.":
            "Dimensions are editable planning allowances. Check them against your chosen blocks.";
    }
    internal static PlanBlock NewBlock(string id,string name)
    {
        decimal side=Regex.Match(name,@"([\d.,]+) m$") is { Success:true } match && decimal.TryParse(match.Groups[1].Value,out var d) ? d :
            name switch { "Assembler"=>5, "Refinery"=>7.5m, _=>2.5m };
        if(GridFloorPlan.Category(name)=="Gate" && side==2.5m)side=5;
        return new(id,name,1,0,side,GridFloorPlan.Category(name) is "Door" or "Gate" or "Window"?.5m:side,side);
    }
    private void AddClick(object sender,RoutedEventArgs e)
    {
        var block=Catalog.SelectedItem as ProjectCatalog.Block;
        string name=block?.Name??Search.Text.Trim();
        if (name.Length==0) return;
        string id=block?.Id??"custom/"+name.ToUpperInvariant();
        if (edits.FirstOrDefault(b=>b.Block.Id==id) is { } same)
        {
            if (int.TryParse(same.Qty.Text,out var n) && n is >=1 and <99999) same.Qty.Text=(n+1).ToString();
            same.Qty.Focus(); same.Qty.SelectAll(); return;
        }
        if (edits.Count>=300) { Notice.Text="Use up to 300 different block types."; return; }
        Row(NewBlock(id,name));
        Changed(false);
        edits[^1].Qty.Focus(); edits[^1].Qty.SelectAll();
    }

    private void Row(PlanBlock b)
    {
        bool locked=catalog.Locked(b.Id);
        if(locked)b=b with {SpaceOnly=true};
        var panel=new StackPanel { Margin=new Thickness(0,7,6,8) };
        var top=new DockPanel { Margin=new Thickness(0,0,0,4) };
        var remove=new Button { Content="Remove", ToolTip="Remove this block type and all its copies from the plan.",Padding=new Thickness(7,2,7,2) };
        DockPanel.SetDock(remove,Dock.Right); top.Children.Add(remove);
        var reserve=new CheckBox{Content=locked?"Recovery only":"Space only",IsChecked=b.Reserved,IsEnabled=!locked,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,10,0),
            ToolTip="Reserve the footprint. Leave it empty on paste and skip materials, power and automatic connections."};
        ToolTipService.SetShowOnDisabled(reserve,true);
        if(!locked && (GridFloorPlan.RoutePart(b.Id) || GridFloorPlan.WallPart(b.Group) || b.Group=="Dock"))
            reserve.Visibility=Visibility.Collapsed;
        DockPanel.SetDock(reserve,Dock.Right);top.Children.Add(reserve);
        top.Children.Add(new TextBlock {Text=b.Name, FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(top);
        var cells=new System.Windows.Controls.Primitives.UniformGrid { Rows=1 };
        TextBox Field(string caption,decimal value)
        {
            var col=new StackPanel { Margin=new Thickness(0,0,4,0) };
            col.Children.Add(new TextBlock {Text=caption,Style=(Style)FindResource("Caption")});
            var box=new TextBox { Text=value.ToString("0.####"),MaxLength=12, ToolTip=b.Name+" · "+caption };
            col.Children.Add(box); cells.Children.Add(col); box.TextChanged+=(_,_)=>Changed(false);
            if(caption!="Watts")box.LostKeyboardFocus+=(_,_)=>RememberCounts();
            return box;
        }
        var edit=new Edit(b,Field("Quantity",b.Count),Field("L (m)",b.Length),Field("W (m)",b.Width),Field("H (m)",b.Height),Field("Watts",b.Watts),reserve,remove);
        edit.Power.IsEnabled=!b.Reserved;
        reserve.Click+=(_,_)=>
        {
            edit.Power.IsEnabled=reserve.IsChecked!=true;
            layoutSet=false;
            if(layoutBlocks!=null)layoutBlocks=layoutBlocks.Select(part=>part.Id==b.Id?
                part with {SpaceOnly=reserve.IsChecked==true}:part).ToArray();
            Changed(false);
        };
        panel.Children.Add(cells); Lines.Children.Add(panel); edits.Add(edit);
        remove.Click+=(_,_)=>{ edits.Remove(edit); Lines.Children.Remove(panel); Changed(false); RememberCounts(); };
    }
    private void Changed(bool geometry=true)
    {
        if(changing)return;
        if(geometry){layoutOrigin=null;implicitDoors=0;layoutSet=false;moves=null;layoutBlocks=null;wallLines=null;walkLines=null;floorSections=roofSections=null;clearAisles=true;}
        dirty=true;
        Refresh();
    }
    private void FoundationChanged()
    {
        if(changing)return;
        layoutSet=false;
        Changed(false);
    }
    // The last committed positions are the baseline while a quantity is being typed.
    // For example, replacing 12 with 15 must not discard eleven positions at "1".
    private GridFloorPlan? layoutOrigin;
    private int implicitDoors;
    private bool overLimit;
    private void RememberCounts()
    {
        if(changing || layoutOrigin==null || Draft() is not {} plan || plan.Moves==null)return;
        var layout=new GridFloorPlan(plan);
        if(layout.PlacementError!=null)return;
        implicitDoors+=layoutOrigin.AutoDoors;
        layoutOrigin=layout;
        moves=plan.Moves;
        layoutBlocks=plan.LayoutBlocks;
    }

    private GridPlan? Reconcile(GridFloorPlan source,GridPlan next)
    {
        var blocks=next.Blocks.ToList();
        void IncludeDoors(int count)
        {
            if(count==0)return;
            var door=GridFloorPlan.EntryDoor;
            int row=blocks.FindIndex(b=>b.Id==door.Id);
            if(row<0)blocks.Add(door with {Count=count});
            else blocks[row]=blocks[row] with {Count=blocks[row].Count+count};
        }
        IncludeDoors(implicitDoors);
        if(blocks.Count==source.Plan.Blocks.Length && blocks.Zip(source.Plan.Blocks).All(pair=>
            pair.First.Id==pair.Second.Id && pair.First.Count==pair.Second.Count &&
            pair.First.Length==pair.Second.Length && pair.First.Width==pair.Second.Width))
            return implicitDoors==0?next:next with {Blocks=blocks.ToArray()};

        // Automatic openings become explicit once the plan has fixed coordinates.
        IncludeDoors(source.AutoDoors);
        if(blocks.Count>300 || blocks.Where(b=>!GridFloorPlan.RoutePart(b.Id)).Sum(b=>b.Count)>4096)
        {overLimit=true;return null;}
        var existing=source.Editable().Concat(source.Docks).ToArray();
        var order=existing.Select((item,index)=>(item.Key,index)).ToDictionary(t=>t.Key,t=>t.index);
        var original=existing.OrderBy(source.IsStaged)
            .ThenBy(e=>e.Index).ToLookup(e=>e.Block.Id);
        var kept=new List<GridFloorPlan.Footprint>();
        var waiting=new List<GridFloorPlan.Footprint>();
        var added=new List<PlanBlock>();
        foreach(var b in blocks.Where(b=>!GridFloorPlan.RoutePart(b.Id)))
        {
            int retained=0;
            foreach(var old in original[b.Id].Take(b.Count))
            {
                retained++;
                if(b.Group=="Dock" && !source.IsStaged(old))continue;
                int l=GridFloorPlan.Tiles(b.Length),w=GridFloorPlan.WallPart(b.Group)?1:GridFloorPlan.Tiles(b.Width);
                if((old.Turn&1)!=0)(l,w)=(w,l);
                var item=old with {Block=b,L=l,W=w,Group=b.Group};
                if(source.IsStaged(old))waiting.Add(item);
                else if((GridFloorPlan.WallPart(b.Group)?source.Walls.Any(wall=>source.WallFits(wall,item)):source.OnDeck(item))
                    && !kept.Any(other=>other.Overlaps(item.X,item.Z,l,w)))kept.Add(item);
                else added.Add(b);
            }
            for(int i=retained;i<b.Count;i++)added.Add(b);
        }
        int start=source.Right+3;
        int x=start,z=0,column=0;
        int depth=Math.Max(source.Z,(int)Math.Ceiling(Math.Sqrt(added.Sum(b=>
            (double)(GridFloorPlan.Tiles(b.Length)+1)*(GridFloorPlan.Tiles(b.Width)+1)))));
        foreach(var b in added)
        {
            int l=GridFloorPlan.Tiles(b.Length),w=GridFloorPlan.WallPart(b.Group)?1:GridFloorPlan.Tiles(b.Width);
            while(true)
            {
                if(z>0 && z+w>depth){x+=column+1;column=z=0;}
                var conflict=waiting.FirstOrDefault(e=>e.Overlaps(x,z,l,w));
                if(conflict==null)break;
                column=Math.Max(column,conflict.X+conflict.L-x);
                z=conflict.Z+conflict.W+1;
            }
            waiting.Add(new(b,x,z,l,w,b.Group));
            z+=w+1;
            column=Math.Max(column,l);
        }
        var edits=new List<BlockMove>();
        var indices=source.Docks.GroupBy(e=>e.Block.Id).ToDictionary(g=>g.Key,g=>g.Count());
        void SaveMove(GridFloorPlan.Footprint item,bool staged)
        {
            int i=indices.GetValueOrDefault(item.Block.Id);
            edits.Add(new(item.Block.Id,i,item.X,item.Z,item.Turn,staged));
            indices[item.Block.Id]=i+1;
        }
        foreach(var item in kept.OrderBy(e=>order[e.Key]))SaveMove(item,false);
        foreach(var item in waiting)SaveMove(item,true);
        return next with {Blocks=blocks.ToArray(),Moves=edits.ToArray(),
            LayoutBlocks=next.LayoutBlocks??source.Plan.LayoutBlocks??source.Plan.Blocks};
    }
    private GridPlan? Draft()
    {
        overLimit=false;
        static bool Valid(TextBox field,out decimal x, decimal min=.01m,decimal max=1000000m) =>
            decimal.TryParse(field.Text,System.Globalization.NumberStyles.AllowDecimalPoint|System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.CurrentCulture,out x) && x>=min && x<=max && decimal.Round(x,4)==x;
        List<PlanBlock> blocks=new();
        foreach (var row in edits)
        {
            if (!int.TryParse(row.Qty.Text,out int n) || n is <1 or >99999 ||
                !Valid(row.L,out var l,.01m,1000) || !Valid(row.W,out var w,.01m,1000) || !Valid(row.H,out var h,.01m,1000) ||
                !Valid(row.Power,out var watts,-1000000000m,1000000000m)) return null;
            blocks.Add(row.Block with {Count=n,Length=l,Width=w,Height=h,Watts=watts,SpaceOnly=row.Reserve.IsChecked==true || catalog.Locked(row.Block.Id)});
        }
        if(!int.TryParse(Platform.Text,out var platform) || platform is <0 or >100)return null;
        if(!(Valid(Long,out var length) && Valid(Wide,out var width) && Valid(High,out var height) && Valid(Gap,out var gap,0,100)))return null;
            var plan=new GridPlan(PlanName.Text.Trim(),length,width,height,blocks.ToArray(),false,Optional.IsChecked==true,Building.SelectedIndex==0,gap,seed,armor,shape,roof,layoutSet,overhead,moves,clearAisles,platform,Airlock.SelectedIndex==1,layoutBlocks,wallLines,walkLines,floorSections,roofSections);
        return layoutOrigin==null?plan:Reconcile(layoutOrigin,plan);
    }
    private void SizeClick(object sender,RoutedEventArgs e)
    {
        if (Draft() is not { } plan) { Notice.Text="Enter valid dimensions."; return; }
        var size=ProjectCatalog.Size(plan);
        Long.Text=size.Length.ToString("0.##"); Wide.Text=size.Width.ToString("0.##"); High.Text=size.Height.ToString("0.##");
    }
    private void Refresh()
    {
        Lift.Text=int.TryParse(Platform.Text,out var count) && count is >=0 and <=100?$"× 2.5 m = {count*2.5m:0.#} m":"0–100 blocks";
        Totals.Children.Clear(); Preview.IsEnabled=false;
        AutoPanel.Visibility=Visibility.Collapsed;
        CopyStatus.Text=ProjectionClient.Configure(Copy,null,copying);
        Envelope.Text=Summary.Text=Suggested.Text="";
        if (Draft() is not { } plan) { Notice.Text=overLimit?"An edited layout supports 4,096 items and 300 types. Reduce the quantities to keep your layout.":"Check dimensions, whole quantities (1–99,999), watts, aisle width and platform height (0–100 blocks)."; return; }
        var layout=new GridFloorPlan(plan);
        decimal area=layoutSet?layout.Area/4m:plan.Length*plan.Width;
        Envelope.Text=$"{area:0.##} m² / {area*plan.Height:0.##} m³";
        Preview.IsEnabled=!copying;
        CopyStatus.Text=ProjectionClient.Configure(Copy,layout,copying)??"Layout set";
        if(layout.Staged.Count>0)CopyStatus.Text+=$" · {layout.Staged.Count} staged, excluded from copy";
        CopyStatus.Foreground=Copy.IsEnabled && layout.Staged.Count==0?(Brush)FindResource("Accent"):Brushes.Gold;
        var parts=layoutSet?layout.AutoParts().ToArray():[];
        if(parts.Length>0)
        {
            AutoPanel.Visibility=Visibility.Visible;
            AutoParts.Text=(layout.Overhead?"Overhead":"Beneath floor")+" · Automatic\n"+
                string.Join("   ·   ",parts.Select(p=>$"{p.Count:N0} × {p.Name}"));
        }
        var t=catalog.Estimate(plan,layout);
        Summary.Text=$"{plan.Blocks.Sum(x=>x.Count)+parts.Sum(p=>p.Count)-layout.ReservedCount:N0} planned"+
            (layout.ReservedCount==0?"":$"  ·  {layout.ReservedCount} space only")+"   ·   "+(plan.Blocks.All(x=>x.Reserved || x.Watts==0)?"No power budget entered":$"{t.Power:N1} W net demand");
        var size=ProjectCatalog.Size(plan);
        Suggested.Text=edits.Count==0?"Control room reserved. Add blocks or preview the empty plan.":$"Suggested L × W × H    {size.Length:0.##} × {size.Width:0.##} × {size.Height:0.##} m";
        bool fits=edits.Count==0 || layout.Fits;
        Suggested.Foreground=fits?(Brush)FindResource("Text"):Brushes.Gold;
        Notice.Text=!fits?"Open Blueprint/Layout Editor to review the required footprint and 0.5 m rounding.":
            dirty?"Unsaved changes. Use Save As for a separate project.":"";
        void List(string label,Dictionary<string,decimal> table,string suffix)
        {
            Totals.Children.Add(new TextBlock {Text=label, Foreground=(Brush)FindResource("Accent"),Margin=new Thickness(0,12,0,5),FontWeight=FontWeights.SemiBold});
            foreach (var (name,n) in table.OrderBy(x=>x.Key))
            {
                var line=new DockPanel {Margin=new Thickness(0,3,5,3)};
                var qty=new TextBlock { Text=n.ToString("#,0.###")+suffix, Margin=new Thickness(6,0,0,0) };
                DockPanel.SetDock(qty,Dock.Right); line.Children.Add(qty);
                string material=name;
                if(name.EndsWith(" kg") || name.EndsWith(" units"))
                {
                    int cut=name.LastIndexOf(' ');
                    material=name[..cut];
                    qty.Text+=name[cut..];
                }
                line.Children.Add(new TextBlock {Text=material,TextWrapping=TextWrapping.Wrap});
                Totals.Children.Add(line);
            }
        }
        if (t.Unknown.Count>0) Totals.Children.Add(new TextBlock {Text="Partial totals. No full recipe for "+string.Join(", ",t.Unknown),Foreground=Brushes.Gold,TextWrapping=TextWrapping.Wrap});
        List("Structure and routes",layout.Structure().ToDictionary(b=>b.Name,b=>(decimal)b.Count),"");
        List("Components",t.Components,""); List("Raw ore",t.Ore,"");
    }

    private void SaveClick(object sender,RoutedEventArgs e)=>Save(false);
    private void TemplateClick(object sender,RoutedEventArgs e)=>Save(true);
    private bool NameTaken(string name)=>saved.Any(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase));
    private string CopyName()
    {
        var name=PlanName.Text.Trim();
        for(int n=1;;n++)
        {
            var suffix=n==1?"":" "+n;
            if(name.Length!=0)suffix=" - Copy"+suffix;
            var stem=name.Length==0?"New Project":name[..Math.Min(name.Length,PlanName.MaxLength-suffix.Length)].TrimEnd();
            if(!NameTaken(stem+suffix))return stem+suffix;
        }
    }

    private void SaveAsClick(object sender,RoutedEventArgs e)
    {
        if(Draft()==null){Notice.Text="Check project values before saving a copy.";return;}
        SaveAsDialog().Dialog.ShowDialog();
    }
    private (Window Dialog,TextBox Name,Button Save) SaveAsDialog()
    {
        var panel=new StackPanel{Margin=new Thickness(20)};
        var dialog=new Window{Title="Save Project As",Owner=this,Content=panel,Width=440,
            SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Background=Background,Foreground=Foreground};
        var name=new TextBox{Text=CopyName(),MaxLength=PlanName.MaxLength,Padding=new Thickness(8,6,8,6)};
        var hint=new TextBlock{Margin=new Thickness(0,9,0,15),TextWrapping=TextWrapping.Wrap};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var create=new Button{Content="Save Copy",IsDefault=true,Background=new SolidColorBrush(Color.FromRgb(25,83,106)),Margin=new Thickness(0,0,8,0)};
        buttons.Children.Add(create);
        buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});
        panel.Children.Add(new Label{Target=name,Content="New project name",Padding=new Thickness(0,0,0,6),Foreground=Foreground});
        panel.Children.Add(name);panel.Children.Add(hint);panel.Children.Add(buttons);
        void Validate()
        {
            var text=name.Text.Trim();
            create.IsEnabled=text.Length!=0 && !NameTaken(text);
            hint.Foreground=create.IsEnabled?(Brush)FindResource("Muted"):Brushes.Gold;
            hint.Text=create.IsEnabled?"Continue editing the new project. The original stays unchanged.":
                text.Length==0?"Enter a project name.":"That name is already in use. Choose another name.";
        }
        name.TextChanged+=(_,_)=>Validate();
        create.Click+=(_,_)=>
        {
            if(Save(false,dialog,name.Text))dialog.Close();
            else {hint.Text=Notice.Text;hint.Foreground=Brushes.Gold;}
        };
        Validate();
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};
        return (dialog,name,create);
    }

    private bool Save(bool template,Window? owner=null,string? asName=null)
    {
        if(Draft() is not {} plan){Notice.Text="Check project values before saving.";return false;}
        if(asName!=null)
        {
            var name=asName.Trim();
            if(name.Length==0 || name.Length>PlanName.MaxLength || NameTaken(name))
            {Notice.Text="Choose a new project name that is not already in use.";return false;}
            plan=plan with {Name=name};
        }
        if(plan.Name.Length==0){Notice.Text="Enter a project name before saving.";return false;}
        var next=saved.Where(p=>p.Template!=template || !p.Name.Equals(plan.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (next.Length!=saved.Length && MessageBox.Show(owner??this,"Replace the saved "+(template?"template":"project")+" “"+plan.Name+"”?",
            "Grid Project Manager",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
        {
            Notice.Text="Save canceled. The saved project is unchanged.";
            return false;
        }
        try
        {
            GridPlan[] updated=[..next,plan with {Template=template}];
            save(updated); saved=updated; LoadList();
            Saved.SelectedItem=Saved.Items.Cast<Entry>().First(i=>i.Plan==saved[^1]);
            if(asName!=null)
            {
                changing=true;
                PlanName.Text=plan.Name;
                changing=false;
            }
            RememberCounts();
            dirty=false;
            Notice.Text=(asName!=null?$"Saved a new project “{plan.Name}”. You are editing the copy.":
                (template?"Template":"Project")+" saved to this profile.")+recent.Record(saved[^1],true);
            return true;
        }
        catch(Exception ex) { Notice.Text="Unable to save. "+ex.Message;return false; }
    }

    internal static void CheckTabOrder(params Control[] row)
    {
        for(int i=1;i<row.Length;i++)
        {
            CheckMove(row[i-1],row[i],System.Windows.Input.FocusNavigationDirection.Next);
            CheckMove(row[i],row[i-1],System.Windows.Input.FocusNavigationDirection.Previous);
        }

        static void CheckMove(Control from,Control expected,System.Windows.Input.FocusNavigationDirection direction)
        {
            from.MoveFocus(new System.Windows.Input.TraversalRequest(direction));
            if(!expected.IsKeyboardFocusWithin)
                throw new InvalidDataException($"Tab order {direction} from {from.Name} expected {expected.Name}, reached {(System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.Name}.");
        }
    }

    internal static void Check(Action<Window> render,Action<Window> renderLayout)
    {
        var source=ProjectCatalog.Current.GetAwaiter().GetResult();
        GridPlan[] written=[];
        JsonNode? stored=null;
        var revisions=new GridLayoutHistory([],null,v=>stored=JsonSerializer.SerializeToNode(v));
        var w=new GridProjectWindow(source,[],p=>written=JsonSerializer.Deserialize<GridPlan[]>(JsonSerializer.Serialize(p))!,revisions)
            { ShowActivated=false,Left=-3300,Top=20,WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            w.Show();w.UpdateLayout();
            CheckTabOrder(w.Saved,w.OpenProject,w.NewProject,w.PlanName,w.Long,w.Wide,w.High,w.Building,w.Gap,w.Estimate,w.Preview,w.Search);
            CheckTabOrder(w.Furnish,w.SaveTemplate,w.SaveAs,w.SaveProject);
            if(!w.Preview.IsEnabled || new GridFloorPlan(w.Draft()!).Rooms.Single().Name!="Bridge")throw new InvalidOperationException("Empty plan must reserve the control room.");
            w.Building.SelectedIndex=1;
            w.BridgeClick(w,new());
            if(new GridFloorPlan(w.Draft()!).DoorCount!=0 || w.Furnish.Content.ToString()!.Contains("Exterior Door"))
                throw new InvalidDataException("Open plans must skip the exterior door.");
            w.Building.SelectedIndex=0;
            w.BridgeClick(w,new());
            w.BridgeClick(w,new());
            var furnished=new GridFloorPlan(w.Draft()!);
            if(furnished.DoorCount!=1 || furnished.ExteriorDoors!=1 || new GridFloorPlan(furnished.Plan with {LayoutSet=true}).CopyIssue()!=null ||
                !w.Furnish.Content.ToString()!.Contains("Exterior Door"))
                throw new InvalidDataException("Enclosed plans need one exterior sliding door. "+furnished.CopyIssue());
            w.LoadPlan(Blank);
            w.PlanName.Text="Kemik research outpost";
            foreach (var (name,n) in new[]{("Battery 2.5 m",4),("Assembler",2),("Refinery",1),("Cargo Container 2.5 m",6),("Sliding Door",6),("Reactor 2.5 m",1)})
            {
                w.Catalog.SelectedItem=source.Blocks.Values.First(x=>x.Name.Replace(',','.')==name);
                w.AddClick(w.Add,new()); w.edits[^1].Qty.Text=n.ToString();
            }
            w.UpdateLayout();
            var row=w.edits[0];
            CheckTabOrder(row.Qty,row.L,row.W,row.H,row.Power);
            w.armor=new(Roof:true,North:true); w.SizeClick(w,new()); w.Save(true); w.Save(false);
            if(written.Length!=2 || written[0].Blocks.Sum(b=>b.Count)!=20) throw new InvalidDataException("Project round trip failed");
            var plan=written[1]; var estimate=source.Estimate(plan);
            var open=ProjectCatalog.Size(plan with {Enclosed=false});
            if (open.Length>=plan.Length || open.Height>=plan.Height || estimate.Components.Count<3 || estimate.Ore.Count<2 || estimate.Unknown.Any(n=>!n.Contains("armor",StringComparison.OrdinalIgnoreCase) && !n.StartsWith("Conveyor")) || new GridFloorPlan(plan).HeavyCount==0)
                throw new InvalidDataException($"Size or cost calculation failed {open} {plan.Length} {plan.Height} {string.Join(",",estimate.Unknown)}");
            w.BridgeClick(w,new());w.SizeClick(w,new());
            if(new GridFloorPlan(w.Draft()!).DoorCount!=6)throw new InvalidDataException("Changed existing door count.");
            GridLayoutWindow.Check(plan,w.Draft()!,renderLayout);
            w.LoadPlan(written[0]);
            if(w.Copy.IsEnabled || !w.CopyStatus.Text.Contains("Apply Layout"))throw new InvalidDataException("Unset layout allowed copy.");
            w.AcceptLayout(new GridFloorPlan(w.Draft()! with { LayoutSet=true }));
            w.Search.Text="battery"; w.Catalog.SelectedIndex=2; w.UpdateLayout();
            if(!w.Copy.IsEnabled || !w.AutoPanel.IsVisible)throw new InvalidDataException("No copy or generated parts after Apply Layout. "+w.CopyStatus.Text);
            CheckTabOrder(w.Furnish,w.Copy,w.SaveTemplate,w.SaveAs,w.SaveProject);
            w.Width=w.MinWidth;w.UpdateLayout();
            if(w.Preview.TranslatePoint(new System.Windows.Point(w.Preview.ActualWidth,0),w).X>w.ActualWidth)
                throw new InvalidDataException("The editor button is clipped at minimum width.");
            w.Width=1160;
            w.Platform.Text="2";w.Airlock.SelectedIndex=1;
            w.AcceptLayout(new GridFloorPlan(w.Draft()! with { LayoutSet=true }));
            if(!w.Copy.IsEnabled)throw new InvalidDataException("Raised layout failed. "+w.CopyStatus.Text);
            render(w);
            w.PlanName.Text="Kemik science station";
            w.Save(false);
            w.LoadPlan(written[^1]);
            if(!w.Copy.IsEnabled || !w.AutoPanel.IsVisible || w.Draft() is not {Platform:2,Airlock:true})throw new InvalidDataException("Saved layout lost placement or connections.");
        var applied=new GridFloorPlan(w.Draft()!);
        w.edits[0].Qty.Text="7";
        var enlarged=new GridFloorPlan(w.Draft()!);
        if(!w.Copy.IsEnabled || enlarged.Staged.Count!=3 || enlarged.Staged.Any(e=>e.X<applied.Right) ||
            !applied.Pieces().SequenceEqual(enlarged.Pieces()) || !enlarged.Pieces().SequenceEqual(new GridFloorPlan(enlarged.BuildPlan).Pieces()))
            throw new InvalidDataException($"Quantity change altered an applied layout. {enlarged.CopyIssue()} {w.CopyStatus.Text}");
        var stagedView=w.Editor(enlarged.Plan);
        stagedView.ShowActivated=false;
        stagedView.WindowStartupLocation=WindowStartupLocation.Manual;
        stagedView.Left=-3200;
        try
        {
            stagedView.Show();stagedView.UpdateLayout();
            if(!stagedView.Copy.IsEnabled || !stagedView.StageNotice.Text.Contains("3 staged"))
                throw new InvalidDataException("Staging must preserve copy and identify excluded equipment.");
            renderLayout(stagedView);
        }
        finally {stagedView.Close();}
        w.RememberCounts();
        w.edits[0].Qty.Text="5";
        var reduced=new GridFloorPlan(w.Draft()!);
        if(reduced.Staged.Count!=1 || !applied.Pieces().SequenceEqual(reduced.Pieces()))
            throw new InvalidDataException("Remove unplaced equipment first.");
        w.edits[0].Qty.Text="2";w.RememberCounts();
        w.edits[0].Qty.Text="4";
        if(new GridFloorPlan(w.Draft()!).Staged.Count!=2)throw new InvalidDataException("Restored a deleted placement.");
        w.LoadPlan(written[^1]);
        w.BridgeClick(w,new());
        var extra=new GridFloorPlan(w.Draft()!);
        if(extra.Staged.Count!=4 || extra.Staged.Count(e=>e.Group=="Dock")!=1 ||
            !applied.Pieces().SequenceEqual(extra.Pieces()))throw new InvalidDataException("New block types changed the layout.");
        w.LoadPlan(extra.Plan);
        w.edits.Single(e=>e.Block.Group=="Dock").Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var afterRemoval=new GridFloorPlan(w.Draft()!);
        if(afterRemoval.Staged.Count!=3 || !applied.Pieces().SequenceEqual(afterRemoval.Pieces()))
            throw new InvalidDataException("Removing a type changed unrelated equipment.");
        w.LoadPlan(written[^1]);
            var battery=w.edits[0];
            battery.Power.Text="125";
            battery.Reserve.IsChecked=true;
            battery.Reserve.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var space=w.Draft()!;
            var spaceLayout=new GridFloorPlan(space with {LayoutSet=true});
            var spaceCosts=source.Estimate(space,spaceLayout);
            var reference=source.Estimate(space with {Blocks=space.Blocks.Skip(1).ToArray()},spaceLayout);
            if(spaceLayout.ReservedCount!=4 || battery.Power.IsEnabled || spaceCosts.Power!=0 ||
               !spaceCosts.Components.OrderBy(p=>p.Key).SequenceEqual(reference.Components.OrderBy(p=>p.Key)) ||
               !spaceCosts.Ore.OrderBy(p=>p.Key).SequenceEqual(reference.Ore.OrderBy(p=>p.Key)) ||
               !spaceCosts.Unknown.SetEquals(reference.Unknown) || spaceLayout.CopyIssue()!=null ||
               spaceLayout.Pieces().Any(p=>p.Id==battery.Block.Id))
                throw new InvalidDataException("Reserved battery included in costs, power or projection.");
            var mock=new ProjectCatalog();
            var def=source.Blocks[battery.Block.Id];
            mock.Blocks[def.Id]=def with {RecoveryOnly=true};
            var locked=mock.ApplyRestrictions(space with {Blocks=[battery.Block]});
            if(!locked.Blocks.Single().Reserved || new GridFloorPlan(locked).Pieces().Any(p=>p.Id==def.Id) ||
                !ProjectCatalog.RecoveryOnly(JsonSerializer.SerializeToElement(new {RecoveryOnly=true})) ||
                ProjectCatalog.RecoveryOnly(JsonSerializer.SerializeToElement(new {BuildTimePerItem=1000})))
                throw new InvalidDataException("Recovery restriction must survive a profile reload.");
            w.edits[0].Qty.Text="7";
            if(w.Copy.IsEnabled || w.AutoPanel.IsVisible)throw new InvalidDataException("Stale layout after equipment change.");
            w.LoadPlan(written[0] with {Name="",LayoutSet=false});
            var editor=w.Editor(w.Draft()!);
            editor.ShowActivated=false;
            editor.WindowStartupLocation=WindowStartupLocation.Manual;
            editor.Left=-3200;
            editor.Top=20;
            int count=written.Length;
            try
            {
                editor.Show();editor.UpdateLayout();
                editor.SaveLayout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(written.Length!=count || !editor.Hint.Text.Contains("name"))throw new InvalidDataException("Blank layout name.");
                editor.ProjectName.Text="Changed floor plan";
                editor.CheckDrawing();
                editor.Use.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(written.Length!=count || !w.dirty || !editor.SaveLayout.IsEnabled || !w.Copy.IsEnabled)
                    throw new InvalidDataException("Apply must leave the layout unsaved. "+editor.Hint.Text);
                int slots=revisions.Entries.Length;
                if(stored==null || slots==0 || revisions.Entries[0].Saved || revisions.Entries[0].Plan.Name!="Changed floor plan")
                    throw new InvalidDataException("Applied layout missing from profile history.");
                editor.SaveLayout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(revisions.Entries.Length!=slots || !revisions.Entries[0].Saved)
                    throw new InvalidDataException("Saving an applied snapshot should promote it in place.");
                if(written.Length!=count+1 || w.dirty || !editor.IsVisible || written[^1] is not
                    {Name:"Changed floor plan",LayoutSet:true,Template:false,WalkLines:not null,WallLines:not null,FloorSections:not null,RoofSections:not null})
                    throw new InvalidDataException("Save layout failed. "+editor.Hint.Text);
                w.LoadPlan(written[^1]);
                var loaded=new GridFloorPlan(w.Draft()!);
                if(!loaded.Paths.SequenceEqual(editor.Layout.Paths) || !loaded.Pieces().SequenceEqual(editor.Layout.Pieces()) ||
                    loaded.HeavyCount!=editor.Layout.HeavyCount || loaded.LightCount!=editor.Layout.LightCount)
                    throw new InvalidDataException("Saved floor plan changed during reload.");
            var first=w.edits.First(e=>!GridFloorPlan.RoutePart(e.Block.Id) && e.Block.Group!="Dock");
            first.Qty.Text=(first.Block.Count+2).ToString();
            var revised=new GridFloorPlan(JsonSerializer.Deserialize<GridPlan>(JsonSerializer.Serialize(w.Draft()!))!);
            if(revised.Staged.Count!=2 || !revised.Paths.SequenceEqual(loaded.Paths) ||
                !new GridFloorPlan(revised.BuildPlan).Pieces().SequenceEqual(loaded.Pieces()))
                throw new InvalidDataException("Staging changed custom walls, floors or paths. "+revised.PlacementError);
            w.LoadPlan(written[^1]);
            }
            finally {editor.Close();}

            var original=written[^1];
            var view=w.SaveAsDialog();
            try
            {
                view.Dialog.WindowStartupLocation=WindowStartupLocation.Manual;
                view.Dialog.Left=-3000;
                view.Dialog.ShowActivated=false;
                view.Dialog.Show();view.Dialog.UpdateLayout();
                string copyName=view.Name.Text;
                if(!view.Save.IsEnabled || copyName==original.Name)throw new InvalidDataException("Invalid Save As suggestion.");
                renderLayout(view.Dialog);
                view.Name.Text="   ";
                if(view.Save.IsEnabled)throw new InvalidDataException("Save As accepted a blank name.");
                view.Name.Text="  "+original.Name.ToUpperInvariant()+"  ";
                if(view.Save.IsEnabled || w.Save(false,view.Dialog,view.Name.Text))throw new InvalidDataException("Save As would replace the original.");
                view.Name.Text=copyName;
                view.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(written.Length!=count+2 || written[^1].Name!=copyName || written[^1].Template ||
                    w.PlanName.Text!=copyName || w.dirty || !w.Copy.IsEnabled ||
                    JsonSerializer.Serialize(written[^2])!=JsonSerializer.Serialize(original) ||
                    JsonSerializer.Serialize(written[^1] with {Name=original.Name})!=JsonSerializer.Serialize(original))
                    throw new InvalidDataException("Save As lost or replaced the original project.");
            }
            finally {if(view.Dialog.IsVisible)view.Dialog.Close();}
            var reopened=new GridLayoutHistory(written,stored);
            GridLayoutWindow.CheckHistory(source,reopened,original,renderLayout);
        }
        finally { w.dirty=false; w.Close(); }
    }
}
