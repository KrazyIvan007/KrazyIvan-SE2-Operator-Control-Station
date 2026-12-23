using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using SE2VkbHosas;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed class TobiiSetupWindow : Window
{
    private readonly TextBox portField;
    private readonly TextBlock status;
    private readonly Button listen;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private UdpClient? receiver;
    private const string GameHubDownloads = "https://gaming.tobii.com/getstarted/";
    private readonly TobiiDirectSession direct=new();
    private readonly Button gameHub = new()
    {
        Content = "Get or update Tobii Game Hub", Visibility = Visibility.Collapsed,
        Margin = new Thickness(0, 0, 8, 6)
    };
    private readonly ComboBox sourceBox;
    private readonly ComboBox trackerBox;
    private readonly DeadZoneEditor deadZone;
    public HeadDeadZone DeadZone => deadZone.Value;
    internal bool SaveProfile { get; private set; }
    public string Source { get; private set; }
    public string TrackerModel { get; private set; }
    private sealed record Hardware(string Id,string Label,string Image,string Help,string SupportUrl);
    private static readonly Hardware[] HardwareChoices =
    [
        new("Tobii5","Tobii Eye Tracker 5","EyeTracker5","Calibrate in Tobii Experience. Install Tobii Game Hub for Direct Tobii, then run Start feed test.",
            "https://help.tobii.com/hc/en-us/articles/209525589-Getting-started-with-Tobii-Game-Hub"),
        new("Tobii6","Tobii Tracker 6","EyeTracker6","Install Tobii Game Hub 5.0 or later and calibrate there. Run Start feed test to check the direct connection.",
            "https://gaming.tobii.com/getstarted/"),
        new("TrackIR5","TrackIR 5","TrackIR5","Use the official TrackIR software to set up or test the tracker. Native TrackIR input in SE2OCS is pending.",
            "https://www.trackir.com/downloads/")
    ];
    private DateTime lastPose;
    private DateTime listeningSince;
    public int Port { get; private set; }
    public (bool Enabled,bool Ship,bool Vehicle,bool OnFoot) Tracking { get; private set; }

    public TobiiSetupWindow(int port,string source,string model,(bool Enabled,bool Ship,bool Vehicle,bool OnFoot) tracking,
        HeadDeadZone initialDeadZone,Action<int,string,string,(bool Enabled,bool Ship,bool Vehicle,bool OnFoot),HeadDeadZone> apply)
    {
        Port = port;
        Source=source;
        TrackerModel=model;
        Tracking=tracking;
        Title = "Eye Tracker Setup | KrazyIvan's SE2 Controls";
        Width = 800;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Shell");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        var body = new StackPanel { Margin = new Thickness(22) };
        Content = new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        MaxHeight=SystemParameters.WorkArea.Height-52;
        body.Children.Add(new TextBlock { Text = "Eye Tracker Setup", FontSize = 29 / AppTextSize.Factor,
            FontWeight=FontWeights.SemiBold });
        if (AppTextSize.Factor != 1)
        {
            ((ScrollViewer)Content).Content = null;
            AppTextSize.FitDialog(this,body,730);
        }
        var hardwareRow = new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,4) };
        hardwareRow.Children.Add(new TextBlock { Text="Tracking hardware",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0) });
        trackerBox = new ComboBox { ItemsSource=HardwareChoices,DisplayMemberPath=nameof(Hardware.Label),Width=220,
            SelectedItem=HardwareChoices.FirstOrDefault(hardware => hardware.Id == model) ?? HardwareChoices[0] };
        hardwareRow.Children.Add(trackerBox);
        body.Children.Add(hardwareRow);
        var help = new TextBlock { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,12) };
        body.Children.Add(help);
        var actions = new WrapPanel { Margin = new Thickness(0,0,0,10) };
        var guide = new Button { Content="Open manufacturer setup", Margin = new Thickness(0,0,8,6) };
        guide.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(((Hardware)trackerBox.SelectedItem).SupportUrl) { UseShellExecute=true }); }
            catch (Exception ex) { Report(ex.Message); }
        };
        listen = new Button { Content="Start feed test",Margin=new Thickness(0,0,0,6) };
        listen.Click += (_, _) => { if (!timer.IsEnabled) StartListening(); else StopListening("Feed test stopped."); };
        gameHub.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(GameHubDownloads) { UseShellExecute = true }); }
            catch (Exception ex) { Report(ex.Message); }
        };
        actions.Children.Add(guide);
        actions.Children.Add(gameHub);
        actions.Children.Add(listen);
        body.Children.Add(actions);
        var sourceRow = new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,8) };
        sourceRow.Children.Add(new TextBlock { Text="Tracking source",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0) });
        sourceBox=new ComboBox { ItemsSource=new[]{"Direct Tobii","OpenTrack UDP"},SelectedIndex=source=="OpenTrack"?1:0,Width=170 };
        sourceRow.Children.Add(sourceBox);
        body.Children.Add(sourceRow);
        var row = new StackPanel { Orientation=Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text="Local OpenTrack UDP port",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0) });
        portField = new TextBox { Text=port.ToString(), Width=90,Padding=new Thickness(5) };
        row.Children.Add(portField);
        body.Children.Add(row);
        row.Visibility=sourceBox.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        sourceBox.SelectionChanged += (_, _) =>
        {
            row.Visibility = sourceBox.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            RefreshGameHubButton();
        };
        CheckBox Option(string label,bool value) => new()
        {
            Content=label, IsChecked=value, Foreground=Foreground, Margin=new Thickness(0,0,15,5),
            VerticalAlignment=VerticalAlignment.Center
        };
        var master=Option("Enable head-tracking freelook",tracking.Enabled);
        master.Margin=new Thickness(0,13,0,7);
        body.Children.Add(master);
        var contexts=new WrapPanel();
        var ship=Option("Ship",tracking.Ship);
        var vehicle=Option("In Vehicle",tracking.Vehicle);
        var foot=Option("On Foot",tracking.OnFoot);
        var all=Option("All",tracking.Ship && tracking.Vehicle && tracking.OnFoot);
        contexts.Children.Add(ship); contexts.Children.Add(vehicle); contexts.Children.Add(foot); contexts.Children.Add(all);
        body.Children.Add(contexts);
        deadZone=new DeadZoneEditor(initialDeadZone);
        var preview = new DockPanel { Margin=new Thickness(0,8,0,0) };
        var devicePhoto = new Image { Width=212,Height=162,Stretch=Stretch.Uniform,Margin=new Thickness(0,8,15,0),
            VerticalAlignment=VerticalAlignment.Top };
        DockPanel.SetDock(devicePhoto,Dock.Left);
        preview.Children.Add(devicePhoto);
        preview.Children.Add(deadZone);
        body.Children.Add(preview);
        var changing=false;
        void UpdateAll(object sender,RoutedEventArgs args)
        {
            if (changing) return;
            changing=true;
            all.IsChecked=ship.IsChecked==true && vehicle.IsChecked==true && foot.IsChecked==true;
            changing=false;
        }
        foreach(var context in new[]{ship,vehicle,foot}) { context.Checked+=UpdateAll; context.Unchecked+=UpdateAll; }
        void ToggleAll(object sender,RoutedEventArgs args)
        {
            if (changing) return;
            changing=true;
            ship.IsChecked=vehicle.IsChecked=foot.IsChecked=all.IsChecked;
            changing=false;
        }
        all.Checked+=ToggleAll; all.Unchecked+=ToggleAll;
        status = new TextBlock { Text="If SE2 is already receiving tracking, close it or turn freelook off before running the diagnostic.",
            Margin=new Thickness(0,12,0,16),TextWrapping=TextWrapping.Wrap,
            Foreground=(Brush)Application.Current.FindResource("Accent") };
        body.Children.Add(status);
        var footer=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };
        var live = new Button { Content="Apply tracking now", ToolTip="Update the active game settings and keep this window open.",Margin=new Thickness(0,0,8,0) };
        var done = new Button { Content="Keep as Draft", ToolTip="Close this window and keep edits in OCS until you save the profile.", Margin=new Thickness(0,0,8,0) };
        var save = new Button { Content=MainWindow.ProfileSaveLabel };
        save.Click += (_, _) => { if (ReadSettings()) { SaveProfile = true; DialogResult=true; } };
        bool ReadSettings()
        {
            TrackerModel=((Hardware)trackerBox.SelectedItem).Id;
            if (TrackerModel=="TrackIR5") return false;
            Source=sourceBox.SelectedIndex==0?"Direct":"OpenTrack";
            if (Source=="OpenTrack")
            {
                if (!TryPort(out var selected)) return false;
                Port=selected;
            }
            Tracking=(master.IsChecked==true,ship.IsChecked==true,vehicle.IsChecked==true,foot.IsChecked==true);
            deadZone.Commit();
            return true;
        }
        live.Click += (_, _) =>
        {
            if (!ReadSettings()) return;
            try { StopListening(""); apply(Port,Source,TrackerModel,Tracking,DeadZone); Report("Applied to the active profile. The updated SE2 plugin reloads it automatically."); }
            catch (Exception ex) { Report(ex.Message); }
        };
        done.Click += (_, _) => { if (ReadSettings()) DialogResult=true; };
        footer.Children.Add(live); footer.Children.Add(done); footer.Children.Add(save); body.Children.Add(footer);
        void UpdateHardware()
        {
            var hardware=(Hardware)trackerBox.SelectedItem;
            var available=hardware.Id!="TrackIR5";
            help.Text=hardware.Help;
            guide.Content=available ? "Open manufacturer setup" : "Get or update TrackIR software";
            devicePhoto.Source=HardwarePhoto.Load(hardware.Image);
            sourceRow.Visibility=available?Visibility.Visible:Visibility.Collapsed;
            row.Visibility=available && sourceBox.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            master.IsEnabled=contexts.IsEnabled=deadZone.IsEnabled=listen.IsEnabled=live.IsEnabled=done.IsEnabled=save.IsEnabled=available;
            RefreshGameHubButton();
            Report(!available ? "Use the TrackIR application to test head tracking."
                : gameHub.Visibility == Visibility.Visible ? "Direct Tobii requires the Game Hub integration runtime."
                : "Start the feed test to verify yaw and pitch.");
        }
        trackerBox.SelectionChanged += (_,_) =>
        {
            if (((Hardware)trackerBox.SelectedItem).Id != "TrackIR5") sourceBox.SelectedIndex=0;
            UpdateHardware();
        };
        UpdateHardware();
        Activated += (_, _) => RefreshGameHubButton();
        timer.Tick += (_, _) => Poll();
        Closed += (_, _) => StopListening("");
    }

    private void RefreshGameHubButton()
    {
        gameHub.Visibility = trackerBox.SelectedItem is Hardware { Id: not "TrackIR5" } &&
            sourceBox.SelectedIndex == 0 && (direct.RuntimeNeedsAttention || !TobiiDirectSession.RuntimeFilesAvailable())
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Report(string text) => status.Text = text;

    private bool TryPort(out int port)
    {
        if (int.TryParse(portField.Text,out port) && port is >= 1 and <= 65535) return true;
        Report("Enter a UDP port from 1 to 65535.");
        return false;
    }

    private void StartListening()
    {
        Source=sourceBox.SelectedIndex==0?"Direct":"OpenTrack";
        if(Source=="Direct")
        {
            listeningSince=DateTime.UtcNow;
            lastPose=default;
            listen.Content="Stop feed test";
            sourceBox.IsEnabled=false;
            trackerBox.IsEnabled=false;
            RefreshGameHubButton();
            Report("Connecting to the locally installed Tobii runtime.");
            timer.Start();
            return;
        }
        if (!TryPort(out var port)) return;
        try
        {
            receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback,port));
            lastPose = default;
            listeningSince = DateTime.UtcNow;
            listen.Content="Stop feed test";
            portField.IsEnabled=false;
            sourceBox.IsEnabled=false;
            trackerBox.IsEnabled=false;
            Report($"Waiting for an OpenTrack pose on 127.0.0.1:{port}.");
            timer.Start();
        }
        catch (SocketException ex) { Report($"Could not listen on port {port}. Close any other receiver using it. {ex.Message}"); }
    }

    private void StopListening(string message)
    {
        timer.Stop();
        receiver?.Dispose();
        receiver=null;
        direct.Dispose();
        deadZone.ClearPose();
        sourceBox.IsEnabled=true;
        trackerBox.IsEnabled=true;
        listen.Content="Start feed test";
        portField.IsEnabled=true;
        Report(message);
    }

    private void Poll()
    {
        if (Source=="Direct")
        {
            var pose=direct.Read(new WindowInteropHelper(this).Handle,Environment.TickCount64);
            if (pose is { } sample)
            {
                lastPose=DateTime.UtcNow;
                gameHub.Visibility = Visibility.Collapsed;
                deadZone.ShowPose(sample.Yaw,sample.Pitch);
                Report($"Direct Tobii  ·  Yaw {sample.Yaw:F1}°   Pitch {sample.Pitch:F1}°   Roll {sample.Roll:F1}°");
            }
            else if (DateTime.UtcNow-lastPose > TimeSpan.FromSeconds(1))
            {
                if (direct.RuntimeNeedsAttention) RefreshGameHubButton();
                Report(direct.Status);
            }
            if (DateTime.UtcNow-listeningSince>TimeSpan.FromMinutes(3)) StopListening("Feed test timed out. Start it again if needed.");
            return;
        }
        if (receiver == null) return;
        try
        {
            var source = new IPEndPoint(IPAddress.Any,0);
            for (var i=0; i<32 && receiver.Available>0; i++)
                if (Parse(receiver.Receive(ref source)) is { } pose)
                {
                    lastPose=DateTime.UtcNow;
                    deadZone.ShowPose(pose.Yaw,pose.Pitch);
                    Report($"Receiving pose  ·  Yaw {pose.Yaw:F1}°   Pitch {pose.Pitch:F1}°   Roll {pose.Roll:F1}°");
                }
            var now=DateTime.UtcNow;
            if (lastPose != default && now-lastPose > TimeSpan.FromSeconds(1))
            {
                lastPose=default;
                Report("Tracking feed went quiet. Waiting for the next local pose.");
            }
            if (now-listeningSince > TimeSpan.FromMinutes(3))
                StopListening("Feed test timed out. Start it again if needed.");
        }
        catch (SocketException ex) { StopListening(ex.Message); }
    }

    internal static (double Yaw,double Pitch,double Roll)? Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length != 48) return null;
        var yaw=BinaryPrimitives.ReadDoubleLittleEndian(packet.Slice(24,8));
        var pitch=BinaryPrimitives.ReadDoubleLittleEndian(packet.Slice(32,8));
        var roll=BinaryPrimitives.ReadDoubleLittleEndian(packet.Slice(40,8));
        return double.IsFinite(yaw) && double.IsFinite(pitch) && double.IsFinite(roll) ? (yaw,pitch,roll) : null;
    }
}



