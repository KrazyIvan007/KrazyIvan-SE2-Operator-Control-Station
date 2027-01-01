using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SE2VkbHosas;
using Ocs.Toolbars;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    internal static void CheckFlightPanel(string path)
    {
        if (!IsSelfCheck) throw new InvalidOperationException();
        GameActions.Scan();
        using var coordinator=new MfdCoordinator();
        coordinator.timer.Stop();
        var dir=Directory.CreateTempSubdirectory("OCS-FlightPanel-");
        var library=new FlightPanelLibrary(dir.FullName);
        var profile=Profile.Blank();
        bool Save(FlightPanelLayout plan)
        {
            profile.Data["FlightPanels"]=JsonSerializer.SerializeToNode(FlightPanelPreferences.From(plan));
            return true;
        }
        var panel=new FlightPanelWindow(coordinator,library.Open(profile),Save,dir.FullName);
        coordinator.AttachFlightPanel(panel);
        JsonElement Rates()=>JsonSerializer.Deserialize<JsonElement>(coordinator.MotionOptionsJson(1,out _,out _));
        try
        {
            FpsRadarWindow.CheckPanelReader(dir.FullName);
            panel.Receive(null,"Offline");
            FlightPanelWindow.ShowTest(panel);
            panel.CheckLayouts(path,Rates);
            panel.CheckButtons(path);
            var file=Path.Combine(dir.FullName,"test.json");
            profile.Save(file);
            var reopened=library.Open(Profile.Open(file));
            var blank=library.Open(Profile.Blank());
            var data=profile.Data["FlightPanels"]!.ToJsonString();
            if (!reopened.AlwaysOnTop || blank.AlwaysOnTop || reopened.Selected!="Radar" || reopened.TabSide!="Left" || blank.TabSide!="Top" || reopened.FootTarget?.Name!="Survey" || !reopened.AutoOnFoot ||
                reopened.Tabs.First().Name!="Survey" || reopened.Tabs.Any(t=>t.Name=="Mining") ||
                blank.Tabs.Count!=8 || blank.Tabs.Any(t=>t.Name=="Survey") || data.Contains("Tiles") ||
                data.Contains("Grid") || data.Contains("Seat") || data.Contains("Survey"))
                throw new InvalidDataException("Profile layout persistence or isolation failed.");
            var legacy=Profile.Blank();
            var prior=FlightPanelLayout.Factory();
            prior.Tabs.RemoveAll(t=>t.Id is "FPS" or "Building" or "Bridge");
            prior.Selected="Docking";
            prior.Add(true);
            prior.Current.Name="Hangar";
            legacy.Data["FlightPanels"]=JsonSerializer.SerializeToNode(new {LastGrid="z/4",
                Layouts=new Dictionary<string,FlightPanelLayout>{{"z/4",prior}}});
            if (library.Open(legacy).Current.Name!="Hangar" || library.Open(legacy).Tabs.Count!=9 ||
                library.Read().Designs.Count!=3) throw new InvalidDataException("Migration lost a design.");
            coordinator.Settings[0].Page="Radar";
            coordinator.Show(0,true);
            if (!Rates().GetProperty("GroundRadar").GetBoolean() ||
                Rates().GetProperty("Pages").EnumerateArray().Count(p=>p.GetString()=="Radar")!=1)
                throw new InvalidDataException("Shared demand was not combined.");
            coordinator.Settings[1].Page="Ground Radar";
            coordinator.Settings[1].TopoDockingView=false;
            coordinator.Settings[1].TopoManualDocking=false;
            coordinator.Show(1,true);
            var topo=panel.Displays.Single(d=>d.PanelTopoSource!=null);
            var mode=coordinator.Settings[1];
            if (topo.TopoDockingRequested) throw new InvalidDataException("Panel ignored disabled MFD docking.");
            mode.TopoDockingView=true;
            if (!topo.TopoDockingRequested || topo.TopoManualDockingActive)
                throw new InvalidDataException("Panel missed automatic MFD docking.");
            mode.TopoDockingView=false;
            mode.TopoManualDocking=true;
            mode.ManualDockingActive=true;
            if (!topo.TopoManualDockingActive || !topo.TopoDockingRequested)
                throw new InvalidDataException("Panel missed manual MFD docking.");
            mode.ManualDockingActive=false;
            mode.TopoManualDocking=false;
            if (topo.TopoDockingRequested) throw new InvalidDataException("Panel stayed in docking mode.");
            mode.TopoDockingView=true;
            var standaloneTopo=coordinator.windows[1]!;
            standaloneTopo.CheckDefaultView(false);
            topo.CheckDefaultView(false);
            standaloneTopo.CheckDefaultView(true);
            topo.CheckDefaultView(true);
            if (mode.DockingCamera==null || coordinator.TopoViews.PanelDockingBySeat.Count!=1)
                throw new InvalidDataException("Missing independent panel and MFD docking defaults.");
            panel.CheckDockingDefault();
            mode.TopoDockingView=false;
            var together=Rates();
            if (together.GetProperty("Pages").EnumerateArray().Count(p=>p.GetString()=="Ground Radar")!=1 ||
                !together.GetProperty("GroundRadarManualDocking").GetBoolean())
                throw new InvalidDataException("Topo and docking views must share one scan.");
            panel.WindowState=WindowState.Minimized;
            var standalone=Rates();
            if (standalone.GetProperty("GroundRadarHz").GetInt32()<=0 ||
                standalone.GetProperty("GroundRadarDockingMeters").GetInt32()!=0 ||
                standalone.GetProperty("Landing").GetInt32()!=0 ||
                standalone.GetProperty("GroundRadarManualDocking").GetBoolean())
                throw new InvalidDataException("Only the standalone Topo and Radar feeds should remain.");
            coordinator.Show(1,false);
            var hidden=Rates();
            if (hidden.GetProperty("GroundRadarHz").GetInt32()!=0 || hidden.GetProperty("Radar").GetInt32()<=0)
                throw new InvalidDataException("The last Topo subscriber should release only its own scan.");
            panel.WindowState=WindowState.Normal;
            if (Rates().GetProperty("GroundRadarHz").GetInt32()!=together.GetProperty("GroundRadarHz").GetInt32())
                throw new InvalidDataException("Restoring the panel changed the shared scan rate.");
            panel.Close();
            if (Rates().GetProperty("Radar").GetInt32()==0 || Rates().GetProperty("GroundRadar").GetBoolean() ||
                Rates().GetProperty("Landing").GetInt32()!=0) throw new InvalidDataException("Wrong feeds after closing panel.");
            coordinator.Show(0,false);
            if (Rates().GetProperty("Radar").GetInt32()!=0) throw new InvalidDataException("Last consumer left radar active.");
            File.WriteAllText(path+".result.txt","PASS Command Panel customizer, native presets, profile references, saved layouts, migration, FPS switching and shared feed checks.");
        }
        finally
        {
            coordinator.CloseFlightPanel();
            dir.Delete(true);
        }
    }
}

internal partial class FlightPanelWindow
{
    internal static void ShowTest(Window window)
    {
        window.ShowActivated=false;
        window.ShowInTaskbar=false;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-5500; window.Top=5;
        window.Show();
    }

    private static void Require(bool value,string message)
    {
        if (!value) throw new InvalidDataException(message);
    }

    private static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static IEnumerable<T> Descendants<T>(DependencyObject view)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(view);i++)
        {
            var child=VisualTreeHelper.GetChild(view,i);
            if(child is T item) yield return item;
            foreach(var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static void Snapshot(Window window,string path)
    {
        window.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(window);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var file=File.Create(path+".png");
        png.Save(file);
    }

    internal void CheckButtons(string path)
    {
        Require(PanelIcon.All.Length is >=200 and <=300 && PanelIcon.All.Select(i=>i.Name).Distinct().Count()==PanelIcon.All.Length,
            "Icon names must be distinct.");
        var font=new Typeface("Segoe MDL2 Assets");
        Require(font.TryGetGlyphTypeface(out var glyphs) && PanelIcon.All.All(i=>i.Glyph==0 || glyphs.CharacterToGlyphMap.ContainsKey(i.Glyph)),
            "Missing Windows symbol.");
        var choices=PanelAction.Catalog(null).ToArray();
        CheckShipControls(path,choices);
        Require(choices.Any(c=>c.Token=="Dampeners") && choices.Any(c=>c.Shortcut?.Action==MfdBinding.ToggleFps) &&
            GameActions.Available.Count>0 && GameActions.Available.All(g=>choices.Any(c=>c.Token==g.Token) &&
            (g.Type!="Analog" || choices.Any(c=>c.Token==g.Token+":-1"))),"Missing action.");
        var plan=FlightPanelLayout.Factory();
        var tab=plan.Add(false);
        tab.Tiles[0]="Button Panel";
        tab.Tiles[1]="FPS Radar";
        var row=tab.Buttons[0];
        var editor=new PanelKeyEditor(this,choices,row,0);
        ShowTest(editor);
        try
        {
            editor.ActionSearch.Text="Dampeners";
            editor.Actions.SelectedItem=choices.First(c=>c.Token=="Dampeners");
            Snapshot(editor,path+"-KeyEditor");
            editor.ActionSearch.Text="no such action";
            Require(!editor.SaveButton.IsEnabled,"Search allowed a hidden action.");
            editor.ActionSearch.Text="Dampeners";
            editor.IconSearch.Text="Dampeners";
            Require(editor.Icons.Children.OfType<Button>().Count(b=>b.IsVisible)==3 && editor.SaveButton.IsEnabled,
                "Search or default label failed.");
            Click(editor.SaveButton);
            Require(editor.IsVisible && row.Count==1 && !editor.SaveButton.IsEnabled &&
                editor.Position.SelectedIndex==1,"Adding a button must keep the editor open and reset the action.");
            editor.ActionSearch.Clear();
            editor.Actions.SelectedItem=choices.First(c=>c.Token=="Boost");
            editor.Position.SelectedIndex=0;
            Click(editor.SaveButton);
            Require(editor.IsVisible && row.Count==2 && row[0].Token=="Boost" && row[0].Hold &&
                row[1].Token=="Dampeners" && editor.Position.SelectedIndex==2,"Batch insert overwrote a previous button.");
            row.RemoveAt(0);
            row.AddRange(Enumerable.Repeat(row[0],22));
            editor.Actions.SelectedItem=choices.First(c=>c.Token=="Lights");
            Click(editor.SaveButton);
            editor.Actions.SelectedItem=choices.First(c=>c.Token=="Boost");
            Require(row.Count==24 && !editor.SaveButton.IsEnabled && editor.IsVisible &&
                editor.CloseEditor.Content as string=="Done","Panel limit or Done failed.");
            row.RemoveRange(1,23);
        }
        finally {editor.Close();}
        Require(row.Single().Icon=="Dampeners","Button editor did not save the icon.");
        row.AddRange([new("Boost","Boost","Boost",true),new("Lights","Lights","Lights",false),
            new("ToggleSpeedLimit","Speed limiter","Speed limiter",false),new("ParkingBrake","Park","Brake",false),
            new("mfd:-1:ToggleFpsRadar","FPS radar","Radar",false),new("tool:Player Management","Player","Helmet",false),
            new(choices.First(c=>c.Group=="SE2").Token,"SE2 control","Ship",false)]);
        var clone=tab.Copy();
        clone.Swap(0,1);
        clone.Buttons[1].RemoveAt(0);
        Require(tab.Buttons[0].Count==8 && clone.Buttons[1].Count==7 && clone.Tiles[1]=="Button Panel","Copy or swap changed another button panel.");
        library.SaveDesign(tab);
        var loaded=library.Read().Resolve(new([tab.Id],tab.Id,false,"FPS","Right"));
        Require(loaded.Current.Buttons[0].SequenceEqual(row),"Button library round trip.");
        var newProfile=Profile.Blank();
        newProfile.Data["FlightPanels"]=JsonSerializer.SerializeToNode(FlightPanelPreferences.From(loaded));
        Require(library.Open(newProfile).Current.Buttons[0].SequenceEqual(row),"Shared button design lost in new profile.");
        var preview=new FlightPanelWindow(owner,loaded,_=>false,libraryRoot,true);
        preview.Receive(null,"Offline");
        ShowTest(preview);
        try
        {
            Snapshot(preview,path+"-Buttons");
            var body=(DockPanel)preview.cards.First().Child;
            var grid=(System.Windows.Controls.Primitives.UniformGrid)((ScrollViewer)body.Children.OfType<ScrollViewer>().Single()).Content;
            Require(grid.Children.Count==8 && grid.Children.OfType<Button>().All(b=>!b.IsEnabled),"Preview sent live buttons.");
            preview.CheckDividers(path);
        }
        finally { preview.Close(); }
        string suffix=".Test."+Guid.NewGuid().ToString("N");
        using var receiver=FlightPanelInput.Open(Environment.ProcessId,true,suffix)!;
        using var sender=FlightPanelInput.Open(Environment.ProcessId,false,suffix)!;
        string native=choices.First(c=>c.Token.EndsWith(":-1")).Token;
        Require(!sender.Tap("unknown",true,0) && sender.Tap(native,true,1) && sender.Tap(native,true,2) &&
            receiver.Poll(true,5)==native && receiver.Poll(true,6)==null && receiver.Poll(true,7)==native,"Button edge separation.");
        receiver.Poll(true,8);
        Require(sender.Tap("Lights",true,10) && receiver.Poll(false,15)==null && sender.Tap("Lights",false,17) &&
            receiver.Poll(false,500)==null,"Stale or wrong seat panel command.");
        Require(sender.Press("Boost",true,600) && receiver.Poll(true,602)=="Boost","Missing hold.");
        sender.Renew(900);
        Require(receiver.Poll(true,1010)=="Boost" && receiver.Poll(true,1300)==null,"Stuck hold.");
        sender.Renew(1400);
        Require(receiver.Poll(true,1401)==null && sender.Press("Lights",true,1402) && receiver.Poll(true,1403)=="Lights","Hold restarted after expiry.");
        sender.Release();
        Require(receiver.Poll(true,1404)==null,"Button release missed.");
    }

    private static void CheckBuildingAssets(string path)
    {
        var now=DateTimeOffset.UtcNow;
        var session=Guid.NewGuid();
        var tap=new BuildingRequest(Guid.NewGuid(),session,now,Guid.NewGuid(),8,9);
        var edit=tap with { Page=-1,Slot=-1,LibraryVersion=Guid.NewGuid(),Command=new LibraryCommand(Guid.NewGuid(),2,3) };
        Require(edit.Current(session,now) && !(edit with { Grid=true }).Current(session,now) &&
            !edit.Current(Guid.NewGuid(),now) && !(edit with { LibraryVersion=null }).Current(session,now) &&
            !new LibraryCommand(Guid.NewGuid(),2,9).Fits(BuildingPreview.Rows),"Invalid library request accepted.");
        Require(tap.Current(session,now) && !tap.Current(Guid.NewGuid(),now) &&
            !tap.Current(session,now.AddSeconds(2)) && !(tap with { Revision=Guid.Empty }).Current(session,now) &&
            !(tap with { Slot=-1 }).Current(session,now),"Invalid slot or stale selection accepted.");
        Require(BuildingBoard.Supported(BuildingPreview.Rows) && BuildingPreview.Rows.Length==9 &&
            BuildingPreview.Rows.All(row=>row.Length==10),"Unexpected toolbar shape.");
        var old=JsonSerializer.Deserialize<FlightPanelPreferences>(
            """{"Panels":["Radar","Flight","FPS"],"Selected":"Radar","AutoOnFoot":true,"OnFootPanel":"FPS","TabSide":"Right"}""")!;
        var upgraded=new FlightCatalog().Resolve(old);
        Require(upgraded.Tabs.Select(t=>t.Name).SequenceEqual(["Radar","Flight","Bridge","FPS","Toolbar"]) &&
            upgraded.Current.Id=="Radar" && upgraded.AutoOnFoot && upgraded.TabSide=="Right","Older toolbar profile lost tabs.");
        Require(new FlightCatalog().Resolve(old with {Panels=["Building","FPS","Flight"],Selected="Building"})
            .Tabs.Select(t=>t.Name).SequenceEqual(["Toolbar","FPS","Flight","Bridge"]),"Previously added toolbar moved or duplicated.");
        upgraded.Tabs.RemoveAll(t=>t.Id is "Building" or "Bridge");
        Require(new FlightCatalog().Resolve(FlightPanelPreferences.From(upgraded)).Tabs.Count==3,"Removed toolbar reappeared.");
        var custom=new FlightPanelTab("Toolbar",["Building","Empty","Empty","Empty"]) {Id=Guid.NewGuid().ToString("N")};
        var catalog=new FlightCatalog { Designs=[custom] };
        var existing=catalog.Resolve(new([custom.Id,"Radar"],custom.Id,false,"Radar"));
        Require(catalog.Designer().Valid() && existing.Tabs.Count==4 && existing.Current.Id==custom.Id &&
            existing.Tabs.Single(t=>t.Id=="Building").Name=="Toolbar (OCS)","A previous custom Toolbar tab must not be displaced.");
        catalog.Designs.Add(new FlightPanelTab("Bridge",["3D ship","Empty","Empty","Empty"]){Id=Guid.NewGuid().ToString("N")});
        var migrated=catalog.Resolve(old with {StandardRevision=1});
        Require(catalog.Designer().Valid() && migrated.Tabs.Single(t=>t.Id=="Bridge").Name=="Bridge (OCS)" &&
            migrated.Tabs.All(t=>t.Id!="Building"),"Bridge replaced a saved name or restored a hidden toolbar.");
        migrated.Tabs.RemoveAll(t=>t.Id=="Bridge");
        Require(catalog.Resolve(FlightPanelPreferences.From(migrated)).Tabs.All(t=>t.Id!="Bridge"),"Removed Bridge came back.");
        var row=tap with {Slot=-1,RowOnly=true,Grid=true};
        var variant=tap with {Page=1,Slot=0,Variant=BuildingPreview.Rows[1][0].Variants![1].Id};
        Require(row.Current(session,now) && row.Matches(row.Revision,true,BuildingPreview.Rows) &&
            !row.Matches(row.Revision,false,BuildingPreview.Rows) && !(row with {Slot=0}).Current(session,now) &&
            !row.Matches(Guid.NewGuid(),true,BuildingPreview.Rows) && variant.Current(session,now) &&
            variant.Matches(variant.Revision,false,BuildingPreview.Rows) &&
            !(variant with {Variant=Guid.NewGuid()}).Matches(variant.Revision,false,BuildingPreview.Rows) &&
            !(variant with {Grid=true}).Current(session,now),"Row, context, variant or revision validation failed.");
        var supplied=Environment.GetEnvironmentVariable("SE2OCS_ICON_CHECK_ROOTS");
        if (string.IsNullOrWhiteSpace(supplied)) return;
        foreach (string game in supplied.Split(';',StringSplitOptions.RemoveEmptyEntries))
        {
            string content=Path.GetFullPath(Path.Combine(game,"..","GameData","Vanilla","Content"));
            int read=0;
            var errors=new List<string>();
            foreach (var group in new[]{"Armors","Blocks","CharacterTools","Items","UI/HUD","UI/Screens/GScreen"})
            foreach (var file in Directory.EnumerateFiles(Path.Combine(content,group),"*",SearchOption.AllDirectories))
            {
                if (file.Contains(@"\Datapads\Banners\",StringComparison.OrdinalIgnoreCase)) continue;
                if (Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp")) continue;
                if (Se2ToolbarIcon.Read(file,96)==null) errors.Add(Path.GetRelativePath(content,file));
                else read++;
            }
            File.AppendAllText(path+".icons.txt",$"\n{game}  {read} decoded, {errors.Count} unsupported. "+string.Join(", ",errors));
            Require(read>0 && errors.Count==0,"Review updated game icon resources in the icon report.");
        }
    }

    private void CheckShipControls(string path,PanelAction[] choices)
    {
        var test=Profile.Blank();
        var bindings=new List<(InputId Key,InputId Stick,string Token)>();
        foreach(var (token,label) in ShipControls.Labels)
        {
            int number=bindings.Count;
            InputId key=new("keyboard","Keyboard",(65+number).ToString()), stick=new("left","Button",(6+number).ToString());
            Require(GameActions.Display(token)==label && GameActions.Token(label)==token &&
                Profile.Functions(key,"Keyboard").Contains(label) && Profile.Functions(stick,"Button").Contains(label) &&
                !Profile.Functions(new("left","Axis","RX"),"Axis").Contains(label) &&
                choices.Any(c=>c.Token==token && !c.Holdable) && FlightPanelInput.Allowed(token),"Missing ship control "+label);
            test.Assign(key,null,token);
            test.Assign(stick,null,token,"Long");
            bindings.Add((key,stick,token));
        }
        string file=Path.Combine(libraryRoot,"ship-controls.json");
        test.Save(file);
        var reopened=Profile.Open(file);
        foreach(var item in bindings)
            Require(reopened.Assignments(item.Key).Contains(item.Token) && reopened.Assignments(item.Stick,"Long").Contains(item.Token),
                "Ship binding did not persist.");
        static ShipControls Command(params string[] names)=>ShipControls.Read(names.ToHashSet(),new HashSet<string>());
        var held=ShipControls.Labels.Keys.ToHashSet();
        var toggle=Command("ShipThrustersToggle");
        Require(ShipControls.Read(held,held)==default && toggle.Power(true)==false && toggle.Power(false)==true &&
            Command("ShipThrustersOn").Power(true)==true && Command("ShipThrustersOff").Power(false)==false &&
            Command("ShipThrustersOn","ShipThrustersOff").Power(false)==null,"Thruster button edge or power decision.");
        Require(Command("ToggleLandingGear") is {Gear:true,AutoLock:false} &&
            Command("ToggleGearAutoLock") is {Gear:false,AutoLock:true} && ShipControls.Lock(true,true,false)==false &&
            ShipControls.Lock(true,false,true)==null && ShipControls.Lock(false,false,false)==null && ShipControls.Lock(false,false,true)==true,
            "Lock and AutoLock must be independent.");
        var editor=new PanelKeyEditor(this,choices,[],0);
        ShowTest(editor);
        try
        {
            editor.ActionSearch.Text="ship thrusters";
            editor.Actions.SelectedItem=choices.Single(c=>c.Token=="ShipThrustersToggle");
            Require(editor.Actions.Items.Count>=3 && editor.SaveButton.IsEnabled,"Missing thruster options.");
            Snapshot(editor,path+"-Thrusters");
        }
        finally {editor.Close();}
    }

    private void CheckDividers(string path)
    {
        void Drag(int row,int divider,double by)
        {
            var thumb=Tiles.Children.OfType<Grid>().ElementAt(row).Children.OfType<Thumb>().ElementAt(divider);
            thumb.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
            thumb.RaiseEvent(new DragDeltaEventArgs(by,0){RoutedEvent=Thumb.DragDeltaEvent});
            UpdateLayout();
            thumb.RaiseEvent(new DragCompletedEventArgs(by,0,false){RoutedEvent=Thumb.DragCompletedEvent});
        }
        double[] Sizes()=>cards.Select(c=>c.ActualWidth).ToArray();
        DockPanel Header(int i)=>(DockPanel)((DockPanel)cards[i].Child).Children[0];
        void Choose(int i,string value)=>Header(i).Children.OfType<ComboBox>().Single().SelectedItem=value;
        void RemoveAt(int i)=>Click(Header(i).Children.OfType<Button>().First());
        Width=1510;
        Click(Edit);
        Require(cards.Count==2 && Selected.Buttons[0].Count==8,"Unused panels took editor space.");
        Click(AddPanel);
        Choose(2,"Radar");
        Click(AddPanel);
        Require(cards.Count==4 && !AddPanel.IsEnabled,"Add panel limit.");
        UpdateLayout();
        var before=Sizes();
        RemoveAt(3);
        UpdateLayout();
        var three=Sizes();
        Require(cards.Count==3 && AddPanel.IsEnabled && three[0]>before[0],"Empty panel did not release space.");
        Drag(0,0,-84);
        var after=Sizes();
        Require(Math.Abs(after[0]-three[0]+84)<2 && Math.Abs(after[1]-three[1]-84)<2 &&
            Math.Abs(three[2]-after[2])<2,"Drag changed the wrong neighbors.");
        Snapshot(this,path+"-ThreePanels");
        Drag(0,0,-10000);
        Require(cards[0].ActualWidth>=235 && Math.Abs(three[2]-cards[2].ActualWidth)<2,"Minimum panel width.");
        Click(EqualWidths);
        UpdateLayout();
        Drag(0,1,76);
        var keyGrid=Descendants<UniformGrid>(cards[0]).Single(g=>g.Children.OfType<PanelButton>().Count()==8);
        var original=Selected.Buttons[0].ToArray();
        var first=keyGrid.Children[0];
        Require(KeyDrag.Slot(new(299,299),300,300,3,8)==7 && KeyDrag.Slot(new(99,125),300,300,3,8)==3 &&
            KeyDrag.Slot(new(-1,70),300,300,3,8)==-1,"Wrong drag target on a wrapped row.");
        KeyDrag.Move(keyGrid,Selected.Buttons[0],0,6);
        Require(keyGrid.Children[6]==first && Selected.Buttons[0][6]==original[0] &&
            Selected.Buttons[0].Take(6).SequenceEqual(original.Skip(1).Take(6)),"Drag did not shift neighbors.");
        var saved=Selected.Copy();
        Click(Commit);
        var reopened=library.Read().Designs.Single(d=>d.Id==saved.Id);
        Require(reopened.Buttons[0].SequenceEqual(saved.Buttons[0]),"Button order lost after save.");
        Require(reopened.Widths!.SequenceEqual(saved.Widths!) && cards.Count==3 && Selected.Buttons[0].Count==8 &&
            !Tiles.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<Thumb>()).Any(),"Panel size round trip.");
        Width=980;
        Click(Edit);
        Click(AddPanel);
        Choose(3,"Button Panel");
        UpdateLayout();
        before=Sizes();
        Drag(1,0,65);
        after=Sizes();
        Require(Math.Abs(before[0]-after[0])<2 && Math.Abs(after[2]-before[2]-65)<2 &&
            Math.Abs(after[3]-before[3]+65)<2,"Wrapped rows did not resize independently.");
        var wrappedKeys=Descendants<UniformGrid>(cards[0]).Single(g=>g.Children.OfType<PanelButton>().Count()==8);
        KeyDrag.Move(wrappedKeys,Selected.Buttons[0],6,0);
        Require(Selected.Buttons[0].SequenceEqual(original),"Reverse reorder lost settings.");
        Snapshot(this,path+"-WrappedPanels");
        Swap(0); Swap(2);
        RemoveAt(1);
        Require(cards.Count==3 && Selected.Buttons[1].Count==8 && Selected.Tiles[1]=="Button Panel","Button panel lost in move.");
        DiscardClick(this,new());
        Require(Selected.Widths!.SequenceEqual(saved.Widths!) && Selected.Buttons[0].SequenceEqual(saved.Buttons[0]),"Discard lost panel settings.");
    }

    private void CheckEngineering(string path,Action refresh)
    {
        UpdateLayout();
        var views=Descendants<GridOrbitView>(this).Where(v=>v.IsVisible).ToArray();
        Require(views.Length==2 && views.All(v=>v.HasData && v.Markers.Length==1 &&
            v.Markers[0].Brush==MfdDisplayWindow.Amber),"Damage needs both MFD cameras and the reported fault.");
        var damage=cards.Single(c=>Selected.Tiles[(int)c.Tag]=="Damage");
        void Choose(string name)
        {
            Click(Descendants<Button>(damage).Single(b=>Equals(b.Content,name)));
            UpdateLayout();
        }
        double paired=views[0].ActualWidth;
        Choose("3D");
        Require(views[0].ActualWidth>paired*1.9 && !views[1].IsVisible,"3D damage view did not expand.");
        Snapshot(this,path+"-3D");
        views[0].ZoomAt(new(82,60),120);
        views[0].Drag(new(15,10),System.Windows.Input.MouseButton.Left);
        views[0].Drag(new(5,10),System.Windows.Input.MouseButton.Right);
        var focus=views[0].FocusPoint;
        refresh();
        Require(views[0].Zoom>1 && views[0].FocusPoint==focus && views[0].Markers.Length==1,
            "Engineering lost a camera or damage marker during refresh.");
        Choose("Fit");
        Require(!views[0].Changed && views[0].Zoom==1,"Engineering Fit did not reset the camera.");
        Choose("Side");
        Require(!views[0].IsVisible && views[1].ActualWidth>paired*1.9,"Side damage view did not expand.");
        Choose("Top");
        Require(views[0].ActualWidth>paired*1.9 && !views[1].IsVisible,"Top damage view did not expand.");
        Choose("Top + Side");
        Require(views.All(v=>v.IsVisible && Math.Abs(v.ActualWidth-paired)<2),"Damage views did not restore.");
    }

    internal void CheckDockingDefault()
    {
        var prior=Selected;
        SelectTab(layout.Tabs.Single(t=>t.Id=="Docking"));
        var dock=displays.Single(d=>d.TopoManualDockingActive);
        dock.CheckDefaultView(true,checkRestore:true);
        SelectTab(prior);
    }

    private void CheckBridge(string path,Func<JsonElement> rates,JsonElement live)
    {
        double w=Width,h=Height;
        var previous=layout.TabSide;
        SelectTab(layout.Tabs.Single(t=>t.Id=="Bridge"));
        var data=JsonSerializer.SerializeToNode(live)!.AsObject();
        data["Seat"]="Control Seat 2.5 m";
        data["Systems"]!.AsArray().Add(JsonSerializer.SerializeToNode(new {Name="Dampeners",Detail="On"}));
        data["BridgeFaults"]=JsonSerializer.SerializeToNode(new[]{new {Index=0,Name="Port thruster",Integrity=74}});
        var capture=Environment.GetEnvironmentVariable("SE2OCS_TEST_HULL");
        data["HullCells"]=File.Exists(capture)?JsonNode.Parse(File.ReadAllText(capture)):JsonSerializer.SerializeToNode(FlightPanelSample.PreviewCells);
        data["Ship"]="A-0 Scout 01";
        var frame=JsonSerializer.SerializeToElement(data);
        Receive(frame,"Connected");
        GridOrbitView WaitForScan()
        {
            Require(bridgePanels.Count==3,"Bridge instruments missing.");
            var view=bridgePanels.Single(p=>p.Camera!=null).Camera!;
            // Exercise the production background hull builder before checking or capturing the camera.
            long deadline=Environment.TickCount64+5000;
            while((!view.HasData || view.Markers.Length==0 || !view.Markers[0].Label.Contains("74%")) &&
                  Environment.TickCount64<deadline)
            {
                Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(1);
            }
            Require(view.HasData && view.Markers.Length==1 && view.Markers[0].Label.Contains("74%"),"Bridge scan missing.");
            return view;
        }
        var map=WaitForScan();
        // Identical bounds with and without the measured pane must invalidate the Bridge mesh.
        var paneFrame=JsonSerializer.SerializeToNode(frame)!.AsObject();
        paneFrame["HullCells"]=new JsonArray(0,0,0,4,4,9,2);
        paneFrame["HullPanes"]=new JsonObject { ["0"]=new JsonArray(0,0,0,1000,0,0,1000,1000,1000) };
        void CheckVertices(int expected)
        {
            Receive(JsonSerializer.SerializeToElement(paneFrame),"Connected");
            var viewport=(Viewport3D)map.Children[0];
            var model=(System.Windows.Media.Media3D.Model3DGroup)((System.Windows.Media.Media3D.ModelVisual3D)viewport.Children[1]).Content;
            var mesh=(System.Windows.Media.Media3D.MeshGeometry3D)((System.Windows.Media.Media3D.GeometryModel3D)model.Children[0]).Geometry;
            Require(mesh.Positions.Count==expected && map.Markers.Length==1,"Bridge pane mesh or damage pin lost.");
        }
        CheckVertices(3);
        paneFrame.Remove("HullPanes");
        CheckVertices(24);
        Receive(frame,"Connected");
        WaitForScan();
        map.Preset(false,true);
        map.ZoomAt(new(10,10),120);
        Receive(frame,"Connected");
        Require(map.Zoom>1 && map.Markers.Length==1 && map.Markers[0].Label.Contains("74%"),"Live Bridge lost camera or damage.");
        var partial=JsonSerializer.SerializeToNode(frame)!.AsObject();
        partial["HullScanIncomplete"]=true;
        partial["HullCells"]=null;
        Receive(JsonSerializer.SerializeToElement(partial),"Connected");
        Require(map.HasData,"Temporary scan delay cleared Bridge.");
        Receive(frame,"Connected");
        var demand=rates();
        Require(!demand.GetProperty("GroundRadar").GetBoolean() && demand.GetProperty("Radar").GetInt32()==0 &&
            demand.GetProperty("Pages").EnumerateArray().Count(p=>p.GetString()=="Systems")==1 &&
            demand.GetProperty("Pages").EnumerateArray().Count(p=>p.GetString()=="Damage")==1 &&
            demand.GetProperty("Pages").EnumerateArray().Count(p=>p.GetString()=="3D ship")==1,"Bridge requested incorrect hull feeds.");
        foreach(var side in FlightPanelLayout.Sides)
        {
            Width=1580;Height=812;layout.TabSide=side; Rebuild();
            CancelFlight.Visibility=Visibility.Collapsed;
            foreach(var part in bridgePanels) part.Update(frame,FlightPanelSample.Course,300);
            WaitForScan();
            Snapshot(this,path+"-Bridge-"+side);
        }
        Width=MinWidth; Height=MinHeight;
        Snapshot(this,path+"-Bridge-Compact");
        Width=2560; Height=720;layout.TabSide="Top";Rebuild();
        CancelFlight.Visibility=Visibility.Collapsed;
        foreach(var part in bridgePanels) part.Update(frame,FlightPanelSample.Course,300);
        WaitForScan();
        Snapshot(this,path+"-Bridge-Wide");
        WindowState=WindowState.Minimized;
        Require(!ReadoutDemand.Any(),"Minimized Bridge kept the feeds open.");
        WindowState=WindowState.Normal;
        Width=w;Height=h;layout.TabSide=previous;
        Receive(live,"Connected");
    }

    internal void CheckLayouts(string path,Func<JsonElement> rates)
    {
        void Idle()=>Require(rates().GetProperty("Pages").GetArrayLength()==0 &&
            rates().GetProperty("FpsRadarMeters").GetInt32()==0,"Unneeded feed requested.");
        Require(!Samples && layout.Tabs.Count==8 && PanelOptions.IsVisible,"Live profile started in emulation.");
        SelectTab(layout.Tabs.Single(t=>t.Id=="Radar"));
        Snapshot(this,path+"-Offline");
        Require(waitingLabel?.Text.Trim()=="Waiting for SE2" && !Footer.IsVisible,"Waiting label or offline footer.");
        GamePresence(true);
        Require(waitingLabel?.Text=="","Waiting label persisted while the game was running.");
        void CheckNavigation()
        {
            if (VerticalTabs)
            {
                var tab=Tabs.Children.OfType<Button>().First();
                double outer=tab.TranslatePoint(new(),this).X;
                double inner=Viewport.TranslatePoint(new(),this).X;
                double gapOutside=layout.TabSide=="Left" ? outer : ActualWidth-outer-tab.ActualWidth;
                double gapInside=layout.TabSide=="Left" ? inner-outer-tab.ActualWidth : outer-inner-Viewport.ActualWidth;
                Require(Math.Abs(gapOutside-gapInside)<=1 && Navigation.Width<128,"Vertical tab gutters or menu width.");
            }
            var button=PanelCustomizer.TranslatePoint(new(),this);
            var options=PanelOptions.TranslatePoint(new(),this);
            double gap=VerticalTabs ? options.Y-button.Y-PanelCustomizer.ActualHeight : options.X-button.X-PanelCustomizer.ActualWidth;
            Require(PanelCustomizer.IsVisible && button.X>0 && gap is >=0 and <=10 &&
                (VerticalTabs ? button.X==options.X : button.Y==options.Y) &&
                DockPanel.GetDock(Navigation).ToString()==layout.TabSide && Logo.IsVisible &&
                (VerticalTabs ? Strip.ViewportHeight : Strip.ViewportWidth)>=80,
                "Invalid navigation layout for "+layout.TabSide);
        }
        CheckNavigation();
        Click(PanelCustomizer);
        var designer=customizer ?? throw new InvalidDataException("Footer shortcut failed.");
        Require(optionsWindow==null && designer.Samples && !designer.PanelCustomizer.IsVisible,
            "Footer shortcut should open just the sample designer.");
        try
        {
            foreach(var tab in designer.layout.Tabs.ToArray())
            {
                designer.SelectTab(tab);
                if(tab.Id=="Engineering") designer.CheckEngineering(path+"-Engineering",designer.Sample);
                if(tab.Id=="Bridge")
                {
                    var view=designer.bridgePanels.Single(p=>p.Camera!=null).Camera!;
                    Require(view.HasData && view.Markers.Length==1,"3D sample hull or damage unavailable.");
                    view.ZoomAt(new(120,100),120);
                    designer.Sample();
                    Require(view.Zoom>1,"Refreshing a scan reset the camera.");
                    view.Fit();
                    var editor=designer.bridgePanels.Single(p=>p.Pages.Contains("Bridge controls"));
                    Click(Descendants<Button>(editor).Single(b=>Equals(b.Content,"Edit buttons")));
                    Require(designer.draft!=null && designer.Selected.Id!="Bridge" &&
                        designer.Selected.Buttons[1].Count==6,"Bridge should edit a copy with six controls.");
                    designer.Selected.Buttons[1].RemoveAt(0);
                    designer.DiscardClick(designer,new());
                    Require(designer.Selected.Buttons[1].Count==6,"Discard changed the default controls.");
                }
                Snapshot(designer,path+"-"+tab.Id);
                Idle();
            }
            designer.SelectTab(designer.layout.Tabs.Single(t=>t.Id=="Building"));
            var board=designer.buildingBoards.Single();
            Require(board.SlotCount==90 && !designer.buildingTimer.IsEnabled,"Expected nine offline toolbars.");
            var preview=BuildingPreview.Rows.SelectMany(r=>r).ToArray();
            var missing=preview.Where(t=>!t.Empty && t.Icon==null).Select(t=>t.Label).ToArray();
            File.WriteAllText(path+".icons.txt",$"{preview.Length} cells / {preview.Count(t=>t.Icon!=null)} populated icons / {board.IconCount} distinct images decoded. Missing: "+
                (missing.Length==0 ? "none" : string.Join(", ",missing)));
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SE2OCS_ICON_CHECK_ROOTS")))
                Require(missing.Length==0 && board.IconCount==preview.Where(t=>!t.Empty).Select(t=>t.Icon).Distinct().Count(),
                    "Review missing icons in the Building preview.");
            CheckBuildingAssets(path);
            var buttons=((Grid)board.View.Content).Children.OfType<Button>().ToArray();
            var slots=buttons.Where(b=>Grid.GetColumn(b)>0).ToArray();
            var rowKeys=buttons.Where(b=>Grid.GetColumn(b)==0).ToArray();
            Click(rowKeys[6]);
            Require(rowKeys.Length==9 && rowKeys[6].Background==MfdDisplayWindow.Accent && slots.All(b=>b.BorderThickness.Left!=2),
                "Row switch activated a slot.");
            var junction=slots[43];
            Require(slots.Length==90 && slots.All(b=>((Grid)b.Content).Children.OfType<TextBlock>().All(t=>t.Text.Length==1)) &&
                junction.ToolTip as string=="T-junction" && System.Windows.Automation.AutomationProperties.GetName(junction).Contains("T-junction"),
                "Building should use icons with item names on hover and for screen readers.");
            Click(junction);
            Require(junction.BorderThickness.Left==2 && slots[10].BorderThickness.Left==1 && board.Caption.Text=="T-junction" &&
                !board.Status.Text.Contains("T-junction"),"Sample tap did not move the toolbar highlight.");
            designer.Width=2560; designer.Height=720;
            Snapshot(designer,path+"-BuildingEdge");
            board.CheckGesture(()=>Snapshot(designer,path+"-ToolbarHold"));
            board.CheckModIcons(()=>Snapshot(designer,path+"-ToolbarMods"));
            board.CheckLibrary(()=>Snapshot(designer,path+"-LibraryDrop"));
            designer.Width=880; designer.Height=510;
            Snapshot(designer,path+"-Compact");
            designer.Width=2560; designer.Height=720;
            designer.SelectTab(designer.layout.Tabs.Single(t=>t.Id=="FPS"));
            Snapshot(designer,path+"-Edge");
            designer.Width=980; designer.Height=610;
            Click(designer.Edit);
            Require(designer.Selected.Id!="FPS","Standard screen was editable.");
            designer.Swap(0);designer.Swap(1);
            designer.TitleField.Text="Survey";
            Click(PanelOptions);
            var pending=optionsWindow ?? throw new InvalidDataException("Options did not open.");
            Click(pending.Designer);
            Click(PanelCustomizer);
            pending.Close();
            Require(customizer==designer && designer.IsVisible && designer.draft!=null && designer.Selected.Name=="Survey",
                "Switching shortcuts lost the design draft.");
            Snapshot(designer,path+"-Editor");
            Click(designer.Commit);
            Require(designer.draft==null && Selected.Id=="Radar" && layout.Tabs.Count==8 &&
                designer.layout.Tabs.Single(t=>t.Id=="FPS").Tiles[0]=="FPS Radar","Designer modified the profile or a standard screen.");
            Click(designer.NewTab);
            Click(designer.Commit);
            Require(designer.draft!=null,"Blank panel accepted.");
            designer.DiscardClick(this,new());
            foreach (var option in FlightPanelTab.Instruments.Skip(1))
            {
                Click(designer.Edit);
                designer.Selected.Tiles[0]=option;
                designer.Rebuild();
                designer.UpdateLayout();
                Idle();
                designer.DiscardClick(this,new());
            }
            Click(designer.Mode);
        }
        finally {if (designer.IsVisible) designer.Close();}
        var options=optionsWindow ?? throw new InvalidDataException("Could not return to Options.");
        try
        {
            Snapshot(options,path+"-Options");
            Require(options.KeepOnTop.IsChecked==false && !Topmost,"Always on Top enabled by default.");
            options.KeepOnTop.IsChecked=true;
            Click(options.Add);
            var survey=options.Foot.Items.Cast<FlightPanelTab>().Single(t=>t.Name=="Survey");
            options.Foot.SelectedItem=survey;
            Button MoveButton(int row,int command)=>(Button)((DockPanel)options.Rows.Children[row]).Children[command];
            var order=options.Foot.Items.Cast<FlightPanelTab>().ToArray();
            int last=order.Length-1;
            Click(MoveButton(last,4));
            Require(options.Foot.Items[0]==survey && !MoveButton(0,4).IsEnabled,"Jump to top failed.");
            Click(MoveButton(0,1));
            Require(order.SequenceEqual(options.Foot.Items.Cast<FlightPanelTab>()) && !MoveButton(last,1).IsEnabled,"Jump to bottom reordered other tabs.");
            Click(MoveButton(last,3));
            Require(options.Foot.Items[last-1]==survey,"Move up failed.");
            Click(MoveButton(last-1,2));
            Click(MoveButton(last,4));
            Snapshot(options,path+"-Move");
            Click((Button)((DockPanel)options.Rows.Children[5]).Children[0]);
            options.LayoutName.Text="Exploration";
            options.TabSide.SelectedItem="Left";
            Click(options.SaveAs);
            Snapshot(options,path+"-CustomOptions");
            options.ApplyForTest();
            Require(Topmost,"Always on Top not applied.");
        }
        finally {if (options.IsVisible) options.Close();}
        var other=new FlightPanelWindow(owner,library.Open(Profile.Blank()),_=>true,libraryRoot);
        other.Receive(null,"Offline"); ShowTest(other);
        try
        {
            var otherOptions=other.CreateOptions();
            ShowTest(otherOptions);
            Click(otherOptions.Load);
            otherOptions.ApplyForTest();
            Require(!other.Topmost && other.layout.Tabs[0].Name=="Survey" && other.layout.FootTarget?.Id=="FPS" && other.layout.TabSide=="Left",
                "Loading another profile layout copied user settings or lost design.");
        }
        finally {other.Close();}
        var live=FlightPanelSample.Frame(0,"Flight");
        Receive(live,"Connected");
        Require(Selected.Id=="Radar","Saved tab lost.");
        CheckBridge(path,rates,live);
        SelectTab(layout.Tabs.Single(t=>t.Id=="Engineering"));
        var engineering=JsonSerializer.SerializeToNode(live)!.AsObject();
        var capture=Environment.GetEnvironmentVariable("SE2OCS_TEST_HULL");
        if(File.Exists(capture))
        {
            engineering["HullCells"]=JsonNode.Parse(File.ReadAllText(capture));
            engineering["Blocks"]=engineering["HullCells"]!.AsArray().Count/7;
        }
        var scan=JsonSerializer.SerializeToElement(engineering);
        var instrument=displays.Single(d=>d.ActiveTelemetryPage=="Damage");
        instrument.Refresh(scan,"Connected");
        CheckEngineering(path+"-EngineeringShip",()=>instrument.Refresh(scan,"Connected"));
        Snapshot(this,path+"-EngineeringShip");
        var demand=rates().GetProperty("Pages").EnumerateArray().Select(p=>p.GetString()).ToArray();
        Require(demand.Count(p=>p=="Damage")==1 && !demand.Contains("3D ship") && !demand.Contains("Ground Radar"),
            "Engineering requested extra hull or radar feeds.");
        var incomplete=JsonSerializer.SerializeToNode(live)!.AsObject();
        incomplete["HullScanIncomplete"]=true;
        incomplete["Blocks"]=0;
        incomplete["Damaged"]=0;
        incomplete["Damage"]=null;
        incomplete["HullCells"]=null;
        var delayed=JsonSerializer.SerializeToElement(incomplete);
        var before=displays.ToArray();
        Receive(delayed,"Connected");
        foreach (var tile in displays) tile.Refresh(delayed,"Connected");
        Require(Live && before.SequenceEqual(displays) && rates().GetProperty("Pages").GetArrayLength()>=4,
            "A delayed hull scan interrupted other Engineering instruments.");
        Snapshot(this,path+"-DelayedHull");
        displays.Single(d=>d.ActiveTelemetryPage=="Damage").CheckDamageContinuity(live,delayed);
        Receive(live,"Connected");
        SelectTab(layout.Tabs.Single(t=>t.Id=="Radar"));
        var r=rates();
        Require(r.GetProperty("GroundRadarManualDocking").GetBoolean() &&
            r.GetProperty("GroundRadar").GetBoolean() && r.GetProperty("Radar").GetInt32()>0 &&
            r.GetProperty("Landing").GetInt32()>0,"Radar tab missing feeds.");
        Snapshot(this,path+"-Receiving");
        var width=Width; var height=Height;
        Width=MinWidth; Height=MinHeight;
        foreach(string side in new[]{"Top","Bottom","Right","Left"})
        {
            layout.TabSide=side;
            Rebuild();
            UpdateLayout();
            Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Snapshot(this,path+"-"+side);
            CheckNavigation();
            var start=activeTab!.TranslatePoint(new(),Strip);
            Require(VerticalTabs ? start.Y>=-1 && start.Y+activeTab.ActualHeight<=Strip.ViewportHeight+1 :
                start.X>=-1 && start.X+activeTab.ActualWidth<=Strip.ViewportWidth+1,"Active tab outside scroll area on "+side);
            Require(!Footer.IsVisible && CancelFlight.IsVisible,"Live footer or cancellation control.");
        }
        Width=width; Height=height;
        WindowState=WindowState.Minimized;
        Idle();
        WindowState=WindowState.Normal;
        var foot=JsonSerializer.SerializeToElement(new {SeatOccupied=false,Player=new {OnFoot=true,Alive=true,
            Vitals=new {Oxygen=.83,Health=.93,Hydrogen=.75,Energy=.6,Speed=4.5,Gravity=.64}}});
        Receive(foot,"Connected · Waiting for grid");
        Require(Selected.Name=="Survey" && rates().GetProperty("FpsRadarMeters").GetInt32()>0 &&
            rates().GetProperty("Pages").EnumerateArray().Single().GetString()=="Player vitals","Wrong FPS selection or feeds.");
        Snapshot(this,path+"-OnFoot");
        WindowState=WindowState.Minimized;
        Idle();
        WindowState=WindowState.Normal;
        Receive(null,"Disconnected");
        Idle();
        var next=JsonSerializer.SerializeToElement(new { GridId="different/ship",SeatId="different/ship/seat",SeatOccupied=true });
        Receive(next,"Connected");
        Require(Selected.Id=="Radar" && rates().GetProperty("FpsRadarMeters").GetInt32()==0,"Seat change lost profile.");
        layout.AutoOnFoot=false;
        Receive(foot,"Connected");
        Require(Selected.Id=="Radar","Disabled automatic switch still triggered.");
        Idle();
        // Restore the profile preference before the next real tab selection saves it.
        layout.AutoOnFoot=true;
        SelectTab(layout.Tabs.Single(t=>t.Id=="Building"));
        Require(buildingTimer.IsEnabled && rates().GetProperty("FpsRadarMeters").GetInt32()==0 && displays.Count==0,
            "Building started an unrelated data feed.");
        var liveBoard=buildingBoards.Single();
        liveBoard.Display(BuildingPreview.Rows,4,2,true);
        liveBoard.Message("Sample",false);
        liveBoard.SampleLibrary();
        Idle();
        Snapshot(this,path+"-BuildingSide");
        Receive(next,"Connected");
        Require(Selected.Id=="Building" && buildingBoards.Single().SlotCount==0 && !buildingBoards.Single().HasCatalog &&
            toolbarSeat.Length>0,"Stale FPS buttons in a seat.");
        var waitingBoard=buildingBoards.Single();
        var waitingGrid=(Grid)waitingBoard.View.Content;
        var originalMessage=waitingGrid.Children[0];
        buildingSource=(123,Guid.NewGuid(),toolbarSeat);
        for(int poll=0;poll<5;poll++) ResetBoard(WaitingForToolbar,keepSource:true);
        Require(buildingSource!=null && ReferenceEquals(originalMessage,waitingGrid.Children[0]) && !buildingActive,
            "Repeated toolbar waits rebuilt the message or lost the seat.");
        ResetBoard(WaitingForToolbar);
        waitingBoard.Display(BuildingPreview.Rows,2,0,true);
        Receive(foot,"Connected");
        Require(Selected.Id=="Building" && buildingBoards.Single().SlotCount==0 && toolbarSeat.Length==0,"Stale seat buttons on foot.");
        liveBoard=buildingBoards.Single();
        liveBoard.Display(BuildingPreview.Rows,4,2,true);
        WindowState=WindowState.Minimized;
        Idle();
        Require(!buildingTimer.IsEnabled && liveBoard.SlotCount==0,"Hidden toolbar still active.");
        WindowState=WindowState.Normal;
        SelectTab(layout.Tabs.Single(t=>t.Id=="Radar"));
        Require(!buildingTimer.IsEnabled && buildingBoards.Count==0,"Toolbar survived a tab switch.");
        Require(layout.AutoOnFoot && layout.FootTarget?.Name=="Survey","Building changed the automatic on-foot tab.");
        Receive(live,"Connected");
    }
}

internal sealed partial class BuildingBoard
{
    internal void CheckModIcons(Action snapshot)
    {
        // Invented test tiles. A PNG in a package, an overlay and a named
        // fallback must all work without any preinstalled mod or game assets.
        var original=rows!;
        var sample=original.Select(r=>r.ToArray()).ToArray();
        byte[] pixels=new byte[32*32*4];
        for (int i=0;i<32*32;i++)
        {
            int x=i%32,y=i/32;
            if (Math.Abs(x-16)+Math.Abs(y-16) is >14 or <8) continue;
            pixels[i*4]=225; pixels[i*4+1]=230; pixels[i*4+2]=60; pixels[i*4+3]=255;
        }
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32,32,96,96,PixelFormats.Bgra32,null,pixels,128)));
        using var png=new MemoryStream();
        encoder.Save(png);
        png.Position=0;
        if (ToolbarFiles.OpenArtwork(png,8)!=null || ToolbarFiles.OpenArtwork(new MemoryStream([0,1,2,3]),64)!=null)
            throw new InvalidDataException("Invalid packaged artwork was accepted.");
        png.Position=0;
        string packaged;
        using (var art=ToolbarFiles.OpenArtwork(png,1024*1024) ?? throw new InvalidDataException("No staged mod PNG."))
        using (var bad=ToolbarFiles.OpenArtwork(new MemoryStream([0x89,0x50,0x4e,0x47,0]),1024)!)
        {
            packaged=art.Name;
            var choices=Enumerable.Range(1,7).Select(i=>new BuildingVariant(Guid.NewGuid(),"Survey probe "+i,
                i==2 ? null : packaged,i+" m")).ToArray();
            sample[6][7]=new("Survey probe",packaged,[],false,choices);
            sample[6][8]=new("Core sampler",bad.Name,[packaged],false);
            sample[7][7]=new("Rig controller",null,[],false);
            sample[7][8]=new("Scanner",packaged,[packaged],false,IsGroup:true);
            Display(sample,6,8,true);
            Host.UpdateLayout();
            Button Slot(int row,int col)=>cells.Single(c=>c.Page==row && c.Slot==col).Button;
            Grid Layers(int row,int col)=>((Grid)Slot(row,col).Content).Children.OfType<Grid>().Single();
            if (Layers(6,7).Children.OfType<Image>().Count()!=1 || Layers(7,8).Children.OfType<Image>().Count()!=2 ||
                !((Grid)Slot(7,8).Content).Children.OfType<TextBlock>().Any(t=>t.Text=="+") ||
                ((Grid)Slot(6,8).Content).Children.OfType<TextBlock>().Any(t=>t.Text=="+") ||
                Layers(6,8).Children.OfType<TextBlock>().Single().Text!="Core sampler" ||
                Layers(7,7).Children.OfType<TextBlock>().Single().Text!="Rig controller" ||
                !Slot(6,8).IsEnabled || Caption.Text!="Core sampler")
                throw new InvalidDataException("Mod toolbar icon or label priority failed.");
            Slot(7,7).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Caption.Text!="Rig controller") throw new InvalidDataException("No action for a missing icon.");
            var button=Slot(6,7);
            StartPress(button,6,7,sample[6][7],null,SourceBounds(button).TopLeft);
            OpenFlyout();
            if (options.Count!=7 || options.Select(o=>o.Bounds.X).Distinct().Count()!=2)
                throw new InvalidDataException("Expected a two-column mod group.");
            var box=options[1].Bounds;
            var point=new System.Windows.Point(box.X+10,box.Y+10);
            Track(point);
            snapshot();
            Release(point);
            if (!Caption.Text.Contains("Survey probe 2")) throw new InvalidDataException("Could not choose an iconless variant.");
        }
        if (File.Exists(packaged)) throw new InvalidDataException("Mod image survived disposal.");
        Display(original,1,0,true);
    }

    internal bool HasCatalog=>catalog.Length!=0;
    internal void CheckLibrary(Action snapshot)
    {
        var original=rows!;
        Mode(false);Filter("Armor");Host.UpdateLayout();
        int index=Array.FindIndex(visible,e=>e.Item.Tile.Variants is {Length:>1});
        if(index<0)throw new InvalidDataException("Missing sample library group.");
        void Begin()
        {
            var source=(Button)libraryGrid.Children[index];
            StartPress(source,-1,index,visible[index].Item.Tile,null,SourceBounds(source).TopLeft+new Vector(12,12));
        }
        Begin();OpenFlyout();
        if(options.Count<2)throw new InvalidDataException("Missing library flyout.");
        var point=options[1].Bounds.TopLeft+new Vector(10,10);
        Track(point);var label=Caption.Text;Release(point);
        if(rows!=original || label!=Caption.Text || label!=activeTool)throw new InvalidDataException("Use Tool changed a slot or lost its variant.");
        Mode(true);
        System.Windows.Point Center(int slot)
        {
            var box=SourceBounds(cells.Single(c=>c.Page==1 && c.Slot==slot).Button);
            return new(box.Left+box.Width/2,box.Top+box.Height/2);
        }
        foreach(var cancel in new[]{new System.Windows.Point(-1,-1),Center(9)})
        {
            Begin();Track(cancel);Release(cancel);
            if(rows!=original || overlay.IsVisible)throw new InvalidDataException("Invalid drop was accepted.");
        }
        var target=Center(3);
        Begin();Track(target);snapshot();Release(target);
        if(rows==null || rows[1][3]!=visible[index].Item.Tile || !undo.IsEnabled ||
            rows.SelectMany(r=>r).Zip(original.SelectMany(r=>r)).Count(pair=>pair.First!=pair.Second)!=1)
            throw new InvalidDataException("Expected exactly one slot change.");
        undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(rows!=original || undo.IsEnabled)throw new InvalidDataException("Toolbar undo failed.");
        Filter("All");Mode(false);
    }

    internal void CheckGesture(Action snapshot)
    {
        foreach(var size in new[]{new Size(480,330),new Size(1360,510),new Size(2460,640)})
        for (int p=0;p<9;p++)
        foreach(int count in new[]{2,3,6,14})
        foreach(double x in new[]{2.0,size.Width-94})
        {
            double h=size.Height/9;
            var source=new Rect(x,p*h+2,92,h-4);
            var boxes=StackBounds(source,size,count,p,9);
            if(boxes.Length!=count || boxes.Any(b=>b.Left<4 || b.Right>size.Width-4 || b.Top<4 || b.Bottom>size.Height-4 ||
                (p<4 ? b.Top<=source.Bottom : b.Bottom>=source.Top)))
                throw new InvalidDataException("Flyout direction or bounds failed.");
        }
        var cell=cells.Single(c=>c.Page==1 && c.Slot==1);
        var location=SourceBounds(cell.Button);
        var origin=new System.Windows.Point(location.Left+10,location.Top+10);
        void Begin()
        {
            StartPress(cell.Button,cell.Page,cell.Slot,rows![1][1],null,origin);
            OpenFlyout();
            if (options.Count!=3) throw new InvalidDataException("Missing flyout choices.");
        }
        System.Windows.Point Center(int i)=>new(options[i].Bounds.Left+10,options[i].Bounds.Top+12);
        Begin();
        var prior=last;
        Track(Center(0));
        if(!Caption.Text.Contains("0.25 m")) throw new InvalidDataException("Missing variant label.");
        Track(Center(1));
        if(!Caption.Text.Contains("0.5 m") || prior!=last) throw new InvalidDataException("Slide activated a tile.");
        snapshot();
        Release(origin);
        if(last!=prior || overlay.IsVisible) throw new InvalidDataException("Release outside did not cancel.");
        Begin();
        Release(Center(1));
        if (last is not { Page:1,Slot:1 } || !Caption.Text.Contains("0.5 m") || overlay.IsVisible)
            throw new InvalidDataException("Release did not apply the highlighted variant.");
    }
}

internal sealed partial class MfdDisplayWindow
{
    internal void CheckDefaultView(bool docking,bool checkRestore=false)
    {
        const string seat="demo/1/seat";
        if (checkRestore && (settings.DockingCamera==null || settings.DockingCamera!=TopoViews.PanelDockingBySeat[seat]))
            throw new InvalidDataException("Rebuilt docking tile lost its seat default.");
        Refresh(FlightPanelSample.Frame(0,"Radar"),"Connected");
        SetDockingViewRange(20);
        var sample=FlightPanelSample.Terrain;
        RefreshGroundRadar("demo/1",docking ? sample : sample with { Docking=null },DateTimeOffset.UtcNow);
        var content=(DockPanel)GroundRadarContent();
        var save=content.Children.OfType<WrapPanel>().SelectMany(row=>row.Children.OfType<Button>())
            .Single(b=>Equals(b.Content,"Set Default View"));
        if (!save.IsEnabled || groundRadar.IsDockingCameraActive!=docking)
            throw new InvalidDataException("Default view action is unavailable for the active camera.");
        if (docking) groundRadar.MoveDockingCamera(.4,-.2);
        else groundRadar.MoveTopoOrbit(.25,-.1);
        groundRadar.ZoomCamera(120);
        var camera=groundRadar.DockingCamera;
        var orbit=groundRadar.Orbit;
        save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (!docking && (TopoViews.Default!=orbit || TopoViews.ForGrid("demo/new")!=orbit))
            throw new InvalidDataException("Topo default did not carry over to a new grid.");
        if (!docking) return;
        groundRadar.MoveDockingCamera(.2,.3);
        groundRadar.ResetDockingCamera();
        if (settings.DockingCamera!=camera || groundRadar.DockingCamera!=camera ||
            (panelHost!=null && TopoViews.PanelDockingBySeat[seat]!=camera))
            throw new InvalidDataException("Docking camera did not return to its saved view.");
    }

    internal void CheckDamageContinuity(JsonElement complete,JsonElement partial)
    {
        void CheckHeld(bool expected)
        {
            if ((damageHoldNotice.Parent==damageBody && pageContent.Content==damagePanel)!=expected)
                throw new InvalidDataException("Incorrect last-complete damage scan notice.");
        }
        CheckHeld(true);
        Refresh(complete,"Connected");
        CheckHeld(false);
        // Older plugins have rows but no 3D bounds. Never substitute the demo ship for a live grid.
        var old=JsonSerializer.SerializeToNode(complete)!.AsObject();
        old.Remove("HullCells");
        old["Top"]=new JsonArray("121","010");
        old["Side"]=new JsonArray("210");
        Refresh(JsonSerializer.SerializeToElement(old),"Connected");
        if (damageViews?.Parent!=null || !damageBody.Children.OfType<UniformGrid>().Any(g=>g.Children.Count==2))
            throw new InvalidDataException("Legacy Damage projections are missing or show a stale hull.");
        var repaired=JsonSerializer.SerializeToNode(complete)!.AsObject();
        repaired["HullCells"]=new JsonArray(0,0,0,0,0,0,1, 1,0,0,1,0,0,3);
        repaired["Blocks"]=1;
        repaired["Damaged"]=0;
        repaired["Missing"]=1;
        repaired["Damage"]=new JsonArray();
        Refresh(JsonSerializer.SerializeToElement(repaired),"Connected");
        if(damageViews?.Parent!=damageBody || damageViews.Top.Markers.Length!=1 ||
            damageViews.Top.Markers[0].Brush!=Red || damageViews.Side.Markers[0].Brush!=Red)
            throw new InvalidDataException("Damage views did not restore the recently missing marker.");
        Refresh(complete,"Connected");
        Refresh(partial,"Connected");
        lastDamageAt-=3000;
        Refresh(partial,"Connected");
        if (pageContent.Content is not TextBlock { Text:"Waiting for a complete damage scan" })
            throw new InvalidDataException("An expired hull scan still appeared current.");
        Refresh(complete,"Connected");
        var different=JsonSerializer.SerializeToNode(partial)!.AsObject();
        different["SeatId"]="demo/2/seat";
        different["GridId"]="demo/2";
        Refresh(JsonSerializer.SerializeToElement(different),"Connected");
        if (pageContent.Content==damagePanel)
            throw new InvalidDataException("Damage carried into a different grid.");
        Refresh(complete,"Connected");
        CheckHeld(false);
    }
}

internal sealed partial class FpsRadarWindow
{
    internal static void CheckPanelReader(string folder)
    {
        // Check the actual reader and canvas on a local fixture with no game process.
        var settings=new FpsSettings {Range=20};
        var sample=new RadarSample(7,DateTimeOffset.UtcNow,20,false,[],[]);
        var block=new RadarBlock("Assemblers",[new(1,2,3)]);
        var first=sample with { Blocks=[block] };
        var repeated=JsonSerializer.SerializeToElement(first).Deserialize<RadarSample>()!
            with { CapturedUtc=first.CapturedUtc.AddMilliseconds(16) };
        if (!RadarCanvas.SameStationaryFrame(first,repeated) ||
            RadarCanvas.SameStationaryFrame(first,repeated with { Blocks=[block with { Damaged=true }] }) ||
            RadarCanvas.SameStationaryFrame(first,repeated with { Blocks=[block with { Corners=[new(2,2,3)] }] }) ||
            RadarCanvas.SameStationaryFrame(first,repeated with { WalkingSpeed=1 }))
            throw new InvalidDataException("FPS scene reuse missed a change to damage, geometry or movement.");
        File.WriteAllText(Path.Combine(folder,"fps-radar.json"),JsonSerializer.Serialize(sample));
        var feed=ReadForPanel(settings,folder,7);
        try
        {
            var deadline=Environment.TickCount64+4500;
            while (feed.sample==null && Environment.TickCount64<deadline)
            {
                Thread.Sleep(5);
                feed.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            }
            if (feed.sample?.ProcessId!=7 || !feed.Streaming || feed.IsVisible)
                throw new InvalidDataException("FPS panel reader failed to acquire the on-foot scan.");
        }
        finally { feed.TelemetryProcess=null; feed.Close(); }
        if (feed.Streaming || feed.timer.IsEnabled || feed.watcher!=null)
            throw new InvalidDataException("FPS panel reader outlived its consumer.");
    }
}

internal partial class FlightPanelOptions
{
    internal void ApplyForTest()=>ApplyClick(this,new());
}
