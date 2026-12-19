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
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "LCD Videos"));
            w.UpdateLayout();
            w.lcdVideos.CheckVideo(root,() => render(w, "video"));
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
