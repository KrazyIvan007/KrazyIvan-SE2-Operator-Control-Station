using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

public partial class App : Application
{
    internal const string ProductName = "KrazyIvan's SE2 Controls";

    private void Start(object sender, StartupEventArgs e)
    {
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
            var window = new MainWindow();
            if (e.Args is ["--check", var screenshot])
            {
                window.ShowInTaskbar = false;
                window.ShowActivated = false;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -3000;
                window.Top = 20;
                window.Show();
                void Render(string path, bool includeChrome = false)
                {
                    window.UpdateLayout();
                    var content = (FrameworkElement)window.Content;
                    var visual = includeChrome ? window : content;
                    var width = includeChrome ? (int)Math.Ceiling(window.ActualWidth) : (int)Math.Max(1350, content.ActualWidth + 44);
                    var height = includeChrome ? (int)Math.Ceiling(window.ActualHeight) : (int)Math.Max(900, content.ActualHeight + 44);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(path);
                    png.Save(stream);
                }

                MfdCoordinator.CheckWindowIsolation(screenshot);
                MfdDisplayRadar.CheckContactTypes();
                MfdDisplayRadar.CheckNavigationLayers();
                window.VerifyDashboardLayout();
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
                var activeProfileLabel = window.DashboardProfile.Text;
                var status = window.Status.Text;
                window.DashboardProfile.Text = "Example HOSAS profile";
                window.Status.Text = "Profile loaded.";
                Render(screenshot, includeChrome: true);
                window.DashboardProfile.Text = activeProfileLabel;
                window.Status.Text = status;
                window.ShowKeybindings(true);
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
                    if (sample.CustomCount != 1 || !sample.Rows.Any(row => row.Assignment == GameActions.Display(move.Token)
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
            window.Loaded += window.CheckReleaseAtStartup;
            window.Show();
            window.ShowProfileCompatibilityNote();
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












