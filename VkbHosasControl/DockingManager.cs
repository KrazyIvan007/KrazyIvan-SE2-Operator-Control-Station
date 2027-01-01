using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

// Grid IDs are local to a save. Port addresses are grid ID / block cell.
// Display strings are never used to choose a connector.
internal sealed record PortAssignment(string Ship, string Station, double? Twist = null, bool NearGps=false);
internal sealed record DockRoute(Guid Id, string Name, PortAssignment Pair, string ShipName, string GridName);
internal sealed class DockingDirectory
{
    public Dictionary<string,string> Receivers { get; set; } = new();
    public HashSet<string> Disabled { get; set; } = new();
    public Dictionary<string,List<DockRoute>> Routes { get; set; } = new();

    internal static string Address(string grid, string port) => grid.Split('/')[0]+"/"+port;
    internal bool Allowed(string grid,string port) => Receivers.TryGetValue(Address(grid,port),out var name) &&
        !string.IsNullOrWhiteSpace(name) && !Disabled.Contains(Address(grid,port));
    internal string? Alias(string grid, string port) => Allowed(grid,port) ? Receivers.GetValueOrDefault(Address(grid,port)) : null;
    internal bool Enabled(string grid, DockRoute route) => Routes.TryGetValue(grid,out var saved) &&
        saved.Contains(route) && grid == Address(grid,route.Pair.Ship.Split('/')[0]) &&
        !string.IsNullOrWhiteSpace(Alias(grid,route.Pair.Station));
}

internal sealed partial class GridControlPanelWindow
{
    private sealed record PortRow(string Key, string Grid, string Name, string State, bool Own, double Distance,
        string? ConnectedTo=null, double? Twist=null, bool Verified=false)
    {
        public string GridId => Key.Split('/')[0];
        public string Display { get; set; } = "";
    }
    private sealed record DockGrid(string Key, string Label);
    private readonly TextBlock dockHeading = new(), dockFeedback = new(), routeSummary = new(), receiveSummary = new();
    private readonly TextBlock dockHostNotice = new() { Foreground=Brushes.Gold, TextWrapping=TextWrapping.Wrap,
        Visibility=Visibility.Collapsed, Margin=new Thickness(0,6,0,0) };
    private readonly TextBox routeName = new() { MaxLength=64 }, receiveName = new() { MaxLength=64 };
    private readonly ComboBox routes = new(), destinations = new(), destinationPort = new(), outgoing = new(), receiving = new();
    private readonly ComboBox recoverRoutes = new() { DisplayMemberPath=nameof(DockRoute.Name), Visibility=Visibility.Collapsed };
    private readonly TextBlock recoverHint=new() { Foreground=Brushes.Gold, TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,
        Text="Matching connectors from another save. Choose a route to review, then Save destination to restore it here." };
    private DockRoute? recovering;
    private readonly CheckBox allowReceiving = new() { Content="Enable this connector for auto-docking", Foreground=Text };
    private Button scanPorts = null!, saveRoute = null!, deleteRoute = null!, saveReceiver = null!, newRoute = null!;
    private TabItem dockingTab = null!;
    private PortRow[] portRows = [];
    private string dockGrid = "", dockSeat = "", dockWorld = "";
    private int dockProcess;
    private Guid requestedScan;
    private long scanDeadline, nextDockRead, portsExpire;
    private bool loadingPorts, dockEditing, dockActive, dockContext;
    private DockRoute? EditingRoute => routes.SelectedItem as DockRoute;
    internal void SelectDockingManager() => managementTabs.SelectedItem = dockingTab;

    private FrameworkElement CreateDockingManager()
    {
        var page = new StackPanel { Margin=new Thickness(18,12,18,18) };
        var top=new DockPanel();
        scanPorts=ActionButton("Refresh connectors", ScanPorts);
        DockPanel.SetDock(scanPorts,Dock.Right);
        top.Children.Add(scanPorts);
        dockHeading.FontSize=19;
        dockHeading.FontWeight=FontWeights.SemiBold;
        dockHeading.Foreground=Brushes.Turquoise;
        top.Children.Add(dockHeading);
        page.Children.Add(top);
        page.Children.Add(Note("Enable and save each receiving connector on its grid. Only accessible, enabled receivers appear as destinations."));
        page.Children.Add(dockHostNotice);
        var cards=new Grid { Margin=new Thickness(0,16,0,8) };
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1.12,GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        page.Children.Add(cards);
        var ship=Card(0,"Departing ship","Save a named destination for this ship’s Autopilot MFD.");
        var station=Card(1,"Receiving grid","Only enabled ports accept auto-docking. Save each change separately.");
        Field(ship,"Saved destinations",routes,nameof(DockRoute.Name));
        newRoute=ActionButton("New destination",()=>{ routes.SelectedItem=null; LoadRoute(null); routeName.Focus(); });
        newRoute.Margin=new Thickness(0,6,0,0);
        ship.Children.Add(newRoute);
        ship.Children.Add(recoverHint);
        ship.Children.Add(recoverRoutes);
        recoverRoutes.SelectionChanged+=(_,_)=>{
            if(loadingPorts || recoverRoutes.SelectedItem is not DockRoute source) return;
            loadingPorts=true;
            routes.SelectedItem=null;
            loadingPorts=false;
            LoadRoute(source);
            recovering=source;
            dockFeedback.Text="Review both connectors. Save destination copies this route and its alignment to the current world.";
        };
        Field(ship,"Destination name on MFD",routeName);
        Field(ship,"Connector on this ship",outgoing,nameof(PortRow.Display));
        Field(ship,"Receiving grid",destinations,nameof(DockGrid.Label));
        Field(ship,"Receiving connector",destinationPort,nameof(PortRow.Display));
        ship.Children.Add(Note("",routeSummary));
        var actions=new WrapPanel { Margin=new Thickness(0,14,0,0) };
        actions.Children.Add(saveRoute=ActionButton("Save destination",SaveRoute));
        actions.Children.Add(deleteRoute=ActionButton("Delete destination",DeleteRoute));
        ship.Children.Add(actions);
        var position=new WrapPanel { Margin=new Thickness(0,8,0,0) };
        position.Children.Add(setPosition=ActionButton("Set Docking Position",CapturePosition));
        position.Children.Add(resetPosition=ActionButton("Reset orientation",()=>StorePosition(EditingRoute,true)));
        ship.Children.Add(position);
        ship.Children.Add(Note("Lock both connectors, then use Set Docking Position to save your angle relative to the port. The receiving ship can move between trips. Park it before you engage and keep it still until lock."));
        Field(station,"Connector on this grid",receiving,nameof(PortRow.Display));
        allowReceiving.Margin=new Thickness(0,14,0,0);
        station.Children.Add(allowReceiving);
        Field(station,"Port name in OCS",receiveName);
        station.Children.Add(Note("Use any label. The connector’s name in SE2 stays the same."));
        saveReceiver=ActionButton("Save receiving port",SaveReceiver);
        saveReceiver.Margin=new Thickness(0,16,0,0);
        saveReceiver.HorizontalAlignment=HorizontalAlignment.Left;
        station.Children.Add(saveReceiver);
        station.Children.Add(Note("",receiveSummary));
        station.Children.Add(new Border { Height=1, Background=Line, Margin=new Thickness(0,18,0,6) });
        station.Children.Add(Note("Only your current OCS profile uses these settings. Ships must be stationary to receive a dock. SE2 still checks access, compatibility and availability."));
        page.Children.Add(Note("",dockFeedback));
        routes.SelectionChanged+=(_,_)=>{ if (!loadingPorts) LoadRoute(EditingRoute); };
        destinations.SelectionChanged+=(_,_)=>{ if(!loadingPorts) LoadTarget(null); };
        receiving.SelectionChanged+=(_,_)=>{ if(!loadingPorts) LoadReceiver(); };
        foreach (var pick in new[]{outgoing,destinationPort})
            pick.SelectionChanged+=(_,_)=>{ if(!loadingPorts) DockActions(); };
        foreach (var field in new[]{routeName,receiveName})
            field.TextChanged+=(_,_)=>{ if (!loadingPorts) DockActions(); };
        allowReceiving.Checked+=(_,_)=>DockActions();
        allowReceiving.Unchecked+=(_,_)=>DockActions();
        ResetPortContext();
        return new ScrollViewer { Content=page, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };

        TextBlock Note(string message,TextBlock? block=null)
        {
            block??=new();
            block.Text=message;
            block.Foreground=Muted;
            block.TextWrapping=TextWrapping.Wrap;
            block.Margin=new Thickness(0,7,0,0);
            return block;
        }
        StackPanel Card(int column,string title,string subtitle)
        {
            var body=new StackPanel();
            var border=new Border { Background=Panel, BorderBrush=Line, BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(6), Padding=new Thickness(16), Child=body,
                Margin=column==0?new Thickness(0,0,6,0):new Thickness(6,0,0,0) };
            Grid.SetColumn(border,column);
            cards.Children.Add(border);
            body.Children.Add(new TextBlock { Text=title, FontSize=16, FontWeight=FontWeights.SemiBold, Foreground=Text });
            body.Children.Add(Note(subtitle));
            return body;
        }
        static void Field(StackPanel panel,string label,Control field,string? display=null)
        {
            panel.Children.Add(new Label { Content=label, Target=field, Foreground=Text, Padding=new Thickness(0,11,0,4) });
            field.MinHeight=29;
            field.VerticalContentAlignment=VerticalAlignment.Center;
            if(field is ComboBox combo) combo.DisplayMemberPath=display!;
            panel.Children.Add(field);
        }
    }

    private Guid requestedPosition;
    private Button setPosition = null!, resetPosition = null!;

    private void CapturePosition()
    {
        if (!setPosition.IsEnabled || EditingRoute is not { } route) return;
        ScanPorts();
        if (requestedScan==default) return;
        requestedPosition=requestedScan;
        dockFeedback.Text=$"Checking the lock for “{route.Name}”…";
    }

    private void StorePosition(DockRoute? route, bool reset)
    {
        if (route==null || !view.Docking.Enabled(dockGrid,route) || !dockContext || dockActive ||
            EditingRoute?.Id!=route.Id || !dockEditing) return;
        double? twist=null;
        if (!reset)
        {
            var local=portRows.FirstOrDefault(p=>p.Own && p.Key==route.Pair.Ship);
            var station=portRows.FirstOrDefault(p=>!p.Own && p.Key==route.Pair.Station);
            if (local?.ConnectedTo!=route.Pair.Station || station?.ConnectedTo!=route.Pair.Ship ||
                local.Twist is not double angle || !(Math.Abs(angle)<=Math.PI))
            {
                dockFeedback.Text="Dock and lock this exact connector pair on a parked grid, then select Set Docking Position.";
                return;
            }
            twist=angle;
        }
        var saved=view.Docking.Routes[dockGrid];
        saved[saved.IndexOf(route)]=route with { Pair=route.Pair with { Twist=twist } };
        ReloadRoutes(route.Id);
        viewChanged();
        dockFeedback.Text=reset ? $"“{route.Name}” will match connector orientation." :
            $"Docking position saved for “{route.Name}”. The next approach will match this orientation.";
    }

    private void ResetPortContext()
    {
        dockContext=dockActive=dockEditing=false;
        dockGrid=dockSeat=dockWorld="";
        dockProcess=0;
        requestedPosition=requestedScan=default;
        portsExpire=nextDockRead=0;
        portRows=[];
        loadingPorts=true;
        foreach(var picker in new[]{routes,destinations,destinationPort,outgoing,receiving}) picker.ItemsSource=null;
        routeName.Text=receiveName.Text="";
        allowReceiving.IsChecked=false;
        loadingPorts=false;
        dockHeading.Text="Docking Manager";
        dockFeedback.Text="Take a control seat to manage this grid.";
        DockActions();
    }

    private void ScanPorts()
    {
        if (!dockContext || dockActive || requestedScan!=default ||
            Environment.GetCommandLineArgs().Contains("--check")) return;
        requestedScan=Guid.NewGuid();
        scanDeadline=Environment.TickCount64+5000;
        var result=FlightLink.Send("Ports",dockSeat,dockProcess,commandId:requestedScan);
        if (result!="Command sent to SE2") requestedScan=default;
        dockFeedback.Text=requestedScan==default ? result : "Looking for accessible connectors…";
        dockEditing=false;
        DockActions();
    }

    private void RefreshDockingManager(JsonElement? snapshot,int? process)
    {
        if (managementTabs.SelectedItem!=dockingTab)
        {
            if(dockContext) ResetPortContext();
            return;
        }
        var grid=MfdDisplayWindow.String(snapshot,"GridId");
        var seat=MfdDisplayWindow.String(snapshot,"SeatId");
        var world=MfdDisplayWindow.String(snapshot,"WorldId");
        bool supported=DockingSupported(snapshot);
        dockHostNotice.Visibility=Bool(snapshot,"MultiplayerPlaytest")==true ? Visibility.Visible : Visibility.Collapsed;
        dockHostNotice.Text=supported
            ? "Experimental · Host only. Own the departing ship. Other players’ shared ports require access and explicit enablement. Stay seated."
            : "Experimental · Auto-docking requires the Multiplayer Play Test host and a compatible plugin. Guests can use Landing Assist.";
        if (process is not > 0 || world.Length==0 || !grid.StartsWith(world+"/",StringComparison.Ordinal) ||
            !seat.StartsWith(grid+"/",StringComparison.Ordinal) || Bool(snapshot,"SeatOccupied")!=true ||
            !supported)
        {
            if(dockContext) ResetPortContext();
            return;
        }
        bool changed=seat!=dockSeat || process!=dockProcess;
        if (changed)
        {
            ResetPortContext();
            dockSeat=seat;
            dockGrid=grid;
            dockWorld=world;
            dockProcess=process.Value;
            dockContext=true;
            dockHeading.Text="Docking Manager  ·  "+MfdDisplayWindow.String(snapshot,"Ship");
        }
        long now=Environment.TickCount64;
        if (now<nextDockRead) return;
        nextDockRead=now+350;
        bool prior=dockActive;
        dockActive=Bool(FlightLink.Read(process,world),"Active")==true;
        if (dockActive)
        {
            dockEditing=false;
            requestedScan=default;
            dockFeedback.Text="Finish the current flight before changing docking settings.";
        }
        else if (changed || prior) ScanPorts();
        else if (requestedScan!=default)
        {
            var response=FlightLink.Read(process,world,ports:true);
            if (MfdDisplayWindow.String(response,"SeatId")==seat &&
                MfdDisplayWindow.String(response,"Command")==requestedScan.ToString() &&
                Member(response,"Ports") is { ValueKind:JsonValueKind.Array } ports)
            {
                var capture=requestedPosition==requestedScan ? EditingRoute : null;
                requestedPosition=requestedScan=default;
                try
                {
                    PopulatePorts(ports.Deserialize<PortRow[]>()??[]);
                    if (capture!=null) StorePosition(capture,false);
                }
                catch (JsonException) { dockFeedback.Text="Invalid scan. Refresh connectors."; }
                if (portRows.Length==0) dockFeedback.Text=MfdDisplayWindow.String(response,"Status");
            }
            else if(now>scanDeadline)
            {
                requestedScan=default;
                dockFeedback.Text="No connector data received. Check the docking test plugin and refresh connectors.";
            }
        }
        else if (dockEditing && now>=portsExpire)
        {
            dockEditing=false;
            dockFeedback.Text="The connector list has expired. Refresh connectors to check availability.";
        }
        DockActions();
    }

    private void PopulatePorts(PortRow[] ports)
    {
        ports=ports.Where(p=>p.Verified).ToArray();
        var previous=EditingRoute?.Id;
        var received=(receiving.SelectedItem as PortRow)?.Key;
        portRows=ports;
        dockEditing=true;
        portsExpire=Environment.TickCount64+300000;
        var directory=view.Docking;
        string Caption(PortRow p) => p.Own ? p.Name : directory.Alias(dockGrid,p.Key) ?? p.Name;
        foreach(var group in ports.GroupBy(p=>(p.GridId,Caption(p))))
            foreach(var p in group)
            {
                string name=Caption(p);
                if(group.Count()>1) name+=" ["+p.Key.Split('/')[1]+"]";
                p.Display=$"{name}  ·  {p.State}";
            }
        loadingPorts=true;
        var own=ports.Where(p=>p.Own).OrderBy(p=>p.Name).ToArray();
        outgoing.ItemsSource=own;
        receiving.ItemsSource=own;
        receiving.SelectedItem=own.FirstOrDefault(p=>p.Key==received)??own.FirstOrDefault();
        var stations=ports.Where(p=>!p.Own && directory.Allowed(dockGrid,p.Key))
            .GroupBy(p=>p.GridId).OrderBy(g=>g.Min(p=>p.Distance)).ToArray();
        destinations.ItemsSource=stations.Select(g=>
        {
            string name=g.First().Grid;
            if (stations.Count(h=>h.First().Grid==name)>1) name+=$"  #{g.Key}";
            double metres=g.Min(p=>p.Distance);
            return new DockGrid(g.Key, name+"  ·  "+(metres<1000?$"{metres:N0} m":$"{metres/1000:N1} km"));
        }).ToArray();
        loadingPorts=false;
        ReloadRoutes(previous);
        LoadReceiver();
        dockFeedback.Text=$"{own.Length} connectors on this grid   ·   {stations.Length} receiving grids in range";
    }

    private void ReloadRoutes(Guid? selected)
    {
        loadingPorts=true;
        var saved=(view.Docking.Routes.GetValueOrDefault(dockGrid)??[]).Where(r=>view.Docking.Enabled(dockGrid,r) &&
            portRows.Any(p=>p.Own && p.Key==r.Pair.Ship) && portRows.Any(p=>!p.Own && p.Key==r.Pair.Station)).ToList();
        var matches=view.Docking.Routes.Where(kv=>kv.Key.Split('/')[0]!=dockGrid.Split('/')[0])
            .SelectMany(kv=>kv.Value.Where(r=>view.Docking.Enabled(kv.Key,r)))
            .Where(r=>!saved.Any(s=>s.Pair==r.Pair || string.Equals(s.Name,r.Name,StringComparison.OrdinalIgnoreCase)) &&
                view.Docking.Allowed(dockGrid,r.Pair.Station) &&
                portRows.Any(p=>p.Own && p.Key==r.Pair.Ship && (p.Name==r.ShipName || p.Display.Split("  ·  ")[0]==r.ShipName)) &&
                portRows.Any(p=>!p.Own && p.Key==r.Pair.Station && p.Grid==r.GridName))
            .DistinctBy(r=>(r.Name,r.Pair)).ToArray();
        recoverRoutes.ItemsSource=matches;
        recoverRoutes.SelectedIndex=-1;
        recoverRoutes.Visibility=recoverHint.Visibility=matches.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        routes.ItemsSource=saved.ToArray();
        routes.SelectedItem=saved.FirstOrDefault(s=>s.Id==selected)??saved.FirstOrDefault();
        loadingPorts=false;
        LoadRoute(EditingRoute);
    }

    private void LoadRoute(DockRoute? route)
    {
        loadingPorts=true;
        recovering=null;
        if(recoverRoutes.SelectedItem as DockRoute!=route) recoverRoutes.SelectedIndex=-1;
        routeName.Text=route?.Name??"";
        outgoing.SelectedItem=route==null && outgoing.Items.Count==1 ? outgoing.Items[0]:
            outgoing.Items.OfType<PortRow>().FirstOrDefault(p=>p.Key==route?.Pair.Ship);
        destinations.SelectedItem=route==null && destinations.Items.Count==1 ? destinations.Items[0]:
            destinations.Items.OfType<DockGrid>().FirstOrDefault(g=>g.Key==route?.Pair.Station.Split('/')[0]);
        loadingPorts=false;
        LoadTarget(route?.Pair.Station);
    }

    private void LoadTarget(string? key)
    {
        loadingPorts=true;
        var id=(destinations.SelectedItem as DockGrid)?.Key;
        var ports=portRows.Where(p=>!p.Own && p.GridId==id && view.Docking.Allowed(dockGrid,p.Key))
            .OrderBy(p=>p.Display).ToArray();
        destinationPort.ItemsSource=ports;
        destinationPort.SelectedItem=key==null && ports.Length==1?ports[0]:ports.FirstOrDefault(p=>p.Key==key);
        loadingPorts=false;
        DockActions();
    }

    private void LoadReceiver()
    {
        loadingPorts=true;
        var local=receiving.SelectedItem as PortRow;
        var alias=local==null?null:view.Docking.Alias(dockGrid,local.Key);
        allowReceiving.IsChecked=local!=null && view.Docking.Allowed(dockGrid,local.Key);
        receiveName.Text=alias??local?.Name??"";
        loadingPorts=false;
        DockActions();
    }

    private void DockActions()
    {
        if(loadingPorts) return;
        scanPorts.IsEnabled=dockContext && !dockActive && requestedScan==default;
        bool edit=dockEditing && scanPorts.IsEnabled;
        foreach(var field in new Control[]{recoverRoutes,routes,routeName,outgoing,destinations,destinationPort,receiving,newRoute})
            field.IsEnabled=edit;
        deleteRoute.IsEnabled=edit && EditingRoute!=null;
        bool selected=receiving.SelectedItem is PortRow;
        bool enabled=allowReceiving.IsChecked==true;
        allowReceiving.IsEnabled=edit && selected;
        receiveName.IsEnabled=edit && selected && enabled;
        saveReceiver.IsEnabled=edit && selected && (!enabled || receiveName.Text.Trim().Length>0);
        int count=portRows.Count(p=>p.Own && view.Docking.Allowed(dockGrid,p.Key));
        receiveSummary.Text=!dockContext ? "" : $"{count} enabled on this grid";
        bool duplicate=view.Docking.Routes.GetValueOrDefault(dockGrid)?.Any(p=>p.Id!=EditingRoute?.Id &&
            p.Name.Equals(routeName.Text.Trim(),StringComparison.OrdinalIgnoreCase))==true;
        bool valid=outgoing.SelectedItem is PortRow && destinationPort.SelectedItem is PortRow;
        saveRoute.IsEnabled=edit && valid && !duplicate && routeName.Text.Trim().Length>0;
        var current=EditingRoute;
        bool savedPair=current!=null && (outgoing.SelectedItem as PortRow)?.Key==current.Pair.Ship &&
            (destinationPort.SelectedItem as PortRow)?.Key==current.Pair.Station && current.Name==routeName.Text.Trim();
        setPosition.IsEnabled=edit && savedPair;
        resetPosition.IsEnabled=edit && savedPair && current?.Pair.Twist!=null;
        routeSummary.Foreground=duplicate?Brushes.Gold:Muted;
        routeSummary.Text=!dockContext ? "" : duplicate ? "Choose a different destination name." :
            !valid && EditingRoute!=null ? "A saved connector is missing or disabled. Select its replacement or refresh." :
            destinations.Items.Count==0 ? "Enable and save a receiving port on the destination grid first. Check access and refresh." :
            !valid ? "Select both connectors." :
            savedPair && current?.Pair.Twist!=null ? "Using your saved docking position for this pair." :
            outgoing.SelectedItem is PortRow {State:not "Available"} || destinationPort.SelectedItem is PortRow {State:not "Available"}
            ? "You can save this pair now. Park the receiving grid and free both ports before flight." :
            "Autopilot will use only this pair. Stay seated during docking.";
    }

    private void SaveReceiver()
    {
        if(!saveReceiver.IsEnabled || !dockEditing || receiving.SelectedItem is not PortRow { Own:true } port) return;
        string key=DockingDirectory.Address(dockGrid,port.Key);
        bool enable=allowReceiving.IsChecked==true;
        if(enable) { view.Docking.Disabled.Remove(key); view.Docking.Receivers[key]=receiveName.Text.Trim(); }
        else view.Docking.Disabled.Add(key);
        viewChanged();
        DockActions();
        dockFeedback.Text=enable?"Receiving port saved. Other ships in this profile can now select it.":"Port disabled. Saved destinations using it cannot auto-dock.";
    }

    private void SaveRoute()
    {
        if (!saveRoute.IsEnabled || outgoing.SelectedItem is not PortRow {Own:true} ship ||
            destinationPort.SelectedItem is not PortRow {Own:false, Verified:true} target || !view.Docking.Allowed(dockGrid,target.Key)) return;
        var route=new DockRoute(EditingRoute?.Id??Guid.NewGuid(),routeName.Text.Trim(),
            (EditingRoute??recovering)?.Pair is { } pair && pair.Ship==ship.Key && pair.Station==target.Key
                ? pair : new(ship.Key,target.Key),ship.Display.Split("  ·  ")[0],target.Grid);
        if(!view.Docking.Routes.TryGetValue(dockGrid,out var saved)) view.Docking.Routes[dockGrid]=saved=[];
        saved.RemoveAll(s=>s.Id==route.Id);
        saved.Insert(0,route);
        ReloadRoutes(route.Id);
        viewChanged();
        dockFeedback.Text=$"Saved “{route.Name}”. Choose it on the Autopilot MFD and use Autopilot & Dock.";
    }

    private void DeleteRoute()
    {
        if (!deleteRoute.IsEnabled || EditingRoute is not { } route) return;
        view.Docking.Routes[dockGrid].RemoveAll(s=>s.Id==route.Id);
        ReloadRoutes(null);
        viewChanged();
        dockFeedback.Text=$"Removed “{route.Name}” from this ship.";
    }

    private void CheckDockingManager(Action capture)
    {
        var station=new PortRow("2/0,4,2","Kemik Station","Connector","Available",false,180,Verified:true);
        var disabled=new PortRow("2/0,1,2","Kemik Station","Connector","Available",false,174,Verified:true);
        var ship=new PortRow("1/0,0,2","Scout 01","Connector","Available",true,4,Verified:true);
        var shipOther=ship with { Key="1/0,3,2" };
        var prior=view.Docking;
        view.Docking=new();
        try
        {
            var host=JsonSerializer.SerializeToElement(new { WorldId="test",GridId="test/1",SeatId="test/1/0",SeatOccupied=true,
                MultiplayerPlaytest=true, PlaytestDockingHost=true });
            var guest=JsonSerializer.SerializeToElement(new { WorldId="test",GridId="test/1",SeatId="test/1/0",SeatOccupied=true,
                MultiplayerPlaytest=true, PlaytestDockingHost=false });
            RefreshDockingManager(host,42);
            if (!dockContext || !scanPorts.IsEnabled || dockHostNotice.Visibility!=Visibility.Visible)
                throw new InvalidDataException("Host cannot refresh connectors");
            RefreshDockingManager(guest,42);
            if (dockContext || scanPorts.IsEnabled || saveReceiver.IsEnabled || saveRoute.IsEnabled)
                throw new InvalidDataException("Guest retained host port controls");
            dockHostNotice.Visibility=Visibility.Collapsed;
            dockContext=true;
            dockGrid="test/1";
            PopulatePorts([ship,shipOther,station,disabled,station with {Key="99/0,0,0",Verified=false}]);
            if(destinations.Items.Count!=0 || destinationPort.Items.Count!=0 || allowReceiving.IsChecked==true || saveRoute.IsEnabled || ship.Display==shipOther.Display)
                throw new InvalidDataException("Unconfigured ports must be off and duplicate names distinguishable");
            dockGrid="test/2";
            PopulatePorts([station with {Own=true},disabled with {Own=true}]);
            allowReceiving.IsChecked=true;
            receiveName.Text="East berth";
            SaveReceiver();
            receiving.SelectedIndex=1;
            allowReceiving.IsChecked=true;
            receiveName.Text="West berth";
            SaveReceiver();
            if(view.Docking.Alias(dockGrid,station.Key)!="East berth" || view.Docking.Alias(dockGrid,disabled.Key)!="West berth")
                throw new InvalidDataException("Multiple berths on one grid lost");
            allowReceiving.IsChecked=false;
            SaveReceiver();
            dockGrid="test/1";
            dockHeading.Text="Docking Manager  ·  Scout 01";
            gridLabel.Text="Scout 01 · Control Seat";
            PopulatePorts([ship,shipOther,station,disabled]);
            if(destinationPort.Items.Count!=1 || !ReferenceEquals(destinationPort.SelectedItem,station) || outgoing.SelectedItem!=null)
                throw new InvalidDataException("Only the enabled berth should be visible");
            outgoing.SelectedItem=shipOther;
            routeName.Text="Kemik cargo run";
            SaveRoute();
            allowReceiving.IsChecked=true;
            receiveName.Text="Shuttle bay";
            SaveReceiver();
            var route=EditingRoute ?? throw new InvalidDataException("Dock route did not save");
            var copy=JsonSerializer.Deserialize<GridManagementView>(JsonSerializer.Serialize(view))!.Docking;
            if(!copy.Enabled("test/1",route) || copy.Enabled("other/1",route) ||
                route.Pair!=new PortAssignment(shipOther.Key,station.Key) || copy.Receivers.Count!=3 || copy.Allowed(dockGrid,disabled.Key))
                throw new InvalidDataException("Docking must retain exact pair, ship, world and both roles");
            UpdateLayout();
            capture();
            StorePosition(route,false);
            if(EditingRoute?.Pair.Twist!=null) throw new InvalidDataException("Undocked pose saved");
            PopulatePorts([shipOther with { ConnectedTo=station.Key,Twist=Math.PI/4 },station]);
            StorePosition(route,false);
            if(EditingRoute?.Pair.Twist!=null) throw new InvalidDataException("One-sided lock saved");
            PopulatePorts([ship,shipOther with { ConnectedTo=station.Key,Twist=Math.PI/4 },station with { ConnectedTo=shipOther.Key }]);
            StorePosition(route,false);
            SaveRoute();
            var taught=JsonSerializer.Deserialize<GridManagementView>(JsonSerializer.Serialize(view))!.Docking;
            if(taught.Routes[dockGrid].Single().Pair.Twist!=Math.PI/4) throw new InvalidDataException("Lost dock position");
            StorePosition(EditingRoute,true);
            if(EditingRoute!=route) throw new InvalidDataException("Failed to reset dock position");
            routes.SelectedItem=null;
            outgoing.SelectedItem=ship;
            routeName.Text="Kemik cargo run";
            if(saveRoute.IsEnabled) throw new InvalidDataException("Duplicate route name");
            routeName.Text="Kemik return";
            SaveRoute();
            if(routes.Items.Count!=2 || EditingRoute?.Pair.Ship!=ship.Key) throw new InvalidDataException("Multiple routes lost");
            DeleteRoute();
            if(EditingRoute!=route) throw new InvalidDataException("Deleted a different route");
            dockGrid="copy/1";
            if(view.Docking.Allowed(dockGrid,station.Key))throw new InvalidDataException("Receiver leaked across worlds");
            view.Docking.Receivers["copy/"+station.Key]="East berth";
            PopulatePorts([ship,shipOther,station]);
            if(recoverRoutes.Items.Count!=1 || EditingRoute!=null) throw new InvalidDataException("Cross-save route must require review");
            recoverRoutes.SelectedIndex=0;
            SaveRoute();
            if (EditingRoute?.Pair!=route.Pair || !view.Docking.Enabled(dockGrid,EditingRoute) || !view.Docking.Enabled("test/1",route))
                throw new InvalidDataException("Explicit restoration lost a matching pair");
            dockGrid="test/1";
            PopulatePorts([ship,shipOther,disabled]);
            if(destinationPort.SelectedItem!=null || saveRoute.IsEnabled)
                throw new InvalidDataException("Never substitute a missing port");
            view.Docking.Receivers.Remove("test/"+station.Key);
            if(view.Docking.Enabled("test/1",route)) throw new InvalidDataException("Disabled port still enabled");
            if(routes.Items.Count!=0)throw new InvalidDataException("Inaccessible destination still offered");
            view.Docking.Receivers["test/"+station.Key]="East berth";
            PopulatePorts([ship,shipOther,station]);
            DeleteRoute();
            if(view.Docking.Routes[dockGrid].Count!=0) throw new InvalidDataException("Route not removed");
        }
        finally { view.Docking=prior; ResetPortContext(); }
    }
}
