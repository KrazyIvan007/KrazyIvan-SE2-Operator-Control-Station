using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using SE2VkbHosas;
using SharpDX.DirectInput;

namespace VkbHosasControl;

public partial class MainWindow : Window
{
    private int releaseCheck;
    private static readonly SolidColorBrush UpdateOrange = new(Color.FromRgb(255, 177, 91));
    private static readonly SolidColorBrush CurrentGreen = new(Color.FromRgb(120, 229, 173));
    private static readonly SolidColorBrush PreviewYellow = new(Color.FromRgb(255, 222, 113));

    private void CheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        releaseCheck++;
        var window=new OcsUpdateWindow(this);
        if (window.ShowDialog()==true) Close();
    }

    internal bool PrepareForUpdate(Window owner) => CanDiscard(owner);
    internal void UpdateAccepted() => dirty=false; // Discard was confirmed before launching Setup.

    private void OpenWebsiteClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://se2ocs.dev/") { UseShellExecute = true });
    });

    private void OpenFeedbackClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://se2ocs.dev/feedback/") { UseShellExecute = true });
    });

    private void OpenDiscordClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://discord.gg/YBkkJ3m4MF") { UseShellExecute = true });
    });

    private void OpenPatreonClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.patreon.com/cw/KIVLogics") { UseShellExecute = true });
    });

    internal async void CheckReleaseAtStartup(object sender, RoutedEventArgs e)
    {
        Loaded -= CheckReleaseAtStartup;
        int request=++releaseCheck;
        try
        {
            var release=await OcsRelease.CheckAsync(CancellationToken.None);
            if (IsLoaded && request==releaseCheck) ApplyReleaseVersion(release.Version);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidDataException)
        {
            // The status button offers a fresh check even after an offline startup.
        }
    }

    internal void ApplyReleaseVersion(Version latest)
    {
        var installed = OcsRelease.Installed;
        bool update = latest > installed;
        updateAvailable=update;
        RefreshUpdatePulse();
        ReleaseStatusButton.Content = update ? "OCS Update Available" :
            latest == installed ? "Current Version Installed" : "Newer Version than Released";
        if (update)
        {
            ReleaseStatusButton.Foreground = UpdateOrange;
            ReleaseStatusButton.FontWeight = FontWeights.Bold;
        }
        else
        {
            ReleaseStatusButton.Foreground = latest == installed ? CurrentGreen : PreviewYellow;
            ReleaseStatusButton.ClearValue(Control.FontWeightProperty);
        }
    }

    private void AboutClick(object sender,RoutedEventArgs e)
    {
        var body = new StackPanel { Margin=new Thickness(22) };
        body.Children.Add(Text(App.ProductName,27,"Accent"));
        body.Children.Add(ScreenHelp.Content(ProfilesPage.IsVisible ? "Profiles" :
            KeybindingsPage.IsVisible ? "OCS Keybindings" : "Home"));
        string[] details =
        [
            $"Version {VersionLabel.Text.TrimStart('v')}",
            "Release date  ·  " + (typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute),false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(item => item.Key == "ReleaseDate")?.Value ?? "Unavailable"),
            $"Space Engineers 2  ·  {(GameActions.Build.Length == 0 ? "Game build unavailable" : GameActions.Build)}",
            $"Detected SE2 actions  ·  {GameActions.Available.Count}",
            $"Runtime  ·  {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})",
            "Windows controller configuration for Space Engineers 2",
            "Home music  ·  OpenGameArt  ·  CC0",
            "Steller Dreams  —  Synth-thetic",
            "Somnium  —  Adiutorium",
            "Exploration Theme  —  Cleyton Kauffman"
        ];
        foreach (var line in details)
            body.Children.Add(new TextBlock { Text=line,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0) });
        body.Children.Add(new Button { Content="Close",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,16,0,0) });
        var dialog = new Window { Title="About",Owner=this,Content=body,Width=500,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)FindResource("Shell"),
            Foreground=(Brush)FindResource("Text"),FontSize=14 };
        AppTextSize.FitDialog(dialog,body,360);
        dialog.ShowDialog();
    }
    private Se2BindingsWindow? bindingsWindow;

    private void AppSettingsClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        var previous = AppTextSize.Percent;
        var settings = new AppSettingsWindow(previous, ApplyTextSize, BackgroundAudioEnabled) { Owner=this };
        if (ReferenceEquals(sender, DashboardOptimizeRates))
            settings.ContentRendered += (_, _) => settings.PreviewHardwareRates();
        if (settings.ShowDialog() != true) { ApplyTextSize(previous); return; }
        preferences["TextSizePercent"] = AppTextSize.Percent;
        preferences["OcsBackgroundAudio"] = settings.KeepGameAudio;
        SavePreferences();
        if (settings.PendingStreamRate is int hz)
        {
            SynchronizeMfdProfile();
            mfd!.ApplyStreamRate(hz);
            FlushMfdLayout();
            if (mfdLayoutPending) return;
            RefreshDashboard();
        }
        if (!SetBackgroundAudio(settings.KeepGameAudio))
        {
            SetStatus("Could not apply the OCS background audio setting.");
            return;
        }
        SetStatus(settings.PendingStreamRate is int rate ? $"Saved adjustable MFD stream rates at {rate} Hz."
            : $"App text size set to {AppTextSize.Label(AppTextSize.Percent)}.");
    });

    internal void ApplyTextSize(int percent)
    {
        AppTextSize.Set(percent);
        var factor = AppTextSize.Factor;
        Application.Current.Resources["ToolTipFontSize"] = 12d * factor;
        foreach (var element in new FrameworkElement[]{DashboardSidebar,DashboardSidebarGame,DashboardSidebarSetup,
            DashboardSidebarUtilities,DashboardPage,ProfilesPage,KeybindingsPage,StatusStrip})
            AppTextSize.Scale(element);
        ControlTitle.FontSize = 22 / factor;
        ArrangeBindingColumns();
        AppTextSize.Grow(this,1380 + 350 * (factor-1),920 + 160 * (factor-1));
        UpdateDiagramSize();
        if (view != null) Render();
        foreach (var notes in OwnedWindows.OfType<PatchNotesWindow>()) notes.ApplyTextSize();
        bindingsWindow?.ApplyTextSize();
    }

    private void UpdateDiagramSize()
    {
        // Reserve room for the vertical scrollbar, even when resizing changes the number of wrapped labels.
        double available = Math.Floor(DiagramScroll.ActualWidth) - 32;
        DiagramScroll.HorizontalScrollBarVisibility = available < 640 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (arrangePhoto != null)
        {
            // Keep the hardware controls at normal UI scale. Only the image needs to fit the remaining space.
            double width = Math.Clamp(available,640,1440);
            DiagramView.Width = Diagram.Width = width;
            arrangePhoto(width);
        }
        else
        {
            Diagram.Width = 960;
            DiagramView.Width = available < 640 ? 640 : double.NaN;
        }
    }

    private void Se2BindingsClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        if (bindingsWindow != null)
        {
            bindingsWindow.Activate();
            bindingsWindow.ReloadOnEntry();
            return;
        }
        var window = new Se2BindingsWindow { Owner = this, CurrentProfile = () => profile,
            OnControlsChanged=NativeKeysChanged,
            OpenProfileControls=display =>
            {
                if (display!=null)
                {
                    OpenMfdBindings();
                    mfdSetup?.ShowTarget(display.Display);
                }
                else { ShowKeybindings(true); Activate(); }
            } };
        bindingsWindow = window;
        window.Closed += (_,_) => bindingsWindow = null;
        TrackWorkspaceWindow(BindingsPlacement, window);
        window.Show();
    });

    private Profile profile;
    private string? selectedProfilePath;
    private readonly JsonObject preferences;
    private bool updating;
    private bool updatingPress;
    private bool dirty;
    private bool adding;
    private View? view;
    private VkbHosasControl.Point? editingHat;
    private VkbHosasControl.Point? selected;
    private InputId? selectedInput;
    private VkbDevices? hardware;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(36) };
    private (View View, VkbHosasControl.Point Point, DateTime Start)? capture;
    private readonly Dictionary<Guid, int[]> samples = new();
    private Action<double>? arrangePhoto;
    private static string Preferences => Path.Combine(Profile.Root,"control-station.json");
    private string? LastProfilePath => (string?)preferences["LastActiveProfile"];
    private string BackupFolder => (string?)preferences["BackupFolder"] ?? Profile.Library;
    private Slot[] deviceSlots = Catalog.Slots;

    private void SyncDeviceSlots(string? selectId = null)
    {
        var slots = Catalog.SlotsFor(profile);
        if (selectId == null && Device.ItemsSource != null && slots.SequenceEqual(deviceSlots)) return;
        var previous = Device.SelectedItem as string;
        var wasUpdating = updating;
        updating = true;
        try
        {
            deviceSlots = slots;
            Device.ItemsSource = slots.Select(s => s.Label).Append("Keyboard").ToArray();
            Device.SelectedItem = selectId == null ? previous : Catalog.LabelFor(selectId);
            if (Device.SelectedIndex < 0) Device.SelectedIndex = 0;
        }
        finally { updating = wasUpdating; }
    }

    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += DetectKeypadKey;
        Deactivated += (_, _) =>
        {
            if (capture is { } pending && CanDetectKeypadKey(pending.View,pending.Point))
            {
                timer.Stop();
                capture = null;
            }
        };
        ShowKeybindings(false);
        var dashboardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        dashboardTimer.Tick += (_, _) => UpdateDashboardGameStatus();
        Loaded += (_, _) => { UpdateDashboardGameStatus(); dashboardTimer.Start(); };
        Closed += (_, _) => dashboardTimer.Stop();
        SearchBindings(SinglePress);
        SearchBindings(DoublePress);
        SearchBindings(LongPress);
        VersionLabel.Text = "v" + typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        preferences = CleanInstallPreferences.Open(Profile.Root, Preferences);
        InitializeDashboard();
        SetBackgroundAudio(BackgroundAudioEnabled);
        Closed += (_, _) => SetBackgroundAudio(false);
        DiagramScroll.SizeChanged += (_,_) => UpdateDiagramSize();
        ApplyTextSize(preferences["TextSizePercent"] is JsonValue textSize && textSize.TryGetValue<int>(out var percent) ? percent : 100);
        selectedProfilePath=LastProfilePath;
        profile=Profile.OpenAtStartup(Profile.Active,selectedProfilePath,preferences["Hardware"] as JsonObject);
        MigrateHomePreferences();
        InitializeMfdBindings();
        timer.Tick += (_, _) => Try(Poll);
        inputTestTimer.Tick += (_, _) => PollInputTest();
        Closed += (_, _) => inputTestTimer.Stop();
        Closed += (_, _) => { timer.Stop(); hardware?.Dispose(); };
        Closing += (_, e) =>
        {
            e.Cancel = !CanDiscard();
            if (!e.Cancel) SaveWorkspaceOnExit();
        };
        updating = true;
        SyncDeviceSlots();
        VehicleMode.ItemsSource = new[] { "Auto","Ship","Rover" };
        VehicleMode.SelectedItem = profile.VehicleMode;
        updating = false;
        Try(GameActions.Scan);
        RefreshLibrary();
        RefreshViews();
        InitializeWorkspaceWindows();
        SetStatus($"{ProfileDisplayName(selectedProfilePath)} loaded. {GameActions.Available.Count} action definitions found in SE2 {GameActions.Build}.");
    }

    internal void ShowProfileCompatibilityNote(string? path = null)
    {
        if (profile.CompatibilityNote is { } note)
            ProfileWarningWindow.Show("This profile uses a setting that this version of SE2OCS no longer supports.",
                path ?? (File.Exists(Profile.Active) ? Profile.Active : selectedProfilePath ?? Profile.Active), note, this);
    }

    private void SavePreferences()
    {
        Directory.CreateDirectory(Profile.Root);
        File.WriteAllText(Preferences, preferences.ToJsonString());
    }

    private void SetStatus(string message)
    {
        Status.Text = message;
        DashboardProfile.Text = ProfileDisplayName(selectedProfilePath) + (dirty ? " · Unsaved changes" : "");
        DashboardSave.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HomeClick(object sender, RoutedEventArgs e) => ShowKeybindings(false);
    private void KeybindingsClick(object sender, RoutedEventArgs e) => ShowKeybindings(true);
    private void ProfilesClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        RefreshLibrary();
        ShowMainPage(ProfilesPage, ProfilesNav);
    });

    internal void ShowKeybindings(bool show) =>
        ShowMainPage(show ? KeybindingsPage : DashboardPage, show ? BindingsNav : HomeNav);

    private void ShowMainPage(FrameworkElement current, Button nav)
    {
        foreach (var page in new FrameworkElement[] { DashboardPage, ProfilesPage, KeybindingsPage })
            page.Visibility = ReferenceEquals(page, current) ? Visibility.Visible : Visibility.Collapsed;
        StationRail.Visibility = current == KeybindingsPage ? Visibility.Collapsed : Visibility.Visible;
        foreach (var side in new[] { HomeNav, ProfilesNav, BindingsNav })
            Selector.SetIsSelected(side,side==nav);
        if (current==KeybindingsPage) RefreshBindingChoices();
        else { timer.Stop(); capture=null; }
    }

    private void ArrangeFooter(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        // Leave room for status messages at larger text sizes or narrow window widths.
        bool compact = e.NewSize.Width < 840;
        Grid.SetColumnSpan(Status, compact ? 2 : 1);
        Grid.SetColumn(FooterActions, compact ? 0 : 1);
        Grid.SetColumnSpan(FooterActions, compact ? 2 : 1);
        Grid.SetRow(FooterActions, compact ? 1 : 0);
        FooterActions.MaxWidth = e.NewSize.Width;
    }

    internal void VerifyDashboardLayout()
    {
        UpdateLayout();
        if (Math.Abs(DashboardGrid.ColumnDefinitions[1].ActualWidth-16)>1 || rateRows.Count != 5)
            throw new InvalidOperationException("Home dashboard did not load its telemetry rows.");
        foreach(var slider in new[]{AllRates,MusicVolume})
        {
            if (slider.Template.FindName("PART_Track",slider) is not System.Windows.Controls.Primitives.Track track ||
                track.Thumb == null || track.Thumb.ActualWidth < 10 || track.Minimum != slider.Minimum ||
                track.Maximum != slider.Maximum || track.Value != slider.Value || track.Orientation != slider.Orientation)
                throw new InvalidOperationException("The dashboard slider lost its track or value binding.");
        }
        double height = Height;
        Height = 1150;
        UpdateLayout();
        void CheckFooter()
        {
            var loader = LoaderLaunchButton.TranslatePoint(new(0,0), LaunchButton);
            if (loader.Y < LaunchButton.ActualHeight + 5 ||
                Math.Abs(loader.X + (LoaderLaunchButton.ActualWidth - LaunchButton.ActualWidth) / 2) > 1 ||
                LoaderLaunchButton.ActualHeight < 38 || LaunchButton.ActualHeight < 50 ||
                LaunchButton.ActualWidth < 254 || LoaderLaunchButton.ActualWidth < 130)
                throw new InvalidOperationException("Keep SE2PL centered below direct launch and preserve both touch targets.");
            if (LaunchButton.ActualHeight < LoaderLaunchButton.ActualHeight + 8 ||
                LaunchButton.ActualWidth < LoaderLaunchButton.ActualWidth + 40)
                throw new InvalidOperationException("Direct launch must remain larger than the SE2PL button.");
            if (FeedbackLabel.TextAlignment != System.Windows.TextAlignment.Center ||
                Math.Abs(HomePreferencesBar.TranslatePoint(new(0, HomePreferencesBar.ActualHeight), DashboardPage).Y
                    - (DashboardPage.ActualHeight - 12)) > 1 ||
                Math.Abs(VersionLabel.TranslatePoint(new(0, VersionLabel.ActualHeight / 2), StatusStrip).Y
                    - ReleaseStatusButton.TranslatePoint(new(0, ReleaseStatusButton.ActualHeight / 2), StatusStrip).Y) > 1)
                throw new InvalidOperationException("Home preferences or footer controls are misaligned.");
        }
        CheckFooter();
        var rows = ((Grid)SidebarScroll.Content).RowDefinitions;
        if (Math.Abs(rows[1].ActualHeight - rows[3].ActualHeight) > 1 ||
            Math.Abs(rows[3].ActualHeight - rows[5].ActualHeight) > 1)
            throw new InvalidOperationException("Uneven navigation spacing.");
        Height = MinHeight;
        UpdateLayout();
        CheckFooter();
        if (SidebarScroll.ScrollableHeight <= 0 || HomeNav.ActualHeight < 38)
            throw new InvalidOperationException("Short sidebar should scroll without shrinking controls.");
        Height = height;
        UpdateLayout();
        foreach (bool mute in new[] {false,true})
        foreach (bool running in new[] {false,true})
        foreach (int volume in new[] {0,75,100})
            if (AllowMusic(mute,running,volume) != (!mute && !running && volume != 0))
                throw new InvalidOperationException("Music state disagrees with preference or game state.");
    }

    private void UpdateDashboardGameStatus()
    {
        try
        {
            if (Se2Bindings.ApplyPending())
            {
                bindingsWindow?.ConfirmQueuedSave();
                SetStatus("Native keybinds saved to SE2.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (Status.Text != error.Message) SetStatus(error.Message);
        }
        var processes = System.Diagnostics.Process.GetProcessesByName("SpaceEngineers2");
        foreach (var process in processes) process.Dispose();
        SetGameRunning(processes.Length > 0);
        if (DashboardPage.IsVisible) RefreshDashboard();
    }
    internal const string ProfileSaveLabel = "Save changes to profile";
    private void Change(string message)
    {
        dirty = true;
        mfdBindingProfile = shortcutProfile = null;
        bindingsWindow?.RefreshProfile();
        RefreshBindingChoices();
        SetStatus(message + "  Choose Save changes to profile to apply.");
    }
    private bool CanDiscard(Window? owner = null)
    {
        if (mfd?.FlushPlayerNotes() == false) return false;
        if (volumeSave.IsEnabled) SaveAmbience();
        mfd?.CaptureGeometry();
        FlushMfdLayout();
        return !dirty || MessageBox.Show(owner ?? this, "Discard unapplied changes?", Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
    }
    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { timer.Stop(); capture = null; SetStatus(ex.Message); }
    }

    private static bool SamePath(string? left,string? right) => string.Equals(left,right,StringComparison.OrdinalIgnoreCase);
    private static string ProfileDisplayName(string? path) =>
        path==null ? "Unnamed setup" : Path.GetFileNameWithoutExtension(path);
    private static string NamedProfiles => Path.Combine(Profile.Library,"named");

    private IEnumerable<string> LibraryFiles() => new[]{NamedProfiles,BackupFolder}.Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder))
        .Where(path => Path.GetExtension(path).Equals(".se2controls",StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase));

    private void RememberActiveProfile()
    {
        preferences["LastActiveProfile"]=selectedProfilePath;
        preferences["LastActiveProfileUsedUtc"]=DateTimeOffset.UtcNow.ToString("O");
        SavePreferences();
    }

    private void RefreshLibrary()
    {
        updating=true;
        try
        {
            var files=LibraryFiles().OrderBy(Path.GetFileName);
            var items=files.Select(path=>new FileChoice(path,ProfileDisplayName(path))).ToList();
            if(selectedProfilePath is { } current && !items.Any(item=>SamePath(item.Path,current)))
                items.Add(new FileChoice(current,ProfileDisplayName(current)));
            var active = items.FirstOrDefault(item => SamePath(item.Path, selectedProfilePath));
            foreach (var selector in new System.Windows.Controls.Primitives.Selector[] { Profiles, HomeProfiles, ProfileLibraryList })
            {
                selector.ItemsSource = items;
                selector.DisplayMemberPath = nameof(FileChoice.Name);
                selector.SelectedItem = active;
            }
        }
        finally { updating=false; }
    }

    private sealed record FileChoice(string Path,string Name);

    private void ProfileToolTipOpening(object sender,ToolTipEventArgs e)
    {
        if (Profiles.IsDropDownOpen || Profiles.SelectedItem is not FileChoice choice) { e.Handled=true; return; }
        var text = new FormattedText(choice.Name,CultureInfo.CurrentUICulture,Profiles.FlowDirection,
            new Typeface(Profiles.FontFamily,Profiles.FontStyle,Profiles.FontWeight,Profiles.FontStretch),
            Profiles.FontSize,Brushes.Black,VisualTreeHelper.GetDpi(Profiles).PixelsPerDip);
        e.Handled=text.WidthIncludingTrailingWhitespace <= Profiles.ActualWidth - Profiles.Padding.Left - Profiles.Padding.Right - 24;
    }

    private void Load(string path, bool isActive, Window? owner = null, bool matchControllers = false, bool offerMatching = false)
    {
        try
        {
            if (!CanDiscard(owner)) return;
            var next = Profile.OpenCompatible(path, preferences["Hardware"] as JsonObject);
            if (offerMatching)
            {
                bool? choice = ChooseProfileMatching(owner ?? this);
                if (!choice.HasValue) return;
                matchControllers = choice.Value;
            }
            if (matchControllers && EditHardware(owner ?? this, next, matchOnly: true) == HardwareEdit.Cancelled) return;
            if (!isActive || matchControllers) next.Save(Profile.Active);
            profile=next;
            SelectWorkspaceProfile(isActive ? LastProfilePath : path);
            if (!isActive) RememberActiveProfile();
            dirty=false;
            updating=true;
            VehicleMode.SelectedItem=profile.VehicleMode;
            updating=false;
            RefreshViews();
            SetStatus(isActive ? $"{ProfileDisplayName(selectedProfilePath)} reopened." :
                $"{ProfileDisplayName(path)} is active in SE2.");
            ShowProfileCompatibilityNote(path);
        }
        catch (ProfileLoadException error)
        {
            ProfileWarningWindow.Show(error, owner ?? this);
        }
        finally { RefreshLibrary(); }
    }

    private void ProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (updating || sender is not ComboBox { SelectedItem: FileChoice item }) return;
        ActivateProfileChoice(item);
    }

    private void LoadSelectedProfileClick(object sender, RoutedEventArgs e)
    {
        if (ProfileLibraryList.SelectedItem is FileChoice item) ActivateProfileChoice(item);
    }

    private void ProfileLibrarySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LoadSelectedProfileButton != null)
            LoadSelectedProfileButton.IsEnabled = ProfileLibraryList.SelectedItem is FileChoice;
    }

    private void ActivateProfileChoice(FileChoice item)
    {
        if(SamePath(item.Path,LastProfilePath) && !File.Exists(item.Path))
            Try(()=>Load(Profile.Active,true));
        else Try(()=>Load(item.Path,false));
    }

    private void CreateProfileClick(object sender,RoutedEventArgs e) => Try(() => NameProfile(this,false));

    private void NameProfile(Window owner,bool rename,string? source = null, bool saveAs = false)
    {
        if (!rename && !saveAs && !CanDiscard()) return;
        var wasActive = SamePath(source,LastProfilePath);
        var originalName = ProfileDisplayName(source);
        var panel = new StackPanel { Margin=new Thickness(18) };
        var field = new TextBox { Margin=new Thickness(0,6,0,8),MaxLength=100,Text=rename ? originalName : saveAs && selectedProfilePath != null ? ProfileDisplayName(selectedProfilePath) + " Copy" : "" };
        var message = new TextBlock { TextWrapping=TextWrapping.Wrap };
        var dialog = new Window { Owner=owner,Title=saveAs ? "Save Profile As" : rename ? "Rename Profile" : "Create New Profile",Width=460,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel,
            Background=(Brush)FindResource("Panel"),Foreground=(Brush)FindResource("Text") };
        if (saveAs) panel.Children.Add(new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12),
            Text=$"Save a copy of {ProfileDisplayName(selectedProfilePath)} with your current changes. The copy becomes active and the original stays unchanged." });
        panel.Children.Add(new TextBlock { Text="Profile name" });
        panel.Children.Add(field);
        panel.Children.Add(message);
        var buttons = new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0) };
        var cancel = new Button { Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,6,0) };
        var create = new Button { Content=saveAs ? "Save Profile As" : rename ? "Rename" : "Create",IsDefault=true };
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        panel.Children.Add(buttons);
        var blank = saveAs || rename ? null : Profile.Blank();
        string? createdPath = null;
        create.Click += (_,_) =>
        {
            var name = field.Text.Trim();
            if (name.Length == 0 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || System.Text.RegularExpressions.Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            { message.Text="Enter a valid Windows file name for this profile."; return; }
            if (name.Equals("Active profile",StringComparison.OrdinalIgnoreCase)
                || LibraryFiles().Any(path => ProfileDisplayName(path).Equals(name,StringComparison.OrdinalIgnoreCase))
                || (selectedProfilePath != null && ProfileDisplayName(selectedProfilePath).Equals(name,StringComparison.OrdinalIgnoreCase)))
            { message.Text="That profile name is already in use."; return; }
            try
            {
                var canMove = rename && source != null && !SamePath(source,Profile.Active) && File.Exists(source);
                var path = canMove
                    ? Path.Combine(Path.GetDirectoryName(source!)!,name + Path.GetExtension(source!))
                    : Path.Combine(NamedProfiles,name + ".se2controls");
                if (canMove) File.Move(source!,path);
                else if (rename && source != null) throw new FileNotFoundException("The saved profile no longer exists.",source);
                else if (rename) (File.Exists(Profile.Active) && wasActive ? Profile.Open(Profile.Active) : profile).Save(path,overwrite:false);
                else if (saveAs)
                {
                    if (!SaveProfileCopy(path))
                    {
                        message.Text="Could not save the current notes. Check Player Management and try again.";
                        return;
                    }
                }
                else blank!.Save(path,overwrite:false);
                createdPath = path;
                dialog.DialogResult = true;
            }
            catch (IOException error) { message.Text=error.Message; }
            catch (UnauthorizedAccessException error) { message.Text=error.Message; }
        };
        dialog.Loaded += (_,_) => { field.Focus(); if (rename || saveAs) field.SelectAll(); };
        AppTextSize.FitDialog(dialog,panel,320);
        if (dialog.ShowDialog() != true || saveAs) return;
        if (rename)
        {
            RenameWorkspaceProfile(source, createdPath);
            if (wasActive)
            {
                preferences["LastActiveProfile"]=createdPath;
                SavePreferences();
            }
            RefreshLibrary();
            SetStatus($"Renamed {originalName} to {ProfileDisplayName(createdPath)}.");
            return;
        }
        SelectWorkspaceProfile(createdPath);
        profile=blank!;
        updating=true;
        VehicleMode.SelectedItem=profile.VehicleMode;
        updating=false;
        RefreshViews();
        Apply();
    }

    private int DeleteProfiles(Window owner,string[] requested)
    {
        var paths = requested.Where(path => !SamePath(path,Profile.Active) && File.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0) return 0;
        var prompt = "Delete these saved profiles?\n\n" + string.Join("\n",paths.Take(12).Select(ProfileDisplayName));
        if (paths.Length > 12) prompt += $"\nAnd {paths.Length-12} more.";
        if (dirty && paths.Any(path => SamePath(path,selectedProfilePath))) prompt += "\n\nUnapplied edits to the selected profile will be discarded.";
        if (MessageBox.Show(owner,prompt,"Delete Profiles",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return 0;
        if (mfd?.FlushPlayerNotes() == false) return 0;
        if (volumeSave.IsEnabled) SaveAmbience();
        var active = paths.Any(path => SamePath(path,selectedProfilePath))
            ? Profile.OpenAtStartup(Profile.Active,LastProfilePath,preferences["Hardware"] as JsonObject) : null;
        var deleted = new List<string>();
        try
        {
            foreach (var path in paths)
            {
                File.Delete(path);
                deleted.Add(path);
            }
        }
        finally
        {
            var activeDeleted = deleted.Any(path => SamePath(path,LastProfilePath));
            if (activeDeleted) { preferences["LastActiveProfile"]=null; SavePreferences(); }
            if (active != null && deleted.Any(path => SamePath(path,selectedProfilePath)))
            {
                SelectWorkspaceProfile(LastProfilePath);
                profile=active;
                dirty=false;
                updating=true;
                VehicleMode.SelectedItem=profile.VehicleMode;
                updating=false;
                RefreshViews();
            }
            if (restoreWorkspace && deleted.Count > 0)
            {
                foreach (var path in deleted) workspacePlacements.Remove(NotesKey(path));
                SaveWorkspacePlacements();
            }
            RefreshLibrary();
            if (deleted.Count > 0) SetStatus($"Deleted {deleted.Count} saved profile(s). The current SE2 configuration is still active.");
        }
        return deleted.Count;
    }

    private void ProfileManagerClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        IEnumerable<string> Paths() => selectedProfilePath is { } path ? LibraryFiles().Append(path) : LibraryFiles();
        var manager = new ProfileManagerWindow(Paths,() => LastProfilePath,() => ProfileDisplayName(selectedProfilePath),
            DeleteProfiles,(owner,path) => NameProfile(owner,true,SamePath(path,Profile.Active) ? null : path),
            owner => Load(Profile.Active,true,owner),Apply,SetFolder,() => NamedProfiles,() => BackupFolder,
            ImportBindings,
            (owner, path) => Load(path, SamePath(path, Profile.Active), owner, matchControllers: true),
            saveAs: owner => NameProfile(owner,false,saveAs:true)) { Owner = this };
        manager.ShowDialog();
        RefreshLibrary();
    });

    private void ReviewBindingsClick(object sender, RoutedEventArgs e) =>
        Try(() => BindingReview.Show(profile, this));

    private void ImportBindingsClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        ImportBindings(this);
        RefreshLibrary();
    });

    private void ImportBindings(Window owner)
    {
        var importer = new ImportBindingsWindow(profile, NamedProfiles, (dialog, target) => EditHardware(dialog, target) != HardwareEdit.Cancelled) { Owner = owner };
        if (importer.ShowDialog()!=true || importer.SavedPath is not { } path) return;
        if (importer.LoadAfterImport) Load(path,false,owner);
        if (!SamePath(path,selectedProfilePath))
            SetStatus($"Created {ProfileDisplayName(path)}. Load it in Profiles, then open OCS Keybindings → Imported inputs.");
        else SetStatus("Imported profile active. Check each device in OCS Keybindings → Imported inputs and save any changes.");
    }

    private void SetFolder(Window owner)
    {
        var dialog = new OpenFolderDialog { Title = "Select the profile backup folder", InitialDirectory = BackupFolder };
        if (dialog.ShowDialog(owner) != true) return;
        preferences["BackupFolder"] = dialog.FolderName;
        SavePreferences();
        RefreshLibrary();
        SetStatus("Backup folder: " + BackupFolder);
    }
    private void OpenProfilesFolderClick(object sender, RoutedEventArgs e) => Try(() => ProfileManagerWindow.OpenFolder(NamedProfiles));
    private void OpenProfileBackupFolderClick(object sender, RoutedEventArgs e) => Try(() => ProfileManagerWindow.OpenFolder(BackupFolder));
    private void ChooseProfileBackupFolderClick(object sender, RoutedEventArgs e) => Try(() => SetFolder(this));
    private void Backup(object sender, RoutedEventArgs e) => Try(() => SaveProfileAs(this));
    private void SaveChangesClick(object sender,RoutedEventArgs e) => SaveChangesToProfile(this);

    internal bool SaveChangesToProfile(Window owner, Action<string>? feedback = null)
    {
        try
        {
            bool saved = selectedProfilePath == null ? SaveProfileAs(owner) : SaveCurrent(selectedProfilePath);
            feedback?.Invoke(saved ? $"Saved to {ProfileDisplayName(selectedProfilePath)}." : "Profile not saved.");
            return saved;
        }
        catch (Exception error)
        {
            string message = "Could not save the profile. " + error.Message;
            SetStatus(message);
            feedback?.Invoke(message);
            return false;
        }
    }

    private bool SaveProfileAs(Window owner)
    {
        Directory.CreateDirectory(BackupFolder);
        var dialog = new SaveFileDialog { InitialDirectory = BackupFolder, Filter = "SE2 Controls profile (*.se2controls)|*.se2controls",
            AddExtension = true, DefaultExt = ".se2controls", FileName = selectedProfilePath == null ? "My HOSAS profile"
                : ProfileDisplayName(selectedProfilePath), Title = "Save Profile As" };
        if (dialog.ShowDialog(owner) != true) return false;
        var name = Path.GetExtension(dialog.FileName).Equals(".se2controls",StringComparison.OrdinalIgnoreCase)
            ? dialog.FileName : dialog.FileName + ".se2controls";
        return SaveCurrent(name);
    }
    private void LoadBackup(object sender, RoutedEventArgs e) => Try(() =>
    {
        var dialog = new OpenFileDialog { InitialDirectory = BackupFolder, Filter = "SE2 Controls profiles (*.se2controls;*.json)|*.se2controls;*.json|SE2 Controls profile (*.se2controls)|*.se2controls|Legacy JSON profile (*.json)|*.json", Title = "Load Saved Profile" };
        if (dialog.ShowDialog(this) == true) Load(dialog.FileName, false, offerMatching: true);
    });

    private bool? ChooseProfileMatching(Window owner)
    {
        bool? match = null;
        var layout = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Owner = owner, Title = "Load saved profile", Content = layout, Width = 500,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground
        };
        layout.Children.Add(new TextBlock
        {
            Text = "Moved this profile from another PC? Match each controller to its saved hardware slot to keep all of its bindings.",
            TextWrapping = TextWrapping.Wrap
        });
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var load = new Button { Content = "Load as saved", IsDefault = true, Margin = new Thickness(0, 0, 8, 4) };
        var identify = new Button { Content = "Match controllers", Margin = new Thickness(0, 0, 8, 4) };
        load.Click += (_, _) => { match = false; dialog.DialogResult = true; };
        identify.Click += (_, _) => { match = true; dialog.DialogResult = true; };
        buttons.Children.Add(load);
        buttons.Children.Add(identify);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        layout.Children.Add(buttons);
        return dialog.ShowDialog() == true ? match : null;
    }

    private void Apply() => SaveCurrent(selectedProfilePath);

    private bool SaveProfileCopy(string path)
    {
        if (mfd?.FlushPlayerNotes() == false) return false;
        if (File.Exists(path)) throw new IOException("That profile name is already in use.");

        // Stage changes with independent note and radar identities. A failed
        // create must leave all live controls attached to the original profile.
        var copy = profile.CopyForSaveAs();
        CopyNotesForNewProfile(copy);
        copy.Save(path,overwrite:false);
        copy.Save(Profile.Active);
        volumeSave.Stop();
        foreach (string key in new[] { "NotesId", "MfdRadarProfileId", "TrackingShortcutEnabled" })
            if (copy.Data[key] is { } value) profile.Data[key] = value.DeepClone();
        if (mfd != null) mfd.Navigation.RadarProfile = (string)profile.Data["MfdRadarProfileId"]!;
        return ActivateSavedProfile(path);
    }

    private bool SaveCurrent(string? path)
    {
        if (mfd?.FlushPlayerNotes() == false) return false;
        if (volumeSave.IsEnabled) SaveAmbience();
        if (selectedProfilePath != null && !SamePath(path,selectedProfilePath)) CopyNotesForNewProfile(profile);
        if (selectedProfilePath != null && !SamePath(path,selectedProfilePath) &&
            profile.Data["MfdRadarProfileId"] != null && mfd != null)
            profile.Data["MfdRadarProfileId"] = mfd.Navigation.RadarProfile = Guid.NewGuid().ToString("N");
        if (path != null && !SamePath(path,Profile.Active))
            profile.Save(path);
        profile.Save(Profile.Active);
        return ActivateSavedProfile(path);
    }

    private bool ActivateSavedProfile(string? path)
    {
        SelectWorkspaceProfile(path, copyPlacement: true);
        dirty = false;
        RememberActiveProfile();
        mfd?.UpdatePlayerNotes();
        RefreshLibrary();
        SetStatus($"Saved {ProfileDisplayName(selectedProfilePath)} as active. SE2 reloads it automatically.");
        return true;
    }

    private void ManualClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        var file=Path.Combine(AppContext.BaseDirectory,"Operator's Manual.pdf");
        if(!File.Exists(file)) throw new FileNotFoundException("Operator's Manual.pdf is missing from the app folder.");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute=true });
    });

    private void PatchNotesClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        var notes = OwnedWindows.OfType<PatchNotesWindow>().FirstOrDefault();
        if (notes != null)
        {
            if (notes.WindowState == WindowState.Minimized) notes.WindowState = WindowState.Normal;
            notes.Activate();
            return;
        }
        var window = new PatchNotesWindow { Owner = this };
        TrackWorkspaceWindow(NotesPlacement, window);
        window.Show();
    });
    private async void LaunchClick(object sender, RoutedEventArgs e)
    {
        if (!Installation.HasStandaloneLauncher)
        {
            const string message = "The direct-launch files are missing. Run SE2OCS Setup again to restore them. You can still use Launch through SE2PL if the loader is installed.";
            SetStatus(message);
            MessageBox.Show(this, message, "Direct launch setup", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var choices = new StackPanel { Margin = new Thickness(18) };
        var dialog = new Window
        {
            Title = "Launch SE2 Directly", Owner = this, Content = choices,
            Width = 370, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Shell"), Foreground = (Brush)FindResource("Text")
        };
        bool playtest = false;
        var singlePlayer = new Button { Content = "Launch Single Player", Margin = new Thickness(0, 0, 0, 8), MinHeight = 40 };
        var multiplayer = new Button { Content = "Launch Multiplayer Play Test", Margin = new Thickness(0, 0, 0, 8), MinHeight = 40 };
        singlePlayer.Click += (_, _) => dialog.DialogResult = true;
        multiplayer.Click += (_, _) => { playtest = true; dialog.DialogResult = true; };
        choices.Children.Add(singlePlayer);
        choices.Children.Add(multiplayer);
        var managePlugins = new Button { Content = "Manage direct-launch plugins", Margin = new Thickness(0, 0, 0, 8), MinHeight = 34 };
        managePlugins.Click += (_, _) => OpenPluginManager(dialog);
        choices.Children.Add(managePlugins);
        choices.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinHeight = 34 });
        AppTextSize.FitDialog(dialog, choices, 312);
        if (dialog.ShowDialog() != true) return;
        LaunchButton.IsEnabled = false;
        try
        {
            Se2Bindings.ApplyPending();
            Apply();
            await Installation.LaunchStandalone(playtest, ReadPlugins().Where(plugin => plugin.Enabled(playtest)).Select(plugin => plugin.Path));
            SetStatus("Direct launch requested.");
        }
        catch (Exception error) { SetStatus(error.Message); }
        finally { LaunchButton.IsEnabled = true; }
    }
    private void MfdBindingsClick(object sender, RoutedEventArgs e)
    {
        OpenMfdBindings();
    }
    private void LaunchThroughSe2PlClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        Se2Bindings.ApplyPending();
        Apply();
        using var loader = System.Diagnostics.Process.Start(Se2PlLaunch.Prepare())
            ?? throw new InvalidOperationException("Could not open SE2 Plugin Loader.");
        SetStatus("Choose regular SE2 or Multiplayer Playtest and launch with SE2OCS enabled in the loader.");
    });

    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && VehicleMode.SelectedItem is string mode) { profile.VehicleMode = mode; Change("Cockpit mode changed."); }
    }

    private Model? ModelFor(Slot slot)
    {
        var saved = profile.HardwareFor(slot).Model;
        if ((string?)profile.Data["Hardware"]?[slot.Id]?["Brand"] == CustomHardwareDevice.Brand &&
            CustomHardwareDevice.Read(profile,slot) is { } custom)
            return new Model(CustomHardwareDevice.Brand,custom.Name,profile.HardwareFor(slot).Type,"custom");
        return Catalog.Models.FirstOrDefault(model => model.Name == saved);
    }

    private void TobiiClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        var window = new TobiiSetupWindow(profile.TobiiPort,profile.TobiiSource,profile.TrackerModel,profile.Tracking,profile.TobiiDeadZone,(port,source,model,tracking,deadZone) =>
        {
            SaveRadarProfile();
            var active=File.Exists(Profile.Active)?Profile.Open(Profile.Active):Profile.Empty();
            active.TobiiPort=port;
            active.TobiiSource=source;
            active.TrackerModel=model;
            active.TobiiDeadZone=deadZone;
            active.SetTracking(tracking.Enabled,tracking.Ship,tracking.Vehicle,tracking.OnFoot);
            active.Save(Profile.Active);
            profile.TobiiPort=port;
            profile.TobiiSource=source;
            profile.TrackerModel=model;
            profile.TobiiDeadZone=deadZone;
            profile.SetTracking(tracking.Enabled,tracking.Ship,tracking.Vehicle,tracking.OnFoot);
        }) { Owner=this };
        if (window.ShowDialog() == true)
        {
            profile.TobiiPort=window.Port;
            profile.TobiiSource=window.Source;
            profile.TrackerModel=window.TrackerModel;
            profile.TobiiDeadZone=window.DeadZone;
            var tracking=window.Tracking;
            profile.SetTracking(tracking.Enabled,tracking.Ship,tracking.Vehicle,tracking.OnFoot);
            Change("Eye tracker settings updated.");
            if (window.SaveProfile) SaveChangesToProfile(this);
        }
    });

    private void HardwareClick(object sender, RoutedEventArgs e)
    {
        var edit = EditHardware(this, profile);
        if (edit == HardwareEdit.Cancelled) return;
        mfdBindingProfile = shortcutProfile = null;
        RefreshViews();
        mfdSetup?.RefreshBindings();
        if (edit == HardwareEdit.SaveProfile)
        {
            Change("Custom hardware added to this profile.");
            SaveChangesToProfile(this);
            return;
        }
        Try(() =>
        {
            var active = File.Exists(Profile.Active) ? Profile.Open(Profile.Active) : Profile.Empty();
            var savedPath = selectedProfilePath;
            var saved = savedPath != null && !SamePath(savedPath, Profile.Active) && File.Exists(savedPath)
                ? Profile.Open(savedPath) : null;
            active.CopyHardwareFrom(profile);
            saved?.CopyHardwareFrom(profile);
            active.Save(Profile.Active);
            if (saved != null) saved.Save(savedPath!);
            SetStatus(dirty
                ? "Hardware saved. SE2 reloads it automatically. Other edits still need Save Changes."
                : "Hardware saved. SE2 reloads it automatically.");
        });
    }

    private enum HardwareEdit { Cancelled, SaveHardware, SaveProfile }

    private HardwareEdit EditHardware(Window owner, Profile target, bool matchOnly = false, Action<Window>? preview = null)
    {
        // The picker and the slot controls share a draft until Hardware Setup is accepted.
        var draft = matchOnly ? target : Profile.ForImport(target);
        var result = HardwareEdit.SaveHardware;
        string? customSlot = null;
        string? previousLeft = target.DeviceSelector("left");
        bool inheritedSem = target.DeviceSelector("sem") == null;
        var identifiedSlots = new HashSet<string>(StringComparer.Ordinal);
        var pendingRemoval = new HashSet<Slot>();
        var wings = new Dictionary<string,WingPicker>();
        int sourceWidth = matchOnly ? 265 : 200;
        var selections = new List<(Slot Slot, ComboBox Type, ComboBox Brand, ComboBox Model, TextBox WindowsDevice, Action Reload)>();
        var panel = new StackPanel { Margin = new Thickness(16) };
        var rows = new StackPanel();
        var list = new ScrollViewer
        {
            Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(160, Math.Min(550, (SystemParameters.WorkArea.Height - 72) / AppTextSize.Factor - 175)),
            Margin = new Thickness(0, 0, 0, 6)
        };
        var dialog = new Window { Owner = owner, Content = panel, Title = matchOnly ? "Match saved controllers" : "Hardware setup", Width = 1130,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("Panel"), Foreground = (Brush)FindResource("Text"), ResizeMode = ResizeMode.NoResize };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        if (!matchOnly)
        {
            var add = new Button
            {
                Content = "Add Custom Hardware…", VerticalAlignment = VerticalAlignment.Center,
                Background = MfdDisplayWindow.ColorBrush("#285070"), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(16, 0, 0, 0),
                ToolTip = "Set up an unlisted controller, import a layout or export one to share."
            };
            DockPanel.SetDock(add, Dock.Right);
            header.Children.Add(add);
            add.Click += (_, _) => Try(AddCustomHardware);
            var addPanel = new Button
            {
                Content = "Add Panel", VerticalAlignment = VerticalAlignment.Center,
                Background = MfdDisplayWindow.ColorBrush("#285070"), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "Add a panel slot to this profile. Save hardware setup to keep it."
            };
            DockPanel.SetDock(addPanel, Dock.Right);
            header.Children.Add(addPanel);
            addPanel.Click += (_, _) => Try(() =>
            {
                var slot = Catalog.AddPanel(draft);
                int position = Array.IndexOf(Catalog.SlotsFor(draft), slot);
                AddSlotRow(slot, position);
                list.UpdateLayout();
                selections[position].Brand.Focus();
                ((FrameworkElement)rows.Children[position]).BringIntoView();
            });
        }
        var instructions = new StackPanel();
        instructions.Children.Add(new TextBlock
        {
            Text = matchOnly ? "Match saved controllers" : "Hardware Setup",
            FontSize = 23, FontWeight = FontWeights.SemiBold
        });
        instructions.Children.Add(new TextBlock
        {
            Text = matchOnly
                ? "Click Identify, then move or press a control on the matching device. Other slots keep their saved IDs and bindings."
                : "Choose a model, click Identify and use a control. Open OCS Keybindings to view the device and assign actions.",
            Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        });
        header.Children.Add(instructions);
        panel.Children.Add(header);
        var labels = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,0,8) };
        foreach (var (label,width) in new (string,int)[] { ("Slot",150),("Peripheral type",153),("Brand",113),("Model",288),("Windows device name or GUID",sourceWidth) })
            labels.Children.Add(new TextBlock { Text = label, Width = width, FontWeight=FontWeights.SemiBold, Foreground=(Brush)FindResource("Muted") });
        panel.Children.Add(labels);
        panel.Children.Add(list);
        foreach (var slot in Catalog.SlotsFor(draft)) AddSlotRow(slot, selections.Count);

        void AddSlotRow(Slot slot, int position)
        {
            if (matchOnly && string.IsNullOrWhiteSpace(target.DeviceSelector(slot.Id)) &&
                target.HardwareFor(slot).Model == "None") return;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7), Background=(Brush)FindResource("NavigationSurface") };
            var label = new DockPanel { Width = 150 };
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(label);
            row.Children.Add(controls);
            var type = new ComboBox { Width = 145, ItemsSource = Catalog.Types, Margin = new Thickness(0,0,8,0) };
            var brand = new ComboBox { Width = 105, Margin = new Thickness(0,0,8,0) };
            var model = new ComboBox { Width = 280, Margin = new Thickness(0,0,8,0) };
            var source = new TextBox { Width = sourceWidth, VerticalContentAlignment = VerticalAlignment.Center };
            if (matchOnly)
            {
                type.IsEnabled = brand.IsEnabled = model.IsEnabled = false;
                source.IsReadOnly = true;
            }
            var wing=wings[slot.Id]=new WingPicker(model,brand,matchOnly);
            controls.Children.Add(type); controls.Children.Add(brand); controls.Children.Add(wing.Model); controls.Children.Add(wing.Source(source));
            var identify = new Button { Content="Identify", Margin=new Thickness(7,0,0,0), Padding=new Thickness(7,4,7,4) };
            controls.Children.Add(identify);
            if (!matchOnly && Catalog.IsExtraPanel(slot))
            {
                var remove = new Button
                {
                    Content = "Remove", Width = 68, Margin = new Thickness(0,0,8,0), Padding = new Thickness(4),
                    Background = MfdDisplayWindow.ColorBrush("#60313F"),
                    ToolTip = $"Remove {slot.Label} and its bindings from this profile when you save."
                };
                remove.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(IsEnabled)) { Source = identify });
                DockPanel.SetDock(remove, Dock.Right);
                label.Children.Add(remove);
                var notice = new TextBlock
                {
                    Text = $"Saving will remove {slot.Label} and its bindings from this profile.",
                    Foreground = MfdDisplayWindow.ColorBrush("#FFCE79"), VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed
                };
                row.Children.Add(notice);
                remove.Click += (_, _) =>
                {
                    // Keep the row and its unsaved edits available for Undo until the dialog commits.
                    bool removing = pendingRemoval.Add(slot);
                    if (!removing) pendingRemoval.Remove(slot);
                    controls.Visibility = removing ? Visibility.Collapsed : Visibility.Visible;
                    notice.Visibility = removing ? Visibility.Visible : Visibility.Collapsed;
                    remove.Content = removing ? "Undo" : "Remove";
                    remove.Background = MfdDisplayWindow.ColorBrush(removing ? "#285070" : "#60313F");
                    remove.ToolTip = removing ? $"Keep {slot.Label} and its bindings." :
                        $"Remove {slot.Label} and its bindings from this profile when you save.";
                };
            }
            label.Children.Add(new TextBlock { Text = slot.Label, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = slot.Label });
            identify.Click += async (_, _) =>
            {
                identify.IsEnabled=false;
                try
                {
                    SetStatus("Move or press one control on the device you want to identify.");
                    identify.Content="Move / press";
                    hardware ??= new VkbDevices(_ => { });
                    var hwnd = new WindowInteropHelper(this).Handle;
                    var now = DateTime.UtcNow;
                    var baseline = new Dictionary<Guid,int[]>();
                    while (dialog.IsVisible && (DateTime.UtcNow-now).TotalSeconds < 8)
                    {
                        await Task.Delay(40);
                        var candidates = new List<VkbDevices.Device>();
                        foreach (var device in hardware.Poll(hwnd))
                        {
                            if (device.State is not { } state || device.Previous is not { } previous) continue;
                            var id = device.Info.InstanceGuid;
                            var values = Values(state);
                            if ((DateTime.UtcNow-now).TotalMilliseconds < 420 || !baseline.TryGetValue(id,out var start))
                            { baseline[id]=values; continue; }
                            var button = state.Buttons.Where((pressed,index) => pressed && !previous.Buttons[index]).Any();
                            var axis = values.Where((value,index) => Math.Abs(value-start[index])>9000).Any();
                            var pov = state.PointOfViewControllers.Where((value,index) => value >= 0
                                && value != previous.PointOfViewControllers[index]).Any();
                            if (button || axis || pov) candidates.Add(device);
                        }
                        if (candidates.Count != 1) continue;
                        var chosen = candidates[0];
                        identifiedSlots.Add(slot.Id);
                        source.Text = chosen.Info.InstanceGuid.ToString("D");
                        source.ToolTip = chosen.Info.ProductName.Trim();
                        identify.Content = "Found";
                        if(!matchOnly && brand.SelectedItem as string==Winwing.Brand)
                            wing.Capture(chosen);
                        return;
                    }
                    identify.Content = "Retry";
                }
                catch (Exception ex) { SetStatus(ex.Message); identify.Content = "Retry"; }
                finally { identify.IsEnabled=true; }
            };
            var feedback = new Button { Content = "Feedback", Margin = new Thickness(6, 0, 0, 0), ToolTip = "Test force feedback or vibration for this hardware slot" };
            feedback.Click += (_, _) =>
            {
                if(brand.SelectedItem as string==Winwing.Brand && !Guid.TryParse(source.Text,out _))
                {
                    SetStatus("Identify the WINWING device before testing feedback.");
                    return;
                }
                var testWindow = new Window
                {
                    Owner = dialog, Title = "Force Feedback and Vibration",
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    SizeToContent = SizeToContent.Height, Width = 430, ShowInTaskbar = false,
                    Background = Background, Foreground = Foreground
                };
                var instance = Guid.TryParse(source.Text, out var deviceId) ? deviceId : Guid.Empty;
                testWindow.Content = new Border { Padding = new Thickness(18), Child = new HardwareFeedbackTest(testWindow, instance,brand.SelectedItem as string==Winwing.Brand) };
                testWindow.ShowDialog();
            };
            if (!matchOnly) controls.Children.Add(feedback);
            rows.Children.Insert(position, row);
            CustomHardwareDevice? custom = null;
            void UpdateModels() {
                model.ItemsSource = custom != null && (string?)brand.SelectedItem == CustomHardwareDevice.Brand
                    ? new[] { "None", custom.Name } : new[] { "None" }.Concat(Catalog.Models.Where(m => m.Type == (string?)type.SelectedItem
                    && m.Brand == (string?)brand.SelectedItem).Select(m => m.Name));
                model.SelectedIndex = 0;
            }
            void UpdateBrands() {
                brand.ItemsSource = new[] { "None" }.Concat(Catalog.Models.Where(m => m.Type == (string?)type.SelectedItem).Select(m => m.Brand).Distinct())
                    .Concat(custom != null ? new[] { CustomHardwareDevice.Brand } : []);
                brand.SelectedIndex = 0;
            }
            type.SelectionChanged += (_, _) => UpdateBrands();
            brand.SelectionChanged += (_, _) => UpdateModels();
            void Reload()
            {
                custom = CustomHardwareDevice.Read(draft, slot);
                var current = draft.HardwareFor(slot);
                // A new or renamed custom layout can keep the same type and brand.
                if ((string?)type.SelectedItem == current.Type) UpdateBrands();
                else type.SelectedItem = current.Type;
                var known = Catalog.Models.FirstOrDefault(item => item.Name == current.Model);
                bool isCustom = (string?)draft.Data["Hardware"]?[slot.Id]?["Brand"] == CustomHardwareDevice.Brand && custom != null;
                brand.SelectedItem = isCustom ? CustomHardwareDevice.Brand : known?.Brand ?? "None";
                model.SelectedItem = isCustom ? custom!.Name : known?.Name ?? "None";
                wing.Load(draft,slot);
                source.Text = draft.DeviceSelector(slot.Id) ?? (slot.Id == "sem" ? draft.DeviceSelector("left") : "") ?? "";
                source.ToolTip = null;
                identify.Content = "Identify";
            }
            Reload();
            selections.Insert(position, (slot, type, brand, model, source, Reload));
        }
        var save = new Button
        {
            Content = matchOnly ? "Load matched profile" : "Save hardware setup", Style=(Style)FindResource("StationPrimary"),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        commands.Children.Add(save);
        commands.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });
        panel.Children.Add(commands);
        void StageRows()
        {
            foreach (var row in selections)
            {
                if (pendingRemoval.Contains(row.Slot)) continue;
                var selector = row.WindowsDevice.Text.Trim();
                if (row.Slot.Id == "sem" && (SamePath(selector, draft.DeviceSelector("left")) ||
                    (inheritedSem && SamePath(selector, previousLeft)))) selector = "";
                draft.SetHardware(row.Slot,(string?)row.Type.SelectedItem ?? row.Slot.Type,
                    (string?)row.Brand.SelectedItem ?? "None",(string?)row.Model.SelectedItem ?? "None",selector);
                if(row.Brand.SelectedItem as string==Winwing.Brand)
                    wings[row.Slot.Id].Save(draft,row.Slot,selector);
            }
        }
        void AddCustomHardware()
        {
            StageRows();
            var wanted = customSlot ?? (Device.SelectedIndex >= 0 && Device.SelectedIndex < deviceSlots.Length
                ? deviceSlots[Device.SelectedIndex].Id : null);
            var available = selections.Select(row => row.Slot).Where(slot => !pendingRemoval.Contains(slot)).ToArray();
            int initial = Math.Max(0, Array.FindIndex(available, slot => slot.Id == wanted));
            if (ShowCustomHardware(dialog, draft, available, initial, ReferenceEquals(target, profile)) is not { } added) return;
            customSlot = added.Slot.Id;
            selections.Single(row => row.Slot.Id == added.Slot.Id).Reload();
            if (added.SaveProfile) Commit(HardwareEdit.SaveProfile);
        }
        void Commit(HardwareEdit choice)
        {
            if (matchOnly)
            {
                var matches = selections.Where(row => identifiedSlots.Contains(row.Slot.Id))
                    .ToDictionary(row => row.Slot.Id, row => Guid.Parse(row.WindowsDevice.Text), StringComparer.Ordinal);
                if (target.MatchControllers(matches) is { } error)
                {
                    MessageBox.Show(dialog, error, dialog.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                dialog.DialogResult = true;
                return;
            }
            var populated = selections.Where(row => row.Slot.Id is "left" or "right" && (string?)row.Model.SelectedItem != "None" && Guid.TryParse(row.WindowsDevice.Text,out _));
            if (populated.GroupBy(row => Guid.Parse(row.WindowsDevice.Text)).Any(group => group.Count()>1))
            {
                MessageBox.Show(dialog,"Two selected slots have the same device ID. Identify each physical stick separately.","Hardware setup");
                return;
            }
            StageRows();
            foreach (var slot in pendingRemoval)
            {
                draft.RemoveExtraPanel(slot);
                if (customSlot == slot.Id) customSlot = null;
            }
            target.CopyHardwareFrom(draft);
            result = choice;
            dialog.DialogResult = true;
        }
        save.Click += (_, _) => Commit(HardwareEdit.SaveHardware);
        AppTextSize.FitDialog(dialog,panel,1095);
        if(dialog.Content==panel)
        {
            dialog.MaxHeight=SystemParameters.WorkArea.Height-28;
            dialog.MaxWidth=SystemParameters.WorkArea.Width-20;
            dialog.Content=null;
            dialog.Content=new ScrollViewer {Content=panel,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        }
        if (preview!=null)
        {
            dialog.ShowInTaskbar=false;
            dialog.ShowActivated=false;
            dialog.WindowStartupLocation=WindowStartupLocation.Manual;
            dialog.Left=-3000;
            dialog.Show();
            try { preview(dialog); }
            finally { dialog.Close(); }
            return HardwareEdit.Cancelled;
        }
        if (dialog.ShowDialog() != true) return HardwareEdit.Cancelled;
        if (customSlot != null && ReferenceEquals(target, profile)) SyncDeviceSlots(customSlot);
        return result;
    }

    private void DeviceChanged(object sender, SelectionChangedEventArgs e) { if (!updating) RefreshViews(); }
    private void AngleChanged(object sender, SelectionChangedEventArgs e) => DisplayHardwareView();

    private void DisplayHardwareView()
    {
        if (updating) return;
        timer.Stop();
        capture = null;
        Select(null, null);
        editingHat = null;
        view = Angle.SelectedItem as View;
        HighlightView();
        Render();
    }

    private void RefreshViews()
    {
        wingPage=0;
        if (!ReferenceEquals(profile, mfdProfile))
            RestoreHome(HomeSettings.Read(profile.Data["Home"] as JsonObject));
        SynchronizeMfdProfile();
        bindingsWindow?.RefreshProfile();
        mfd?.UpdatePlayerNotes();
        LoadBindingDevice();
    }

    private void LoadBindingDevice()
    {
        timer.Stop(); capture = null; adding = false; editingHat = null;
        Select(null, null);
        updating = true;
        SyncDeviceSlots();
        View[] options = [];
        if (Device.SelectedIndex >= 0 && Device.SelectedIndex < deviceSlots.Length)
        {
            var slot = deviceSlots[Device.SelectedIndex];
            var alias = slot.Id == "sem" && profile.DeviceSelector("sem") == null ? "left" : slot.Id;
            if (ModelFor(slot) is Model model)
                options = model.ViewKey switch
                {
                    "" when model.Brand==Winwing.Brand => [Winwing.Controls(profile,slot,model),
                        new View("winwing","Windows inputs",model.Brand + "/" + model.Name,[],slot.Id,slot.Id)],
                    "" => [new View(slot.Id,"Windows inputs",model.Brand + "/" + model.Name,[],slot.Id,alias)],
                    "keyboard" => [new View(slot.Id,"Keyboard hotkeys","",[],slot.Id,alias)],
                    "custom" when CustomHardwareDevice.Read(profile,slot) is { } custom =>
                        [.. custom.Photo != null && custom.Inputs.Any(row => row.X.HasValue)
                            ? new[] { new View(slot.Id, "Custom photo", "custom:" + slot.Id, custom.Points(alias, true), slot.Id, alias) } : [],
                         new View(slot.Id, "Custom inputs", "", custom.Points(alias, false), slot.Id, alias, ShowCustom:false),
                         new View(slot.Id,"Windows inputs","",[],slot.Id,alias)],
                    _ => Views.All.Where(v => v.Device == model.ViewKey).Select(v => v with { Slot = slot.Id, Alias = alias })
                        .Where(v => !v.RequiresCustom || profile.Points(v).Length > 0)
                        .Append(new View(slot.Id,"Windows inputs",model.Brand + "/" + model.Name,[],slot.Id,alias)).ToArray()
                };
            if (profile.ImportedPoints(slot.Id).Length>0)
                options = [new View(slot.Id,"Imported inputs","",[],slot.Id,alias), .. options];
        }
        Angle.ItemsSource = options;
        Angle.DisplayMemberPath = nameof(View.Name);
        Angle.SelectedIndex = options.Length > 0 ? 0 : -1;
        Angle.IsEnabled = options.Length > 1;
        view = options.FirstOrDefault();
        BuildViewButtons(options);
        updating = false;
        RefreshBindingChoices();
        Render();
    }

    private void Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element,x); Canvas.SetTop(element,y); Diagram.Children.Add(element);
    }
    private TextBlock Text(string text, double size, string brush = "Text") => new()
    {
        Text = text, FontSize = size >= 24 ? size / AppTextSize.Factor : size, Foreground = (Brush)FindResource(brush)
    };
    private void Render()
    {
        wingLast=null;
        inputTestLabels.Clear();
        Diagram.Children.Clear();
        arrangePhoto = null;
        UpdateDiagramSize();
        Diagram.Height = 550;
        AddCallout.IsEnabled = view != null;
        if (view == null)
        {
            if (Device.SelectedIndex == deviceSlots.Length) DrawKeyboard();
            else Place(Text("No model selected for this slot. Choose a model in Hardware setup.", 20, "Muted"), 22, 25);
            return;
        }
        if (editingHat is { } hat)
        {
            AddCallout.IsEnabled = false;
            DrawHat(view,hat);
            return;
        }
        if (view.Name == "Keyboard hotkeys")
        {
            AddCallout.IsEnabled = false;
            DrawKeyboard();
            return;
        }
        if (view.Name == "WINWING inputs")
        {
            DrawWinwing(view);
            return;
        }
        if (view.Name == "Custom inputs")
        {
            DrawCustomInputs(view);
            return;
        }
        if (view.Name is "Windows inputs" or "Imported inputs")
        {
            AddCallout.IsEnabled = false;
            DrawWindowsInputs(view);
            return;
        }
        ImageSource? asset;
        if (view.Photo.StartsWith("custom:",StringComparison.Ordinal))
        {
            var slot = deviceSlots.First(item => item.Id == view.Slot);
            asset = CustomHardwareDevice.Read(profile,slot)?.Image();
            if (asset == null)
            {
                DrawCustomInputs(view);
                return;
            }
        }
        else
        {
            try
            {
                asset = view.Photo.StartsWith("schematic:", StringComparison.Ordinal)
                    ? HardwareSchematics.Draw(view) : HardwarePhoto.Load(view.Photo);
            }
            catch (IOException)
            {
                AddCallout.IsEnabled = false;
                DrawWindowsInputs(view);
                return;
            }
        }
        if (!view.ShowCustom) AddCallout.IsEnabled = false;
        var keypad = AzeronViews.IsKeypad(view);
        var image = new Image { Source = asset, Stretch = keypad ? Stretch.Uniform : Stretch.Fill,
            Cursor = adding ? Cursors.Cross : Cursors.Arrow };
        image.MouseLeftButtonUp += (_, e) => {
            if (!adding || view == null || !view.ShowCustom) return;
            var position = e.GetPosition(image);
            var name = PromptName();
            adding = false;
            if (!string.IsNullOrWhiteSpace(name)) {
                var point = profile.Add(view, name.Trim(), position.X / image.ActualWidth, position.Y / image.ActualHeight);
                Select(point, null);
                Change("Photo callout added.");
            }
            Render();
        };
        var title = Text(view.Name.ToUpperInvariant(), 15, "Accent");
        Diagram.Children.Add(image);
        Diagram.Children.Add(title);
        var help = keypad ? Text("Choose a view above for the other keys. The profile switch stays in Azeron.\n"+
            "Detect a controller input or a key sent by the active Azeron profile.",13,"Muted") : null;
        if (help!=null)
        {
            help.TextWrapping=TextWrapping.Wrap;
            Diagram.Children.Add(help);
        }
        var points = profile.Points(view);
        var left = points.Where(p => p.X <= .5).OrderBy(p => p.Y).ThenBy(p=>p.X).ToArray();
        var right = points.Where(p => p.X > .5).OrderBy(p => p.Y).ThenByDescending(p=>p.X).ToArray();
        var leftLabels = DrawCallouts(view, left);
        var rightLabels = DrawCallouts(view, right);
        arrangePhoto = width =>
        {
            var layout = new HardwareLayout(width);
            var sideHeight = Math.Max(MeasureCallouts(leftLabels,layout.LabelWidth),MeasureCallouts(rightLabels,layout.LabelWidth));
            var photo = layout.Photo(sideHeight);
            image.Width=photo.Width;
            image.Height=photo.Height;
            Canvas.SetLeft(image,photo.X);
            Canvas.SetTop(image,photo.Y);
            Canvas.SetLeft(title,photo.X);
            Canvas.SetTop(title,photo.Y-27);
            var bottom=photo.Bottom;
            if (help!=null)
            {
                help.Width=photo.Width;
                help.Measure(new Size(photo.Width,double.PositiveInfinity));
                Canvas.SetLeft(help,photo.X);
                Canvas.SetTop(help,bottom+8);
                bottom+=8+help.DesiredSize.Height;
            }
            var leftBottom = ArrangeCallouts(layout,photo,left,leftLabels,true);
            var rightBottom = ArrangeCallouts(layout,photo,right,rightLabels,false);
            Diagram.Height=Math.Ceiling(Math.Max(bottom,Math.Max(leftBottom,rightBottom)))+3;
        };
        UpdateDiagramSize();
    }

    private void DrawWindowsInputs(View current)
    {
        if (current.Name == "Imported inputs")
        {
            DrawImportedInputs(current);
            return;
        }
        Place(Text(ModelFor(deviceSlots.Single(slot => slot.Id == current.Slot))?.Name ?? current.Name,24,"Accent"),18,18);
        var alias = current.Alias ?? current.Device;
        var identified = !string.IsNullOrWhiteSpace(profile.DeviceSelector(alias));
        Place(Text(identified ? "Detect an input, then assign an SE2 function. Move a hat in one direction at a time."
            : "Open Hardware setup and use Identify to pair this peripheral with its Windows device.",14,"Muted"),18,55);
        if (current.Device=="winwing")
            Place(Text("For the complete Windows control list, select WINWING inputs and click Read inputs.",13,"Muted"),18,121);
        else if (ModelFor(deviceSlots.Single(slot => slot.Id == current.Slot)) is { ViewKey:"" })
            Place(Text("A model-specific diagram has not been added for this peripheral yet.",13,"Muted"),18,121);
        var detect = new Button { Content="Detect new input", IsEnabled=identified };
        detect.Click += (_,_) =>
        {
            Select(new VkbHosasControl.Point("detect-new","New Windows input",0,0,"Any"),null);
            CaptureClick(detect,new RoutedEventArgs());
        };
        Place(detect,18,85);
        var direction = new Button { Content="Detect axis direction", IsEnabled=identified };
        direction.Click += (_,_) =>
        {
            Select(new VkbHosasControl.Point("detect-new","New axis direction",0,0,"AxisDirection"),null);
            CaptureClick(direction,new RoutedEventArgs());
        };
        Place(direction,171,85);
        var capabilities = Text("",13,"Muted");
        var inspect = new Button { Content="Read Windows input counts", IsEnabled=identified };
        inspect.Click += (_,_) => Try(() =>
        {
            hardware ??= new VkbDevices(_ => { });
            var matches = hardware.Poll(new WindowInteropHelper(this).Handle)
                .Where(device => MatchesDevice(profile.DeviceSelector(alias),device)).Take(2).ToArray();
            if (matches.Length != 1)
            {
                capabilities.Text = "Windows did not report a unique device. Reconnect it and use Identify.";
                return;
            }
            var counts = matches[0].Stick.Capabilities;
            capabilities.Text = $"Windows reports {counts.AxeCount} axes, {counts.ButtonCount} buttons, and {counts.PovCount} POV controls.";
        });
        Place(inspect,357,85);
        Place(capabilities,18,140);
        var controls = profile.Points(current);
        for (var index=0;index<controls.Length;index++)
        {
            var control = controls[index];
            DrawHatSlot(control,control.Label,profile.Input(current,control),18+(index%3)*311,173+(index/3)*124,287);
        }
        Diagram.Height = Math.Max(Diagram.Height,173+((controls.Length+2)/3)*124);
    }

    private void DrawImportedInputs(View current)
    {
        var controls=profile.ImportedPoints(current.Slot ?? current.Device);
        var ready=controls.Count(c=>profile.Input(current,c)!=null);
        Place(Text($"Imported inputs   ·   {ready} of {controls.Length} detected",24,"Accent"),18,18);
        var identified = !string.IsNullOrWhiteSpace(profile.DeviceSelector(current.Alias ?? current.Device));
        var match=new Button { Content="Match detected inputs",IsEnabled=identified,
            ToolTip="Fill empty bindings on this device from the imported actions. Existing choices are kept." };
        match.Click+=(_,_)=>{
            capture=null;
            timer.Stop();
            var count=profile.MatchMissingImports(current);
            if(count==0) { SetStatus("No empty matches found. Use Detect input on a specific row to pair it."); return; }
            Select(null,null);
            Render();
            Change($"Matched {count} imported control(s).");
        };
        Place(match,715,14);
        var hint = Text(!identified
            ? "Open Hardware setup and identify this device before detecting imported inputs."
            : ready==controls.Length ? "Check the assigned actions and axis directions. Save changes to profile after editing."
            : "Detect missing inputs here or on the controller diagram. For axes, start centered and move as shown.",14,"Muted");
        Place(hint,18,56);
        for(var index=0;index<controls.Length;index++)
        {
            var control=controls[index];
            var imported=profile.ImportedInput(current,control)!;
            var label=imported.Axis ? $"{control.Label} · move {imported.Positive}" : control.Label;
            DrawHatSlot(control,label,profile.Input(current,control),18+(index%3)*311,96+(index/3)*252,287,
                proposal:imported,allowDetect:identified,showDouble:imported.Assignments.Any(assignment=>assignment.Press=="Double"));
        }
        Diagram.Height=Math.Max(Diagram.Height,96+((controls.Length+2)/3)*252);
    }

    private readonly record struct HardwareLayout(double Width)
    {
        public double LabelWidth => Math.Clamp(Math.Round(Width*.24),192,270);
        public Rect Photo(double sideHeight)
        {
            double width=Math.Min(Width-2*(LabelWidth+14),660);
            double height=Math.Round(width*416/524);
            // Center short photos between the labels without moving the image down an entire long list.
            double top=Math.Clamp(Math.Round((sideHeight-height)/2),30,96);
            return new Rect((Width-width)/2,top,width,height);
        }
    }

    private sealed record PhotoCallout(StackPanel Panel, Polyline Line, Ellipse Pin, Polyline? Outline, Ellipse? Halo);
    private static double CalloutGap(int count) => count>=9 ? 4 : 8;

    private static double MeasureCallouts(PhotoCallout[] labels,double width)
    {
        double height=0;
        var gap=CalloutGap(labels.Length);
        foreach (var label in labels)
        {
            label.Panel.Width=width;
            label.Panel.Measure(new Size(width,double.PositiveInfinity));
            height+=Math.Ceiling(label.Panel.DesiredSize.Height)+gap;
        }
        return Math.Max(0,height-gap);
    }

    private static double ArrangeCallouts(HardwareLayout layout,Rect photo,Point[] points,PhotoCallout[] labels,bool left)
    {
        if (labels.Length==0) return 0;
        double x=left ? 0 : layout.Width-layout.LabelWidth;
        var heights=labels.Select(label=>Math.Ceiling(label.Panel.DesiredSize.Height)).ToArray();
        var centers=labels.Select(label=>Math.Round(((Button)label.Panel.Children[0]).DesiredSize.Height/2)).ToArray();
        var anchors=CalloutAnchors(photo,points);
        var rows=CalloutRows(photo,anchors,heights,centers);
        var starts=rows.Select((row,i)=>row+centers[i]).ToArray();
        var routes=CalloutRoutes(left ? layout.LabelWidth : x,left ? photo.Left : photo.Right,anchors,starts,left);
        for (int i=0;i<labels.Length;i++)
        {
            var label=labels[i];
            Canvas.SetLeft(label.Panel,x);
            Canvas.SetTop(label.Panel,rows[i]);
            label.Line.Points=new PointCollection(routes[i]);
            if (label.Outline!=null) label.Outline.Points=label.Line.Points;
            void CenterPin(Ellipse pin)
            {
                Canvas.SetLeft(pin,anchors[i].X-pin.Width/2);
                Canvas.SetTop(pin,anchors[i].Y-pin.Height/2);
            }
            CenterPin(label.Pin);
            if (label.Halo!=null) CenterPin(label.Halo);
        }
        return rows[^1]+heights[^1];
    }

    private static System.Windows.Point[] CalloutAnchors(Rect photo, Point[] points) =>
        points.Select(p=>new System.Windows.Point(photo.Left+photo.Width*p.X,photo.Top+photo.Height*p.Y)).ToArray();

    private static double[] CalloutRows(Rect photo,System.Windows.Point[] anchors,double[] heights,double[] centers)
    {
        if (anchors.Length==0) return [];
        // Wrapped names and multiple reverse-axis options need more room than a one-line assignment.
        double gap=CalloutGap(anchors.Length);
        var rows=new double[anchors.Length];
        for (int i=0;i<rows.Length;i++)
            rows[i]=Math.Max(i==0 ? 0 : rows[i-1]+heights[i-1]+gap,Math.Round(anchors[i].Y-centers[i]));
        double shift=Math.Clamp(rows[^1]+heights[^1]-photo.Bottom,0,rows[0]);
        for (int i=0;i<rows.Length;i++) rows[i]-=shift;
        return rows;
    }

    private static System.Windows.Point[][] CalloutRoutes(double boxEdge,double photoEdge,System.Windows.Point[] anchors,double[] starts,bool left)
    {
        var depths = anchors.Select(anchor => Math.Abs(anchor.X - boxEdge)).ToArray();
        var paths = starts.Select(start => new List<System.Windows.Point> { new(boxEdge,start) }).ToArray();
        // Keep the straight path where possible. At each anchor depth, open a gap only where the
        // straight paths would be crowded or out of order. Preserve their order between stations.
        foreach (var depth in depths.Append(Math.Abs(photoEdge-boxEdge)).Distinct().Order())
        {
            var active = Enumerable.Range(0,anchors.Length).Where(i => depths[i] >= depth).ToArray();
            var y = active.Select(i => paths[i][0].Y + (anchors[i].Y-paths[i][0].Y) * depth/depths[i]).ToArray();
            var pins = Enumerable.Range(0,active.Length).Where(j => depths[active[j]] == depth).ToArray();
            var lower = -1;
            foreach (var upper in pins.Append(active.Length))
            {
                var gap = 10d;
                if (lower >= 0 && upper < active.Length)
                    gap = Math.Min(gap,(y[upper] - y[lower]) / (upper - lower));
                for (var j = lower + 1; j < upper; j++)
                {
                    if (upper < active.Length) y[j] = Math.Min(y[j],y[upper] - gap*(upper-j));
                    if (j > 0) y[j] = Math.Max(y[j],y[j-1] + gap);
                }
                lower = upper;
            }
            for (var j = 0; j < active.Length; j++)
            {
                var path = paths[active[j]];
                var next = new System.Windows.Point(boxEdge + (left ? depth : -depth),y[j]);
                while (path.Count > 1)
                {
                    var a = path[^2];
                    var b = path[^1];
                    if (Math.Abs((b.X-a.X)*(next.Y-a.Y)-(next.X-a.X)*(b.Y-a.Y)) > .01) break;
                    path.RemoveAt(path.Count-1);
                }
                path.Add(next);
            }
        }
        return paths.Select(path => path.ToArray()).ToArray();
    }

    private PhotoCallout[] DrawCallouts(View current,Point[] points)
    {
        var labels = new PhotoCallout[points.Length];
        var brush = (Brush)FindResource("Accent");
        for (var i = 0; i < points.Length; i++)
        {
            var point = points[i];
            var input = profile.Input(current, point);
            var isHat = profile.IsHat(current,point);
            Polyline? outline=null;
            Ellipse? halo=null;
            if (AzeronViews.IsKeypad(current))
            {
                outline=new Polyline { Stroke=Brushes.Black, StrokeThickness=3, Opacity=.78, IsHitTestVisible=false };
                halo=new Ellipse { Width=11, Height=11, Fill=Brushes.Black, IsHitTestVisible=false };
                Diagram.Children.Add(outline);
                Diagram.Children.Add(halo);
            }
            var line=new Polyline { Stroke=brush, StrokeThickness=1.2, Opacity=.82, IsHitTestVisible=false };
            var pin=new Ellipse { Width=7,Height=7,Fill=brush,IsHitTestVisible=false };
            Diagram.Children.Add(line);
            Diagram.Children.Add(pin);
            var panel = new StackPanel();
            var header = new Button { Padding = new Thickness(4,2,4,2), MinHeight=28,
                Content = new TextBlock { Text=point.Label, TextWrapping=TextWrapping.Wrap, TextAlignment=System.Windows.TextAlignment.Center },
                FontSize = 15, FontWeight=FontWeights.SemiBold, ToolTip = point.Label+" · "+(isHat?"Hat":input?.Display??"Detect input") };
            Selector.SetIsSelected(header,point==selected);
            header.Click += (_, _) => { if (isHat) OpenHat(point); else { Select(point,input); Render(); } };
            panel.Children.Add(header);
            if (isHat)
            {
                var directions = HatSlots.DirectionsFor(point).ToArray();
                var hasCenter = HatSlots.HasCenter(point) || profile.Input(current,HatSlots.Part(point,"center","CenterPress"))!=null;
                var inputs = directions.Select(direction =>
                    profile.HatDirection(current,point,HatSlots.Part(point,direction.Key,"Direction"),direction.Angle));
                if (hasCenter) inputs = inputs.Append(profile.HatDirection(current,point,HatSlots.Part(point,"center","CenterPress"),-1));
                if (HatSlots.HasAnalog(point))
                    inputs = inputs.Concat(AxisIds.Select(channel => profile.Input(current,HatSlots.Part(point,"analog-"+channel,"Axis"))));
                if (profile.CustomHat(current,point) || profile.IsHatOrbit(current,point) && profile.ReadOrbitTuning(current,point).Analog)
                    inputs = inputs.Concat(new[] { "horizontal", "vertical" }.Select(channel => profile.Input(current,profile.HatAxis(current,point,channel)))).Distinct();
                WatchTestInput(header, inputs.Append(input));
                var bound = inputs.Count(id => profile.HasShipHold(id) || profile.EditorAssignments(id).Length + profile.EditorAssignments(id,"Double").Length + profile.EditorAssignments(id,"Long").Length > 0);
                var caption = AzeronViews.IsKeypad(current) && point.Hat == HatLayout.MiniStick
                    ? "Axes, directions + click" : point.Hat == HatLayout.AnalogClick ? "Axes + center click"
                    : $"{directions.Length} directions{(hasCenter ? " + center click" : "")}";
                var edit = new Button { Content=caption+" ›", ToolTip="Open "+caption,
                    Padding=new Thickness(3,1,3,1), FontSize=14, MinHeight=25 };
                edit.Click += (_, _) => OpenHat(point);
                panel.Children.Add(edit);
                var details=Text(profile.IsHatOrbit(current,point) ? "Whole hat · third-person orbit"
                    : profile.CustomHat(current,point) ? "Custom analog axes"
                    : HatSlots.HasAnalog(point) ? "Axes, directions and click"
                    : $"{bound} of {directions.Length + (hasCenter ? 1 : 0)} slots bound",13,"Muted");
                details.TextWrapping=TextWrapping.Wrap;
                panel.Children.Add(details);
            }
            else if (input == null)
            {
                var detect = new Button { Content = "Detect input", Padding = new Thickness(4,2,4,2), FontSize = 14, MinHeight=26, Foreground=(Brush)FindResource("Accent") };
                detect.Click += (_, _) => { Select(point,null); CaptureClick(detect,new RoutedEventArgs()); };
                panel.Children.Add(detect);
            }
            else
            {
                WatchTestInput(header, [input]);
                if (profile.HasShipHold(input))
                {
                    header.BorderBrush = brush;
                    header.ToolTip = point.Label + " · Hold for ship Boost";
                }
                var choices = profile.EditorFunctions(input,point.Kind);
                var assignments = profile.EditorAssignments(input);
                var box = new ComboBox { FontSize=14, Padding=new Thickness(6,0,0,0), MinHeight=27,
                    ItemsSource=choices, SelectedItem=GameActions.Display(assignments.FirstOrDefault() ?? "Unassigned"), IsTextSearchEnabled=true,
                    ToolTip=assignments.Length > 0 ? string.Join(", ",assignments.Select(GameActions.Display)) : "Assign an OCS or SE2 action" };
                SearchBindings(box);
                box.SelectionChanged += (_, _) => {
                    if (BindingSearch.IsRestoring(box) || box.SelectedItem is not string next) return;
                    if (!TryAssign(box, input, assignments.Length == 1 || next == "Unassigned" ? assignments.FirstOrDefault() : null, next, "Single")) return;
                    Select(point,input);
                    Change("Binding changed.");
                    Dispatcher.BeginInvoke(Render);
                };
                panel.Children.Add(box);
                if (input.Kind == "Axis") AddReverseChecks(panel,input);
            }
            Diagram.Children.Add(panel);
            labels[i]=new PhotoCallout(panel,line,pin,outline,halo);
        }
        return labels;
    }

    private void AddReverseChecks(Panel panel,InputId input)
    {
        var assignments = profile.Assignments(input);
        var checks = new StackPanel { Margin=new Thickness(2,3,0,0) };
        foreach (var function in assignments.Length == 0 ? new string?[] { null } : assignments)
        {
            var checkbox = new CheckBox
            {
                Content = new TextBlock { Text=assignments.Length > 1 ? "Reverse " + GameActions.Display(function!) : "Reverse axis",
                    TextWrapping=TextWrapping.Wrap },
                IsChecked = profile.AxisReverse(input,function), Foreground = (Brush)FindResource("Text"),
                FontSize = 14, Margin = new Thickness(0,0,4,0)
            };
            void Update(object sender,RoutedEventArgs args)
            {
                profile.SetAxisReverse(input,function,checkbox.IsChecked==true);
                if (selectedInput == input && CurrentBinding.SelectedItem is string active
                    && active == GameActions.Display(function ?? ""))
                    Invert.IsChecked = checkbox.IsChecked;
                Change("Axis direction changed.");
            }
            checkbox.Checked += Update;
            checkbox.Unchecked += Update;
            checks.Children.Add(checkbox);
        }
        panel.Children.Add(checks);
    }

    private void OpenHat(VkbHosasControl.Point point)
    {
        editingHat = point;
        Select(null,null);
        Render();
        SetStatus("Choose an input to assign a function.");
    }

    private void DrawHat(View current,VkbHosasControl.Point hat)
    {
        var back = new Button { Content="←  Back to controller" };
        back.Click += (_, _) => { editingHat=null; capture=null; timer.Stop(); Select(null,null); Render(); };
        Place(back,12,10);
        Place(Text(hat.Label,24,"Accent"),12,50);
        var custom=profile.CustomHat(current,hat);
        var mode=new ComboBox { Width=255,ItemsSource=new[]{"Individual direction bindings","Custom analog axes","Whole hat · third-person orbit"},
            SelectedIndex=profile.IsHatOrbit(current,hat)?2:custom?1:0 };
        mode.SelectionChanged+=(_,_)=>{
            capture=null;
            timer.Stop();
            Select(null,null);
            profile.SetHatMode(current,hat,mode.SelectedIndex==1,mode.SelectedIndex==2);
            Change($"{mode.SelectedItem} enabled.");
            Render();
        };
        Place(mode,385,54);
        bool orbit = profile.IsHatOrbit(current,hat);
        if (orbit)
        {
            var tune = new Button { Content = "Orbit Settings…", Padding = new Thickness(7,3,7,3) };
            tune.Click += (_,_) => EditOrbitSettings(current,hat);
            Place(tune,675,54);
        }
        if (custom || orbit && profile.ReadOrbitTuning(current,hat).Analog)
        {
            Place(Text(custom
                ? "Start centered. Detect each axis once, then choose a continuous action or assign each direction separately."
                : "Detect both orbit axes. Choose Custom analog axes above to use them for other actions.",13),12,91);
            for (var i=0;i<2;i++)
            {
                var axis=profile.HatAxis(current,hat,i==0?"horizontal":"vertical");
                var learned=profile.Input(current,axis);
                var x=12+320*i;
                DrawHatSlot(axis,i==0?"Horizontal axis":"Vertical axis",learned,x,120,298,assign:custom);
                if (!custom) continue;
                Place(Text("Directional actions",15,"Accent"),x,278);
                foreach (var sign in new[]{-1,1})
                {
                    var half=learned is { Kind:"Axis" } ? learned with { Kind="AxisDirection", Angle=sign } : null;
                    var title=i==0 ? sign<0 ? "←  Left  (−)" : "→  Right  (+)" : sign<0 ? "↑  Up  (−)" : "↓  Down  (+)";
                    var y=sign<0?310:388;
                    var label=new Button{Content=title,Width=298,Height=21,FontSize=12,Padding=new Thickness(2,0,2,0)};
                    label.Click+=(_,_)=>Select(axis,learned);
                    WatchTestInput(label,[half]);
                    Place(label,x,y);
                    var existing=profile.EditorAssignments(half).FirstOrDefault();
                    var box=new ComboBox { Width=298,MinHeight=26,FontSize=12,IsEnabled=half!=null,
                        ItemsSource=half==null ? new[]{"Detect the axis above"} : profile.EditorFunctions(half,half.Kind),
                        SelectedItem=half==null ? "Detect the axis above" : GameActions.Display(existing ?? "Unassigned") };
                    if (half!=null)
                    {
                        SearchBindings(box);
                        box.SelectionChanged+=(_,_)=>{
                            if (BindingSearch.IsRestoring(box) || box.SelectedItem is not string next ||
                                !TryAssign(box,half,existing,next,"Single")) return;
                            Select(axis,learned);
                            Change("Analog direction changed.");
                            Dispatcher.BeginInvoke(Render);
                        };
                    }
                    Place(box,x,y+21);
                }
            }
            if (custom)
            {
                Place(Text("Direction actions use the physical axis sign. Reverse axis affects continuous actions only.",13,"Muted"),12,476);
                Place(Text("Leave the full axis unassigned if you only want the directional actions.",13,"Muted"),12,500);
            }
            DrawCenter();
            return;
        }
        Place(Text(orbit
            ? profile.ReadOrbitTuning(current,hat).AutoDiagonals
                ? "Learn one POV direction, or learn each cardinal input separately. Whole POV orbit includes diagonals."
                : "Only the directions shown here will orbit. Detect each direction the hardware reports."
            :"Detect an input, then select its function.",13),12,91);
        foreach (var (key,label,angle) in HatSlots.DirectionsFor(hat))
        {
            var radians = angle * Math.PI / 18000;
            var col = 1 + Math.Round(Math.Sin(radians));
            var row = 1 - Math.Round(Math.Cos(radians));
            var slot = HatSlots.Part(hat,key,"Direction");
            DrawHatSlot(slot,label,profile.HatDirection(current,hat,slot,angle),12+col*215,120+row*115,200,
                !profile.IsHatOrbit(current,hat));
        }
        DrawCenter();
        void DrawCenter()
        {
            var center = HatSlots.Part(hat,"center","CenterPress");
            DrawHatSlot(center,HatSlots.HasCenter(hat) ? "●  Center click" : "●  Center click (if supported)",
                profile.Input(current,center),675,120,264);
        }
        if (HatSlots.HasAnalog(hat))
        {
            const int analogTop = 388;
            Place(Text("Analog channels",16),675,analogTop - 26);
            var twoAxes = hat.Hat is HatLayout.MiniStick or HatLayout.AnalogClick;
            var count = twoAxes ? 2 : AxisIds.Length;
            for (var index = 0; index < count; index++)
            {
                var channel = AxisIds[index];
                var label = twoAxes ? (index == 0 ? "Horizontal" : "Vertical") : channel;
                var slot = index<2 ? profile.HatAxis(current,hat,index==0?"horizontal":"vertical") : HatSlots.Part(hat,"analog-"+channel,"Axis");
                DrawHatSlot(slot,label,profile.Input(current,slot),675+(index%2)*137,analogTop+(index/2)*108,128);
            }
            Diagram.Height = Math.Max(Diagram.Height,analogTop + ((count+1)/2)*108);
        }
        if (profile.Input(current,hat) is { } legacy)
            DrawHatSlot(hat,"Previously learned input",legacy,12,470,205);
    }

    private void DrawHatSlot(VkbHosasControl.Point slot,string label,InputId? input,double x,double y,double width,bool assign=true,bool allowDetect=true,bool showDouble=false,ImportInput? proposal=null)
    {
        var panel = new StackPanel { Width=width };
        var heading = new Button { Content=label, ToolTip=proposal?.Summary ?? label,Padding=new Thickness(3,1,3,1),FontSize=12 };
        WatchTestInput(heading, [input]);
        heading.Click += (_, _) => Select(slot,input);
        panel.Children.Add(heading);
        panel.Children.Add(Text(input?.Display ?? "Input not learned",12,"Muted"));
        if (slot.Kind=="CenterPress")
            panel.Children.Add(Text("Press straight in. Requires a button or key.",11,"Muted"));
        if (proposal!=null)
        {
            var summary=Text("Imported  →  "+string.Join(" + ",proposal.Assignments.Select(a=>GameActions.Display(a.Target)+(a.Press=="Double" ? " (double)" : ""))),12,"Accent");
            summary.TextTrimming=TextTrimming.CharacterEllipsis;
            summary.ToolTip=proposal.Summary;
            panel.Children.Add(summary);
        }
        var detect = new Button { Content=input==null?"Detect input":"Detect again", Padding=new Thickness(4,2,4,2), IsEnabled=allowDetect };
        detect.Click += (_, _) => { Select(slot,input); CaptureClick(detect,new RoutedEventArgs()); };
        panel.Children.Add(detect);
        if (!assign)
        {
            panel.Children.Add(Text("Used for whole-hat orbit",11,"Muted"));
        }
        else
        {
            AddAssignment("Single",slot.Kind == "CenterPress" || showDouble ? "Single press" : null);
            if (slot.Kind == "CenterPress" || showDouble) AddAssignment("Double","Double press");
            if ((slot.Kind == "CenterPress" || showDouble) && input?.Kind is null or "Button" or "Hat" or "Keyboard")
                AddAssignment("Long","Long press");
            if (input?.Kind == "Axis") AddReverseChecks(panel,input);
        }
        void AddAssignment(string press,string? caption)
        {
            if (input==null && proposal!=null) return;
            if (caption != null) panel.Children.Add(Text(caption,11,"Muted"));
            if (input == null)
            {
                panel.Children.Add(new ComboBox { ItemsSource = new[] { "Detect input to choose a function" },
                    SelectedIndex=0, IsEnabled=false, FontSize=11, MinHeight=23 });
                return;
            }
            var existing = profile.EditorAssignments(input,press);
            var choice = new ComboBox { ItemsSource=profile.EditorFunctions(input,slot.Kind),
                SelectedItem=GameActions.Display(existing.FirstOrDefault() ?? "Unassigned"),
                FontSize=11, Padding=new Thickness(4,0,0,0), MinHeight=23 };
            SearchBindings(choice);
            choice.SelectionChanged += (_, _) => {
                if (BindingSearch.IsRestoring(choice) || choice.SelectedItem is not string next) return;
                if (!TryAssign(choice, input, existing.FirstOrDefault(), next, press)) return;
                Select(slot,input);
                Change(proposal==null ? "Hat binding changed." : "Imported binding changed.");
                Dispatcher.BeginInvoke(Render);
            };
            panel.Children.Add(choice);
        }
        Place(panel,x,y);
    }

    private void Select(VkbHosasControl.Point? point, InputId? input)
    {
        selected = point; selectedInput = input;
        if (capture is { } pending && pending.Point!=point) { timer.Stop(); capture=null; }
        ControlTitle.Text = point?.Label ?? "Choose a control";
        ReviewScroll.ScrollToTop();
        ControlInput.Text = input?.Display ?? (point == null ? "" : "Windows input has not been learned");
        CaptureButton.IsEnabled = point != null && view != null;
        CaptureButton.Visibility=CaptureButton.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        CaptureButton.Content=input==null?"Detect input":"Detect again";
        ForgetInput.IsEnabled = point != null && view != null && input != null;
        EditAsHat.IsEnabled = point != null && view != null && editingHat == null;
        EditAsHat.Visibility=EditAsHat.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        ForgetInput.Visibility=ForgetInput.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        CaptureHint.Text = point?.Kind=="CenterPress" ? "Press the center switch or its mapped key. Returning a POV to neutral is not a click." :
            point != null && input?.Kind != "Keyboard" ? "Detect input, then move or press one physical control." : "";
        RefreshInspector();
    }
    private void RefreshInspector()
    {
        if (hardwareShortcutButton != null)
            hardwareShortcutButton.Visibility = selectedInput is { Kind: "Button" or "Hat" } ? Visibility.Visible : Visibility.Collapsed;
        var assignments = profile.EditorAssignments(selectedInput);
        CurrentBinding.ItemsSource = assignments.Select(GameActions.Display).ToArray();
        CurrentBinding.SelectedIndex = assignments.Length > 0 ? 0 : -1;
        ClearBinding.IsEnabled = assignments.Length > 0;
        updatingPress=true;
        var digital=selectedInput is { Kind: not "Axis" }
            && !(view!=null && editingHat!=null && selected?.Kind=="Direction" && profile.IsHatOrbit(view,editingHat));
        PressOptions.Visibility=digital?Visibility.Visible:Visibility.Collapsed;
        var allowLong = digital && selectedInput?.Kind is "Button" or "Keyboard" or "Hat";
        ShipBoostHold.Visibility = allowLong ? Visibility.Visible : Visibility.Collapsed;
        RefreshShipBoostHint();
        LongOptions.Visibility = LongLabel.Visibility = PressHelp.Visibility =
            allowLong ? Visibility.Visible : Visibility.Collapsed;
        CurrentBinding.Visibility=ClearBinding.Visibility=!digital && assignments.Length>0?Visibility.Visible:Visibility.Collapsed;
        if (digital)
        {
            var input=selectedInput!;
            SinglePress.ItemsSource=profile.EditorFunctions(input,input.Kind);
            DoublePress.ItemsSource=profile.EditorFunctions(input,input.Kind);
            SinglePress.SelectedItem=GameActions.Display(profile.EditorAssignments(input,"Single").FirstOrDefault() ?? "Unassigned");
            DoublePress.SelectedItem=GameActions.Display(profile.EditorAssignments(input,"Double").FirstOrDefault() ?? "Unassigned");
            LongPress.ItemsSource = allowLong ? profile.EditorFunctions(input,input.Kind) : null;
            LongPress.SelectedItem = allowLong ? GameActions.Display(profile.EditorAssignments(input,"Long").FirstOrDefault() ?? "Unassigned") : null;
        }
        ClearSingle.IsEnabled=digital && profile.EditorAssignments(selectedInput,"Single").Length>0;
        ClearDouble.IsEnabled=digital && profile.EditorAssignments(selectedInput,"Double").Length>0;
        ClearLong.IsEnabled=allowLong && profile.EditorAssignments(selectedInput,"Long").Length>0;
        updatingPress=false;
        RefreshRelatedShortcuts();
        if (controlFirst) RefreshBindingChoices(); else RefreshBindingReview();
    }

    private void RefreshShipBoostHint()
    {
        ShipBoostHint.Visibility = Visibility.Collapsed;
        if (ShipBoostHold.Visibility != Visibility.Visible || selectedInput == null) return;
        bool explicitHold = profile.HasShipHold(selectedInput);
        bool existing = profile.HasBoostPress(selectedInput);
        ShipBoostHold.IsChecked = explicitHold || existing;
        ShipBoostHold.IsEnabled = explicitHold || !existing;
        if (!existing && !explicitHold) return;
        ShipBoostHint.Visibility = Visibility.Visible;
        ShipBoostHint.Text = existing
            ? "Boost already works as a hold in flight. It controls jetpack boost on foot. To free that press, clear Boost below and select Hold for ship Boost."
            : "With reserve thrusters ready, Boost starts immediately. The three presses below still work on foot.";
    }

    private void ShipBoostHoldClick(object sender, RoutedEventArgs e)
    {
        if (selectedInput is not { Kind: "Button" or "Keyboard" or "Hat" } input) return;
        if (ShipBoostHold.IsChecked == true &&
            BoostConflict.ForEdit(profile, input, ButtonGesture.ShipHold, null, "Boost") is { } conflict)
        {
            RefreshShipBoostHint();
            if (conflict.Retry(this))
            {
                SetStatus("Select another key or button for ship Boost, or clear the conflicting assignment first.");
                DiagramScroll.Focus();
            }
            return;
        }
        profile.Assign(input, null, ShipBoostHold.IsChecked == true ? "Boost" : "Unassigned", ButtonGesture.ShipHold);
        RefreshShipBoostHint();
        mfdSetup?.RefreshBindings();
        Change("Ship Boost binding changed.");
        Dispatcher.BeginInvoke(Render);
    }

    private bool TryAssign(ComboBox combo, InputId input, string? previous, string label, string press)
    {
        string next = GameActions.Token(label);
        var action=DisplayShortcut.Find(next);
        var problem=action!=null && action.Create(input,press,false) is { } pending
            ? BoostConflict.ForMfd(profile,pending) : BoostConflict.ForEdit(profile, input, press, previous, next);
        if (problem is { } conflict)
        {
            var original = profile.EditorAssignments(input, press).FirstOrDefault() ?? "Unassigned";
            BindingSearch.Restore(combo, GameActions.Display(original));
            if (conflict.Retry(this))
                combo.Dispatcher.InvokeAsync(() =>
                {
                    if (combo.IsVisible) { combo.Focus(); combo.IsDropDownOpen = true; }
                }, DispatcherPriority.Input);
            return false;
        }
        if (!profile.EditAssignment(input,previous,next,press,out var error))
        {
            BindingSearch.Restore(combo,GameActions.Display(previous??"Unassigned"));
            SetStatus(error??"Could not set this shortcut.");
            return false;
        }
        mfdSetup?.RefreshBindings();
        RefreshRelatedShortcuts();
        return true;
    }

    private void PressBindingChanged(object sender,SelectionChangedEventArgs e)
    {
        if (updatingPress || selectedInput is not { Kind:not "Axis" } input
            || sender is not ComboBox { SelectedItem:string action } combo || BindingSearch.IsRestoring(combo)) return;
        var press=ReferenceEquals(sender,LongPress)?"Long":ReferenceEquals(sender,DoublePress)?"Double":"Single";
        if (!TryAssign(combo, input, profile.EditorAssignments(input,press).FirstOrDefault(), action, press)) return;
        RefreshShipBoostHint();
        ClearSingle.IsEnabled=profile.EditorAssignments(input,"Single").Length>0;
        ClearDouble.IsEnabled=profile.EditorAssignments(input,"Double").Length>0;
        ClearLong.IsEnabled=profile.EditorAssignments(input,"Long").Length>0;
        Change(press + " press binding changed.");
        Dispatcher.BeginInvoke(Render);
    }

    private void ClearPressClick(object sender,RoutedEventArgs e)
    {
        if (selectedInput is not { Kind:not "Axis" } input) return;
        var press=ReferenceEquals(sender,ClearLong)?"Long":ReferenceEquals(sender,ClearDouble)?"Double":"Single";
        profile.EditAssignment(input,profile.EditorAssignments(input,press).FirstOrDefault(),"Unassigned",press,out _);
        mfdSetup?.RefreshBindings();
        RefreshInspector();
        Render();
        Change(press+" press assignment cleared.");
    }

    private void ForgetInputClick(object sender,RoutedEventArgs e)
    {
        if (view==null || selected==null || selectedInput==null) return;
        profile.Forget(view,selected);
        if (editingHat is { } hat) profile.RefreshHatOrbit(view,hat);
        Select(selected,null);
        Render();
        Change("Detected input forgotten. Use Detect input to capture the correct control.");
    }

    private static void SearchBindings(ComboBox combo) => new BindingSearch(combo);

    private void EditAsHatClick(object sender,RoutedEventArgs e)
    {
        if (selected is not { } point || view == null) return;
        profile.MarkHat(view,point);
        OpenHat(point);
        Change("Photo callout marked as a hat.");
    }

    private void CurrentBindingChanged(object sender, SelectionChangedEventArgs e)
    {
        AxisOptions.Visibility = selectedInput?.Kind == "Axis" && CurrentBinding.SelectedItem is string ? Visibility.Visible : Visibility.Collapsed;
        if (AxisOptions.Visibility != Visibility.Visible || CurrentBinding.SelectedItem is not string function) return;
        var tune = profile.Tuning(GameActions.Token(function));
        Invert.IsChecked = tune.Invert;
        Deadzone.Text = tune.Deadzone.ToString(CultureInfo.InvariantCulture);
        Curve.Text = tune.Curve.ToString(CultureInfo.InvariantCulture);
    }
    private void ClearClick(object sender, RoutedEventArgs e)
    {
        if (selectedInput == null || CurrentBinding.SelectedItem is not string function) return;
        var existing=profile.EditorAssignments(selectedInput).FirstOrDefault(value => GameActions.Display(value) == function);
        profile.EditAssignment(selectedInput,existing,"Unassigned","Single",out _);
        mfdSetup?.RefreshBindings();
        RefreshInspector();
        Render();
        Change("Binding removed.");
    }
    private void TuneClick(object sender,RoutedEventArgs e)
    {
        if (CurrentBinding.SelectedItem is not string function) return;
        if (!double.TryParse(Deadzone.Text,CultureInfo.InvariantCulture,out var deadzone) || deadzone is < 0 or > .95 || !double.IsFinite(deadzone)
            || !double.TryParse(Curve.Text,CultureInfo.InvariantCulture,out var curve) || curve is < .2 or > 5 || !double.IsFinite(curve))
        { SetStatus("Enter a deadzone from 0 to 0.95 and a response curve from 0.2 to 5."); return; }
        profile.Tune(GameActions.Token(function),Invert.IsChecked == true,deadzone,curve);
        Change("Axis tuning changed.");
        Render();
    }

    private void AddPointClick(object sender,RoutedEventArgs e) { adding = !adding; Render(); SetStatus(adding ? "Click the control location on the photo." : "Callout placement cancelled."); }
    private string? PromptName(string? current=null)
    {
        var dialog = new Window { Title="Name the control",Owner=this,Width=330,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Background, Foreground=Foreground };
        var panel = new StackPanel { Margin=new Thickness(13) };
        var field = new TextBox { Margin=new Thickness(0,0,0,8),Text=current??"",MaxLength=current==null?0:50 };
        var accept = new Button { Content=current==null?"Add callout":"Save label",IsDefault=true,Foreground=Brushes.White };
        accept.Click += (_, _) => dialog.DialogResult = true;
        panel.Children.Add(field); panel.Children.Add(accept); dialog.Content=panel;
        AppTextSize.FitDialog(dialog,panel,250);
        dialog.Loaded += (_, _) => {field.Focus();field.SelectAll();};
        return dialog.ShowDialog() == true ? field.Text : null;
    }

    private void CaptureClick(object sender,RoutedEventArgs e) => Try(() =>
    {
        if (view == null || selected == null) return;
        bool keypadKey = CanDetectKeypadKey(view, selected);
        if (!keypadKey && string.IsNullOrWhiteSpace(profile.DeviceSelector(view.Alias ?? view.Device)))
        {
            SetStatus("Identify this device in Hardware setup before detecting inputs.");
            return;
        }
        hardware ??= new VkbDevices(_ => { });
        samples.Clear();
        capture = (view,selected,DateTime.UtcNow);
        SetStatus(selected.Kind=="CenterPress" ? "Press the center button or its mapped keyboard key. Esc cancels." : keypadKey ? "Press one Azeron control or its assigned keyboard key. Esc cancels."
            : profile.ImportedInput(view,selected) is { Axis:true } axis
            ? $"Ready in half a second. From center, move {axis.Positive}."
            : "Ready in half a second. Press a button, move a hat, or move an axis.");
        timer.Start();
    });

    private static bool CanDetectKeypadKey(View current, Point point) =>
        point.Kind=="CenterPress" || AzeronViews.IsKeypad(current) && point.Kind is "Button" or "Direction";

    // Accept keyboard-emulated center switches only during explicit, focused capture.
    private void DetectKeypadKey(object sender, System.Windows.Input.KeyEventArgs args)
    {
        if (capture is not { } pending || pending.View != view || !KeybindingsPage.IsVisible ||
            !CanDetectKeypadKey(pending.View, pending.Point) || args.OriginalSource is TextBoxBase) return;
        var key = args.Key == System.Windows.Input.Key.System ? args.SystemKey : args.Key;
        if (key == System.Windows.Input.Key.Escape)
        {
            args.Handled = true;
            timer.Stop();
            capture = null;
            SetStatus("Input detection cancelled.");
            return;
        }
        int code = KeyInterop.VirtualKeyFromKey(key);
        if (code is <= 0 or > 255 || args.IsRepeat || System.Windows.Input.Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && key == System.Windows.Input.Key.F4) return;
        args.Handled = true;
        var input = new InputId("keyboard","Keyboard",code.ToString(CultureInfo.InvariantCulture));
        timer.Stop();
        capture = null;
        profile.Learn(pending.View,pending.Point,input);
        Select(pending.Point,input);
        Render();
        Change($"Learned keyboard key {key}. The same keyboard key shares this binding.");
    }

    private static readonly string[] AxisIds = ["X","Y","Z","RX","RY","RZ","Slider1","Slider2"];
    private static int[] Values(JoystickState state) =>
        [state.X,state.Y,state.Z,state.RotationX,state.RotationY,state.RotationZ,state.Sliders[0],state.Sliders[1]];

    private void Poll()
    {
        if (capture is not { } task || hardware == null) { timer.Stop(); return; }
        var elapsed = DateTime.UtcNow - task.Start;
        if (elapsed.TotalSeconds > 15) { timer.Stop(); capture=null; SetStatus("No new input detected. Try again from a neutral control."); return; }
        var devices = hardware.Poll(new WindowInteropHelper(this).Handle);
        var preferred = task.View.Alias ?? task.View.Device;
        var candidates = new List<(InputId Input,int Strength,bool Reverse)>();
        foreach (var device in devices)
        {
            if (device.State is not { } state || device.Previous is not { } previous) continue;
            var id = device.Info.InstanceGuid;
            var alias = profile.Aliases.FirstOrDefault(a => MatchesDevice(profile.DeviceSelector(a),device));
            if (alias == null || !MatchesDevice(profile.DeviceSelector(preferred),device)) continue;
            alias = preferred;
            var values = Values(state);
            // Only axes need the half-second baseline. A short center click
            // during that window would otherwise be lost even on a live device.
            if (task.Point.Kind is not ("CenterPress" or "Button") &&
                (elapsed.TotalMilliseconds < 500 || !samples.ContainsKey(id))) { samples[id]=values; continue; }
            if (task.Point.Kind is not ("Axis" or "AxisDirection"))
            {
                for (var i = 0; i < state.Buttons.Length; i++)
                    if (state.Buttons[i] && !previous.Buttons[i]) candidates.Add((new(alias,"Button",(i+1).ToString()), 100000,false));
                for (var i = 0; task.Point.Kind != "CenterPress" && i < state.PointOfViewControllers.Length; i++)
                    if (state.PointOfViewControllers[i] is >= 0 and < 36000 && previous.PointOfViewControllers[i] != state.PointOfViewControllers[i])
                        candidates.Add((new(alias,"Hat",(i+1).ToString(),state.PointOfViewControllers[i]), 99000,false));
            }
            if (task.Point.Kind is "Axis" or "Any" or "Direction" or "AxisDirection")
                for (var i = 0; i < values.Length; i++)
                {
                    var delta = Math.Abs(values[i]-samples[id][i]);
                    if (delta > 8500)
                        candidates.Add((task.Point.Kind is "Direction" or "AxisDirection"
                            ? new(alias,"AxisDirection",AxisIds[i],Math.Sign(values[i]-samples[id][i]))
                            : new(alias,"Axis",AxisIds[i]), delta,values[i]<samples[id][i]));
                }
        }
        if (candidates.Count == 0) return;
        var detected = candidates.OrderByDescending(c=>c.Strength).First();
        var input = detected.Input;
        var point = task.Point;
        if (task.View.Name == "Windows inputs" && point.Key == "detect-new")
            point = profile.Points(task.View).FirstOrDefault(control => profile.Input(task.View,control) == input)
                ?? profile.Add(task.View,input.Display,0,0);
        if (profile.ImportedInput(task.View,point) is { } imported &&
            imported.Assignments.Select(item => BoostConflict.ForEdit(profile, input, item.Press, null, item.Target))
                .FirstOrDefault(c => c != null) is { } conflict)
        {
            capture = null;
            timer.Stop();
            if (conflict.Retry(this)) CaptureClick(CaptureButton, new RoutedEventArgs());
            else SetStatus("Input detection cancelled.");
            return;
        }
        if (!profile.ConfirmImportedInput(task.View,point,input,detected.Reverse))
        {
            capture=null;
            timer.Stop();
            SetStatus("This input or axis action already has another assignment. Clear it first or detect a different control.");
            return;
        }
        profile.Learn(task.View,point,input);
        if (editingHat is { } hat) profile.RefreshHatOrbit(task.View,hat);
        capture=null; timer.Stop();
        Select(point,input);
        Render();
        var actions=profile.EditorAssignments(input).Select(GameActions.Display)
            .Concat(profile.EditorAssignments(input,"Double").Select(a=>GameActions.Display(a)+" (double)")).ToArray();
        Change(actions.Length>0 ? $"{input.Display} → {string.Join(" + ",actions)}." :
            profile.ImportedPoints(task.View.Slot ?? task.View.Device).Length>0
            ? $"Learned {input.Display}. No automatic match. Use Detect input on the intended row under Imported inputs."
            : "Learned " + input.Display + ".");
    }

    private static bool MatchesDevice(string? selector,VkbDevices.Device device)
    {
        if (Guid.TryParse(selector,out var id)) return id == device.Info.InstanceGuid;
        static string Clean(string name) => name.Trim().Replace("VKBsim ","",StringComparison.OrdinalIgnoreCase);
        return selector != null && Clean(selector).Equals(Clean(device.Info.ProductName),StringComparison.OrdinalIgnoreCase);
    }

    private void DrawKeyboard()
    {
        Place(Text("KEYBOARD  /  Windows virtual keys", 22, "Accent"), 18, 20);
        Place(Text("Select a key to assign an OCS or SE2 action.", 13, "Muted"), 18, 51);
        const double unit = 39, gap = 4, start = 18, top = 133;
        const double nav = start + unit*15 + 15, pad = nav + unit*3 + 15;
        void Key(string label,int code,double x,double y,double units=1,double height=1)
        {
            var input = new InputId("keyboard","Keyboard",code.ToString());
            var button = new Button { Content=label, Width=unit*units-gap, Height=unit*height-gap, Padding=new Thickness(1),
                FontSize=label.Length>8?9:11, ToolTip=$"{label} · Windows VK {input.Value}" };
            if (profile.HasShipHold(input) || profile.ShortcutsFor(input).Any() || profile.Assignments(input).Length + profile.Assignments(input,"Double").Length +
                profile.Assignments(input,"Long").Length > 0) button.BorderBrush=(Brush)FindResource("Accent");
            WatchTestInput(button, [input]);
            button.Click += (_, _) => Select(new VkbHosasControl.Point(input.Value,label,0,0,"Keyboard"),input);
            Place(button,x,y);
        }
        void Row(int row,params (string Label,int Code,double Width)[] keys)
        {
            double x=start;
            foreach (var (label,code,width) in keys) { Key(label,code,x,top+unit*row,width); x+=unit*width; }
        }
        Key("Esc",27,start,top-57);
        for (var i=0;i<12;i++) Key($"F{i+1}",112+i,start+unit*(2+i+.33*(i/4)),top-57);
        Key("PrtSc",44,nav,top-57); Key("ScrLk",145,nav+unit,top-57); Key("Pause",19,nav+unit*2,top-57);
        Row(0,("~ `",192,1),("! 1",49,1),("@ 2",50,1),("# 3",51,1),("$ 4",52,1),("% 5",53,1),("^ 6",54,1),
            ("& 7",55,1),("* 8",56,1),("( 9",57,1),(") 0",48,1),("_ -",189,1),("+ =",187,1),("Backspace",8,2));
        Row(1,("Tab",9,1.5),("Q",81,1),("W",87,1),("E",69,1),("R",82,1),("T",84,1),("Y",89,1),("U",85,1),("I",73,1),
            ("O",79,1),("P",80,1),("[",219,1),("]",221,1),("| \\",220,1.5));
        Row(2,("Caps Lock",20,1.75),("A",65,1),("S",83,1),("D",68,1),("F",70,1),("G",71,1),("H",72,1),("J",74,1),("K",75,1),("L",76,1),
            (";",186,1),("'",222,1),("Enter",13,2.25));
        Row(3,("Shift",160,2.25),("Z",90,1),("X",88,1),("C",67,1),("V",86,1),("B",66,1),("N",78,1),("M",77,1),(",",188,1),(".",190,1),("/",191,1),("Shift",161,2.75));
        Row(4,("Ctrl",162,1.25),("Win",91,1.25),("Alt",164,1.25),("Space",32,6.25),("Alt",165,1.25),("Win",92,1.25),("Menu",93,1.25),("Ctrl",163,1.25));
        var navigation = new (string Label,int Code,int Column,int Row)[] {
            ("Insert",45,0,0),("Home",36,1,0),("PgUp",33,2,0),("Delete",46,0,1),("End",35,1,1),("PgDn",34,2,1),
            ("↑",38,1,3),("←",37,0,4),("↓",40,1,4),("→",39,2,4)
        };
        foreach (var key in navigation) Key(key.Label,key.Code,nav+unit*key.Column,top+unit*key.Row);
        var numberPad = new (string Label,int Code,int Column,int Row)[] {
            ("Num",144,0,0),("/",111,1,0),("*",106,2,0),("-",109,3,0),
            ("7",103,0,1),("8",104,1,1),("9",105,2,1),("4",100,0,2),("5",101,1,2),("6",102,2,2),
            ("1",97,0,3),("2",98,1,3),("3",99,2,3),(".",110,2,4)
        };
        foreach (var key in numberPad) Key(key.Label,key.Code,pad+unit*key.Column,top+unit*key.Row);
        Key("+",107,pad+unit*3,top+unit,1,2);
        Key("Enter",13,pad+unit*3,top+unit*3,1,2);
        Key("0",96,pad,top+unit*4,2);
        Place(Text("Windows reports main Enter and numpad Enter under the same virtual-key code.",12,"Muted"),18,349);
    }
    public void ShowTriggerPreview()
    {
        ShowDiagramPreview("left","Trigger side");
    }

    public void ShowDiagramPreview(string device,string name)
    {
        view = Views.All.Single(candidate => candidate.Device == device && candidate.Name == name)
            with { Slot = "left", Alias = "left" };
        editingHat = null;
        Render();
    }
    public void ShowThrustmasterPreview() => ShowDiagramPreview("t16000m","Base");

    public void ShowKeyboardPreview()
    {
        Device.SelectedIndex = deviceSlots.Length;
        Select(new Point("75","K",0,0,"Keyboard"),new InputId("keyboard","Keyboard","75"));
        if (LongOptions.Visibility != Visibility.Visible || LongPress.Items.Count == 0)
            throw new InvalidDataException("Long press actions missing from keyboard inspector.");
    }
    public void ShowHatPreview()
    {
        Device.SelectedIndex = 0;
        ShowDiagramPreview("left","Grip");
        OpenHat(view!.Points.First(HatSlots.IsHat));
    }

    public int CheckHardwareCount { get; private set; }

    private static void CheckPanelSlots(string file)
    {
        var panels=Catalog.Slots.Where(s=>s.Type=="Panel").ToArray();
        if (!panels.Select(s=>s.Id).SequenceEqual(["sem","panel2","panel3","panel4","panel5","panel6"]) ||
            !panels.Select(s=>s.Label).SequenceEqual(Enumerable.Range(1,6).Select(n=>$"Panel {n}")))
            throw new InvalidDataException("Unexpected controller panel order or profile keys.");

        // Simulate a profile saved before Panel 4 existed, then add three
        // identical panels. Button 1 should remain independent on every device.
        var profile=Profile.Blank();
        foreach(var slot in panels.Skip(3)) profile.Data["Hardware"]!.AsObject().Remove(slot.Id);
        var model=Catalog.Models.First(m=>m.Type=="Panel" && m.Brand=="VIRPIL");
        string[] actions=["Lights","ShipThrustersOn","ShipThrustersOff","ShipThrustersToggle","ToggleLandingGear","ToggleGearAutoLock"];
        var ids=panels.Select(_=>Guid.NewGuid()).ToArray();
        for(int i=0;i<panels.Length;i++)
        {
            if(i==3)
            {
                profile.Save(file);
                profile=Profile.OpenCompatible(file,null);
                if(panels.Skip(3).Any(s=>profile.HardwareFor(s)!=("Panel","None") || profile.DeviceSelector(s.Id)!=null))
                    throw new InvalidDataException("Unconfigured panels inherited an assignment.");
            }
            var slot=panels[i];
            profile.SetHardware(slot,slot.Type,model.Brand,model.Name,ids[i].ToString());
            profile.Assign(new InputId(slot.Id,"Button","1"),null,actions[i]);
        }
        if(profile.MatchControllers(new Dictionary<string,Guid>{{"panel6",ids[0]}})==null)
            throw new InvalidDataException("A panel device was assigned twice.");
        ids[5]=Guid.NewGuid();
        if(profile.MatchControllers(new Dictionary<string,Guid>{{"panel6",ids[5]}}) is {} error)
            throw new InvalidDataException(error);
        profile.Save(file);
        profile=Profile.OpenCompatible(file,null);
        for(int i=0;i<panels.Length;i++)
        {
            var slot=panels[i];
            if(profile.HardwareFor(slot)!=(slot.Type,model.Name) || profile.DeviceSelector(slot.Id)!=ids[i].ToString() ||
                !profile.Assignments(new InputId(slot.Id,"Button","1")).SequenceEqual([actions[i]]))
                throw new InvalidDataException($"Controller or binding lost on {slot.Label}.");
        }

        var draft = Profile.ForImport(profile);
        var extra = Enumerable.Range(7, 4).Select(_ => Catalog.AddPanel(draft)).ToArray();
        if (!Catalog.SlotsFor(profile).SequenceEqual(Catalog.Slots) ||
            !Catalog.SlotsFor(draft).Where(s => s.Type == "Panel").SequenceEqual(panels.Concat(extra)) ||
            extra[^1].Id != "panel10" || Catalog.LabelFor("panel10") != "Panel 10")
            throw new InvalidDataException("Extra panels changed the original profile or are out of order.");
        draft.SetHardware(extra[^1], "Panel", model.Brand, model.Name, Guid.NewGuid().ToString());
        profile.CopyHardwareFrom(draft);
        var input = new InputId("panel10", "Button", "1");
        profile.Assign(input, null, "Lights");
        var rematch = Guid.NewGuid();
        if (profile.MatchControllers(new Dictionary<string,Guid>{{"panel10", ids[0]}}) == null ||
            profile.MatchControllers(new Dictionary<string,Guid>{{"panel10", rematch}}) != null)
            throw new InvalidDataException("Extra panel matching did not check the existing controllers.");
        profile.Save(file);
        var reopened = Profile.OpenCompatible(file, null);
        if (!Catalog.SlotsFor(reopened).SequenceEqual(Catalog.SlotsFor(draft)) ||
            reopened.DeviceSelector("panel10") != rematch.ToString() ||
            !reopened.Assignments(input).SequenceEqual(["Lights"]) ||
            extra.Take(3).Any(s => reopened.HardwareFor(s).Model != "None" || reopened.DeviceSelector(s.Id) != null) ||
            !Catalog.SlotsFor(Profile.ForImport(reopened)).SequenceEqual(Catalog.SlotsFor(draft)) ||
            !Catalog.SlotsFor(Profile.Blank()).SequenceEqual(Catalog.Slots))
            throw new InvalidDataException("Optional panels did not survive reload or leaked to another profile.");
        var sparse = Profile.ForImport(reopened);
        var hardware = sparse.Data["Hardware"]!.AsObject();
        hardware.Remove("panel8");
        hardware["panel07"] = new JsonObject();
        hardware["panel99999999"] = new JsonObject();
        if (Catalog.SlotsFor(sparse).Length != Catalog.Slots.Length + 4 || Catalog.AddPanel(sparse).Id != "panel8")
            throw new InvalidDataException("Unexpected panel numbering in an imported profile.");

        // Remove a middle slot, commit to the live and saved copies, then reuse the gap.
        var removed = extra[1];
        var button = new InputId(removed.Id, "Button", "1");
        var axis = new InputId(removed.Id, "Axis", "X");
        reopened.SetHardware(removed, "Panel", model.Brand, model.Name, Guid.NewGuid().ToString());
        reopened.Assign(button, null, "Dampeners");
        reopened.Assign(axis, null, "Pitch");
        reopened.Data["AxisDefaults"] = new JsonObject { ["panel8:X"] = true, ["panel80:X"] = true };
        reopened.Data["VisualControls"] = new JsonObject { ["panel8:test"] = JsonSerializer.SerializeToNode(button) };
        reopened.Data["CustomDevices"] = new JsonObject { ["panel8"] = new JsonObject() };
        reopened.StageImport(removed.Id, new ImportInput("Device", "1", false, "Test", removed.Id, "", []));
        reopened.SetMfdBinding(0, "ShowHide", new MfdBinding(0, "ShowHide", [], [new("panel8",2),new("panel10",3)]));
        reopened.SetMfdBinding(1, "ShowHide", new MfdBinding(1, "ShowHide", [], [new("panel10",4)]));
        reopened.Data["HardwareShortcuts"] = JsonSerializer.SerializeToNode(new HardwareShortcut[]
        {
            new(button,"Single",[65]), new(input,"Single",[66])
        });
        reopened.Save(file);
        var edit = Profile.ForImport(reopened);
        foreach (var slot in Catalog.Slots) edit.RemoveExtraPanel(slot);
        edit.RemoveExtraPanel(removed);
        if (reopened.DeviceSelector(removed.Id)==null || !reopened.Assignments(button).SequenceEqual(["Dampeners"]) ||
            !Catalog.SlotsFor(edit).SequenceEqual(Catalog.SlotsFor(reopened).Where(s=>s!=removed)))
            throw new InvalidDataException("Removing a panel changed the original profile before Save.");
        reopened.CopyHardwareFrom(edit);
        var saved = Profile.OpenCompatible(file,null);
        saved.CopyHardwareFrom(reopened);
        saved.Save(file);
        var cleaned = Profile.OpenCompatible(file,null);
        if (Catalog.SlotsFor(cleaned).Contains(removed) || cleaned.DeviceSelector(removed.Id)!=null ||
            cleaned.Assignments(button).Length!=0 || cleaned.Assignments(axis).Length!=0 ||
            cleaned.Data["CustomDevices"]?["panel8"]!=null || cleaned.Data["VisualControls"]?["panel8:test"]!=null ||
            cleaned.Data["AxisDefaults"]?["panel8:X"]!=null || cleaned.Data["AxisDefaults"]?["panel80:X"]==null ||
            cleaned.ImportedPoints(removed.Id).Length!=0 || cleaned.ReadMfdBindings().Single().Display!=1 ||
            ReadHardwareShortcuts(cleaned).Single().Input!=input || cleaned.DeviceSelector("panel10")!=rematch.ToString() ||
            !cleaned.Assignments(input).SequenceEqual(["Lights"]) || Catalog.AddPanel(cleaned)!=removed ||
            cleaned.HardwareFor(removed).Model!="None" || cleaned.DeviceSelector(removed.Id)!=null)
            throw new InvalidDataException("Panel removal left stale inputs or damaged another panel.");
    }

    private static bool Crosses(System.Windows.Point a,System.Windows.Point b,System.Windows.Point c,System.Windows.Point d)
    {
        static double Side(System.Windows.Point u,System.Windows.Point v,System.Windows.Point p)
            => (v.X-u.X)*(p.Y-u.Y)-(v.Y-u.Y)*(p.X-u.X);
        return Side(a,b,c)*Side(a,b,d)<-1e-8 && Side(c,d,a)*Side(c,d,b)<-1e-8;
    }

    private static void CheckAnalogHat(Profile test,View current,Point hat,string file)
    {
        var rx=new InputId("left","Axis","RX");
        var down=new InputId("left","AxisDirection","RY",1);
        var up=down with {Angle=-1};
        var center=HatSlots.Part(hat,"center","CenterPress");
        var click=new InputId("left","Button","72");
        var cancel=DisplayShortcut.All.Single(a=>a.Action==MfdBinding.StopFlight);
        var speed=GameActions.Display("ToggleSpeedLimit");
        var orbit=SE2VkbHosas.PressCatalog.Read(System.Text.Json.JsonSerializer.SerializeToElement(test.Data));
        if (!orbit.IsOrbitAxis("left","RX") || orbit.IsOrbitAxis("right","RX"))
            throw new InvalidDataException("Whole-hat orbit did not reserve the correct physical axis.");
        test.SetHatMode(current,hat,true,false);
        test.Assign(rx,null,"Yaw");
        test.Learn(current,center,click);
        test.Assign(click,null,GameActions.Token(speed));
        test.Assign(up,null,"Lights");
        if(!test.EditAssignment(down,null,cancel.Label,"Single",out var problem)) throw new InvalidDataException(problem);
        test.Save(file);
        var restored=Profile.Open(file);
        var catalog=SE2VkbHosas.PressCatalog.Read(System.Text.Json.JsonSerializer.SerializeToElement(restored.Data));
        if (catalog.IsOrbitAxis("left","RX") || !restored.CustomHat(current,hat) ||
            restored.Input(current,restored.HatAxis(current,hat,"horizontal"))!=rx ||
            !restored.Assignments(rx).Contains("Yaw") || !restored.EditorAssignments(down).Contains(cancel.Label) ||
            !restored.Assignments(up).Contains("Lights") || restored.Input(current,center)!=click ||
            !restored.Assignments(click).Contains("ToggleSpeedLimit") ||
            !Profile.Functions(click,"Button").Contains(speed) || !Profile.Functions(new("keyboard","Keyboard","75"),"Keyboard").Contains(speed) ||
            !catalog.Interrupts.Any(i=>i.Buttons is [{Axis:"RY", Direction:1}]))
            throw new InvalidDataException("Custom hat, speed limiter or independent center click did not round-trip.");
        restored.SetHatMode(current,hat,false,true);
        if (!restored.IsHatOrbit(current,hat) || !restored.ReadOrbitTuning(current,hat).Analog ||
            !restored.Assignments(click).Contains("ToggleSpeedLimit"))
            throw new InvalidDataException("Restoring analog orbit lost the center click.");
    }

    public void Check()
    {
        CheckMfdBindingPersistence();
        CheckSharedBindings();
        BoostConflict.Check();
        CheckMfdSeatLayouts();
        CheckHardwareShortcuts();
        CheckAzeronCatalog();
        CheckWinwing();
        CheckCustomHardware();
        foreach (var angle in SemViews.All.GroupBy(item => item.Photo))
        {
            var view = angle.First();
            var blank = Profile.Blank();
            var keys = angle.SelectMany(blank.Points).Select(point => point.Key).ToHashSet(StringComparer.Ordinal);
            string[] expected = [
                "Upper rocker up","Upper rocker press","Upper rocker down",
                "Lower rocker up","Lower rocker press","Lower rocker down",
                "Mode 1","Mode 2","Mode 3","Mode 4","Gear up","Gear center","Gear down","Gear axis",
                "Flaps position 1","Flaps position 2","Flaps position 3","Flaps position 4","Flaps axis",
                "A1","A2","B1","B2","B3","Red button","C switch"
            ];
            if (!keys.SetEquals(expected) || Profile.Empty().Input(view,view.Points.Single(point => point.Key=="B1"))?.Value != "43")
                throw new InvalidDataException($"SEM controls are incomplete on {view.Name}.");
            var profile = Profile.Blank();
            var oldRocker = view.Points.Single(point => point.Key=="Upper rocker");
            profile.Learn(view,oldRocker,new("left","Button","54"));
            if (!profile.Points(view).Contains(oldRocker) || profile.Input(view,oldRocker)?.Value != "54")
                throw new InvalidDataException("An existing SEM detection disappeared.");
        }
        foreach (var group in ScgViews.All.GroupBy(view => view.Device))
        {
            var premium = group.Key.EndsWith('P');
            var face = group.Single(view => view.Name == "Grip face");
            var thumb = group.Single(view => view.Name == "Thumb side").Points.Single();
            var factoryHats = face.Points.Append(thumb).Where(HatSlots.IsHat).ToArray();
            if (factoryHats.Count(point => point.Hat == HatLayout.FourWayClick) != 3
                || factoryHats.Count(point => point.Hat == HatLayout.MiniStick) != (premium ? 1 : 0)
                || group.Single(view => view.Name == "Trigger and rear").Points.Length != 4
                || group.Count(view => view.Name == "Rapid-fire trigger") != (premium ? 1 : 0)
                || group.Single(view => view.Name == "Base").Points.Length != (group.Key.StartsWith("Evo") ? 10 : 2))
                throw new InvalidDataException("An SCG diagram does not match its factory controls.");
        }
        if (Catalog.Models.Select(model => model.Name).Distinct().Count() != Catalog.Models.Length
            || Catalog.Models.Any(model => model.ViewKey is not ("" or "keyboard") &&
                !Views.All.Any(view => view.Device == model.ViewKey && view.Points.Length > 0))
            || !Catalog.Slots.Any(slot => slot.Id == "gamepad") || Catalog.Models.Count(model => model.Type == "Game controller") < 8)
            throw new InvalidDataException("The peripheral catalog contains invalid or incomplete entries.");
        foreach (var sides in Views.All.Where(view => view.Name is "Trigger side" or "Opposite side").GroupBy(view => view.Device))
            if (sides.SelectMany(view => view.Points).GroupBy(point => point.Key).Any(points => points.Count() > 1))
                throw new InvalidDataException($"Duplicate side callout on {sides.Key}.");
        if (VersionLabel.Text != "v" + typeof(MainWindow).Assembly.GetName().Version?.ToString(3))
            throw new InvalidDataException("Footer version does not match the app build.");
        if (!VkbDevices.IsSupported(Guid.Parse("b10a044f-0000-0000-0000-000000000000"),"T.16000M FCS")
            || VkbDevices.IsSupported(Guid.Parse("b10a044f-0000-0000-0000-000000000000"),"Unrelated controller"))
            throw new InvalidDataException("Thrustmaster model recognition did not pass.");
        var thrustmaster = Views.All.Where(view => view.Device == "t16000m").SelectMany(view=>view.Points).ToArray();
        if (thrustmaster.Count(point=>point.Kind=="Axis")!=4 || thrustmaster.Count(point=>point.Kind=="Button")!=16
            || thrustmaster.Count(HatSlots.IsHat)!=1)
            throw new InvalidDataException("T.16000M catalog does not cover all controls.");
        var rightGrip = Views.All.Single(view => view.Device == "right" && view.Name == "Grip");
        var rightHats = rightGrip.Points.Where(HatSlots.IsHat).ToArray();
        if (rightHats.Length != 3 || rightHats.Any(hat => HatSlots.DirectionsFor(hat).Count() != 4 || !HatSlots.HasCenter(hat))
            || thrustmaster.Where(HatSlots.IsHat).Any(hat => HatSlots.DirectionsFor(hat).Count() != 8 || HatSlots.HasCenter(hat)))
            throw new InvalidDataException("Manufacturer hat layouts do not match the hardware catalog.");
        foreach (var view in Views.All)
        {
            var left=view.Points.Where(point=>point.X<=.5).OrderBy(point=>point.Y).ThenBy(point=>point.X).ToArray();
            var right=view.Points.Where(point=>point.X>.5).OrderBy(point=>point.Y).ThenByDescending(point=>point.X).ToArray();
            foreach (var width in new[]{640d, 820d, 1150d})
            {
                var layout=new HardwareLayout(width);
                var photo=layout.Photo(480);
                System.Windows.Point[][] Paths(Point[] points,bool leftSide)
                {
                    var anchors=CalloutAnchors(photo,points);
                    var heights=points.Select(p=>HatSlots.IsHat(p) ? 70d : p.Kind=="Axis" ? 77d : 55d).ToArray();
                    var centers=Enumerable.Repeat(14d,points.Length).ToArray();
                    var rows=CalloutRows(photo,anchors,heights,centers);
                    var starts=rows.Select((row,i)=>row+centers[i]).ToArray();
                    return CalloutRoutes(leftSide ? layout.LabelWidth : width-layout.LabelWidth,
                        leftSide ? photo.Left : photo.Right,anchors,starts,leftSide);
                }
                var routes=Paths(left,true).Concat(Paths(right,false)).ToArray();
                for (var a=0;a<routes.Length;a++)
                    for (var b=a+1;b<routes.Length;b++)
                        for (var i=1;i<routes[a].Length;i++)
                            for (var j=1;j<routes[b].Length;j++)
                                if (Crosses(routes[a][i-1],routes[a][i],routes[b][j-1],routes[b][j]))
                                    throw new InvalidDataException($"Crossing callouts in {view.Photo} at {width}.");
            }
        }
        new DeadZoneEditor(new HeadDeadZone()).VerifyLocks();
        if (GameActions.Available.Count == 0) throw new InvalidOperationException("No SE2 action definitions found.");
        CheckCustomBindings();
        foreach (var model in Views.All)
        {
            if (model.Photo.StartsWith("schematic:",StringComparison.Ordinal))
            {
                if (HardwareSchematics.Draw(model).Width <= 0) throw new InvalidDataException($"Could not draw {model.Device}.");
                continue;
            }
            var asset = HardwarePhoto.Load(model.Photo);
            if (asset.PixelWidth == 0) throw new InvalidDataException($"Could not load {model.Photo}.");
        }
        var probe = new WindowInteropHelper(this).Handle;
        if (probe != 0)
        {
            using var input = new VkbDevices(_ => { });
            var connected = input.Poll(probe).Count();
            CheckHardwareCount = connected;
        }
        var file = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".se2controls");
        try
        {
            var blank = Profile.Blank();
            blank.Save(file,overwrite:false);
            var created = Profile.Open(file);
            if (Catalog.Slots.Any(slot => created.HardwareFor(slot).Model != "None")
                || !string.IsNullOrEmpty(created.DeviceSelector("left")) || !string.IsNullOrEmpty(created.DeviceSelector("right"))
                || created.Data["Axes"] is not JsonObject { Count:0 } || created.Data["Buttons"] is not JsonArray { Count:0 })
                throw new InvalidDataException("A new profile contains inherited settings.");
            try
            {
                blank.Save(file,overwrite:false);
                throw new InvalidDataException("Creating a duplicate profile overwrote an existing file.");
            }
            catch (IOException) when (File.Exists(file)) { }
            CheckPanelSlots(file);
            var sample = Profile.Empty();
            var activePath=file+".active";
            try
            {
                sample.VehicleMode="Rover";
                sample.Save(file);
                sample.VehicleMode="Ship";
                sample.Save(activePath);
                if (Profile.OpenAtStartup(activePath,file,null).VehicleMode!="Ship")
                    throw new InvalidDataException("Startup replaced the active configuration with an older backup.");
                File.Delete(activePath);
                if (Profile.OpenAtStartup(activePath,file,null).VehicleMode!="Rover" || !File.Exists(activePath))
                    throw new InvalidDataException("Startup did not recover the last used profile.");
            }
            finally { if(File.Exists(activePath)) File.Delete(activePath); }
            var left = Catalog.Slots[0];
            sample.EnsureHardware(null);
            var gamepad = Catalog.Slots.Single(slot => slot.Id == "gamepad");
            sample.SetHardware(gamepad,"Game controller","Generic","Xbox / PC controller","b34091bd-5a27-4176-879e-3080e7383dad");
            var genericView = new View(gamepad.Id,"Windows inputs","Generic/Xbox / PC controller",[],gamepad.Id,gamepad.Id);
            var triggerDirection = new InputId(gamepad.Id,"AxisDirection","Z",1);
            var triggerPoint = sample.Add(genericView,triggerDirection.Display,0,0);
            sample.Learn(genericView,triggerPoint,triggerDirection);
            sample.Assign(triggerDirection,null,"Lights");
            sample.Save(file);
            var savedGamepad = Profile.Open(file);
            if (savedGamepad.HardwareFor(gamepad) != ("Game controller","Xbox / PC controller")
                || savedGamepad.Input(genericView,savedGamepad.Points(genericView).Single()) != triggerDirection
                || savedGamepad.Assignments(triggerDirection) is not ["Lights"])
                throw new InvalidDataException("Generic game controller setup and binding did not round trip.");
            sample.SetHardware(left,"Stick","Thrustmaster","T.16000M FCS","00112233-4455-6677-8899-aabbccddeeff");
            sample.TobiiPort=4243;
            sample.TobiiSource="Direct";
            sample.TrackerModel="Tobii6";
            sample.TobiiDeadZone=new HeadDeadZone(4,6,3,8,false,true);
            sample.SetTracking(true,true,false,true);
            sample.Save(file);
            var savedHardware = Profile.Open(file);
            if (savedHardware.HardwareFor(left) != ("Stick","T.16000M FCS") || savedHardware.TobiiPort != 4243 || savedHardware.TobiiDeadZone != new HeadDeadZone(4,6,3,8,false,true) || savedHardware.TobiiSource != "Direct" || savedHardware.TrackerModel != "Tobii6" || savedHardware.Tracking != (true,true,false,true)
                || savedHardware.DeviceSelector("left") != "00112233-4455-6677-8899-aabbccddeeff")
                throw new InvalidDataException("Profile hardware configuration did not round-trip.");
            var asymmetric=new HeadDeadZone(4,6,3,8);
            if (asymmetric.Apply(-3,-7)!=(0f,0f) || asymmetric.Apply(5,2)!=(0f,0f)
                || asymmetric.Apply(-5,-9) is not (<0,<0) || asymmetric.Apply(7,4) is not (>0,>0))
                throw new InvalidDataException("Tobii dead-zone bounds failed.");
            var neutral = new byte[48];
            BitConverter.GetBytes(12.5).CopyTo(neutral,24);
            if (TobiiSetupWindow.Parse(neutral) is not (12.5,0,0) || TobiiSetupWindow.Parse(new byte[47]) != null)
                throw new InvalidDataException("The Tobii diagnostic did not validate synthetic pose data.");
            var input = new InputId("left","Button","43");
            sample.Assign(input,null,"Lights");
            sample.Save(file);
            if (Profile.Open(file).Assignments(input) is not ["Lights"]) throw new InvalidOperationException("Backup did not round-trip.");
            var hatView = Views.All.Single(view => view.Device == "left" && view.Name == "Grip");
            var hat = hatView.Points.First(HatSlots.IsHat);
            var north = HatSlots.Part(hat,"north","Direction");
            sample.Learn(hatView,north,new InputId("left","Hat","1",0));
            var east = sample.HatDirection(hatView,hat,HatSlots.Part(hat,"east","Direction"),9000)
                ?? throw new InvalidOperationException("POV direction was not expanded.");
            var center = new InputId("left","Button","14");
            var minus = new InputId("left","AxisDirection","RY",-1);
            var plus = minus with { Angle=1 };
            sample.SetHatOrbit(hatView,hat,true);
            if (!sample.IsHatOrbit(hatView,hat)) throw new InvalidDataException("Whole-hat assignment did not persist.");
            var tuning = new OrbitTuning(Analog:true, ReverseVertical:true, Speed:1.45, Deadzone:.22);
            sample.Learn(hatView,Profile.OrbitAxis(hat,"horizontal"),new InputId("left","Axis","RX"));
            sample.Learn(hatView,Profile.OrbitAxis(hat,"vertical"),new InputId("left","Axis","RY"));
            sample.SaveOrbitTuning(hatView,hat,tuning);
            if (sample.ReadOrbitTuning(hatView,hat) != tuning ||
                (string?)sample.Data["HatOrbits"]?["left:" + hat.Key]?["Horizontal"]?["Axis"] != "RX" ||
                (string?)sample.Data["HatOrbits"]?["left:" + hat.Key]?["Vertical"]?["Axis"] != "RY")
                throw new InvalidDataException("Customized orbit axes did not reach the game profile.");
            CheckAnalogHat(sample.CopyForSaveAs(),hatView,hat,file);
            sample.SaveOrbitTuning(hatView,hat,new OrbitTuning());
            sample.Assign(east,null,"Lights");
            sample.Assign(center,null,"TobiiRecenter");
            sample.Assign(center,null,"TobiiToggle","Double");
            sample.Assign(center,null,"Power","Long");
            sample.Assign(minus,null,"ParkingBrake");
            sample.Assign(plus,null,"Dampeners");
            sample.Save(file);
            var reopened = Profile.Open(file);
            if (reopened.Assignments(east) is not ["Lights"] || reopened.Assignments(center) is not ["TobiiRecenter"] || reopened.Assignments(center,"Double") is not ["TobiiToggle"]
                || reopened.Assignments(center,"Long") is not ["Power"]
                || reopened.Assignments(minus) is not ["ParkingBrake"] || reopened.Assignments(plus) is not ["Dampeners"])
                throw new InvalidOperationException("Independent hat assignments did not round-trip.");
            sample.Forget(hatView,north);
            if (sample.Input(hatView,north)!=null) throw new InvalidDataException("Wrong learned input was not cleared.");
            var keyboard = new InputId("keyboard","Keyboard","75");
            sample.Assign(keyboard,null,"ParkingBrake");
            sample.Assign(keyboard,null,"Lights","Long");
            sample.Assign(keyboard,null,"ExitSeat","Double");
            sample.Assign(keyboard,null,"Boost", ButtonGesture.ShipHold);
            sample.Assign(center,null,"Boost", ButtonGesture.ShipHold);
            sample.Save(file);
            var boostProfile = Profile.Open(file);
            if (!boostProfile.HasShipHold(keyboard) || !boostProfile.HasShipHold(center) ||
                boostProfile.HasShipHold(minus) || boostProfile.Assignments(keyboard,"Double") is not ["ExitSeat"] ||
                boostProfile.Assignments(center) is not ["TobiiRecenter"] ||
                boostProfile.Assignments(center,"Double") is not ["TobiiToggle"] ||
                boostProfile.Assignments(center,"Long") is not ["Power"])
                throw new InvalidOperationException("Ship holds must preserve all on-foot press slots.");
            sample.Assign(center,null,"Unassigned", ButtonGesture.ShipHold);
            sample.Assign(keyboard,null,"Unassigned", ButtonGesture.ShipHold);
            if (sample.HasShipHold(center) || sample.HasShipHold(keyboard) || sample.Assignments(keyboard,"Long") is not ["Lights"])
                throw new InvalidOperationException("Clearing a ship hold changed an ordinary binding.");
            if (Profile.Open(file).Assignments(keyboard,"Long") is not ["Lights"]) throw new InvalidOperationException("Keyboard hold lost.");
            if (Profile.Open(file).Assignments(keyboard) is not ["ParkingBrake"]) throw new InvalidOperationException("Keyboard binding did not round-trip.");
            var review = BindingReview.Report(Profile.Open(file));
            if (!review.Contains("ParkingBrake", StringComparison.Ordinal) ||
                !review.Contains("Axis RY", StringComparison.Ordinal) ||
                !review.Contains("Keyboard · K", StringComparison.Ordinal) ||
                review.Contains("TobiiRecenter", StringComparison.Ordinal) ||
                BindingReview.Report(Profile.Blank()) != "No duplicate action assignments found.")
                throw new InvalidDataException("Binding review must show shared actions and their inputs.");
            var axis = new InputId("right","Axis","X");
            sample.SetAxisReverse(axis,null,true);
            sample.Assign(axis,null,"Steering");
            sample.Assign(axis,null,"Yaw");
            if(sample.Tuning("Yaw") != (true,.06,1d))
                throw new InvalidDataException("A freshly assigned axis must have valid tuning values.");
            sample.Data["Axes"]!["Yaw"]!["Exponent"]=2;
            sample.Data["Axes"]!["Yaw"]!["Deadzone"]=0;
            if(sample.Tuning("Yaw") != (true,0d,2d))
                throw new InvalidDataException("Whole-number axis tuning must work before the profile is saved.");
            var originalProfile=profile;
            var originalPoint=selected;
            var originalInput=selectedInput;
            try
            {
                profile=sample;
                Select(new VkbHosasControl.Point("axis-check","VKB stick X",.5,.5,"Axis"),axis);
                CurrentBinding.SelectedItem=GameActions.Display("Yaw");
                if (Deadzone.Text!="0" || Curve.Text!="2" || Invert.IsChecked!=true)
                    throw new InvalidDataException("The VKB axis inspector did not display the new tuning.");
            }
            finally
            {
                profile=originalProfile;
                Select(originalPoint,originalInput);
            }
            sample.SetAxisReverse(axis,"Yaw",false);
            sample.Save(file);
            var savedAxes = Profile.Open(file);
            if (savedAxes.Assignments(axis) is not ["Steering","Yaw"]
                || !savedAxes.AxisReverse(axis,"Steering") || savedAxes.AxisReverse(axis,"Yaw"))
                throw new InvalidOperationException("Independent axis reversal did not round-trip.");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }
}

































