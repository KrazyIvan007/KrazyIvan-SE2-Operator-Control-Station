using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    internal Func<DockingDirectory>? DockSettings { get; init; }
    internal Action? ManageDock { get; init; }
    private StackPanel? gpsControls, dockControls;
    private Button? dockGo, dockCheck, dockManage;
    private ComboBox? dockRoutes;
    private TextBlock? portHint, dockTitle;
    private Guid dockCheckId;
    private PortAssignment? checkedDock;

    private void CreateDockPicker(StackPanel parent)
    {
        var box=dockControls=new StackPanel { Margin=new Thickness(0,3,0,6) };
        parent.Children.Add(box);
        box.Children.Add(dockTitle=new TextBlock { TextWrapping=TextWrapping.Wrap, Text="Docking destination", Foreground=Muted });
        var row=new DockPanel { Margin=new Thickness(0,4,0,3) };
        dockGo=NavigationButton("Autopilot & Dock",()=>SendFlight("Dock"));
        dockGo.Foreground=Accent;
        dockGo.ToolTip="Fly to the port’s current position and match the saved orientation. Stay seated and keep the receiving grid parked.";
        dockCheck=NavigationButton("Check dock",()=>SendFlight("CheckDock"));
        dockCheck.ToolTip="Locate the port on its current grid, check nearby clearance and estimate the approach. Keep the receiving grid stopped.";
        foreach(var button in new[]{dockGo,dockCheck})
        {
            button.Margin=new Thickness(5,0,0,0);
            DockPanel.SetDock(button,Dock.Right);
            row.Children.Add(button);
            button.IsEnabled=false;
        }
        row.Children.Add(dockRoutes=new ComboBox { DisplayMemberPath=nameof(DockRoute.Name), MinHeight=27 });
        dockRoutes.SelectionChanged+=(_,_)=> { checkedDock=null; nextFlightRead=0; };
        box.Children.Add(row);
        box.Children.Add(portHint=new TextBlock { Foreground=Muted, TextWrapping=TextWrapping.Wrap });
    }

    // Older Play Test plugins do not advertise this capability.
    internal static bool DockingSupported(JsonElement? snapshot) =>
        Bool(snapshot,"MultiplayerPlaytest")!=true || Bool(snapshot,"PlaytestDockingHost")==true;

    private bool DockFrameReady() => IsNavigationFrameFresh && Bool(frame,"SeatOccupied")==true &&
        !string.IsNullOrEmpty(flightSeat) && String(frame,"SeatId")==flightSeat &&
        DockingSupported(frame) && String(frame,"GridId").Length>0;

    private void ResetDockPicker()
    {
        dockRoutes!.ItemsSource=null;
        checkedDock=null;
    }

    private PortAssignment? SelectedPair() => dockRoutes?.SelectedItem is DockRoute route &&
        DockSettings?.Invoke().Enabled(String(frame,"GridId"),route)==true ? route.Pair : null;

    private void DisplayRoutes(DockingDirectory? directory,string grid,bool ready)
    {
        var saved=directory?.Routes.GetValueOrDefault(grid)??[];
        if(!dockRoutes!.Items.Cast<DockRoute>().SequenceEqual(saved))
        {
            var previous=(dockRoutes.SelectedItem as DockRoute)?.Id;
            dockRoutes.ItemsSource=saved.ToArray();
            dockRoutes.SelectedItem=saved.FirstOrDefault(s=>s.Id==previous) ?? saved.FirstOrDefault();
        }
        var selected=dockRoutes.SelectedItem as DockRoute;
        bool allowed=selected!=null && directory?.Enabled(grid,selected)==true;
        dockRoutes.IsEnabled=ready && saved.Count>0;
        dockCheck!.IsEnabled=dockGo!.IsEnabled=ready && allowed;
        portHint!.Foreground=allowed ? Muted : Brushes.Gold;
        portHint.Text=selected==null ? saved.Count==0 ? "Save a destination in Docking Manager." : "Select a docking destination." :
            !allowed ? "Receiving port disabled. Check Docking Manager." :
            $"{selected.ShipName}  →  {selected.GridName}  ·  {directory!.Alias(grid,selected.Pair.Station)}" +
            (selected.Pair.Twist.HasValue ? "  ·  Saved docking position" : "  ·  Match connector orientation");
    }

    private void RefreshDockPicker(JsonElement snapshot,JsonElement? report,bool ready,bool active)
    {
        bool supported=DockingSupported(snapshot);
        bool playtest=Bool(snapshot,"MultiplayerPlaytest")==true;
        dockTitle!.Text=playtest ? "Docking destination · Experimental (host)" : "Docking destination";
        dockTitle.Foreground=playtest ? Brushes.Gold : Muted;
        bool docking=active && Bool(report,"Docking")==true;
        dockControls!.Visibility=supported && (!active || docking) ? Visibility.Visible:Visibility.Collapsed;
        dockManage!.Visibility=supported && soundPanel!.Visibility!=Visibility.Visible ? Visibility.Visible:Visibility.Collapsed;
        gpsControls!.Visibility=docking?Visibility.Collapsed:Visibility.Visible;
        bool canEdit=supported && ready && DockFrameReady();
        dockManage.IsEnabled=canEdit;
        DisplayRoutes(DockSettings?.Invoke(),String(snapshot,"GridId"),canEdit);
        if (!active && checkedDock!=null && checkedDock==SelectedPair() &&
            String(report,"Command")==dockCheckId.ToString())
        {
            bool estimate=Member(report,"Survey") is { ValueKind:JsonValueKind.Object };
            portHint!.Foreground=estimate && Bool(Member(report,"Survey"),"Warning")!=true ? Accent : Brushes.Gold;
            portHint.Text=String(report,"Status")+(estimate?" · See route details below":"");
        }
        if(docking)
        {
            // All MFDs must indicate the live pair, even when another MFD launched it.
            var ship=String(report,"DockShipKey");
            var target=String(report,"DockStationKey");
            SelectActiveDock(ship,target);
            portHint!.Foreground=Accent;
            portHint.Text=OptionalNumber(report,"DockGap") is { } gap && OptionalNumber(report,"DockOffset") is { } side
                ? $"Gap {gap:N2} m   ·   Lateral error {side:N2} m" : "Remain seated until docking is confirmed.";
        }
    }

    private void SelectActiveDock(string ship,string station)
    {
        // Telemetry identifies ports, while a saved route also stores a learned twist.
        bool Matches(DockRoute route) => route.Pair.Ship==ship && route.Pair.Station==station;
        if (dockRoutes!.SelectedItem is DockRoute selected && Matches(selected)) return;
        dockRoutes.SelectedItem=dockRoutes.Items.OfType<DockRoute>().FirstOrDefault(Matches);
    }

    private void CheckDockPicker(string path)
    {
        var sample=new DockingDirectory();
        var route=new DockRoute(Guid.NewGuid(),"Kemik cargo run",new("1/0,0,2","2/0,2,2",-.73),"Parking Connector","Kemik Station");
        sample.Routes["test/1"]=[route];
        DisplayRoutes(sample,"test/1",true);
        if(dockGo!.IsEnabled) throw new InvalidDataException("Docking needs an enabled port");
        sample.Receivers["test/2/0,2,2"]="East berth";
        DisplayRoutes(sample,"test/1",true);
        if(!dockGo.IsEnabled || !ReferenceEquals(dockRoutes!.SelectedItem,route)) throw new InvalidDataException("Docking controls missing");
        SelectActiveDock(route.Pair.Ship,"other");
        if(dockRoutes.SelectedItem!=null) throw new InvalidDataException("Unrelated connector matched");
        SelectActiveDock(route.Pair.Ship,route.Pair.Station);
        if(!ReferenceEquals(dockRoutes.SelectedItem,route)) throw new InvalidDataException("Lost saved docking angle");
        flightStatus!.Text="Ready to check the route to Kemik Station.";
        flightEta!.Text="";
        CapturePreview(path+".docking.png");
        var guest=JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=true, PlaytestDockingHost=false });
        var older=JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=true });
        var host=JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=true, PlaytestDockingHost=true });
        foreach (var unsupported in new[] { guest, older })
        {
            RefreshDockPicker(unsupported,null,true,false);
            if (dockGo.IsEnabled || dockControls!.Visibility!=Visibility.Collapsed || dockManage!.Visibility!=Visibility.Collapsed)
                throw new InvalidDataException("Play Test guest or earlier plugin offered auto-docking");
        }
        RefreshDockPicker(host,null,true,false);
        DisplayRoutes(sample,"test/1",DockingSupported(host));
        if (!dockGo.IsEnabled || dockControls!.Visibility!=Visibility.Visible || dockManage!.Visibility!=Visibility.Visible ||
            !dockTitle!.Text.Contains("Experimental")) throw new InvalidDataException("Host docking unavailable");
        CapturePreview(path+".docking-host.png");
        RefreshDockPicker(JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=false }),null,false,false);
        ResetDockPicker();
    }
}
