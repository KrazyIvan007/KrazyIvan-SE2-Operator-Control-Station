using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ocs.Lcd;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    internal static void CheckLcdImages(Action<Window, string> render)
    {
        var directory = Directory.CreateTempSubdirectory("OCS-LCD-");
        string root = directory.FullName;
        string command = Path.Combine(root, "grid.control-panel-command.json");
        var state = new GridManagementView();
        var w = new GridControlPanelWindow(command, state, () => {})
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -3300, Top = 20,
            WindowStartupLocation = WindowStartupLocation.Manual, Width = 1180, Height = 700
        };
        try
        {
            w.Show();
            var tabs = w.managementTabs;
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "LCD Images"));
            w.UpdateLayout();
            int saved = state.Tab;
            if (saved != 4 || w.gridPagesById[5].Content != w.lcdVideos ||
                w.gridPagesById[6].Content != w.lcdLogic || w.gridPagesById[7].Content != w.audioPanel)
                throw new InvalidDataException("Menu order changed a saved LCD or audio page number.");
            tabs.SelectedIndex = 0;
            w.RestoreView(new GridManagementView { Tab = saved });
            w.UpdateLayout();
            var page = w.lcdImages;
            if (!page.IsVisible || w.RemotePanelVisible || w.remoteTimer.IsEnabled || ((FrameworkElement)tabs.Tag).IsVisible)
                throw new InvalidDataException("The LCD page did not restore independently of the Control Panel.");
            page.CheckLibrary(root, name => render(w, name));
            var frame = JsonSerializer.SerializeToElement(new
            {
                Ship = "Ironstead I", GridId = "grid", Seat = "Control Seat", SeatId = "seat",
                ControlPanel = new Report("grid","seat", [
                    new Equipment("bridge","Bridge status","LCD",null, Settings: [
                        new BlockSetting("lcd-0-text","Left Text","",null,null,null,null,SurfaceWidth:1024,SurfaceHeight:512,SupportsLocalImages:true),
                        new BlockSetting("lcd-1-text","Right Text","",null,null,null,null,SurfaceWidth:512,SurfaceHeight:512),
                        new BlockSetting("lcd-2-text","Unknown Text","",null,null,null,null)])], [], null,null)
            });
            w.Refresh(frame, "Connected", 19);
            if (page.Screens.Items.Count != 2 || page.Prepare.IsEnabled)
                throw new InvalidDataException("Choose a sized LCD before preparing an image.");
            page.Screens.SelectedIndex = 0;
            w.Refresh(frame, "Connected", 19);
            if (page.Screens.SelectedItem is not LcdTarget { Width:1024, Height:512, Block:"bridge" } || !page.Prepare.IsEnabled)
                throw new InvalidDataException("LCD selection did not survive telemetry.");
            render(w,"library");
            page.RenderLibraryExample(() => render(w,"guide"));
            bool opened = false;
            Exception? failure = null;
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var editor = w.OwnedWindows.OfType<LcdImageEditor>().SingleOrDefault();
                if (editor == null) return;
                try
                {
                    editor.CheckLoadedImage(Path.Combine(root, "Hangar displays", "Operations.png"),1);
                    render(editor, "editor");
                    opened = true;
                }
                catch (Exception ex) { failure = ex; }
                finally { editor.Close(); }
            }));
            page.Prepare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!opened) throw new InvalidDataException("The selected image did not open in the LCD editor.",failure);
            page.WaitForImages(3);
            tabs.SelectedIndex = 0;
            var aspect = new BlockSetting("lcd-0-aspect", "LCD 1 (LCD Panel) preserve aspect ratio", "Off",
                ["On", "Off"], null, null, null);
            var lcd = new Equipment("screen", "LCD Square 2.5 m", "LCD", null, Enabled: true, Settings: [aspect]);
            var fixture = JsonSerializer.SerializeToElement(new
            {
                Ship = "Ironstead I", GridId = "grid", Seat = "Control Seat", SeatId = "seat",
                ControlPanel = new Report("grid", "seat", [lcd], [], null, null)
            });
            w.Refresh(fixture, "Connected", 19);
            w.equipment.SelectedIndex = 0;
            w.UpdateLayout();
            var choices = w.controls.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>()).ToArray();
            var active = choices.Where(System.Windows.Controls.Primitives.Selector.GetIsSelected).ToArray();
            if (choices.Length != 4 || active.Length != 2 || active.Any(b => b.IsEnabled) ||
                !Equals(active[0].Content, "On") || !Equals(active[1].Content, "Off") ||
                choices.Count(b => b.IsEnabled) != 2)
                throw new InvalidDataException("Power and LCD highlighting must follow the reported values.");
            render(w, "settings");
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "OCS-LCDs"));
            w.UpdateLayout();
            w.lcdLogic.CheckLayout(() => render(w,"logic"));
            w.lcdLogic.CheckSources(render);
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "LCD Videos"));
            w.UpdateLayout();
            w.lcdVideos.CheckVideo(root,() => render(w, "video"));
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "Audio Panel"));
            w.UpdateLayout();
            w.audioPanel.CheckAudio(root, () => render(w, "audio"));
            w.SelectDockingManager();
            w.UpdateLayout();
            w.CheckDockingManager(() => render(w,"docking-manager"));
            tabs.SelectedIndex = 0;
            var mixed = new StackPanel();
            w.AddBlockSetting(aspect, [aspect, aspect with { Value = "On" }], ["a","b"], true, mixed);
            if (mixed.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Any(b =>
                !b.IsEnabled || System.Windows.Controls.Primitives.Selector.GetIsSelected(b)))
                throw new InvalidDataException("A mixed selection highlighted one of its choices.");
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "LCD Images"));
            w.Refresh(frame, "Connected", 19);
            w.Width = 640;
            w.Height = 470;
            w.UpdateLayout();
            render(w,"compact");
            w.Refresh(null, "Disconnected");
            if (page.Screens.Items.Count != 0 || page.Prepare.IsEnabled || File.Exists(command))
                throw new InvalidDataException("LCD library retained a stale target or sent a command.");
        }
        finally
        {
            w.Close();
            directory.Delete(true);
        }
    }
}

internal partial class LcdVideosPage
{
    internal void CheckVideo(string root,Action render)
    {
        // Let WPF finish the tab's Loaded callback before installing a simulated feed.
        Pump(60);
        var target = new LogicScreen("display","Cockpit · LCD 1",null,512,512,"bridge",0,null);
        var frame = JsonSerializer.SerializeToElement(new { CockpitStreams = new LogicFrame("test",[target],null,null,null) });
        Refresh(frame,Path.Combine(root,"stream.json"));
        Screen.SelectedIndex = 0;
        if (Apply.IsEnabled || Target == null) throw new InvalidDataException("Video requires a file and screen.");
        static void Pump(int ms)
        {
            var loop = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_,_) => loop.Continue = false;
            timer.Start();
            try { Dispatcher.PushFrame(loop); } finally { timer.Stop(); }
        }
        if (Environment.GetEnvironmentVariable("OCS_CHECK_VIDEO") is { Length: >0 } clip)
        {
            Import([clip]);
            for (int i=0;!opened && i<100;i++) Pump(55);
            if (player == null || !opened || !Apply.IsEnabled) throw new InvalidDataException($"Video preview failed. Open {opened}, context {feed?.Context}, target {Target?.Id}. " + Notice.Text);
            Fps.SelectedItem = 24;
            if ((int?)Fps.SelectedItem != 24) throw new InvalidDataException("Missing 24 fps option.");
            var folder = Path.Combine(root,"VideoTest");
            var task = Task.Run(()=>Prepare(clip,0,24,96,target,false,folder,CancellationToken.None));
            while (!task.IsCompleted) Pump(25);
            var ids = task.GetAwaiter().GetResult();
            var movie = new Ocs.Lcd.LcdVideoLoop(24, ids);
            if (ids.Distinct().Count()!=96 || Ocs.Lcd.LcdVideoLoop.Load(folder,movie.Id) is not { Rate:24 } saved ||
                !saved.Frames.SequenceEqual(ids) || !File.ReadAllBytes(Path.Combine(folder,$"{movie.Id:N}.dds"))
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(folder,"Frames",ids[0]+".dds"))))
                throw new InvalidDataException("Video frame order or poster mismatch.");
        }
        render();
        Refresh(null,path);
        if (Target != null || Apply.IsEnabled || File.Exists(path)) throw new InvalidDataException("Unexpected video command.");
    }
}

internal partial class LcdLogicPage
{
    internal void CheckSources(Action<Window, string> render)
    {
        CheckBlockNames(render);
        var batteries = Demo["Battery"].Devices!;
        var group = new LcdScope("SE2 group","main bank");
        var picks = new LcdScope("Pick blocks", Picks:[batteries[0].Block, batteries[2].Block]);
        var reserve = new LcdScope("Name contains","reserve");
        var lowest = new LcdScope(Metric:"Lowest charge");
        var stock = new LcdScope(Metric:"Shortage", Item:"Steel Plate", Target:100);
        LcdLine[] chosen =
        [
            new("Battery", "Main", Bar:true, Scope:group),
            new("Battery", "Selected", Scope:picks),
            new("Battery", "Weakest", Condition:"Alert below",Limit:40,Bar:true,Scope:lowest),
            new("Battery", "Backup", Scope:reserve with { Metric="Time to full or empty" }),
            new("Stock target", "", Bar:true, Scope:stock)
        ];
        var layout = JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(new LcdLayout("Supply",chosen)))!;
        var rows = layout.Render(Demo,16);
        if (!layout.Valid() || !layout.Pages().Contains("LCD:Battery") || !layout.Pages().Contains("LCD:Cargo") ||
            !rows[0].Text.EndsWith("87.5%") || !rows[1].Text.EndsWith("85.5%") ||
            !rows[2].Text.Contains("Reserve  38%") || !rows[2].Warning || rows[2].Gauge?.StartsWith('\n') != true ||
            !rows[3].Text.Contains("12h 24m") || !rows[4].Text.Contains("50 short") || rows[4].Fill != .5 ||
            !LcdLayout.NativeText(rows).Contains("Reserve") ||
            !picks.Resolve("Battery",batteries[..2]).Single().Value.Contains("Check selected") ||
            !group.Resolve("Battery",null).Single().Value.Contains("unavailable") ||
            (stock with {Target=0}).Valid("Stock target") || (picks with {Picks=[]}).Valid("Battery") ||
            (picks with {Picks=[batteries[0].Block,batteries[0].Block]}).Valid("Battery"))
            throw new InvalidDataException("Filtered LCD readings, validation or serialization failed. " + LcdLayout.NativeText(rows));
        var exceptions = new LcdLayout("Check", [new("Open doors", "", Scope:new(Metric:"Open or moving")),
            new("Thrusters","",Scope:new(Metric:"Offline only")), new("Repair list","Damage"), new("Docking list","Ports")]);
        var fixture = new Dictionary<string,LcdReading>(Demo)
        {
            ["Open doors"] = new("1 open", Devices: [Demo["Open doors"].Devices![0],
                new(new("Airlock","1,2,3"),[],0,0,State:"Open")]),
            ["Repair list"] = new("2 damaged", Details:["2 x Lamp"], Warning:true)
        };
        var reports = exceptions.Render(fixture, 32);
        if (!exceptions.Valid() || reports.Length != 7 || reports[0].Text != "! Airlock  Open" ||
            reports[1].Text != "All working" || !reports[2].Warning || reports[3].Text != "2 x Lamp" ||
            !reports[5].Text.Contains("Survey ship"))
            throw new InvalidDataException("Exception, repair or docking list failed.");
        fixture["Repair list"] = new("30 damaged", Details:Enumerable.Repeat("Lamp",30).ToArray());
        var overflow = exceptions.Render(fixture,32);
        if (overflow.Length != LcdLayout.MaxLines || !overflow[^1].Text.StartsWith("+ 13 more"))
            throw new InvalidDataException("The LCD row limit omitted readings silently.");
        var eta = new LcdScope(Metric:"Time to full or empty");
        if (eta.Resolve("Hydrogen",Demo["Hydrogen"].Devices).Single().Value != "Empty in 6 min" ||
            eta.Resolve("Oxygen",Demo["Oxygen"].Devices).Single().Value != "Full in <1 min" ||
            eta.Resolve("Battery",[batteries[0]]).Single().Value != "Empty in 19h 0m" ||
            eta.Resolve("Battery",[batteries[0] with { Unit="unknown" }]).Single().Value != "Time N/A" ||
            (group with {Metric="Net flow"}).Resolve("Battery", batteries).Single().Value != "main bank  ·  -750 kW")
            throw new InvalidDataException("SE2 energy or gas flow conversion failed.");
        var duplicate = batteries[1] with { Block = new(batteries[0].Block.Name,"8,2,4") };
        var single = picks with { Picks = [duplicate.Block] };
        if (single.Resolve("Battery", [batteries[0],duplicate]).Single().Percent != 80 ||
            group.Resolve("Battery",[batteries[0],duplicate]).Single().Percent != 87.5)
            throw new InvalidDataException("Two batteries with the same name were confused.");
        var alerts = new LcdLayout("Low", [new("Battery","",Condition:"Only below",Limit:40,Scope:new(Separate:true))]);
        if (!alerts.Render(Demo,32).Single().Text.Contains("Reserve") ||
            alerts.Render(Demo,32).Single().Warning != true)
            throw new InvalidDataException("Per-battery threshold failed.");
        var picker = new LcdSourceWindow(chosen[1], batteries, false)
        { ShowActivated=false, ShowInTaskbar=false, Left=-3300, Top=20, WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            picker.Show();
            picker.UpdateLayout();
            if (!picker.Accept.IsEnabled || !picker.Result.Text.Contains("85.5%")) throw new InvalidDataException("LCD picks did not reload.");
            render(picker,"sources");
            picker.Filter.Text = "reserve";
            if (picker.Rows.Children.Count != 1 || picker.Selection?.Picks?.Length != 2)
                throw new InvalidDataException("Searching discarded a previously checked device.");
            picker.Mode.SelectedItem = "Name contains";
            picker.Filter.Text = "bank";
            picker.Separate.IsChecked = true;
            picker.Metric.SelectedItem = "Stored / capacity";
            if (!picker.Accept.IsEnabled || !picker.Result.Text.Contains("Starboard bank") || picker.Result.Text.Contains("Reserve"))
                throw new InvalidDataException("Name filters did not update the per-block preview.");
            picker.Mode.SelectedItem = "SE2 group";
            picker.Group.SelectedItem = "Main bank";
            picker.Metric.SelectedItem = "Lowest charge";
            if (picker.Selection?.Separate != false || !picker.Result.Text.Contains("Starboard bank  80%"))
                throw new InvalidDataException("Weakest group member was incorrect.");
        }
        finally { picker.Close(); }
        var cargo = new LcdSourceWindow(chosen[4], Demo["Cargo"].Devices, false)
        { ShowActivated=false, ShowInTaskbar=false, Left=-3300, Top=20, WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            cargo.Show();
            cargo.UpdateLayout();
            render(cargo,"stock");
            cargo.Target.Text = "0";
            if (cargo.Accept.IsEnabled) throw new InvalidDataException("Invalid stock target accepted.");
        }
        finally { cargo.Close(); }
        CheckStorageSources(render);
        CheckCommandGuide(render);
        CheckReportOptions(render);
        var original = Layout();
        LoadLayout(layout);
        Refresh(JsonSerializer.SerializeToElement(new { CockpitStreams = new LogicFrame("sample",
            [new("display","Supply · LCD 1",null,512,512,"bridge",0,null)],null,null,Demo) }));
        Screen.SelectedIndex = 0;
        Order.SelectedIndex = 2;
        Mode.SelectedIndex = 1;
        UpdateLayout();
        render(Window.GetWindow(this),"supply");
        Mode.SelectedIndex = 0;
        Refresh(null);
        LoadLayout(original);
    }

    private void CheckCommandGuide(Action<Window,string> render)
    {
        var original = Layout();
        var now = new DateTime(2026, 12, 18, 23, 59, 45);
        var clock = new LcdLayout("Clock", [
            new("Centered text","Crew"), new("Right text","Bay 3"),
            new("Countdown","2026-12-19 00:01"), new("Date and time",""),
            new("Time",""), new("Scrolling text","ABCDEFGHIJKLMNOPQRST")]);
        var testRows = clock.Render(Demo,12,now);
        if (!clock.Valid() || testRows[2].Text != "00:01:15" || testRows[3].Text != "2026-12-18 23:59" ||
            testRows[4].Text != "23:59:45" || testRows[5].Text == clock.Render(Demo,12,now.AddSeconds(1))[5].Text ||
            clock.Render(Demo,12,now.AddMinutes(2))[2].Text != "00:00:00" ||
            !LcdLayout.NativeText(testRows,12).StartsWith(new string('\u00a0',4) + "Crew") ||
            (clock with { Lines = [new("Countdown", "2026-02-31 22:59")] }).Valid())
            throw new InvalidDataException("LCD date, countdown, alignment or scroll failed.");

        var mirror = new LcdLayout("Message", [new("Mirror LCD text","", Mirror:new("Workshop","source"))]);
        string channel = LcdLayout.MirrorPrefix + "source";
        var inputs = new Dictionary<string,LcdReading> { [channel] = LcdLayout.MirrorReading("Workshop","Signal\n*Waypoint*") };
        if (!mirror.Valid() || !mirror.Pages().Contains(channel) || mirror.Render(inputs,30).Length != 2 ||
            !LcdLayout.NativeText(mirror.Render(inputs,30)).Contains("\\*Waypoint\\*") ||
            (mirror with { Lines = [new("Mirror LCD text","")] }).Valid() ||
            LcdScope.Default("Item capacity").Resolve("Item capacity", Demo["Item capacity"].Devices).Single().Percent != 40)
            throw new InvalidDataException("LCD mirror or item estimate failed.");
        LoadLayout(new("Copy",[new("Mirror LCD text","")]));
        Refresh(JsonSerializer.SerializeToElement(new { CockpitStreams = new LogicFrame("sample",
            [new("dest","Bridge",null,512,512,"seat",0,null),new("source","Workshop",null,512,512,"block",0,null),
             new("used","Managed","Radar",512,512,"seat",1,null)],null,null,inputs) }));
        Screen.SelectedIndex = 0;
        if (MirrorSource.Items.Count != 1 || Apply.IsEnabled) throw new InvalidDataException("Unsafe mirror source list.");
        MirrorSource.SelectedIndex = 0;
        if (!Apply.IsEnabled || output.Length != 2) throw new InvalidDataException("Source LCD preview unavailable.");
        Screen.SelectedIndex = 1;
        if (Apply.IsEnabled || Copy.IsEnabled) throw new InvalidDataException("A panel could mirror itself.");
        Refresh(null);
        LoadLayout(original);
        var instruments = new LcdLayout("Instruments", [
            new("Production","Factory",Bar:true), new("Seat occupancy","Seats",Bar:true),
            new("Working blocks","Offline", Scope:new(Metric:"Offline only")),
            new("Enabled blocks","", Scope:new(Metric:"Disabled only")),
            new("Mechanisms","",Scope:new("Name contains","Rotor", Metric:"Details")),
            new("Speed","Speed"), new("GPS distance","Home"), new("All inventories","Hold",Bar:true),
            new("Top consumers","Load")]);
        var sample = JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(instruments))!;
        var pages = sample.Pages().ToHashSet();
        var result = sample.Render(Demo,36);
        if (!sample.Valid() || !pages.IsSupersetOf(["LCD:Production","LCD:Seat occupancy","LCD:Working blocks",
            "LCD:Enabled blocks","LCD:Mechanisms","LCD Motion","LCD GPS distance","LCD All inventories","LCD Top consumers","LCD Power","Systems"]) ||
            result[0].Fill != .5 || result[1].Fill != .5 || !result[2].Text.Contains("Beacon") ||
            !result[3].Text.EndsWith("Disabled") || !result[4].Text.Contains("42°") ||
            !result[6].Text.EndsWith("km") || result[7].Fill != .49 || !result[^1].Text.Contains("Assembler"))
            throw new InvalidDataException("LCD telemetry demand or output failed. " + LcdLayout.NativeText(result));
        var distance = new LcdLayout("Destination", [new("GPS distance", "Home")]);
        var home = Demo["GPS distance"].Devices![0];
        if (distance.Render(new Dictionary<string,LcdReading> { ["GPS distance"] = new("",Devices:[home,home]) },18)[0].Text != "Duplicate GPS name" ||
            distance.Render(new Dictionary<string,LcdReading> { ["GPS distance"] = new("", Devices:[]) },18)[0].Text != "Check active GPS name")
            throw new InvalidDataException("LCD displayed a missing or ambiguous GPS point.");

        if (Guide.Where(g => !g.Command.Contains('·')).Select(g => g.Command).Distinct().Count() != 48 ||
            Guide.Count(g => g.Status == FutureGame) != 5 ||
            Guide.Any(g => g.Keys.Any(key => LcdLayout.Functions.Contains(key) != g.Enabled)))
            throw new InvalidDataException("Incomplete command map or roadmap function in live registry.");
        FunctionFilter.SelectedIndex = 2;
        ShowGuide(true);
        UpdateLayout();
        if (Palette.SelectedIndex >= 0 || AddFunction.IsEnabled || GuideEntries.Children.Count != 5)
            throw new InvalidDataException("Roadmap filter should show only disabled entries.");
        foreach (var row in Palette.Items.Cast<ListBoxItem>().Where(i => i.Visibility == Visibility.Visible))
        {
            if (row.IsEnabled) throw new InvalidDataException("Roadmap item enabled.");
            Insert(Palette.Items.IndexOf(row),0);
        }
        if (Layout().Lines.Length != original.Lines.Length || Guide.Where(g => !g.Enabled)
            .Any(g => new LcdLayout("Future",[new(g.Keys[0],"")]).Valid()))
            throw new InvalidDataException("A planned command can enter an LCD layout.");
        render(Window.GetWindow(this),"roadmap");
        FunctionFilter.SelectedIndex = 0;
        FunctionSearch.Text = "ChargeTime";
        if (AddFunction.IsEnabled || GuideEntries.Children.Count != 1) throw new InvalidDataException("ChargeTime matched a battery.");
        FunctionSearch.Text = "chargesumtime";
        if (AddFunction.IsEnabled || GuideEntries.Children.Count != 1) throw new InvalidDataException("Jump drive variant not gated.");
        FunctionSearch.Text = "CargoBar";
        if (!CanAdd(Palette.SelectedIndex) || GuideEntries.Children.Count != 1 || LcdLayout.Functions[Palette.SelectedIndex] != "Cargo")
            throw new InvalidDataException("CargoBar search failed.");
        FunctionSearch.Text = "powerusedtop";
        if (!AddFunction.IsEnabled || GuideEntries.Children.Count != 1 || LcdLayout.Functions[Palette.SelectedIndex] != "Top consumers")
            throw new InvalidDataException("SE1 alias did not select the matching OCS reading.");
        Add(AddFunction,new RoutedEventArgs());
        if (Layout().Lines[^1].Function != "Top consumers" || GuideCard.IsVisible)
            throw new InvalidDataException("Adding from command guide failed.");
        FunctionSearch.Clear();
        LoadLayout(new("Engineering watch", [
            new("Centered text", "ENGINEERING", "Bold"), new("Production", "Factory", Bar:true),
            new("Seat occupancy", "Seats", Bar:true), new("Working blocks","",Scope:new(Metric:"Offline only")),
            new("Top consumers", "Top loads"), new("Speed","Speed"), new("Stopping distance","Braking")]));
        FunctionSearch.Text = "ProdCount";
        Order.SelectedIndex = 1;
        UpdateLayout();
        render(Window.GetWindow(this),"engineering");
        FunctionSearch.Clear();
        LoadLayout(original);
    }

    private void CheckReportOptions(Action<Window,string> render)
    {
        var goals=new LcdScope(Metric:"Shortage",Options:new(Goals:[new("Steel Plate",75),new("Ice",30),new("Motor",8)]));
        var panel=new LcdLayout("Supplies",[new("Stock quotas","",Bar:true,Scope:goals)]);
        var copy=JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(panel))!;
        var results=copy.Render(Demo,32);
        if (!copy.Valid() || results.Length!=2 || !results[0].Text.Contains("25 short") ||
            results[0].Fill is not (>0.66 and <0.67) || !results[1].Text.Contains("8 short") ||
            !copy.Pages().Contains("LCD quotas") || (goals with { Options=new(Goals:[new("A",3),new("a",2)]) }).Valid("Stock quotas"))
            throw new InvalidDataException("Quota aggregation, validation or report demand failed.");
        var loads=Demo["Power flow"].Devices;
        var top=new LcdScope(Metric:"Highest loads",Options:new(Limit:1));
        if (!top.Resolve("Top consumers",loads).Single().Value.Contains("Refinery") ||
            !(top with {Mode="Name contains",Filter="Battery"}).Resolve("Top consumers",loads).Single().Value.Contains("30") ||
            (top with {Options=new(Limit:25)}).Valid("Top consumers")) throw new InvalidDataException("Power filter or limit failed.");
        var work=LcdScope.Default("Build integrity") with {Metric="Incomplete only"};
        if(work.Resolve("Build integrity",Demo["Build integrity"].Devices).Single().Percent!=40)
            throw new InvalidDataException("Construction filter failed");
        var flag=LcdScope.Default("Switch property") with {Options=new(Match:"enabled",On:"Online",Off:"Offline")};
        if(!flag.Resolve("Switch property",Demo["Block details"].Devices).Single().Value.EndsWith("Online"))
            throw new InvalidDataException("Boolean text failed");
        var pos=new LcdLayout("Range",[new("LCD to GPS","Home"),new("Block to GPS","",Scope:LcdScope.Default("Block to GPS") with {Options=new(Match:"Home")})]);
        if(!pos.Valid() || !pos.Render(pos.AtPanel(Demo,new(new("Panel","id"),[],0,0,X:3,Y:4)),32)[0].Text.Contains("5 m"))
            throw new InvalidDataException("Panel GPS origin failed");
        var target=new LcdLayout("Target",[new("Power endurance","",Bar:true,Reference:76),
            new("Ship mass","",Bar:true,Reference:62800)]);
        var pasted=LcdScope.Default("Block to GPS") with {Options=new(Match:"GPS:Station:33:14:25:")};
        if (!target.Valid() || target.Render(Demo,28).Any(r=>r.Fill!=.5) || !pasted.Valid("Block to GPS") ||
            !pasted.Resolve("Block to GPS",Demo["Block position"].Devices).Single().Value.EndsWith("5 m"))
            throw new InvalidDataException("Mass and duration budget or pasted GPS failed");
        var picker=new LcdSourceWindow(panel.Lines[0],Demo["Cargo"].Devices,false)
            { ShowActivated=false,ShowInTaskbar=false,Left=-3300,Top=20,WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            picker.Show();picker.UpdateLayout();
            if (!picker.Accept.IsEnabled || picker.Selection?.Options?.Goals?.Length!=3 || !picker.Result.Text.Contains("25 short"))
                throw new InvalidDataException("Quota window failed to reload.");
            render(picker,"quotas");
        }
        finally {picker.Close();}
    }

    private void CheckStorageSources(Action<Window, string> render)
    {
        var tanks = Demo["Hydrogen"].Devices!;
        var holds = Demo["Cargo"].Devices!;
        var fuel = new LcdScope("SE2 group", "Fuel", Separate:true);
        var freight = new LcdScope(Kind:"Cargo");
        var contents = freight with { Metric="Item list" };
        var exact = new LcdScope("Pick blocks", Picks:[tanks[1].Block]);
        var cargoPick = new LcdScope("Pick blocks", Picks:[holds[1].Block], Kind:"Cargo");
        var board = new LcdLayout("Ship reserves", [
            new("Hydrogen", "Hydrogen", Bar:true, Condition:"Alert below",Limit:45,Scope:fuel),
            new("Oxygen","Cabin O2", Bar:true, Scope:new("Name contains","Cabin")),
            new("Cargo","Holds", Bar:true,Scope:freight),
            new("Free cargo","Space",Scope:cargoPick with { Metric="Room left" }),
            new("Landing gear","Gear",Bar:true,Scope:new(Metric:"Locked %"))
        ]);
        board = JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(board))!;
        var rows = board.Render(Demo,32);
        if (!board.Valid() || rows.Length != 6 || !rows[0].Text.Contains("Aft H2  40%") || !rows[0].Warning ||
            rows[1].Fill != .8 || rows[2].Fill != 1 || rows[3].Fill != .38 || !rows[4].Text.Contains(holds[1].Block.Name+"  180 kg free") ||
            rows[5].Fill != .5 || !rows[5].Text.Contains("50% locked") ||
            !board.Pages().Contains("LCD:Hydrogen") || !board.Pages().Contains("LCD:Oxygen") ||
            !board.Pages().Contains("LCD:Landing gear") || board.Pages().Contains("LCD Stock") ||
            exact.Resolve("Hydrogen", tanks).Single().Percent != 40 ||
            (exact with { Metric="Room left" }).Resolve("Hydrogen", tanks).Single().Percent != 60 ||
            new LcdScope(Metric:"Lowest fill").Resolve("Oxygen",Demo["Oxygen"].Devices).Single().Percent != 84 ||
            new LcdScope(Metric:"Fullest").Resolve("Hydrogen",tanks).Single().Percent != 80 ||
            new LcdScope(Kind:"Cargo").Valid("Hydrogen") || new LcdScope(Kind:"Unknown").Valid("Cargo"))
            throw new InvalidDataException("Tank, cargo or gear readings failed. " + LcdLayout.NativeText(rows));

        var hidden = new LcdLayout("Watch", [
            new("Landing gear","Gear",Condition:"Only above",Limit:80,Scope:new(Metric:"Unlocked only")),
            new("Cargo contents","Holds",Condition:"Only above",Limit:80,Scope:contents),
            new("Lights","Lights",Condition:"Only below",Limit:25,Scope:new(Metric:"Offline only"))]);
        if (hidden.Render(Demo,32).Single().Text != "No active alerts")
            throw new InvalidDataException("Only rules did not filter both item lists and equipment warnings.");
        var inventory = new LcdLayout("Supplies", [new("Cargo contents","Holds", Scope:contents)]);
        var listing = inventory.Render(Demo,32);
        if (!inventory.Valid() || !inventory.Pages().Contains("LCD Stock") || !inventory.Pages().Contains("LCD:Cargo") ||
            listing.Length != 3 || listing[1].Text != "Iron  220" || listing[2].Text != "Steel Plate  50" ||
            (contents with {Separate=true}).Resolve("Cargo contents",holds).Count() != 2 ||
            (contents with {Kind="Drills"}).Resolve("Cargo contents",holds).Single().Details?.Single() != "Ice  38" ||
            (cargoPick with { Metric="Stock / target", Item="Steel Plate", Target=30 }).Resolve("Stock target",holds).Single().Percent != 50 ||
            new LcdScope(Metric:"Unlocked only").Resolve("Connectors", Demo["Connectors"].Devices).Single().Value != "Bow  Unlocked" ||
            new LcdScope(Metric:"Running %").Resolve("Drills", Demo["Drills"].Devices).Single().Percent != 50)
            throw new InvalidDataException("The selected inventory or equipment filter included other blocks.");
        var picker = new LcdSourceWindow(inventory.Lines[0], holds, false)
        { ShowActivated=false, ShowInTaskbar=false, Left=-3300, Top=20, WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            picker.Show();
            picker.UpdateLayout();
            if (picker.Rows.Children.Count != 2 || picker.Result.Text.Contains("Ice") || !picker.Result.Text.Contains("Steel Plate  50"))
                throw new InvalidDataException("The cargo picker did not restore its saved category.");
            render(picker,"containers");
            picker.Kind.SelectedValue = "Drills";
            if (picker.Rows.Children.Count != 1 || !picker.Result.Text.Contains("Ice") || picker.Selection?.Kind != "Drills")
                throw new InvalidDataException("The type filter did not refresh the cargo list.");
            picker.Kind.SelectedValue = "";
            if (picker.Rows.Children.Count != 3) throw new InvalidDataException("All cargo omitted an inventory.");
        }
        finally { picker.Close(); }
        var tanksWindow = new LcdSourceWindow(board.Lines[0], tanks, false)
        { ShowActivated=false, ShowInTaskbar=false, Left=-3300, Top=20, WindowStartupLocation=WindowStartupLocation.Manual };
        try
        {
            tanksWindow.Show();
            tanksWindow.UpdateLayout();
            if (!tanksWindow.Result.Text.Contains("Port H2") || !tanksWindow.Result.Text.Contains("Aft H2"))
                throw new InvalidDataException("Saved tank groups did not restore.");
            render(tanksWindow,"tanks");
        }
        finally { tanksWindow.Close(); }
        LoadLayout(board);
        Refresh(JsonSerializer.SerializeToElement(new { CockpitStreams = new LogicFrame("sample",
            [new("display","Bridge · LCD 1",null,512,512,"bridge",0,null)],null,null,Demo) }));
        Screen.SelectedIndex = 0;
        Order.SelectedIndex = 0;
        Mode.SelectedIndex = 1;
        UpdateLayout();
        if (clipped || !Apply.IsEnabled) throw new InvalidDataException("The storage example did not fit the target screen.");
        render(Window.GetWindow(this),"reserves");
        Mode.SelectedIndex = 0;
        Refresh(null);
    }

    internal void CheckLayout(Action render)
    {
        var original = Layout();
        Move(0, 3);
        if (Layout().Lines[3].Function != "Grid name" || original.Lines[0].Function != "Grid name")
            throw new InvalidDataException("Layout edits leaked into an earlier setup.");
        Move(3, 0);
        var copy = JsonSerializer.Deserialize<LcdLayout>(JsonSerializer.Serialize(Layout()))!;
        var alert = new Dictionary<string,LcdReading>(Demo) { ["Battery"] = new("12%",12) };
        if (!copy.Valid() || copy.Render(alert,36).Count(l => l.Warning) != 1 ||
            !LcdLayout.NativeText(copy.Render(alert,36)).StartsWith("## Aster") ||
            (copy with { Lines = [new("Battery","Low", Condition:"Only below")] }).Render(Demo,36)[0].Warning)
            throw new InvalidDataException("Native LCD validation failed.");
        var target = new LogicScreen("display", "Cockpit · LCD 1", null, 512,512,"bridge",0,null);
        var frame = JsonSerializer.SerializeToElement(new { CockpitStreams = new LogicFrame("sample",[target],null,null,Demo) });
        Refresh(frame);
        Screen.SelectedIndex = 0;
        Order.SelectedIndex = 1;
        Refresh(frame);
        UpdateLayout();
        if (Target == null || !Apply.IsEnabled || Stop.IsEnabled) throw new InvalidDataException("Missing LCD target.");
        render();
        Mode.SelectedIndex = 1;
        if (Preview.Source?.Width != 512) throw new InvalidDataException("Unexpected snapshot size.");
        Mode.SelectedIndex = 0;
        Refresh(null);
        if (Apply.IsEnabled || Target != null) throw new InvalidDataException("Stale LCD target.");
    }
}

internal partial class LcdImagesPage
{
    // Render the manual example without publishing the test machine's temporary path.
    internal void RenderLibraryExample(Action render)
    {
        var folders = Folder.ItemsSource;
        var active = Folder.SelectedValue;
        var location = Location.Text;
        refreshing = true;
        try
        {
            const string example = @"C:\Pictures\Hangar displays";
            Folder.ItemsSource = new[] { new FolderChoice(example) };
            Folder.SelectedIndex = 0;
            Location.Text = Path.Combine(example, FileName.Text);
            render();
        }
        finally
        {
            Folder.ItemsSource = folders;
            Folder.SelectedValue = active;
            Location.Text = location;
            refreshing = false;
        }
    }

    internal void WaitForImages(int count)
    {
        Until(() => Preview.Source != null && Files.Items.Count == count);
        UpdateLayout();
        Until(() => thumbnailSlots.CurrentCount == 2);
    }

    private static void Until(Func<bool> complete)
    {
        if (complete()) return;
        var frame = new DispatcherFrame();
        long end = Environment.TickCount64 + 7000;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_,_) => { if (complete() || Environment.TickCount64 > end) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        if (!complete()) throw new InvalidDataException("LCD library did not finish loading.");
    }

    internal void CheckLibrary(string root, Action<string> render)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root,"Hangar displays")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(root,"Cockpit")).FullName;
        string active = Path.Combine(root,"active.json"), named = Path.Combine(root,"named.json");
        string path = Path.Combine(folder,"Station logo.jpg");
        string external = Path.Combine(root,"Station logo.jpg");
        string asset = Path.Combine(root,"Operations.png");
        void Sample(string resource, string destination)
        {
            using var file = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/"+resource))!.Stream;
            using var output = File.Create(destination);
            file.CopyTo(output);
        }
        Sample("KrazyIvanLogo.jpg",path);
        Sample("AceFlight.jpg",external);
        Sample("LaunchStarfield.png",asset);
        var profile = Profile.Empty();
        profile.Save(active);
        profile.Save(named);
        profile.VehicleMode = "Pending edit";
        var data = LcdImageLibrary.Read(JsonSerializer.SerializeToNode(new { Folder = folder, History = new[]{ external } }));
        var key = "1024x512|" + path;
        data.Framing[key] = new(true,1.5,.2,0);
        Action persist = () => data.Save(profile,active,named);
        Bind(data, "Station builder", persist);
        Until(() => Preview.Source != null);
        if (Prepare.IsEnabled || selected?.Path != path || data.Folders.Count != 1)
            throw new InvalidDataException("Legacy LCD library did not open offline.");
        string invalid = Path.Combine(root,"invalid.png");
        File.WriteAllText(invalid,"invalid");
        void ImportBatch(bool copy, params string[] files)
        {
            Task task = ImportFiles(files,copy);
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        ImportBatch(false,asset,external,invalid);
        WaitForImages(2);
        if (!history || !data.History.SequenceEqual([external,asset]) || !Copy.IsEnabled)
            throw new InvalidDataException("LCD history, deduplication or image validation failed.");
        render("history");
        Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (data.History.Contains(external) || !File.Exists(external))
            throw new InvalidDataException("Forgetting an LCD history entry changed its file.");
        ImportBatch(true,asset,external,invalid);
        ImportBatch(true,asset,external);
        Until(() => Preview.Source != null);
        if (Files.Items.Count != 3 || !File.Exists(Path.Combine(folder,"Station logo (2).jpg")) ||
            File.Exists(Path.Combine(folder,"invalid.png")) || !File.Exists(external))
            throw new InvalidDataException("LCD import overwrote a source or copied duplicates.");
        Activate(second);
        Folder.SelectedValue = folder;
        Until(() => Preview.Source != null && Files.Items.Count == 3);
        Search.Text = "STATION";
        if (Files.Items.Count != 2) throw new InvalidDataException("LCD file search failed.");
        var loaded = LcdImageLibrary.Read(Profile.Open(named).Data[LcdImageLibrary.Key]);
        if (Profile.Open(active).VehicleMode != "Auto" || loaded.Folders.Count != 2 ||
            loaded.Framing[key] != data.Framing[key] || loaded.Folder != folder)
            throw new InvalidDataException("LCD profile save changed other fields or lost framing.");
        var editor = new LcdImageEditor("Bridge",1024,512,loaded,() => {},initialPath:path);
        editor.CheckLoadedImage(path,1.5);
        editor.Close();
        data.ForgetFolder();
        if (data.Folder != second || !File.Exists(path)) throw new InvalidDataException("LCD folder unlink failed.");
        Bind(new(), "Other profile", () => {});
        if (Files.Items.Count != 0 || Folder.Items.Count != 0 || Preview.Source != null)
            throw new InvalidDataException("LCD library mixed two profiles.");
        render("empty");
        Bind(loaded, "Station builder", () => {});
        WaitForImages(3);
    }
}
