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
    private CheckBox gpsDock = null!;
    private ComboBox gpsOutlet=null!;
    private TextBlock gpsDockHint=null!;
    private ComboBox directOutlet=null!;
    private sealed record VerifiedPort(string Key,string Grid,string Name,bool Own,bool Verified);
    private VerifiedPort[] verified=[];
    private long scanValidUntil,refreshAt;
    private int scanProcess;
    private Guid outletRequest;
    private long outletExpires, outletNextRead;
    private sealed record GpsOutlet(string Key,string Label);

    private void AddGpsDock(StackPanel parent)
    {
        gpsDock=new CheckBox { Content="Auto-dock near GPS (500 m)", Foreground=Ink, Margin=new Thickness(0,4,0,4) };
        gpsOutlet=new ComboBox { DisplayMemberPath=nameof(GpsOutlet.Label), MinHeight=28, Visibility=Visibility.Collapsed };
        gpsDockHint=new TextBlock { Foreground=Muted,TextWrapping=TextWrapping.Wrap, Visibility=Visibility.Collapsed };
        parent.Children.Add(gpsDock);
        parent.Children.Add(gpsOutlet);
        parent.Children.Add(gpsDockHint);
        gpsDock.Checked+=(_,_)=>{
            if (!DockFrameReady() || FlightProcess?.Invoke() is not int pid) {gpsDock.IsChecked=false; return;}
            gpsOutlet.Visibility=gpsDockHint.Visibility=Visibility.Visible;
            refreshAt=0;
            if(verified.Length==0)gpsDockHint.Text="Checking ship connectors…";
            flightStart!.IsEnabled=checkFlight!.IsEnabled=false;
        };
        gpsDock.Unchecked+=(_,_)=>{
            gpsOutlet.Visibility=gpsDockHint.Visibility=Visibility.Collapsed;
            gpsOutlet.SelectedIndex=-1;
            nextFlightRead=0;
        };
        gpsOutlet.SelectionChanged+=(_,_)=>nextFlightRead=0;
    }

    private void RefreshGpsDock(bool supported,bool canEdit,bool active)
    {
        gpsDock.Visibility=supported && !active ? Visibility.Visible:Visibility.Collapsed;
        if (!supported || active) gpsDock.IsChecked=false;
        gpsDock.IsEnabled=canEdit;
        if (gpsDock.IsChecked!=true) return;
        if(gpsOutlet.Items.Count==1)gpsOutlet.SelectedIndex=0;
        gpsDockHint.Text=gpsOutlet.Items.Count==0 ? "Waiting for a verified ship connector." :
            "Only enabled, accessible receivers within 500 m qualify. Saved pairs take priority. Stay seated through departure and return to the original seat for docking.";
        gpsOutlet.IsEnabled=canEdit && gpsOutlet.Items.Count>0;
        if (!canEdit || gpsOutlet.SelectedItem is not GpsOutlet)
            flightStart!.IsEnabled=checkFlight!.IsEnabled=false;
    }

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
        directOutlet=new ComboBox { DisplayMemberPath=nameof(GpsOutlet.Label),Visibility=Visibility.Collapsed,
            ToolTip="Choose the connector on this ship",MinHeight=27,Margin=new Thickness(0,0,0,3) };
        directOutlet.SelectionChanged+=(_,_)=>{checkedDock=null;nextFlightRead=0;};
        box.Children.Add(directOutlet);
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
        gpsDock.IsChecked=false;
        dockRoutes!.ItemsSource=null;
        verified=[];refreshAt=scanValidUntil=0;outletRequest=default;
        gpsOutlet.ItemsSource=directOutlet.ItemsSource=null;
        checkedDock=null;
    }

    private void LoadVerified(VerifiedPort[] scan)
    {
        verified=scan.Where(p=>p.Verified && !string.IsNullOrWhiteSpace(p.Key)).OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray();
        var outlets=verified.Where(p=>p.Own).Select(p=>new GpsOutlet(p.Key,p.Name+" · "+p.Key)).ToArray();
        foreach(var combo in new[]{directOutlet,gpsOutlet})
        {
            if(combo.Items.Cast<GpsOutlet>().SequenceEqual(outlets))continue;
            var old=combo.SelectedItem as GpsOutlet;
            combo.ItemsSource=outlets;
            combo.SelectedItem=outlets.FirstOrDefault(p=>p.Key==old?.Key) ?? (old==null && outlets.Length==1 ? outlets[0] : null);
        }
    }

    private void RefreshVerified(bool ready)
    {
        long now=Environment.TickCount64;
        if(!ready || FlightProcess?.Invoke() is not int pid)
        {
            if(verified.Length>0)LoadVerified([]);
            refreshAt=scanValidUntil=0;outletRequest=default;
            return;
        }
        if(scanProcess!=pid || now>=scanValidUntil && verified.Length>0)
        {
            LoadVerified([]);scanProcess=pid;refreshAt=0;outletRequest=default;
        }
        if(outletRequest!=default && now>=outletNextRead)
        {
            outletNextRead=now+250;
            var reply=FlightLink.Read(pid,String(frame,"WorldId"),ports:true);
            if(String(reply,"SeatId")==flightSeat && String(reply,"Command")==outletRequest.ToString())
            {
                outletRequest=default;
                try { LoadVerified(Member(reply,"Ports")?.Deserialize<VerifiedPort[]>()??[]); }
                catch(JsonException){ LoadVerified([]); }
                scanValidUntil=now+12000;
                refreshAt=now+8000;
            }
            else if(now>=outletExpires){outletRequest=default;LoadVerified([]);refreshAt=now+500;}
        }
        if(outletRequest==default && now>=refreshAt)
        {
            outletRequest=Guid.NewGuid();outletExpires=now+4500;outletNextRead=now+200;
            if(FlightLink.Send("Ports",flightSeat!,pid,commandId:outletRequest)!="Command sent to SE2")
            {outletRequest=default;refreshAt=now+2000;}
        }
    }

    private PortAssignment? ResolvePair(DockingDirectory? directory,string grid,DockRoute? route)
    {
        if(route==null || directory?.Allowed(grid,route.Pair.Station)!=true ||
            !verified.Any(p=>!p.Own && p.Key==route.Pair.Station))return null;
        if(route.Pair.Ship.Length>0)
            return directory.Enabled(grid,route) && verified.Any(p=>p.Own && p.Key==route.Pair.Ship) ? route.Pair : null;
        return directOutlet.SelectedItem is GpsOutlet ship && verified.Any(p=>p.Own && p.Key==ship.Key)
            ? new(ship.Key,route.Pair.Station) : null;
    }

    private PortAssignment? SelectedPair() => scanProcess==FlightProcess?.Invoke() && Environment.TickCount64<scanValidUntil
        ? ResolvePair(DockSettings?.Invoke(),String(frame,"GridId"),dockRoutes?.SelectedItem as DockRoute) : null;

    private void DisplayRoutes(DockingDirectory? directory,string grid,bool ready)
    {
        var available=verified.Where(p=>!p.Own && directory?.Allowed(grid,p.Key)==true).ToArray();
        var saved=(directory?.Routes.GetValueOrDefault(grid)??[]).Where(r=>directory!.Enabled(grid,r)
            && available.Any(p=>p.Key==r.Pair.Station) && verified.Any(p=>p.Own && p.Key==r.Pair.Ship)).ToList();
        foreach(var p in available)
            if(!saved.Any(r=>r.Pair.Station==p.Key))
                saved.Add(new(Guid.Empty,$"{directory!.Alias(grid,p.Key)} · {p.Grid} [{p.Key}]",new("",p.Key),"",p.Grid));
        if(!dockRoutes!.Items.Cast<DockRoute>().SequenceEqual(saved))
        {
            var previous=dockRoutes.SelectedItem as DockRoute;
            dockRoutes.ItemsSource=saved.ToArray();
            dockRoutes.SelectedItem=previous==null ? saved.FirstOrDefault() :
                saved.FirstOrDefault(s=>s.Id==previous.Id && s.Pair==previous.Pair);
        }
        var selected=dockRoutes.SelectedItem as DockRoute;
        directOutlet.Visibility=selected?.Pair.Ship=="" ? Visibility.Visible : Visibility.Collapsed;
        directOutlet.IsEnabled=ready;
        var pair=ResolvePair(directory,grid,selected);
        dockRoutes.IsEnabled=ready && saved.Count>0;
        dockCheck!.IsEnabled=dockGo!.IsEnabled=ready && pair!=null;
        portHint!.Foreground=pair!=null ? Muted : Brushes.Gold;
        portHint.Text=selected==null ? saved.Count>0 ? "Select a docking destination." :
            outletRequest!=default ? "Checking connector access…" : "No accessible enabled receivers. Check Docking Manager." :
            pair==null ? "Select a verified connector on your ship." :
            $"{(selected.Pair.Ship=="" ? (directOutlet.SelectedItem as GpsOutlet)?.Label : selected.ShipName)}  →  {selected.GridName}  ·  {directory!.Alias(grid,pair.Station)}" +
            (pair.Twist.HasValue ? "  ·  Saved docking position" : "  ·  Match connector orientation");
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
        RefreshVerified(canEdit);
        RefreshGpsDock(supported,canEdit,active);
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
            dockTitle.Text="Docking · "+String(report,"DockTarget");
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
        VerifiedPort[] fixture=[new(route.Pair.Ship,"Bee","Parking",true,true),
            new(route.Pair.Station,"Kemik","Station",false,true),new("3/0,0,0","Ironstead","Rear",false,true),
            new("4/0,0,0","Neutral","Public",false,false)];
        LoadVerified(fixture);
        sample.Receivers["test/4/0,0,0"]="Neutral";
        sample.Receivers["test/5/0,0,0"]="No access";
        sample.Receivers["other/3/0,0,0"]="Wrong world";
        DisplayRoutes(sample,"test/1",true);
        if(dockGo!.IsEnabled) throw new InvalidDataException("Docking needs an enabled port");
        sample.Receivers["test/2/0,2,2"]="East berth";
        DisplayRoutes(sample,"test/1",true);
        if(!dockGo.IsEnabled || !ReferenceEquals(dockRoutes!.SelectedItem,route)) throw new InvalidDataException("Docking controls missing");
        if(dockRoutes.Items.Count!=1)throw new InvalidDataException("Unverified or unregistered receiver listed");
        sample.Routes.Clear();
        DisplayRoutes(sample,"test/1",true);
        dockRoutes.SelectedIndex=0;
        DisplayRoutes(sample,"test/1",true);
        if(ResolvePair(sample,"test/1",dockRoutes.SelectedItem as DockRoute)!=new PortAssignment(route.Pair.Ship,route.Pair.Station))
            throw new InvalidDataException("Enabled unpaired receiver missing");
        sample.Routes["test/1"]=[route];
        LoadVerified([fixture[0]]);
        DisplayRoutes(sample,"test/1",true);
        if(dockRoutes.Items.Count!=0 || dockGo.IsEnabled)throw new InvalidDataException("Lost access still selectable");
        LoadVerified(fixture);
        DisplayRoutes(sample,"test/1",true);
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
        LoadVerified(fixture);
        DisplayRoutes(sample,"test/1",DockingSupported(host));
        if (!dockGo.IsEnabled || dockControls!.Visibility!=Visibility.Visible || dockManage!.Visibility!=Visibility.Visible ||
            !dockTitle!.Text.Contains("Experimental")) throw new InvalidDataException("Host docking unavailable");
        CapturePreview(path+".docking-host.png");
        RefreshDockPicker(JsonSerializer.SerializeToElement(new { MultiplayerPlaytest=false }),null,false,false);
        ResetDockPicker();
    }
}
