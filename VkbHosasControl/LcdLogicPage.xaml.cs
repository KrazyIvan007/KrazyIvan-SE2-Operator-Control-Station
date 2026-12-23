using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ocs.Lcd;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly LcdLogicPage lcdLogic = new();
    internal IEnumerable<string> LcdPreviewPages => IsVisible && WindowState != WindowState.Minimized &&
        lcdLogic.IsVisible ? lcdLogic.RequestedPages : [];

    private void RefreshLcdLogic()
    {
        if (Owner is MainWindow main) main.BindLcdLogic(lcdLogic);
        lcdLogic.Refresh(latestLocalFrame);
    }
}

public partial class MainWindow
{
    internal void BindLcdLogic(LcdLogicPage page)
    {
        var source = profile;
        page.Bind(source, ProfileDisplayName(selectedProfilePath), node =>
        {
            if (!ReferenceEquals(source, profile)) throw new IOException("Profile changed. Reopen OCS-LCDs.");
            Profile.SaveField(Profile.Active, selectedProfilePath, LcdLogicPage.Key, node);
            source.Data[LcdLogicPage.Key] = node.DeepClone();
        });
    }
}

internal sealed record LogicScreen(string Id, string Name, string? Page, int Width, int Height, string Block,
    int Surface, LcdLayout? Layout, LcdDevice? PanelOrigin=null)
{
    public string Title => $"{Name}   ·   {Width} × {Height}" + (Page == null ? "" : "   ·   " + (Layout?.Name ?? Page));
}
internal sealed record LogicFrame(string? Context, LogicScreen[] Screens, string? CommandId, string? Message,
    Dictionary<string,LcdReading>? Readings);

internal partial class LcdLogicPage : UserControl
{
    internal const string Key = "LcdLogicSetups";
    private static readonly Dictionary<string,string> Colors = new()
    {
        ["Ice"] = "#B9EDFF", ["White"] = "#FFFFFF", ["Sky"] = "#C1EEFF", ["Aqua"] = "#71E6EE",
        ["Mint"] = "#77EAB4", ["Gold"] = "#FFDB7B", ["Orange"] = "#FFBB50", ["Red"] = "#FF8989",
        ["Lilac"] = "#D8B7FF", ["Blue"] = "#92BDFF"
    };
    private static readonly Dictionary<string,LcdReading> Demo = new()
    {
        ["Grid name"] = new("Aster • Survey"), ["Battery"] = new("83%",83, [
            new(new("Port bank","-8,2,4"), ["Main bank"], 9500, 10000, "KilowattHours", -500, "Kilowatts"),
            new(new("Starboard bank","8,2,4"), ["Main bank"], 8000, 10000, "KilowattHours", -250, "Kilowatts"),
            new(new("Reserve","0,2,8"), ["Backup"], 760, 2000, "KilowattHours", 100, "Kilowatts")]),
        ["Hydrogen"] = new("64%",64, [
            new(new("Port H2","2,4,6"), ["Fuel"], 480, 600, "Liters", -3, "LitersPerSecond"),
            new(new("Aft H2","-2,4,6"), ["Fuel","Reserve"], 160, 400, "Liters", 1, "LitersPerSecond")]),
        ["Oxygen"] = new("96%",96, [
            new(new("Cabin O2","3,4,6"), ["Life support"], 750, 750, "Liters", 0, "LitersPerSecond"),
            new(new("Airlock O2","3,4,8"), ["Life support"], 210, 250, "Liters", 1, "LitersPerSecond")]),
        ["Cargo"] = new("38%",38, [
            new(new("Main hold","0,8,4"), ["Freight"], 360, 800, "kg", Items: [new("Iron",220,"Ore"), new("Steel Plate",35,"Component")], Kind:"Cargo"),
            new(new("Supply crate","2,4,4"), ["Freight"], 20, 200, "kg", Items: [new("Steel Plate",15,"Component")], Kind:"Cargo"),
            new(new("Port drill","3,5,7"), ["Mining"], 38, 100, "kg", Items:[new("Ice",38,"Ore")], Kind:"Drills")]),
        ["Free cargo"] = new("62%",62),
        ["Open doors"] = new("0 open / 3 closed", Devices: Enumerable.Range(1,3).Select(i =>
            new LcdDevice(new("Door " + i,$"0,0,{i}"),["Airlocks"],0,0,State:"Closed")).ToArray()),
        ["Lights"] = new("1 / 1 working", Devices: [new(new("Bridge light","2,3,1"), [],0,0,State:"Working")]),
        ["Power demand"] = new("1.2 MW"), ["Generation"] = new("1.8 MW"), ["Power margin"] = new("2.6 MW"),
        ["Seat"] = new("Bridge"), ["Sector"] = new("Survey station"), ["Gravity"] = new("Zero gravity"),
        ["Thrusters"] = new("8 / 8 working", Devices: Enumerable.Range(1,8).Select(i =>
            new LcdDevice(new("Thruster " + i,$"1,0,{i}"),[],0,0,State:"Working")).ToArray()), ["Drills"] = new("1 / 2 collecting", Devices:[
            new(new("Port drill","3,5,7"),["Mining"],0,0,State:"Collecting"),
            new(new("Starboard drill","-3,5,7"),["Mining"],0,0,State:"Idle")]),
        ["Connectors"] = new("2 locked", Devices:[
            new(new("Port","2,5,7"),["Ports"],0,0,State:"Locked"),
            new(new("Stern","0,1,2"),["Ports"],0,0,State:"Locked"),
            new(new("Bow","0,1,-2"),["Ports"],0,0,State:"Unlocked")]),
        ["Landing gear"] = new("1 locked", Devices:[
            new(new("Left leg","2,0,7"),["Feet"],0,0,State:"Locked"),
            new(new("Right leg","-2,0,7"),["Feet"],0,0,State:"Ready to lock")]),
        ["Top ore"] = new("Iron  711 kg"),
        ["Damaged blocks"] = new("0 / 456"), ["Repair list"] = new("No damage"), ["Docked grids"] = new("2"),
        ["Block count"] = new("456"), ["All inventories"] = new("980 / 2000 kg",49),
        ["Power used"] = new("320 kW"),
        ["Power flow"] = new("",Devices:[new(new("Battery 1","2,1,0"),[],30,100,"kW", State:"Battery",Kind:"Battery"),
            new(new("Refinery","2,2,0"),[],200,240,"kW",Kind:"Refinery"),new(new("Assembler","3,2,0"),[],120,140,"kW",Kind:"Assembler")]),
        ["Build integrity"]=new("",Devices:[new(new("Hangar","2,2,4"),[],.8,1),new(new("Generator","1,1,4"),[],1,.4)]),
        ["Block details"]=new("",Devices:[new(new("Rotor","2,2,4"),[],0,0,Fields:[new("enabled","Enabled","On",true),new("speed","Speed","10",Numeric:true)])]),
        ["Block position"]=new("",Devices:[new(new("Cockpit","2,2,4"),[],0,0,X:30,Y:10,Z:25)]),
        ["Count by type"]=new("",Devices:[new(new("Battery","type"),[],4,0,Kind:"Battery")]),
        ["Top consumers"] = new("2",Details:["Refinery  200 kW","Assembler  120 kW"]),
        ["Power summary"] = new("320 kW used",Details:["Output  320 kW","Spare  90 kW"]),
        ["Production"] = new("", Devices:[
            new(new("Refinery","0,1,2"),["Fabrication"],0,0,State:"Producing"),
            new(new("Assembler","1,1,2"),["Fabrication"],0,0,State:"Idle")]),
        ["Working blocks"] = new("", Devices:[
            new(new("Antenna","0,1,3"),[],0,0,State:"Working"),
            new(new("Beacon","1,1,3"),[],0,0,State:"Offline")]),
        ["Enabled blocks"] = new("", Devices:[
            new(new("Antenna","0,1,3"),[],0,0,State:"Enabled"),
            new(new("Beacon","1,1,3"),[],0,0,State:"Disabled")]),
        ["Seat occupancy"] = new("", Devices:[
            new(new("Bridge","2,1,3"),[],0,0,State:"Occupied"),
            new(new("Co-pilot","3,1,3"),[],0,0,State:"Empty")]),
        ["Mechanisms"] = new("", Devices:[
            new(new("Gantry","4,1,3"),[],0,0,"1.50 m",State:"On · Locked"),
            new(new("Rotor","5,1,3"),[],0,0,"42°",State:"On · Unlocked")]),
        ["GPS distance"] = new("",Devices:[new(new("Home",""),[],1500,0)]),
        ["Item capacity"] = new("",Devices:[new(new("Components","5,2,3"),[],40,100,"Steel Plate")]),
        ["Position"] = new("123, 456, 789 m"), ["Altitude"] = new("432 m AGL"),
        ["Speed"] = new("10 m/s"), ["Speed km/h"] = new("36 km/h"), ["Speed mph"] = new("22.37 mph"),
        ["Acceleration"] = new("0.2 m/s²"), ["Gravity strength"] = new("1 g"), ["Ship mass"] = new("31400 kg",Amount:31400), ["Power endurance"]=new("~38 min",Amount:38),["Reactor endurance"]=new("~32 min",Amount:32),
        ["Stopping distance"] = new("25 m"), ["Stopping time"] = new("5 s"), ["Dampeners"] = new("On"),
        ["Docking list"] = new("2 docked", Details:["Port / Survey ship", "Stern / Shuttle"])
    };
    private readonly List<LcdLine> lines = [];
    private readonly List<LcdLayout> setups = [];
    private string path = "";
    private object? bound;
    private Action<JsonNode>? save;
    private LogicFrame? feed;
    private LogicScreen? Target => Screen.SelectedItem as LogicScreen;
    private bool syncing, playtest, dirty;
    private bool Snapshot => Mode.SelectedIndex == 1;
    private string? pendingId, pendingContext;
    private long sentAt;
    private System.Windows.Point dragStart;
    private ListBox? dragList;
    private int dragSource;
    private LcdRenderedLine[] output = [];
    private bool clipped;
    private string? lastKey;
    private readonly record struct DragSource(LcdLogicPage Owner, bool FromPalette, int Index);

    internal LcdLogicPage()
    {
        InitializeComponent();
        LoadButton.IsEnabled = false;
        Saved.SelectionChanged += (_,_) => LoadButton.IsEnabled = Saved.SelectedItem != null;
        InitializeFunctions();
        StyleChoice.ItemsSource = LcdLayout.Styles;
        Typeface.ItemsSource = LcdLayout.Fonts;
        When.ItemsSource = LcdLayout.Conditions;
        Tint.ItemsSource = Ink.ItemsSource = Colors.Keys;
        PointSize.ItemsSource = Enumerable.Range(8,89);
        ScreenSize.ItemsSource = Enumerable.Range(8,73);
        Limit.ItemsSource = Enumerable.Range(0,101);
        foreach (var list in new[] { Palette, Order })
        {
            list.PreviewMouseLeftButtonDown += (_,e) =>
            {
                dragStart = e.GetPosition(this);
                dragSource = IndexAt(list,e.OriginalSource);
                dragList = dragSource < 0 || list == Palette && !CanAdd(dragSource) ? null : list;
            };
            list.PreviewMouseMove += (_,e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || dragList != list) return;
                var delta = e.GetPosition(this) - dragStart;
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragList = null;
                DragDrop.DoDragDrop(list, new DragSource(this,list == Palette,dragSource), DragDropEffects.Move | DragDropEffects.Copy);
            };
        }
        foreach (var box in new[] { StyleChoice, Tint, Typeface, PointSize, Limit, When, Ink, ScreenSize })
            box.SelectionChanged += (_,_) => Edited();
        Caption.TextChanged += (_,_) => Edited();
        ReferenceValue.TextChanged += (_,_) => Edited();
        TitleBox.TextChanged += (_,_) => { if (!syncing) { dirty = true; ShowPreview(); } };
        Bar.Click += (_,_) => Edited();
        Mode.SelectionChanged += (_,_) => ShowPreview();
        LoadLayout(LcdLayout.Starter());
        Notice.Text = "Set up a layout offline or sit in a control seat to choose an LCD.";
    }

    internal void Connect(string commandPath) => path = commandPath;
    internal IEnumerable<string> RequestedPages => Layout().Pages(editor: true).Append("LCD Editor");
    internal void Bind(Profile profile, string name, Action<JsonNode> persist)
    {
        if (ReferenceEquals(bound, profile)) return;
        bound = profile;
        ProfileName.Text = "Logic Setups · " + name;
        setups.Clear();
        save = persist;
        try { setups.AddRange((profile.Data[Key]?.Deserialize<LcdLayout[]>() ?? []).Where(s => s?.Valid() == true)); }
        catch (JsonException) { save = null; Notice.Text = "The saved setups could not be read. Saving is disabled to protect them."; }
        Saved.ItemsSource = setups.ToArray();
        Saved.SelectedIndex = setups.Count == 0 ? -1 : 0;
        LoadLayout(setups.FirstOrDefault() ?? LcdLayout.Starter());
    }

    private static int IndexAt(ListBox list, object source) =>
        source is DependencyObject obj && ItemsControl.ContainerFromElement(list,obj) is ListBoxItem row
        ? list.ItemContainerGenerator.IndexFromContainer(row) : -1;
    private void DragLine(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(typeof(DragSource)) is DragSource d && d.Owner == this
            ? d.FromPalette ? DragDropEffects.Copy : DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }
    private void DropLine(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(DragSource)) is not DragSource d || d.Owner != this) return;
        int index = IndexAt(Order,e.OriginalSource);
        if (index < 0) index = lines.Count;
        else if (Order.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem row &&
            e.GetPosition(row).Y > row.ActualHeight/2) index++;
        if (d.FromPalette) Insert(d.Index,index);
        else Move(d.Index,index > d.Index ? index - 1 : index);
        e.Handled = true;
    }
    private void Insert(int function, int index)
    {
        if (lines.Count >= LcdLayout.MaxLines) { Notice.Text = "A setup holds up to 24 functions."; return; }
        if (!CanAdd(function)) return;
        ShowGuide(false);
        var key = LcdLayout.Functions[function];
        string caption = key switch
        {
            "Countdown" => DateTime.Now.AddHours(1).ToString(LcdLayout.DateFormat,CultureInfo.InvariantCulture),
            "GPS distance" or "LCD to GPS" or "Stock quotas" or "Block position" or "Block to GPS" or "Number property" or "Switch property" or "Block details" or "Build integrity" or "Count by type" => "",
            "Speed km/h" or "Speed mph" => "Speed",
            "Mirror LCD text" or "Item capacity" or "Divider" or "Grid name" or "Stock target" or "Time" or "Date" or "Date and time" => "",
            _ => LcdLayout.Literal(key) ? "Your text" : key
        };
        lines.Insert(index,new(key,caption));
        RefreshOrder(index);
        if (LcdLayout.Literal(key) || key is "GPS distance" or "LCD to GPS" or "Countdown") { Caption.Focus(); Caption.SelectAll(); }
    }
    private void Move(int index, int to)
    {
        if (index < 0 || index >= lines.Count || to < 0 || to >= lines.Count || index == to) return;
        var line = lines[index]; lines.RemoveAt(index); lines.Insert(to,line); RefreshOrder(to);
    }
    private void MoveUp(object sender,RoutedEventArgs e) => Move(Order.SelectedIndex, Order.SelectedIndex-1);
    private void MoveDown(object sender,RoutedEventArgs e) => Move(Order.SelectedIndex, Order.SelectedIndex+1);
    private void Add(object sender,RoutedEventArgs e)
    {
        int index = sender == Palette ? IndexAt(Palette, e.OriginalSource) : Palette.SelectedIndex;
        if (CanAdd(index)) Insert(index, lines.Count);
    }
    private void DeleteLine(object sender,RoutedEventArgs e)
    {
        if (Order.SelectedIndex is int i && i >= 0) { lines.RemoveAt(i); RefreshOrder(Math.Min(i,lines.Count-1)); }
    }
    private void RefreshOrder(int index)
    {
        dirty = true;
        syncing = true;
        Order.Items.Clear();
        for (int i=0; i<lines.Count; i++)
        {
            var line = lines[i];
            string scope = line.Scope == null ? "" : "  ·  " + (line.Scope.Item.Length > 0 ? line.Scope.Item :
                LcdScope.Extreme(line.Scope.Metric) || LcdScope.Exceptions(line.Scope.Metric) ? line.Scope.Metric : line.Scope.Summary);
            Order.Items.Add($"{i+1:00}    {LcdScope.Title(line.Function)}{scope}");
        }
        Order.SelectedIndex = index;
        if (index >= 0) Order.ScrollIntoView(Order.SelectedItem);
        syncing = false;
        DisplayLine();
        ShowPreview();
    }
    private void PickLine(object sender,SelectionChangedEventArgs e) { if (!syncing) { DisplayLine(); UpdateMirrorSources(); } }
    private void DisplayLine()
    {
        int i = Order.SelectedIndex;
        Edit.Visibility = i < 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyOrder.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpButton.IsEnabled = i > 0;
        DownButton.IsEnabled = i >= 0 && i < lines.Count - 1;
        RemoveLineButton.IsEnabled = i >= 0;
        SourcePanel.Visibility = i >= 0 && LcdScope.Source(lines[i].Function) != null ? Visibility.Visible : Visibility.Collapsed;
        if (i < 0) return;
        syncing = true;
        var line = lines[i];
        SourceSummary.Text = line.Scope is { } s ? s.Summary + " · " + s.Metric + (s.IncludeSummary ? " · Summary + blocks" : s.Separate ? " · Each" : "") :
            line.Function == "Stock target" ? "Set item and target" : LcdScope.Source(line.Function) == "Cargo" ? "All cargo" : "All blocks";
        BlockButton.Content = line.Function is "Working blocks" or "Enabled blocks" && line.Scope == null
            ? "Pick blocks…" : "Choose blocks…";
        SourceSummary.ToolTip = line.Scope?.Picks is { Length:>0 } chosen
            ? string.Join(Environment.NewLine,chosen.Select(p => p.Name+"  ·  "+p.Cell))
            : SourceSummary.Text;
        Editing.Text = line.Function switch
        {
            "Mirror LCD text" => "Source LCD · native text",
            "GPS distance" or "LCD to GPS" => "Exact visible GPS name",
            "Countdown" => "Local end · " + LcdLayout.DateFormat,
            _ => LcdScope.Title(line.Function) + (LcdLayout.Literal(line.Function) ? "" : "  ·  Label")
        };
        Caption.ToolTip = line.Function switch
        {
            "GPS distance" or "LCD to GPS" => "Enter a unique, visible GPS name. The LCD will show the name and distance.",
            "Countdown" => "Local date and time in 24-hour format. Example 2027-01-31 18:30",
            _ => "Custom label or text"
        };
        string unit = line.Scope?.Metric == "Room left" || line.Function == "Free cargo" ? "free" :
            LcdLayout.Budget(line.Function) ? "of the entered target" :
            line.Function is "Stock target" or "Stock quotas" ? "of target stocked" :
            line.Function=="Build integrity" ? line.Scope?.Metric=="Incomplete only"?"built":"health remaining" :
            line.Function is "Generation" or "Power used" or "Power flow" ? "of rated power" :
            line.Function=="Switch property" ? "on" :
            LcdScope.PositiveState(line.Function)?.ToLowerInvariant() ??
            (LcdScope.Source(line.Function) == "Cargo" || line.Function == "All inventories" ? "used" : "full");
        Bar.ToolTip = Rule.ToolTip = $"Bars and alerts use the percentage {unit}.";
        Caption.Visibility = line.Function == "Mirror LCD text" ? Visibility.Collapsed : Visibility.Visible;
        MirrorSource.Visibility = line.Function == "Mirror LCD text" ? Visibility.Visible : Visibility.Collapsed;
        BudgetPanel.Visibility=LcdLayout.Budget(line.Function)?Visibility.Visible:Visibility.Collapsed;
        ReferenceTitle.Text=line.Function.EndsWith("endurance")?"Target minutes":"Limit in kg";
        ReferenceValue.Text=line.Reference>0?line.Reference.ToString(CultureInfo.CurrentCulture):"";
        Caption.Text = line.Label;
        Caption.IsEnabled = line.Function != "Divider";
        StyleChoice.SelectedItem = line.Style;
        Typeface.SelectedItem = line.Font;
        PointSize.SelectedItem = line.Size;
        Tint.SelectedItem = ColorName(line.Color);
        Bar.IsEnabled = Rule.IsEnabled = LcdLayout.Ratio(line.Function);
        Bar.IsChecked = line.Bar;
        When.SelectedItem = line.Condition;
        Limit.SelectedItem = line.Limit;
        Limit.IsEnabled = line.Condition != "Always";
        syncing = false;
    }
    private static bool MirrorAllowed(LogicScreen s) => s.Page==null || (s.Layout!=null && !s.Layout.Lines.Any(l=>l.Mirror!=null)) ||
        s.Page is not ("Radar" or "Topo Radar" or "Landing Assist") && s.Layout==null;
    private void UpdateMirrorSources()
    {
        int i = Order.SelectedIndex;
        if (i < 0 || i >= lines.Count || lines[i].Function != "Mirror LCD text") return;
        var choices = (feed?.Screens ?? []).Where(s => MirrorAllowed(s) && s.Id != Target?.Id)
            .Select(s => new LcdPick(s.Name, s.Id)).Where(LcdLayout.ValidMirror).ToArray();
        bool previous = syncing;
        syncing = true;
        if (MirrorSource.ItemsSource is not LcdPick[] existing || !existing.SequenceEqual(choices))
            MirrorSource.ItemsSource = choices;
        MirrorSource.SelectedItem = choices.FirstOrDefault(c => c == lines[i].Mirror);
        syncing = previous;
    }
    private void PickMirror(object sender, SelectionChangedEventArgs e)
    {
        int i = Order.SelectedIndex;
        if (syncing || i < 0 || lines[i].Function != "Mirror LCD text" || MirrorSource.SelectedItem is not LcdPick source) return;
        lines[i] = lines[i] with { Mirror = source };
        dirty = true;
        ShowPreview();
    }

    private LcdSourceWindow? openPicker;
    private string? pickerSource, pickerContext;
    private void EditSource(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (IndexAt(Order,e.OriginalSource) >= 0 && SourcePanel.IsVisible)
        {
            dragList = null;
            e.Handled = true;
            ChooseBlocks(sender,e);
        }
    }

    private void ChooseBlocks(object sender, RoutedEventArgs e)
    {
        int index = Order.SelectedIndex;
        if (index < 0 || LcdScope.Source(lines[index].Function) is not { } source) return;
        var line = lines[index];
        var context = feed?.Context;
        var currentProfile = bound;
        (feed?.Readings ?? Demo).TryGetValue(source, out var reading);
        var dialog = new LcdSourceWindow(line, reading?.Devices, feed?.Readings == null,(feed?.Readings??Demo).GetValueOrDefault("GPS distance")?.Devices) { Owner = Window.GetWindow(this) };
        openPicker = dialog;
        pickerSource = source;
        pickerContext = context;
        try { if (dialog.ShowDialog() != true) return; }
        finally { openPicker = null; pickerSource = pickerContext = null; }
        if (feed?.Context != context || currentProfile != bound || index >= lines.Count || lines[index] != line)
        {
            Notice.Text = "Grid or setup changed. Choose the blocks again.";
            return;
        }
        lines[index] = line with { Scope = dialog.Selection };
        RefreshOrder(index);
    }

    private static string ColorName(string color) => Colors.FirstOrDefault(p => p.Value.Equals(color,StringComparison.OrdinalIgnoreCase)).Key ?? "Ice";
    private static string Hex(ComboBox box) => Colors.GetValueOrDefault(box.SelectedItem as string ?? "Ice","#B9EDFF");
    private void Edited()
    {
        if (syncing) return;
        dirty = true;
        if (Order.SelectedIndex is int i && i >= 0)
        {
            double reference=0;
            if(LcdLayout.Budget(lines[i].Function) && ReferenceValue.Text.Trim()!="" &&
                (!double.TryParse(ReferenceValue.Text,NumberStyles.AllowDecimalPoint,CultureInfo.CurrentCulture,out reference) ||
                reference is <=0 or >1e15)) reference=-1;
            lines[i] = lines[i] with { Reference=reference,Label = Caption.Text, Style = (string)StyleChoice.SelectedItem,
                Color = Hex(Tint), Size = (int)PointSize.SelectedItem, Font = (string)Typeface.SelectedItem,
                Condition = (string)When.SelectedItem, Limit = (int)Limit.SelectedItem, Bar = Bar.IsChecked == true };
            Limit.IsEnabled = lines[i].Condition != "Always";
        }
        ShowPreview();
    }
    private LcdLayout Layout() => new(TitleBox.Text.Trim(),lines.ToArray(), Hex(Ink),(int)ScreenSize.SelectedItem);
    private void LoadLayout(LcdLayout layout)
    {
        syncing = true;
        lines.Clear(); lines.AddRange(layout.Lines);
        TitleBox.Text = layout.Name;
        Ink.SelectedItem = ColorName(layout.Ink);
        ScreenSize.SelectedItem = layout.FontSize;
        syncing = false;
        RefreshOrder(lines.Count == 0 ? -1 : 0);
        dirty = false;
    }
    private bool Confirm(string text) => MessageBox.Show(Window.GetWindow(this),text,"OCS-LCDs",
        MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes;
    private void NewSetup(object sender,RoutedEventArgs e)
    {
        if (dirty && !Confirm("Discard the unsaved changes and start an empty setup?")) return;
        ShowGuide(false);
        string name = "New setup";
        for (int n = 2; setups.Any(s => s.Name.Equals(name,StringComparison.OrdinalIgnoreCase)); n++)
            name = "New setup " + n;
        Saved.SelectedIndex = -1;
        FunctionSearch.Clear();
        FunctionFilter.SelectedIndex = 0;
        LoadLayout(new LcdLayout(name,[]));
        TitleBox.Focus(); TitleBox.SelectAll();
    }

    private void LoadSetup(object sender,RoutedEventArgs e)
    {
        if (Saved.SelectedItem is LcdLayout item && (!dirty || Confirm("Replace the unsaved layout with this setup?"))) LoadLayout(item);
    }
    private void LoadCurrent(object sender,RoutedEventArgs e)
    {
        if (Target?.Layout is { } item && (!dirty || Confirm("Load this LCD’s layout over your unsaved draft?"))) LoadLayout(item);
    }
    private void SaveSetup(object sender,RoutedEventArgs e)
    {
        var current = Layout();
        if(current.Lines.Any(l=>LcdLayout.Budget(l.Function) && (l.Reference<0 || l.Reference==0 && (l.Bar || l.Condition!="Always"))))
        { Notice.Text="Enter a positive mass or time target to use a bar or alert."; return; }
        if(current.Lines.Any(l=>l.Function is "Stock quotas" or "Switch property" or "Number property" or "Block to GPS" && l.Scope==null))
        { Notice.Text="Use Choose blocks to configure the selected report before saving."; return; }
        if (current.Lines.Any(l => l.Function == "Stock target" && l.Scope == null))
        { Notice.Text = "Select Stock target and use Choose blocks to set an item and quantity."; return; }
        if (current.Lines.Any(l => l.Function == "Mirror LCD text" && !LcdLayout.ValidMirror(l.Mirror)))
        { Notice.Text = "Choose a different source LCD with native SE2 text while seated."; return; }
        if (current.Lines.Any(l => l.Function is "GPS distance" or "LCD to GPS" && string.IsNullOrWhiteSpace(l.Label)))
        { Notice.Text = "Enter a unique visible GPS name for GPS distance."; return; }
        if (current.Lines.Any(l => l.Function == "Countdown" && !(current with { Lines = [l], Name = "Clock" }).Valid()))
        { Notice.Text = "Use " + LcdLayout.DateFormat + " for the local countdown deadline."; return; }
        if (save == null || !current.Valid()) { Notice.Text = "Choose a profile, a setup name and at least one function."; return; }
        int index = setups.FindIndex(s=>s.Name.Equals(current.Name,StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && !Confirm("Replace the saved setup? Previously applied LCDs will keep their own copies.")) return;
        var next = setups.ToList();
        if (index < 0) next.Add(current); else next[index] = current;
        try { save(JsonSerializer.SerializeToNode(next)!); }
        catch (Exception ex) { Notice.Text = "Could not save. " + ex.Message; return; }
        setups.Clear(); setups.AddRange(next);
        Saved.ItemsSource = setups.ToArray(); Saved.SelectedItem = current; dirty = false;
        Notice.Text = "Logic Setup saved. Select another screen to reuse this layout.";
    }

    internal void Refresh(JsonElement? frame)
    {
        LogicFrame? next = null;
        playtest = frame is { } f && f.TryGetProperty("MultiplayerPlaytest",out var flag) && flag.ValueKind == JsonValueKind.True;
        if (playtest && Snapshot) Mode.SelectedIndex = 0;
        ((ComboBoxItem)Mode.Items[1]).IsEnabled = !playtest;
        if (frame is { } raw && raw.TryGetProperty("CockpitStreams",out var stream) && stream.ValueKind == JsonValueKind.Object)
            try { next = stream.Deserialize<LogicFrame>(); } catch (JsonException) { }
        if (pendingId != null)
        {
            if (next?.Context != pendingContext || Environment.TickCount64 - sentAt > 12000)
            { pendingId = null; Notice.Text = "SE2 did not confirm the change. Check the target screen."; }
            else if (next != null && pendingId == next.CommandId)
            { pendingId = null; Notice.Text = next.Message ?? "SE2 received the request."; }
        }
        string? previous = feed?.Context == next?.Context ? Target?.Block : null;
        string? previousId = Target?.Id;
        var screens = next?.Screens?.Where(s=>s.Width is >0 and <=4096 && s.Height is >0 and <=4096 && !string.IsNullOrWhiteSpace(s.Block)).ToArray() ?? [];
        if (feed?.Context != next?.Context || !((Screen.ItemsSource as LogicScreen[]) ?? []).Select(s=> (s.Id,s.Block,s.Title))
            .SequenceEqual(screens.Select(s=>(s.Id,s.Block,s.Title))))
        {
            Screen.ItemsSource = screens;
            Screen.SelectedItem = screens.FirstOrDefault(s=>s.Block == previous && s.Id == previousId);
        }
        feed = next;
        if (openPicker != null && pickerSource != null && pickerContext != null && pickerContext == next?.Context)
            openPicker.LoadFirstReading(next.Readings?.GetValueOrDefault(pickerSource)?.Devices);
        ShowPreview();
    }
    private void ScreenChanged(object sender,SelectionChangedEventArgs e) => ShowPreview();
    private LogicScreen? Current => feed?.Screens.FirstOrDefault(s => s.Block == Target?.Block && s.Id == Target?.Id);
    private void ShowPreview()
    {
        if (syncing || ScreenSize.SelectedItem == null) return;
        var target = Current;
        UpdateMirrorSources();
        int width = target?.Width ?? 512, height = target?.Height ?? 512;
        var layout = Layout();
        bool example = feed?.Readings == null;
        output = layout.Render(layout.AtPanel(feed?.Readings ?? Demo,target?.PanelOrigin),LcdLayout.Columns(width,layout.FontSize));
        string key = JsonSerializer.Serialize(new{width,height,Snapshot,layout.Ink,layout.FontSize,output});
        if (key != lastKey)
        {
            Preview.Source = Draw(layout,output,width,height,Snapshot,out clipped,preview:true);
            lastKey = key;
        }
        Custom.Visibility = Snapshot ? Visibility.Visible : Visibility.Collapsed;
        Native.Visibility = Copy.Visibility = Snapshot ? Visibility.Collapsed : Visibility.Visible;
        PreviewInfo.Text = (example ? "Sample values" : "Grid readings") + $"   ·   {width} × {height}" +
            (clipped ? "   ·   Text may clip. Reduce size or shorten labels." : "");
        PreviewInfo.Foreground = clipped ? Brushes.Gold : (Brush)FindResource("Muted");
        Explanation.Text = Snapshot
            ? "Single Player only. A still picture with individual fonts and colors. Values do not update."
            : playtest ? "Experimental · Shared SE2 text updates while the host is seated. Check visibility with another player. Alerts turn the text amber."
            : "Live while seated. SE2 shares one font and color across rows. Alerts turn the text amber. Existing images stay behind the text.";
        Recall.IsEnabled = target?.Layout != null;
        Stop.IsEnabled = target?.Layout != null && pendingId == null;
        bool available = target != null && feed?.Context != null && pendingId == null;
        bool badSource = layout.Lines.Any(l => l.Function == "Mirror LCD text" && (l.Mirror == null ||
            l.Mirror.Cell == target?.Id || feed?.Screens.Any(s => s.Id == l.Mirror.Cell && MirrorAllowed(s) && s.Name == l.Mirror.Name) != true ||
            feed.Readings?.GetValueOrDefault(LcdLayout.MirrorPrefix + l.Mirror.Cell)?.Value != l.Mirror.Name));
        Apply.Content = Snapshot ? "Apply snapshot" : "Apply to LCD";
        Apply.IsEnabled = available && !badSource && layout.Valid() && (Snapshot ? !playtest && target!.Page == null && !clipped :
            target!.Page is null or LcdLayout.Page);
        Copy.IsEnabled = !badSource && layout.Valid() && !example;
        if (badSource) PreviewInfo.Text = "Choose a different source LCD with visible native text. Sit on the grid to load screens.";
        if (layout.Lines.Length == 0) PreviewInfo.Text = "Add a function to preview your display.";
        else if (TitleBox.Text.Trim().Length == 0) PreviewInfo.Text = "Enter a setup name beside Save Setup.";
        else if (target == null && Screen.Items.Count > 0) PreviewInfo.Text = "Choose the target LCD above to apply this layout.";
        Screen.ToolTip = target == null ? "Select a local LCD on the occupied grid." : target.Title;
        if (pendingId == null && target == null)
            Notice.Text = Screen.Items.Count == 0 && playtest ? "No writable LCD. Host the Play Test and sit on a grid you own with an accessible LCD." :
                Screen.Items.Count == 0 ? "No writable LCD. Sit on the local grid with server access, or build a setup offline." :
                "Select a target LCD. Saving a setup does not modify the grid.";
        else if (target?.Page != null && (Snapshot || target.Layout == null)) Notice.Text = "Stop the existing stream before replacing it.";
        else if (pendingId == null && (Notice.Text.StartsWith("Select a target") || Notice.Text.StartsWith("No writable") ||
            Notice.Text.StartsWith("Stop the existing"))) Notice.Text = "Preview is approximate. Use the native LCD options for screen font and alignment.";
    }

    internal static BitmapSource Draw(LcdLayout layout,LcdRenderedLine[] rows,int width,int height,bool snapshot,out bool overflow,bool preview=false)
    {
        var visual = new DrawingVisual();
        double scale = preview ? Math.Min(1d,768d / Math.Max(width,height)) : 1d;
        double pad = Math.Min(width,height)*.04, y = pad;
        bool warning = rows.Any(row=>row.Warning);
        overflow = false;
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale,scale));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(4,15,25)),null,new Rect(0,0,width,height));
            foreach (var row in rows)
            {
                var line = row.Source;
                int size = snapshot ? line.Size : layout.FontSize;
                var font = new Typeface(new FontFamily(snapshot ? line.Font : "Segoe UI"),
                    line.Style=="Italic" ? FontStyles.Italic : FontStyles.Normal,
                    line.Style is "Bold" or "Heading" ? FontWeights.Bold : FontWeights.Normal,FontStretches.Normal);
                var color = (snapshot ? row.Warning : warning) ? "#FFBB50" : snapshot ? line.Color : layout.Ink;
                var value = new FormattedText(snapshot ? row.Text : row.Text + row.Gauge,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,
                    size*(line.Style=="Heading"?1.35:1),new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),1);
                if (value.Width > width - 2*pad || y + value.Height > height-pad) overflow = true;
                double offset = Math.Max(0, width - 2 * pad - value.Width);
                double x = line.Function switch { "Centered text" => offset / 2, "Right text" => offset, _ => 0 };
                dc.DrawText(value,new System.Windows.Point(pad+x,y)); y += value.Height + size * .32;
                if (snapshot && row.Fill is double fraction)
                {
                    double h = Math.Max(4, size * .26), w = width - 2 * pad;
                    if (y + h > height - pad) overflow = true;
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(42,63,79)),null,new Rect(pad,y,w,h),h/2,h/2);
                    if (fraction > 0) dc.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),
                        null,new Rect(pad,y,w*fraction,h),h/2,h/2);
                    y += h + size * .45;
                }
            }
        }
        var result = new RenderTargetBitmap((int)Math.Ceiling(width*scale),(int)Math.Ceiling(height*scale),96,96,PixelFormats.Pbgra32);
        result.Render(visual); result.Freeze(); return result;
    }

    private void Publish(object sender,RoutedEventArgs e) => Request(false);
    private void StopLive(object sender,RoutedEventArgs e) => Request(true);
    private void Request(bool stop)
    {
        var target = Current;
        var context = feed?.Context;
        var setup = Layout();
        if (target == null || context == null || pendingId != null || !(stop ? Stop.IsEnabled : Apply.IsEnabled)) return;
        string action = stop ? "Stop this layout and restore the previous text and style" :
            Snapshot ? "Replace this LCD’s image rotation and clear its text with a local still image" :
            "Replace this LCD’s text with a live native layout visible to players who can see it";
        if (!Confirm(action + "?\n\n" + target.Title)) return;
        if (context != feed?.Context || target.Block != Current?.Block || target.Id != Current?.Id || target.Page != Current?.Page)
        { Notice.Text = "Target changed. Choose the LCD again."; return; }
        try
        {
            if (Snapshot && !stop) LcdDds.Store(Draw(setup,output,target.Width,target.Height,true,out _),id=>Send(id.ToString("N")));
            else Send(null);
        }
        catch(Exception ex) { Notice.Text = "Could not send the layout. " + ex.Message; }
        void Send(string? image)
        {
            var request = new { Context = context, CommandId = Guid.NewGuid().ToString("N"), Screen = target.Id, target.Block,
                Page = stop || image != null ? null : LcdLayout.Page, Layout = stop || image != null ? null : setup,
                StopLayout = stop, Snapshot = image };
            var temp = path + "." + request.CommandId + ".tmp";
            var payload = JsonSerializer.SerializeToUtf8Bytes(request);
            if (payload.Length > 65536) { Notice.Text = "Setup exceeds the SE2 command limit. Use groups or a name filter."; return; }
            try { File.WriteAllBytes(temp,payload); File.Move(temp,path); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            pendingId = request.CommandId; pendingContext = context; sentAt = Environment.TickCount64;
            Notice.Text = "Waiting for SE2 to confirm the selected screen…";
            ShowPreview();
        }
    }
    private void CopyText(object sender,RoutedEventArgs e)
    {
        try { Clipboard.SetText(LcdLayout.NativeText(output, LcdLayout.Columns(Current?.Width ?? 512, Layout().FontSize))); Notice.Text = "Copied the current text. A pasted copy is static."; }
        catch (System.Runtime.InteropServices.COMException) { Notice.Text = "Clipboard busy. Try again."; }
    }
}
