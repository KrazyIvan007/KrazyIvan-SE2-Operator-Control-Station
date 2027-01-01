using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Ocs.Building;

namespace VkbHosasControl;

public partial class MainWindow
{
    private void BuildingToolsClick(object sender,RoutedEventArgs e)
    {
        var tools=new BuildingToolsWindow { Owner=this };
        tools.Review.Click+=(_,_)=>BindingReview.Show(profile,tools);
        TrackWorkspaceDialog(tools);
        tools.ShowDialog();
    }
}

internal partial class BuildingToolsWindow : Window
{
    internal static string SettingsPath => Path.Combine(Profile.Root,ToolSettings.FileName);
    private ToolSettings current=ToolSettings.Defaults;
    private int capture=-1;
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(750)};
    private string? lastReport;
    private static readonly string[] descriptions=[
        "In build mode, aim at an existing block and press the shortcut to copy its type, size, color and orientation. Use your normal build controls to place it.",
        "Aim at the highlighted inventory access point and use the shortcut to move checked items into that container. Aiming at the hull does nothing.",
        "Queue a held block or aim at unfinished construction to add its missing parts. At a cargo port, pull what fits. An empty plan uses the held block. Bulk pull requests ten sets and keeps the plan."];
    internal BuildingToolsWindow()
    {
        InitializeComponent();
        Tabs.SelectedIndex=0;
        Tabs.SelectionChanged+=(_,e)=>{if(e.OriginalSource==Tabs){Refresh();Body.ScrollToTop();}};
        try{current=ToolSettings.Read(SettingsPath);}
        catch(Exception){Error.Text="Settings unreadable. Choose a new shortcut to save defaults.";}
        timer.Tick+=(_,_)=>UpdateReport();
        Closed+=(_,_)=>timer.Stop();
        Refresh();
        timer.Start();
    }
    internal static string Label(SamplerBinding b)
    {
        var keys=new List<string>();
        if((b.Modifiers&2)!=0)keys.Add("Ctrl");
        if((b.Modifiers&1)!=0)keys.Add("Alt");
        if((b.Modifiers&4)!=0)keys.Add("Shift");
        keys.Add((b.Double?"Double ":"")+(b.Key switch{4=>"Middle Click",5=>"Mouse 4",6=>"Mouse 5",_=>KeyInterop.KeyFromVirtualKey(b.Key).ToString()}));
        return string.Join(" + ",keys);
    }
    private void Refresh()
    {
        capture=-1;
        int tab=Tabs.SelectedIndex;
        Body.Visibility=tab is >=0 and <3?Visibility.Visible:Visibility.Collapsed;
        if(tab is <0 or >2)return;
        Permissions.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
        Categories.Visibility=tab==1?Visibility.Visible:Visibility.Collapsed;
        Planner.Visibility=tab==2?Visibility.Visible:Visibility.Collapsed;
        TitleText.Text=ToolSettings.Names[tab];
        Instructions.Text=descriptions[tab];
        Bindings.Children.Clear();
        for(int i=tab;i<=(tab==2?4:tab);i++)BindingRow(i);
        Hint.Text="Choose Change keybind, then press a key or mouse button with optional Ctrl, Alt or Shift.\nDouble press means hold the modifiers and tap the key or button twice within 320 ms.";
        Filters.Children.Clear();
        foreach(var (kind,name) in new (DepositKinds,string)[]{(DepositKinds.Ores,"Ores"),(DepositKinds.Materials,"Refined materials / ingots"),
            (DepositKinds.Parts,"Parts and components"),(DepositKinds.FpsAmmo,"FPS ammo"),(DepositKinds.ShipAmmo,"Ship ammo"),
            (DepositKinds.Weapons,"Weapons and grenades"),(DepositKinds.Tools,"Hand tools"),(DepositKinds.Bottles,"Bottles")})
        {
            var box=new CheckBox{Content=name,Foreground=Brushes.White,IsChecked=current.Categories.HasFlag(kind),Margin=new Thickness(0,6,0,8)};
            box.Click+=(_,_)=>Save(current with {Categories=current.Categories^kind});
            Filters.Children.Add(box);
        }
        Qty.Text=current.Quantity.ToString();
        lastReport=null;Status.Text="";Queue.Text="Build planner is empty";Parts.Children.Clear();UpdateReport();
    }
    private void BindingRow(int i)
    {
        var b=current[i];
        var line=new DockPanel{Margin=new Thickness(0,5,0,6)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(buttons,Dock.Right);line.Children.Add(buttons);
        void ButtonFor(string text,Action click)
        {
            var btn=new Button{Content=text,Padding=new Thickness(8,5,8,5),Margin=new Thickness(6,0,0,0)};
            btn.Click+=(_,_)=>click();buttons.Children.Add(btn);
        }
        var options=new StackPanel();
        var checks=new StackPanel{Orientation=Orientation.Horizontal};
        void CheckBoxFor(string label,bool value,Action click)
        {
            var box=new CheckBox{Content=label,Foreground=Brushes.White,IsChecked=value,Margin=new Thickness(0,0,14,3)};
            box.Click+=(_,_)=>click();checks.Children.Add(box);
        }
        CheckBoxFor(i==2?"Pull items":i==3?"Bulk pull (10×)":i==4?"Add to planner":"Enabled",b.Enabled,()=>Save(current.Replace(i,b with {Enabled=!b.Enabled})));
        CheckBoxFor("Double press",b.Double,()=>Save(current.Replace(i,b with {Double=!b.Double})));
        var chord=new TextBlock{Text=Label(b),FontWeight=FontWeights.SemiBold,FontSize=16,Foreground=Brushes.Cyan,TextWrapping=TextWrapping.Wrap};
        options.Children.Add(checks);options.Children.Add(chord);
        line.Children.Add(options);Bindings.Children.Add(line);
        ButtonFor("Change keybind",()=>{Refresh();capture=i;Hint.Text="Listening for "+ToolSettings.Names[i]+". Press a key, middle click or mouse button 4 or 5. Esc cancels.";});
        ButtonFor("Reset to default",()=>Save(current.Replace(i,ToolSettings.Defaults[i] with {Enabled=b.Enabled})));
        options.ToolTip="Default   "+Label(ToolSettings.Defaults[i]);
    }
    private void Save(ToolSettings next)
    {
        Error.Text="";
        try
        {
            if(!next.Valid)throw new InvalidDataException("That shortcut is already in use. Choose a different combination or double press.");
            Directory.CreateDirectory(Profile.Root);
            File.WriteAllText(SettingsPath+".tmp",JsonSerializer.Serialize(next));
            File.Move(SettingsPath+".tmp",SettingsPath,true);
            current=next;
        }
        catch(Exception ex){Error.Text=ex.Message;}
        Refresh();
    }
    private void Plus(object sender,RoutedEventArgs e)=>Save(current with {Quantity=Math.Min(99,current.Quantity+1)});
    private void Minus(object sender,RoutedEventArgs e)=>Save(current with {Quantity=Math.Max(1,current.Quantity-1)});
    private void Clear(object sender,RoutedEventArgs e)=>Save(current with {Revision=Guid.NewGuid()});
    private void CancelCapture(object? sender,EventArgs e){if(capture>=0)Refresh();}
    private void Capture(int key)
    {
        var next=current[capture] with {Key=key,Modifiers=(int)Keyboard.Modifiers};
        if(next.Valid)Save(current.Replace(capture,next));
        else Hint.Text="Choose a different key or mouse button. Esc cancels.";
    }
    private void UpdateReport()
    {
        if(Tabs.SelectedIndex is not (1 or 2))return;
        try
        {
            var file=Path.Combine(Path.GetTempPath(),"SE2OperatorControlStation","telemetry.json");
            if(!File.Exists(file) || File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddSeconds(-8))
            {
                lastReport=null;Parts.Children.Clear();Queue.Text="Build planner is empty";
                Status.Text="Waiting for an active SE2 session.";return;
            }
            using var data=JsonDocument.Parse(File.ReadAllText(file));
            if(!data.RootElement.TryGetProperty("ProcessId",out var pid))return;
            string report=PullReport.PathFor(pid.GetInt32());
            if(!File.Exists(report)){Status.Text="Waiting for the building tools plugin.";return;}
            var text=File.ReadAllText(report);
            if(text==lastReport)return;
            var r=JsonSerializer.Deserialize<PullReport>(text);
            if(r==null || r.Revision!=current.Revision || r.Process!=pid.GetInt32())return;
            lastReport=text;Status.Text=r.Status;
            Queue.Text=r.Quantity==0?"Build planner is empty":r.Block;
            Parts.Children.Clear();
            void Row(string a,string b,string c,string d)
            {
                var grid=new Grid();
                grid.ColumnDefinitions.Add(new());
                for(int i=0;i<3;i++)grid.ColumnDefinitions.Add(new(){Width=new GridLength(80)});
                int col=0;
                foreach(string value in new[]{a,b,c,d})
                {
                    var label=new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,3,2,3),TextAlignment=col==0?TextAlignment.Left:TextAlignment.Right};
                    Grid.SetColumn(label,col++);grid.Children.Add(label);
                }
                Parts.Children.Add(grid);
            }
            if(r.Lines.Length>0)Row("Component","Required","Collected","Remaining");
            foreach(var line in r.Lines)Row(line.Name,$"{line.Required:0.##}",$"{line.Collected:0.##}",$"{line.Remaining:0.##}");
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){}
    }
    private void OnKey(object sender,KeyEventArgs e)
    {
        if(capture<0) return;
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        e.Handled=true;
        if(e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        if(key==Key.Escape) Refresh();
        else Capture(KeyInterop.VirtualKeyFromKey(key));
    }
    private void OnMouse(object sender,MouseButtonEventArgs e)
    {
        if(capture<0 || e.ChangedButton is MouseButton.Left or MouseButton.Right) return;
        e.Handled=true;
        Capture(e.ChangedButton switch {MouseButton.Middle=>4,MouseButton.XButton1=>5,_=>6});
    }

    internal static void Check(Action<Window,string> render)
    {
        var host=new BuildingToolsWindow {WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,ShowActivated=false};
        try
        {
            host.Show();
            for(int i=0;i<4;i++){host.Tabs.SelectedIndex=i;host.UpdateLayout();render(host,"building"+i);}
            bool ready=false;
            var b=SamplerBinding.Default;
            if(Label(host.current.Sample)!="Shift + Middle Click" || b.Press(true,4,ref ready) || b.Press(false,0,ref ready) ||
                b.Press(true,0,ref ready) || b.Press(false,0,ref ready) || !b.Press(true,4,ref ready) || b.Press(true,4,ref ready))
                throw new InvalidDataException("Sampler press or default binding failed.");
            host.Save(host.current with {Sample=new(75,2,true)});
            if(ToolSettings.Read(SettingsPath).Sample!=new SamplerBinding(75,2,true))throw new InvalidDataException("Sampler save failed.");
            host.Save(ToolSettings.Defaults);
            if(ToolSettings.Read(SettingsPath).Sample!=b)throw new InvalidDataException("Sampler reset failed.");
            var press=new ToolPress();
            int Poll(int ms,bool held)=>press.Poll(host.current,ms,k=>k is 17 or 18 || k==4 && held);
            if(Poll(0,false)!=-1 || Poll(5,true)!=-1 || Poll(10,false)!=-1 || Poll(100,true)!=3 || Poll(510,false)!=-1 ||
                Poll(520,true)!=-1 || Poll(550,false)!=-1 || Poll(850,false)!=2 || Poll(900,false)!=-1)
                throw new InvalidDataException("Double press fired an extra action.");
        }
        finally {host.Close();}
    }
}
