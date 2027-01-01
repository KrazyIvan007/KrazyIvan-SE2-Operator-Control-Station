using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

public partial class App : Application
{
    private void DialogLoaded(object sender, RoutedEventArgs args) => OcsWindowChrome.Apply(sender,args);
    internal const string ProductName = "KrazyIvan's SE2 Controls";

    // Developer builds use private profiles and never acquire the live-session mutex.
    internal static bool DeveloperSession =>
#if OCS_DEVELOPER_SESSIONS
        true;
#else
        false;
#endif
    private DirectoryInfo? checkHome;
    internal static string DataHome { get; private set; } = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    // Keep it open until shutdown. Windows also closes it if the process crashes.
    private System.Threading.Mutex? instance;
    protected override void OnExit(ExitEventArgs e)
    {
        try { base.OnExit(e); }
        finally
        {
            instance?.Dispose();
            try { checkHome?.Delete(recursive:true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void Start(object sender, StartupEventArgs e)
    {
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        bool diagnostic = e.Args is ["--check", _] or ["--check", _, "command-panel" or "flight-panel"];
        if (e.Args.Contains("--check") && (!diagnostic || string.IsNullOrWhiteSpace(e.Args[1])))
        {
            Shutdown(2);
            return;
        }
        string session = @"Local\KIVLogics.SE2OCS.";
#if OCS_DEVELOPER_SESSIONS
        session += $"Developer.{Environment.ProcessId}.";
#endif
        instance=new System.Threading.Mutex(false,session+identity.User!.Value,out bool first);
        if(!first)
        {
            instance.Dispose();
            instance=null;
            if (diagnostic) { Shutdown(3); return; }
            MessageBox.Show("SE2OCS is already running. You can’t open a second instance. Switch to the open OCS window to continue.",
                ProductName,MessageBoxButton.OK,MessageBoxImage.Information);
            Shutdown();
            return;
        }
        if (diagnostic || DeveloperSession)
        {
            // Private profile, settings and telemetry paths. No changes to the parent process or Windows settings.
            checkHome = Directory.CreateTempSubdirectory("SE2OCS-Check-");
            DataHome = checkHome.FullName;
            Directory.CreateDirectory(Profile.Root);
            Environment.SetEnvironmentVariable("TEMP", DataHome);
            Environment.SetEnvironmentVariable("TMP", DataHome);
        }
        OcsWindowChrome.Register();
        if (e.Args.FirstOrDefault()!="--check")
        {
            DispatcherUnhandledException+=(_,failure)=>CrashLog.Record(failure.Exception);
            AppDomain.CurrentDomain.UnhandledException+=(_,failure)=>{
                if(failure.ExceptionObject is Exception error) CrashLog.Record(error);
            };
        }
        try
        {
            AssemblyLoadContext.Default.Resolving += (_, name) =>
            {
                if (name.Name is not ("SharpDX" or "SharpDX.DirectInput")) return null;
                var file = Path.Combine(Installation.GameFolder(), name.Name + ".dll");
                return File.Exists(file) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(file) : null;
            };
            if (e.Args is ["--check", var panelPath, "command-panel" or "flight-panel"])
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                MfdCoordinator.CheckFlightPanel(panelPath);
                Shutdown();
                return;
            }
            var window = new MainWindow();
            if (e.Args is ["--check", var screenshot])
            {
                window.ShowInTaskbar = false;
                window.ShowActivated = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -3000;
                window.Top = 20;
                window.Show();
                void Render(string path, bool includeChrome = false, Window? target = null)
                {
                    var host = target ?? window;
                    host.UpdateLayout();
                    var content = (FrameworkElement)host.Content;
                    var visual = includeChrome ? host : content;
                    var width = includeChrome ? (int)Math.Ceiling(host.ActualWidth) : (int)Math.Max(1350, content.ActualWidth + 44);
                    var height = includeChrome ? (int)Math.Ceiling(host.ActualHeight) : (int)Math.Max(900, content.ActualHeight + 44);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(path);
                    png.Save(stream);
                }

                MfdCoordinator.CheckWindowIsolation(screenshot);
                GroundRadarView.CheckHullOutline();
                GroundRadarView.CheckDockingCameraContinuity();
                RadarRenderChecks.Run(screenshot,window);
                if (File.Exists(screenshot+".space.json"))
                {
                    var topo = new GroundRadarView { AsteroidStyle = 2 };
                    var frame = System.Text.Json.JsonSerializer.Deserialize<GroundRadarView.Snapshot>(
                        File.ReadAllText(screenshot+".space.json"));
                    topo.Update(frame,DateTimeOffset.Now);
                    var detail=topo.Inspect(window) ?? throw new InvalidDataException("No asteroid detail.");
                    detail.WindowStartupLocation=WindowStartupLocation.Manual;
                    detail.Left=-3000;
                    detail.Top=20;
                    detail.ShowActivated=false;
                    detail.Show();
                    try { Render(screenshot+".inspect.png",true,detail); }
                    finally { detail.Close(); }
                }
                WindowMonitors.CheckRestore();
                MfdDisplayRadar.CheckContactTypes();
                MfdDisplayRadar.CheckNavigationLayers();
                Render(screenshot+".station-home.png",true);
                window.VerifyDashboardLayout();
                BindingReview.CheckBuildingInputs(screenshot);
                BuildingToolsWindow.Check((host,name)=>Render(screenshot+"."+name+".png",true,host));
                MfdDisplayWindow.CheckSlopedDamage();
                File.WriteAllText(screenshot+".checks.log","Dashboard passed. Checking remote panel.\n");
                GridControlPanelWindow.CheckProduction((host,label) => Render(screenshot + "." + label + ".png", true, host));
                GridControlPanelWindow.CheckRemotePanel(screenshot);
                PlayerLiveStatus.Check(host=>Render(screenshot+".live.png",true,host));
                GridProjectWindow.Check(host=>Render(screenshot+".project.png",true,host),host=>Render(screenshot+(host is not GridLayoutWindow?".saveas.png":host is GridLayoutWindow { EquipmentPanel.IsVisible:true }?".equipment.png":host is GridLayoutWindow { FootprintPanel.IsVisible:true }?".size.png":host is GridLayoutWindow { RecentPanel.IsVisible:true }?".recent.png":host is GridLayoutWindow { Layout.Glass:true }?".glass.png":host is GridLayoutWindow panel && panel.Layout.Obstructions.Count>0?".impeded.png":".floor.png"),true,host));
                GridControlPanelWindow.CheckLcdImages((host, label) => Render(screenshot + ".lcd-" + label + ".png", true, host));
                File.AppendAllText(screenshot+".checks.log","LCD image library, grid targets and profile isolation passed.\n");
                File.AppendAllText(screenshot+".checks.log","Remote panel passed. Checking modal outline.\n");
                var warning = new BoostConflict(new InputId("left", "Button", "3"), "Parking Brake").Dialog(window);
                foreach (var modal in new Window[] { new Window { Title="Modal check",Width=360,Height=220 },
                                                     new AppSettingsWindow(100,_=>{}), warning })
                {
                modal.Owner = window;
                modal.WindowStartupLocation = WindowStartupLocation.Manual;
                modal.Left = -3000;
                modal.Top = 20;
                modal.ShowInTaskbar = false;
                bool outlined = false;
                modal.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                {
                    try {
                        modal.UpdateLayout();
                        var edge = modal.Template?.FindName("ModalOutline",modal) as FrameworkElement;
                        outlined = edge?.IsVisible == true;
                        if (modal == warning) Render(screenshot + ".boost-conflict.png", true, modal);
                        if (modal is AppSettingsWindow) Render(screenshot+".settings.png",true,modal);
                        File.AppendAllText(screenshot+".checks.log",$"Modal loaded {modal.IsLoaded}, edge {edge?.Visibility}, style {modal.WindowStyle}, modal {System.Windows.Interop.ComponentDispatcher.IsThreadModal}.\n");
                    }
                    finally { modal.Close(); }
                }));
                modal.ShowDialog();
                if (!outlined || window.Template.FindName("ModalOutline",window) is FrameworkElement { IsVisible:true })
                    throw new InvalidDataException($"Only the blocking dialog should have a modal outline ({modal.Title}).");
                }
                File.AppendAllText(screenshot+".checks.log","Modal outline passed.\n");
                var installedVersion = Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
                window.ApplyReleaseVersion(new Version(installedVersion.Major, installedVersion.Minor, installedVersion.Build + 1));
                if (!Equals(window.ReleaseStatusButton.Content, "OCS Update Available") ||
                    window.ReleaseStatusButton.FontWeight != FontWeights.Bold ||
                    window.ReleaseStatusButton.Foreground is not SolidColorBrush updateBrush ||
                    updateBrush.Color != Color.FromRgb(255, 177, 91) || !window.ReleaseStatusButton.IsEnabled)
                    throw new InvalidDataException("The update button did not show the available release correctly.");
                window.ApplyReleaseVersion(installedVersion);
                if (!Equals(window.ReleaseStatusButton.Content, "Current Version Installed") ||
                    window.ReleaseStatusButton.FontWeight == FontWeights.Bold ||
                    window.ReleaseStatusButton.Foreground is not SolidColorBrush currentBrush ||
                    currentBrush.Color != Color.FromRgb(120, 229, 173) || !window.ReleaseStatusButton.IsEnabled)
                    throw new InvalidDataException("The update button did not reset to the current-version style.");
                window.ApplyReleaseVersion(new Version(0, 0, 0));
                if (!Equals(window.ReleaseStatusButton.Content, "Newer Version than Released") ||
                    window.ReleaseStatusButton.Foreground is not SolidColorBrush previewBrush ||
                    previewBrush.Color != Color.FromRgb(255, 222, 113) || !window.ReleaseStatusButton.IsEnabled)
                    throw new InvalidDataException("The update button did not indicate a build ahead of the public release.");
                window.CheckUpdateFlow(screenshot,Render);
                window.CheckHomeProfiles();
                File.AppendAllText(screenshot+".checks.log","Home profile switch, defaults, zero volume and restart passed.\n");
                MfdCoordinator.CheckNotes(screenshot);
                File.AppendAllText(screenshot+".checks.log","Personal notes and Player Management passed.\n");
                var activeProfileLabel = window.DashboardProfile.Text;
                var status = window.Status.Text;
                window.DashboardProfile.Text = "Example HOSAS profile";
                window.ShowDashboardSample();
                window.Status.Text = "Profile loaded.";
                foreach (var model in Enum.GetValues<EngineerModel>().Where(m => m != EngineerModel.Male))
                {
                    window.EngineerChoice.SelectedValue = model;
                    Render(screenshot + "." + model.ToString().ToLowerInvariant() + ".png", includeChrome: true);
                }
                window.EngineerChoice.SelectedValue = EngineerModel.Male;
                Render(screenshot, includeChrome: true);
                window.CheckMfdSetupLayout((setup, page) => Render(screenshot + ".mfd-" + page + ".png", true, setup));
                window.ProfilesNav.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if (!window.ProfilesPage.IsVisible || window.DashboardPage.IsVisible ||
                    !ReferenceEquals(window.HomeProfiles.ItemsSource, window.ProfileLibraryList.ItemsSource))
                    throw new InvalidDataException("The Profiles page did not open with the same library as Home.");
                Render(screenshot + ".profiles.png", includeChrome: true);
                var aboutProfiles = window.CreateAboutProfilesDialog();
                aboutProfiles.ShowActivated = false;
                aboutProfiles.ShowInTaskbar = false;
                aboutProfiles.WindowStartupLocation = WindowStartupLocation.Manual;
                aboutProfiles.Left = -2900;
                aboutProfiles.Top = 40;
                aboutProfiles.Show();
                aboutProfiles.UpdateLayout();
                var aboutImage = new RenderTargetBitmap((int)aboutProfiles.ActualWidth, (int)aboutProfiles.ActualHeight,
                    96, 96, PixelFormats.Pbgra32);
                aboutImage.Render(aboutProfiles);
                var aboutPng = new PngBitmapEncoder();
                aboutPng.Frames.Add(BitmapFrame.Create(aboutImage));
                using (var stream = File.Create(screenshot + ".about-profiles.png")) aboutPng.Save(stream);
                aboutProfiles.Close();
                window.HomeNav.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if (!window.DashboardPage.IsVisible || window.ProfilesPage.IsVisible)
                    throw new InvalidDataException("Home did not restore after visiting Profiles.");
                window.DashboardProfile.Text = activeProfileLabel;
                window.Status.Text = status;
                window.ShowKeybindings(true);
                window.CheckBindingWorkspace((host,name)=>Render(screenshot+"."+name+".png",true,host));
                File.AppendAllText(screenshot+".checks.log","Keybindings, device views, scaled layout and saved profile passed.\n");
                var wizard = new CustomHardwareWizard("Example controller",
                    [new(new("", "Axis", "X"), "Steering"), new(new("", "Axis", "Y"), "Throttle"),
                     new(new("", "Button", "1"), "Lights"), new(new("", "Hat", "1"), "View hat")])
                {
                    ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -2400, Top = 30
                };
                wizard.Show();
                wizard.UpdateLayout();
                var wizardImage = new RenderTargetBitmap((int)wizard.ActualWidth, (int)wizard.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                wizardImage.Render((Visual)wizard.Content);
                var wizardPng = new PngBitmapEncoder();
                wizardPng.Frames.Add(BitmapFrame.Create(wizardImage));
                using (var wizardStream = File.Create(screenshot + ".wizard.png"))
                    wizardPng.Save(wizardStream);
                wizard.Close();
                window.ShowTriggerPreview();
                Render(screenshot + ".trigger.png");
                window.ShowThrustmasterPreview();
                Render(screenshot + ".t16000m.png");
                window.ShowDiagramPreview("t16000m", "Grip");
                window.CheckInputTestPreview();
                Render(screenshot + ".input-test.png");
                window.EndInputTestPreview();
                foreach (var device in new[] { VirpilCm2Views.Key, VirpilThrottleViews.Cm3, VirpilThrottleViews.Cm4, VirpilThrottleViews.Cdt })
                {
                    foreach (var view in Views.All.Where(item => item.Device == device))
                    {
                        window.ShowDiagramPreview(device, view.Name);
                        var viewIndex = Array.IndexOf(Views.All, view);
                        Render($"{screenshot}.{device}-{viewIndex}.png");
                    }
                }
                window.ShowDiagramPreview("PrimeL","Grip");
                Render(screenshot + ".virpil.png");
                window.ShowDiagramPreview("SolRR","Base · Switches and buttons");
                Render(screenshot + ".solr.png");
                window.ShowDiagramPreview("SolRL","Grip · POV enabled");
                Render(screenshot + ".solr-grip.png");
                window.ShowDiagramPreview("sem","Face");
                Render(screenshot + ".sem.png");
                window.ShowDiagramPreview("VPC2","T7–T10 guarded and rocker switches");
                Render(screenshot + ".virpil-toggles.png");
                window.ShowDiagramPreview("VPC1","RGB buttons");
                Render(screenshot + ".virpil-panel1.png");
                window.ShowDiagramPreview("VPC3","Push buttons");
                Render(screenshot + ".virpil-panel3.png");
                window.ShowDiagramPreview("WheelG923Xbox","Wheel");
                Render(screenshot + ".g923.png");
                window.ShowDiagramPreview("AceFlight","Pedals");
                Render(screenshot + ".ace-flight.png");
                window.ShowDiagramPreview("GunfighterLP","Grip face");
                Render(screenshot + ".scg-premium.png");
                window.ShowDiagramPreview("EvoRS","Base");
                Render(screenshot + ".evo-base.png");
                window.ShowKeyboardPreview();
                Render(screenshot + ".keyboard.png");
                window.ShowHatPreview();
                Render(screenshot + ".hat.png");
                var notes = new PatchNotesWindow();
                if (!File.Exists(PatchNotesWindow.NotesPath)) throw new FileNotFoundException("Patch Notes document is missing.");
                notes.Measure(new Size(660,530));
                notes.Arrange(new Rect(0,0,660,530));
                if (notes.Content is not System.Windows.Controls.ScrollViewer
                    { Content: System.Windows.Controls.StackPanel { Children.Count: > 3 } })
                    throw new InvalidDataException("Patch Notes did not load its release history.");
                var version=typeof(App).Assembly.GetName().Version?.ToString(3);
                var manual=Path.Combine(AppContext.BaseDirectory,"Operator's Manual.pdf");
                var stamp=Path.Combine(AppContext.BaseDirectory,"Operator's Manual.version");
                if (!File.Exists(manual) || !File.Exists(stamp) || File.ReadAllText(stamp).Trim()!=version)
                    throw new InvalidDataException("The bundled instruction manual does not match the release version.");
                var tracking = new TobiiSetupWindow(4242,"Direct","Tobii5",(true,true,true,false),
                    new SE2VkbHosas.HeadDeadZone(8,8,5,5,true,true),(_,_,_,_,_)=>{});
                tracking.ShowActivated = false;
                tracking.ShowInTaskbar = false;
                tracking.WindowStartupLocation = WindowStartupLocation.Manual;
                tracking.Left=-3000;
                tracking.Show();
                tracking.UpdateLayout();
                var trackingBitmap=new RenderTargetBitmap((int)tracking.ActualWidth,(int)tracking.ActualHeight,96,96,PixelFormats.Pbgra32);
                trackingBitmap.Render((Visual)tracking.Content);
                var trackingPng=new PngBitmapEncoder();
                trackingPng.Frames.Add(BitmapFrame.Create(trackingBitmap));
                using(var trackingFile=File.Create(screenshot+".tobii.png")) trackingPng.Save(trackingFile);
                tracking.Close();
                var bindings = Se2Bindings.Read();
                var sprint = bindings.Rows.Single(row => row.Assignment.Contains("SpeedBoost"));
                var park = bindings.Rows.Single(row => row.Assignment.Contains("ToggleParkingBrakes"));
                if (!NativeBindingSearch.Find(bindings.Rows, null, "  RUN ").Contains(sprint) ||
                    !NativeBindingSearch.Find(bindings.Rows, "All sections", "dock").Contains(park) ||
                    !NativeBindingSearch.Find(bindings.Rows, park.Section, "landing gear").Contains(park) ||
                    NativeBindingSearch.Find(bindings.Rows, sprint.Section, "dock").Contains(park) ||
                    !NativeBindingSearch.Find(bindings.Rows, null, "").SequenceEqual(bindings.Rows))
                    throw new InvalidDataException("Native control synonym or section search failed.");
                File.AppendAllText(screenshot+".checks.log",$"Native search passed. Run → {sprint.Action}, Dock → {park.Action}.\n");
                if (bindings.Culture == "en-US" && (!bindings.Sections.Contains("Movement Common")
                    || !bindings.Sections.Contains("Movement Character") || !bindings.Sections.Contains("Movement Flight")
                    || !bindings.Rows.Any(row => row.Action == "Camera Distance" && row.Assignment.Contains("ThirdPersonZoomChange"))))
                    throw new InvalidDataException("SE2 control labels and sections did not resolve.");
                var savedControls = Path.GetTempFileName();
                try
                {
                    var move = GameActions.Available.Single(action => action.Name == "MoveForward");
                    File.WriteAllText(savedControls,"""
                        {"$Value":{"CustomizedControls":[{"Action":"MOVE_ID","PrimaryControl":{"InputId":"Keyboard::F7"},
                        "SecondaryControl":{"$Value":{"MainInput":{"InputId":"Mouse::Right"},
                        "Modifiers":[{"InputId":"Keyboard::Alt"}]}}}]}}
                        """.Replace("MOVE_ID",move.Id.ToString("D"),StringComparison.Ordinal));
                    var sample = Se2Bindings.Read(savedControls);
                    if (sample.CustomCount != 1 || !NativeBindingSearch.Find(sample.Rows,null,"F7").Any(row => row.Assignment == GameActions.Display(move.Token)
                        && row.Primary == "F7" && row.Secondary.EndsWith(" + Mouse Right",StringComparison.Ordinal)))
                        throw new InvalidDataException("SE2 customized keyboard and mouse assignments did not override defaults.");
                }
                finally { File.Delete(savedControls); }
                var controls = new Se2BindingsWindow { ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000 };
                controls.Show();
                controls.UpdateLayout();
                var controlsBitmap = new RenderTargetBitmap((int)controls.ActualWidth,(int)controls.ActualHeight,96,96,PixelFormats.Pbgra32);
                controlsBitmap.Render((Visual)controls.Content);
                var controlsPng = new PngBitmapEncoder();
                controlsPng.Frames.Add(BitmapFrame.Create(controlsBitmap));
                using (var controlsFile = File.Create(screenshot + ".bindings.png")) controlsPng.Save(controlsFile);
                controls.Close();
                window.Check();
                var profileManager = new ProfileManagerWindow(() => [],() => null,() => "Active profile",
                    (_,_) => 0,(_,_) => { },_ => { },() => { },_ => { },() => Profile.Library,() => Profile.Library);
                profileManager.Measure(new Size(790,450));
                profileManager.Arrange(new Rect(0,0,790,450));
                BindingSearch.Check();
                var crashFolder=Directory.CreateTempSubdirectory("se2ocs-crash-");
                try
                {
                    var log=CrashLog.Write(crashFolder.FullName,new InvalidOperationException("Crash log check"));
                    var contents=File.ReadAllText(log);
                    if (!contents.Contains("InvalidOperationException: Crash log check",StringComparison.Ordinal) ||
                        !contents.Contains(typeof(App).Assembly.GetName().Version!.ToString(3),StringComparison.Ordinal))
                        throw new InvalidDataException("The crash report did not include the app version and exception.");
                }
                finally { crashFolder.Delete(recursive:true); }
                BindingImporter.Check();
                var emptyShortcuts = SteamShortcuts.Empty();
                const string existingShortcut = @"C:\Example\DifferentApp.exe";
                const string appShortcut = @"C:\Example\KrazyIvan.SE2Controls.exe";
                var originalShortcuts = SteamShortcuts.Edit(emptyShortcuts,existingShortcut,true)!;
                var addedShortcuts = SteamShortcuts.Edit(originalShortcuts,appShortcut,true)!;
                if (SteamShortcuts.Edit(addedShortcuts,appShortcut,true) != null
                    || SteamShortcuts.Edit(originalShortcuts,appShortcut,false) != null
                    || SteamShortcuts.Edit(addedShortcuts,appShortcut,false) is not { } restoredShortcuts
                    || !restoredShortcuts.AsSpan().SequenceEqual(originalShortcuts))
                    throw new InvalidDataException("Steam shortcut round trip failed to preserve existing entries.");
                foreach (var account in SteamShortcuts.Accounts().Where(account => File.Exists(account.ConfigFile)))
                {
                    var currentShortcuts = File.ReadAllBytes(account.ConfigFile);
                    var testShortcut = @"C:\Example\" + Guid.NewGuid() + ".exe";
                    var edited = SteamShortcuts.Edit(currentShortcuts,testShortcut,true)!;
                    if (!SteamShortcuts.Edit(edited,testShortcut,false)!.AsSpan().SequenceEqual(currentShortcuts))
                        throw new InvalidDataException("A local Steam shortcut file did not round trip.");
                }
                window.ApplyTextSize(100);
                var originalWidth = window.Width;
                foreach (var size in AppTextSize.Choices) window.ApplyTextSize(size);
                if (AppTextSize.Percent != 200 || window.Width < originalWidth)
                    throw new InvalidDataException("Increasing text size failed to preserve window space.");
                Render(screenshot + ".200.png");
                var desktopTest = Directory.CreateTempSubdirectory("se2ocs-shortcut-");
                try
                {
                    var shortcut = new DesktopShortcut(desktopTest.FullName,Environment.ProcessPath!);
                    var other = new DesktopShortcut(desktopTest.FullName,Path.Combine(Environment.SystemDirectory,"notepad.exe"));
                    shortcut.Add();
                    shortcut.Add();
                    other.Remove();
                    if (shortcut.Status() != DesktopShortcut.State.Registered ||
                        other.Status() != DesktopShortcut.State.NameInUse)
                        throw new InvalidDataException("The desktop shortcut could not be read back safely.");
                    shortcut.Remove();
                    shortcut.Remove();
                    if (shortcut.Status() != DesktopShortcut.State.Missing)
                        throw new InvalidDataException("The desktop shortcut was not removed.");
                }
                finally { desktopTest.Delete(recursive:true); }
                var settings = new AppSettingsWindow(200,_=>{}) { ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000 };
                settings.Show();
                settings.UpdateLayout();
                settings.Close();
                var enlargedWidth = window.Width;
                window.ApplyTextSize(50);
                if (AppTextSize.Percent != 50 || enlargedWidth != window.Width)
                    throw new InvalidDataException("Reducing text size unexpectedly resized the window.");
                Render(screenshot + ".50.png");
                window.ApplyTextSize(100);
                var catalog = screenshot + ".catalog.json";
                File.WriteAllText(catalog, System.Text.Json.JsonSerializer.Serialize(GameActions.Available,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(screenshot + ".hardware.json",System.Text.Json.JsonSerializer.Serialize(
                    Catalog.Models.Select(model => new { model.Brand,model.Name,model.Type,model.ViewKey,
                        Views=Views.All.Where(view => view.Device == model.ViewKey).Select(view => view.Name).ToArray() }),
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(screenshot + ".result.txt", $"Profile checks passed. VKB devices opened: {window.CheckHardwareCount}. SE2 {GameActions.Build} actions found: {GameActions.Available.Count}.");
                Shutdown();
                return;
            }
            MainWindow = window;
            if (DeveloperSession)
            {
                window.Title += "  ·  Developer preview";
                window.LaunchButton.IsEnabled = window.LoaderLaunchButton.IsEnabled = false;
            }
            else window.Loaded += window.CheckReleaseAtStartup;
            window.Show();
            window.ShowProfileCompatibilityNote();
            if (e.Args is ["--command-panel" or "--flight-panel"]) window.ShowFlightPanel();
        }
        catch (ProfileLoadException incompatible) when (e.Args.FirstOrDefault() != "--check")
        {
            ProfileWarningWindow.Show(incompatible, owner: null);
            Shutdown(1);
        }
        catch (Exception ex)
        {
            if (e.Args.FirstOrDefault() == "--check")
                File.WriteAllText(e.Args[1] + ".error.txt", ex.ToString());
            else
            {
                var log=CrashLog.Record(ex);
                var message=log==null ? ex.Message : $"{ex.Message}\n\nCrash log: {log}";
                MessageBox.Show(message, ProductName);
            }
            Shutdown(1);
        }
    }
}












