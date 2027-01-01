using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static VkbHosasControl.MfdDisplayWindow;
using Button=System.Windows.Controls.Button;

namespace VkbHosasControl;

internal partial class FlightPanelWindow : Window
{
    private readonly MfdCoordinator owner;
    private readonly Func<FlightPanelLayout,bool> save;
    internal Func<FlightPanelLayout,bool>? RememberTab { get; init; }
    private readonly FlightPanelLibrary library;
    private readonly string libraryRoot;
    private readonly bool emulate;
    internal string ProfileName { get; set; }="Current profile";
    private readonly DispatcherTimer simulation = new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer messageTimer = new() { Interval=TimeSpan.FromSeconds(4) };
    private readonly List<MfdDisplayWindow> displays=[];
    private readonly List<FlightDial> gauges=[];
    private readonly List<BridgeInstrument> bridgePanels=[];
    private readonly List<Border> cards=[];
    private FlightPanelLayout layout;
    private FlightPanelLayout? draft;
    private FlightPanelLayout View => draft ?? layout;
    // The automatic on-foot tab is temporary. Never persist it over the pilot's last selection.
    private FlightPanelTab Selected => draft?.Current ?? (AutoFoot ? layout.FootTarget! : layout.Current);
    private bool onFoot, manualFootChoice, playerFresh;
    // A visible toolbar follows the player across seat changes in place.
    private bool AutoFoot => !emulate && onFoot && !manualFootChoice && layout.AutoOnFoot &&
        !layout.Current.Tiles.Contains("Building") && layout.FootTarget!=null;
    private FlightPanelLayout VisibleLayout()
    {
        var copy=layout.Copy();
        copy.Selected=Selected.Id;
        return copy;
    }
    private string seatGrid="", toolbarSeat="", ship="", connection="";
    private bool initialized, updating, disposed, unsaved;
    private JsonElement? frame;
    private int swapFrom=-1;
    private int editPanels;
    private int? dragFrom;
    private System.Windows.Point origin;

    private bool Running => IsVisible && WindowState!=WindowState.Minimized && !disposed;
    private bool Samples => emulate || draft != null;
    internal bool Live => Running && !Samples && seatGrid.Length>0;
    private bool PlayerLive => Running && !Samples && playerFresh;
    internal bool WantsFpsRadar => PlayerLive && onFoot && footRadars.Count>0;
    internal IReadOnlyList<MfdDisplayWindow> Displays => displays;
    internal IEnumerable<string> ReadoutDemand
    {
        get
        {
            if (Live && gauges.Count>0) { yield return "Flight data"; yield return "Systems"; }
            if (Live) foreach (var panel in bridgePanels)
                foreach(var page in panel.Pages) yield return page;
            if (PlayerLive && (playerTiles.Count>0 || WantsFpsRadar)) yield return "Player vitals";
        }
    }
    internal event Action? DemandChanged;
    internal event Action<FlightPanelTab>? DesignSaved;
    private bool gameRunning;
    private Button? activeTab;
    private System.Windows.Documents.Run? waitingLabel;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (emulate || GetTemplateChild("OcsWindowTitle") is not TextBlock title) return;
        title.Text=Title;
        waitingLabel=new System.Windows.Documents.Run { Foreground=Brushes.Yellow };
        title.Inlines.Add(waitingLabel);
        GamePresence(gameRunning);
    }

    internal void GamePresence(bool running)
    {
        gameRunning=running;
        if (waitingLabel!=null)
            waitingLabel.Text=running ? "" : "    Waiting for SE2";
    }

    internal FlightPanelWindow(MfdCoordinator owner, FlightPanelLayout initial, Func<FlightPanelLayout,bool> save, string? libraryRoot=null,bool designer=false)
    {
        this.owner=owner;
        this.save=save;
        this.libraryRoot=libraryRoot ?? Profile.Root;
        library=new FlightPanelLibrary(this.libraryRoot);
        emulate=designer;
        layout=initial;
        layout.CheckTarget();
        InitializeComponent();
        Topmost=!designer && layout.AlwaysOnTop;
        if (designer) Title="Command Panel Customizer";
        NewTab.Visibility=Mode.Visibility=designer ? Visibility.Visible : Visibility.Collapsed;
        PanelCustomizer.Visibility=PanelOptions.Visibility=designer ? Visibility.Collapsed : Visibility.Visible;
        MfdMouseGuard.AttachTouchPanel(this);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width*.94);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height*.86);
        simulation.Tick+=(_,_)=>Sample();
        IsVisibleChanged+=(_,_)=>Activity();
        StateChanged+=(_,_)=>Activity();
        messageTimer.Tick+=(_,_)=>{ messageTimer.Stop(); Toast.Visibility=Visibility.Collapsed; };
        Closed+=(_,_)=> { disposed=true; messageTimer.Stop(); ClearTiles(); };
        Deactivated+=(_,_)=>
        {
            ReleasePanelKey();
            foreach (var board in buildingBoards) board.EndPress();
        };
        PreviewKeyDown+=(_,e)=>
        {
            if (e.Key==Key.F11) { MaximizeClick(this,e); e.Handled=true; }
        };
        TitleField.TextChanged+=(_,_)=>{
            if (!updating && draft!=null) Selected.Name=TitleField.Text;
        };
    }

    internal void Receive(JsonElement? next,string state)
    {
        string id=state=="Connected" && Bool(next,"SeatOccupied")!=false && String(next,"SeatId").Length>0
            ? String(next,"GridId") : "";
        var player=Member(next,"Player");
        bool fresh=state.StartsWith("Connected",StringComparison.Ordinal) &&
            state!="Connected · Holding last data" && Bool(player,"OnFoot").HasValue;
        bool foot=fresh && Bool(player,"OnFoot")==true && Bool(next,"SeatOccupied")!=true && Bool(player,"Alive")!=false;
        string seat=id.Length>0 ? String(next,"SeatId") : "";
        bool change=id!=seatGrid || foot!=onFoot || fresh!=playerFresh || seat!=toolbarSeat && buildingBoards.Count!=0;
        if (id.Length>0) manualFootChoice=false;
        frame=next;
        seatGrid=id;
        toolbarSeat=seat;
        ship=String(next,"Ship");
        connection=state;
        onFoot=foot;
        playerFresh=fresh;
        if (!initialized || change && !Samples)
        {
            initialized=true;
            Rebuild();
        }
        if (Live) foreach (var dial in gauges) dial.Update(frame);
        if (!Samples && Running) UpdatePlayer();
        if (Running && draft==null) StatusLine();
    }

    private bool Store(FlightPanelLayout? proposed=null)
    {
        var next=proposed ?? layout;
        next.CheckTarget();
        unsaved=!(proposed==null && RememberTab!=null ? RememberTab(next) : save(next));
        if (!unsaved)
        {
            layout=next;
            Topmost=!emulate && layout.AlwaysOnTop;
        }
        return !unsaved;
    }

    private void Activity()
    {
        if (!initialized || disposed) return;
        bool visible=Running;
        BuildingActivity(visible);
        // Publish the combined demand once, after all instruments switch.
        bool previous=updating;
        updating=true;
        try { foreach (var display in displays) display.SetInstrumentActive(visible); }
        finally { updating=previous; }
        if (!Samples && visible) UpdatePlayer();
        else foreach (var radar in footRadars) radar.Source=null;
        if (visible && Samples) { Sample(); simulation.Start(); }
        else simulation.Stop();
        DemandChanged?.Invoke();
    }

    private void StatusLine(string? notice=null)
    {
        var flight=Samples ? null : owner.CurrentFlight();
        if (Live) foreach (var instrument in bridgePanels)
            instrument.Update(frame,flight,owner.AutopilotMaxSpeed);
        Mode.IsEnabled=draft==null;
        Footer.Visibility=Samples ? Visibility.Visible : Visibility.Collapsed;
        CancelFlight.Visibility=(Live || Bool(flight,"Active")==true) &&
            !(Live && Selected.Tiles.Contains("Resources & route") && Bool(flight,"Active")==true &&
                String(flight,"SeatId")==toolbarSeat)
            ? Visibility.Visible : Visibility.Collapsed;
        Status.Foreground=Samples ? Amber : Live || PlayerLive ? ColorBrush("#77E7BD") : Muted;
        const string previewNote="The Customizer uses emulated data to show how your layout could look in SE2.";
        Status.Text=Samples ? (draft!=null ? "Design screen" : "Preview")+"  ·  "+previewNote :
            Live ? "LIVE   /   "+ship : PlayerLive && onFoot ? "LIVE   /   On foot" :
            gameRunning ? "Waiting for telemetry" : "Waiting for SE2";
        Hint.Text=notice ?? (unsaved ? "Layout could not be written. Check your profile folder and try saving again." :
            draft!=null ? "Drag buttons to reorder or click to edit. Drag dividers to resize. Use ⇄ to swap or × to remove. Saved edits apply to all profiles using this design." :
            emulate ? "Open Options to add saved screens to a profile." :
            onFoot ? (AutoFoot ? "Using "+Selected.Name+" until you take a seat." : "Ship instruments require a control seat.") :
            !Live ? "Design screens in Command Panel Customizer. Choose your tabs in Options." :
            String(flight,"Status") is {Length:>0} text ? text : "Command Panel  ·  "+Selected.Name);
        Hint.ToolTip=Hint.Text;
        Logo.ToolTip=Status.Text+"\n"+Hint.Text;
        if (!Samples && (notice!=null || unsaved)) FlashMessage(Hint.Text);
    }

    private void FlashMessage(string text)
    {
        ToastText.Text=text;
        Toast.Visibility=Visibility.Visible;
        messageTimer.Stop();
        messageTimer.Start();
    }

    private void Rebuild()
    {
        updating=true;
        try
        {
            ClearTiles();
            swapFrom=-1;
            dragFrom=null;
            Editor.Visibility=draft!=null ? Visibility.Visible : Visibility.Collapsed;
            TitleField.Text=Selected.Name;
            NewTab.Visibility=emulate && draft==null ? Visibility.Visible : Visibility.Collapsed;
            AddPanel.IsEnabled=editPanels<Selected.Tiles.Length;
            EqualWidths.IsEnabled=editPanels>1;
            Edit.Visibility=emulate && draft==null ? Visibility.Visible : Visibility.Collapsed;
            Duplicate.Visibility=Guid.TryParseExact(Selected.Id,"N",out _) ? Visibility.Visible : Visibility.Collapsed;
            Edit.Content=Guid.TryParseExact(Selected.Id,"N",out _) ? "Edit design" : "Customize a copy";
            Strip.IsEnabled=draft==null;
            PositionTabs();
            activeTab=null;
            Tabs.Children.Clear();
            foreach (var t in View.Tabs.Where(t=>t.Visible))
            {
                var button=ActionButton(t.Name,()=>SelectTab(t));
                button.Style=(Style)FindResource("PanelTab");
                button.MinWidth=62;
                button.BorderThickness=DockPanel.GetDock(Navigation) switch {
                    Dock.Left=>new Thickness(0,0,3,0),Dock.Right=>new Thickness(3,0,0,0),
                    Dock.Bottom=>new Thickness(0,3,0,0),_=>new Thickness(0,0,0,3) };
                if (VerticalTabs)
                {
                    button.Margin=new Thickness(2,1,2,1);
                    button.Padding=new Thickness(3,4,3,4);
                    button.Content=new TextBlock { Text=t.Name,TextWrapping=TextWrapping.Wrap,
                        TextAlignment=TextAlignment.Center,MaxWidth=Navigation.Width-18 };
                    System.Windows.Automation.AutomationProperties.SetName(button,t.Name);
                }
                if (t==Selected)
                {
                    button.Background=ColorBrush("#123248");
                    button.BorderBrush=Accent;
                    button.Foreground=Accent;
                    activeTab=button;
                    button.Loaded+=(_,_)=>button.BringIntoView();
                }
                Tabs.Children.Add(button);
            }
            for (int i=0;i<Selected.Tiles.Length;i++)
                if (draft!=null ? i<editPanels : Selected.Tiles[i]!="Empty") AddTile(i);
            ArrangeTiles();
            StatusLine();
        }
        finally { updating=false; }
        Activity();
    }

    private void ClearTiles()
    {
        ClearBuilding();
        ReleasePanelKey();
        simulation.Stop();
        foreach (var display in displays)
        {
            display.MotionDemandChanged-=Request;
            display.SetInstrumentActive(false);
            display.Close();
        }
        displays.Clear();
        foreach (var instrument in bridgePanels) instrument.Dispose();
        bridgePanels.Clear();
        gauges.Clear();
        foreach (var radar in footRadars) radar.Source=null;
        footRadars.Clear();
        playerTiles.Clear();
        cards.Clear();
        Tiles.Children.Clear();
        Tiles.ColumnDefinitions.Clear();
        Tiles.RowDefinitions.Clear();
    }

    private void Request() { if (!updating && Live) DemandChanged?.Invoke(); }

    private Button ActionButton(string title,Action action)
    {
        var b=new Button { Content=title,Style=(Style)FindResource("Touch") };
        b.Click+=(_,_)=>action();
        return b;
    }

    private void BackClick(object sender,RoutedEventArgs args)
    {
        if (!emulate || draft!=null) return;
        var panel=Owner as FlightPanelWindow;
        Close();
        panel?.ShowOptions();
    }

    private void SelectTab(FlightPanelTab tab)
    {
        if (draft!=null) return;
        if (tab==Selected && !AutoFoot && !unsaved) return;
        if (onFoot && !emulate) manualFootChoice=true;
        View.Selected=tab.Id;
        if (!emulate) Store();
        Rebuild();
    }

    private bool ValidateTab()
    {
        Selected.Name=TitleField.Text.Trim();
        if (Selected.Name.Length==0 || View.Tabs.Any(t=>t!=Selected && t.Name.Equals(Selected.Name,StringComparison.OrdinalIgnoreCase)))
        {
            StatusLine("Give this screen a unique name.");
            TitleField.Focus();
            return false;
        }
        if (!Selected.Valid()) { StatusLine("Pick at least one instrument for this screen."); return false; }
        return true;
    }

    private void EditClick(object sender,RoutedEventArgs args)
    {
        if (!emulate) return;
        if (!Guid.TryParseExact(Selected.Id,"N",out _)) { AddTab(true); return; }
        draft=VisibleLayout();
        editPanels=Math.Max(1,Selected.Pack());
        Rebuild();
    }

    private void AddClick(object sender,RoutedEventArgs args)
    {
        if (emulate) AddTab(false);
    }
    private void CopyClick(object sender,RoutedEventArgs args)
    {
        if (draft==null || !ValidateTab()) return;
        var original=Selected.Copy();
        draft=layout.Copy();
        draft.Selected=draft.AppendCopy(original).Id;
        editPanels=Math.Max(1,Selected.Pack());
        Rebuild();
        TitleField.Focus();
        TitleField.SelectAll();
    }
    private void AddTab(bool copy)
    {
        if (!emulate || draft!=null) return;
        draft=VisibleLayout();
        draft.Add(copy);
        editPanels=Math.Max(1,Selected.Pack());
        Rebuild();
        TitleField.Focus();
        TitleField.SelectAll();
    }

    private void AddPanelClick(object sender,RoutedEventArgs args)
    {
        if (draft==null || editPanels>=Selected.Tiles.Length) return;
        if (Selected.Widths is { } widths) widths[editPanels]=widths.Take(editPanels).Average();
        editPanels++;
        Rebuild();
    }

    private void RemovePanel(int index)
    {
        if (draft==null || index<0 || index>=editPanels) return;
        Selected.Remove(index);
        editPanels=Math.Max(1,editPanels-1);
        Rebuild();
    }

    private void EqualWidthsClick(object sender,RoutedEventArgs args)
    {
        if (draft==null) return;
        Selected.ResetWidths();
        Rebuild();
    }

    private void SaveClick(object sender,RoutedEventArgs args)
    {
        if (!emulate || draft==null || !ValidateTab()) return;
        if (!TryLibrary(()=>library.SaveDesign(Selected))) return;
        layout=draft.Copy();
        EndEdit();
        DesignSaved?.Invoke(Selected);
        StatusLine("Saved “"+Selected.Name+"” in OCS. Open Options to add it to a profile.");
    }

    private void DiscardClick(object sender,RoutedEventArgs args) => EndEdit();
    private void EndEdit()
    {
        draft=null;
        Rebuild();
    }

    private bool VerticalTabs=>!emulate && layout.TabSide is "Left" or "Right";
    private void PositionTabs()
    {
        var side=emulate ? Dock.Top : layout.TabSide switch {
            "Left"=>Dock.Left,"Right"=>Dock.Right,"Bottom"=>Dock.Bottom,_=>Dock.Top };
        bool vertical=VerticalTabs;
        DockPanel.SetDock(Navigation,side);
        if (vertical)
        {
            var label=new TextBlock { Text="Engineering",FontSize=14,FontWeight=FontWeights.SemiBold };
            label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Navigation.Width=Math.Max(100,Math.Ceiling(label.DesiredSize.Width)+22);
        }
        else Navigation.Width=double.NaN;
        Navigation.Margin=side switch {
            Dock.Left=>new Thickness(0,0,4,0),Dock.Right=>new Thickness(4,0,0,0),
            Dock.Bottom=>new Thickness(0,7,0,1),_=>new Thickness(0,1,0,7) };
        DockPanel.SetDock(Logo,vertical ? Dock.Top : Dock.Left);
        DockPanel.SetDock(Previous,vertical ? Dock.Top : Dock.Left);
        DockPanel.SetDock(Next,vertical ? Dock.Bottom : Dock.Right);
        DockPanel.SetDock(WindowTools,vertical ? Dock.Bottom : Dock.Right);
        WindowTools.Orientation=Tabs.Orientation=vertical ? Orientation.Vertical : Orientation.Horizontal;
        foreach (Button button in WindowTools.Children)
        {
            button.Margin=vertical ? new Thickness(2,2,2,2) : new Thickness(3,0,3,0);
            button.Padding=vertical ? new Thickness(4,4,4,4) : new Thickness(12,6,12,6);
        }
        object Tool(string icon,string label)
        {
            if(vertical) return label;
            var face=new StackPanel {Orientation=Orientation.Horizontal};
            face.Children.Add(PanelIcon.Find(icon).Draw(16,Accent));
            face.Children.Add(new TextBlock {Text=label,Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            return face;
        }
        PanelCustomizer.Content=Tool("Tools","Customizer");
        PanelOptions.Content=Tool("Settings","Options");
        System.Windows.Automation.AutomationProperties.SetName(PanelOptions,"Command Panel Options");
        foreach (Button tool in WindowTools.Children) tool.VerticalAlignment=VerticalAlignment.Center;
        CancelFlight.Content=vertical ? new TextBlock { Text="Cancel\nAutopilot", TextAlignment=TextAlignment.Center } : "Cancel Autopilot";
        System.Windows.Automation.AutomationProperties.SetName(CancelFlight,"Cancel Autopilot");
        System.Windows.Automation.AutomationProperties.SetName(PanelCustomizer,"Command Panel Customizer");
        WindowTools.Margin=vertical ? new Thickness(0,6,0,0) : new Thickness(6,0,0,0);
        Logo.Margin=vertical ? new Thickness(0,7,0,10) : new Thickness(6,0,12,0);
        Previous.Margin=Next.Margin=vertical ? new Thickness(2,0,2,0) : new Thickness(3,0,3,0);
        Previous.Content=vertical ? "↑" : "‹";
        Next.Content=vertical ? "↓" : "›";
        Strip.PanningMode=vertical ? PanningMode.VerticalOnly : PanningMode.HorizontalOnly;
        Strip.VerticalScrollBarVisibility=vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        Strip.HorizontalScrollBarVisibility=vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
    }
    private void ScrollTabs(double step)
    {
        if (VerticalTabs) Strip.ScrollToVerticalOffset(Strip.VerticalOffset+step);
        else Strip.ScrollToHorizontalOffset(Strip.HorizontalOffset+step);
    }
    private void PreviousClick(object sender,RoutedEventArgs args) => ScrollTabs(-200);
    private void NextClick(object sender,RoutedEventArgs args) => ScrollTabs(200);
    private void TabsScrolled(object sender,ScrollChangedEventArgs args)
    {
        if (Previous==null || Next==null || Strip==null || args.OriginalSource!=Strip) return;
        bool vertical=VerticalTabs;
        double offset=vertical ? Strip.VerticalOffset : Strip.HorizontalOffset;
        double overflow=vertical ? Strip.ScrollableHeight : Strip.ScrollableWidth;
        double arrows=vertical ? Previous.DesiredSize.Height+Next.DesiredSize.Height : Previous.DesiredSize.Width+Next.DesiredSize.Width;
        bool scroll=overflow>(Previous.Visibility==Visibility.Visible ? arrows : 0);
        Previous.Visibility=Next.Visibility=scroll ? Visibility.Visible : Visibility.Collapsed;
        Previous.IsEnabled=offset>0;
        Next.IsEnabled=offset<overflow;
        // Revisit the active tab after the arrows or window tools resize the strip.
        // Manual scrolling alone must never snap back to the active tab.
        if (scroll && (vertical ? args.ViewportHeightChange!=0 : args.ViewportWidthChange!=0))
            activeTab?.BringIntoView();
    }

    private void CancelFlightClick(object sender,RoutedEventArgs args)
    {
        if (!Samples) StatusLine(owner.InterruptFlight(true));
    }
    private void MaximizeClick(object sender,RoutedEventArgs args) =>
        WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
