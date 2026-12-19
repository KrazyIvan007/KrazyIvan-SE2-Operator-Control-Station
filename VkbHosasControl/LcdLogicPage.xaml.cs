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
    int Surface, LcdLayout? Layout)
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
        ["Grid name"] = new("Aster • Survey"), ["Battery"] = new("83%",83), ["Hydrogen"] = new("64%",64),
        ["Oxygen"] = new("96%",96), ["Cargo"] = new("38%",38), ["Free cargo"] = new("62%",62),
        ["Open doors"] = new("0 open / 3 closed"), ["Power margin"] = new("2.6 MW"),
        ["Seat"] = new("Bridge"), ["Sector"] = new("Survey station"), ["Gravity"] = new("Zero gravity"),
        ["Thrusters"] = new("8 / 8 working"), ["Drills"] = new("2 / 2 collecting"), ["Top ore"] = new("Iron  711 kg"),
        ["Damaged blocks"] = new("0 / 456"), ["Docked grids"] = new("2")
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
        Palette.ItemsSource = LcdLayout.Functions;
        Palette.SelectedIndex = 0;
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
                dragList = dragSource < 0 ? null : list;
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
        TitleBox.TextChanged += (_,_) => { if (!syncing) { dirty = true; ShowPreview(); } };
        Bar.Click += (_,_) => Edited();
        Mode.SelectionChanged += (_,_) => ShowPreview();
        LoadLayout(LcdLayout.Starter());
        Notice.Text = "Set up a layout offline or sit in a control seat to choose an LCD.";
    }

    internal void Connect(string commandPath) => path = commandPath;
    internal IEnumerable<string> RequestedPages => Layout().Pages();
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
        if (function < 0 || function >= LcdLayout.Functions.Length) return;
        var key = LcdLayout.Functions[function];
        lines.Insert(index,new(key,key switch { "Text" => "Your text", "Divider" or "Grid name" => "", _ => key }));
        RefreshOrder(index);
        if (key == "Text") { Caption.Focus(); Caption.SelectAll(); }
    }
    private void Move(int index, int to)
    {
        if (index < 0 || index >= lines.Count || to < 0 || to >= lines.Count || index == to) return;
        var line = lines[index]; lines.RemoveAt(index); lines.Insert(to,line); RefreshOrder(to);
    }
    private void MoveUp(object sender,RoutedEventArgs e) => Move(Order.SelectedIndex, Order.SelectedIndex-1);
    private void MoveDown(object sender,RoutedEventArgs e) => Move(Order.SelectedIndex, Order.SelectedIndex+1);
    private void Add(object sender,RoutedEventArgs e) => Insert(Palette.SelectedIndex,lines.Count);
    private void DeleteLine(object sender,RoutedEventArgs e)
    {
        if (Order.SelectedIndex is int i && i >= 0) { lines.RemoveAt(i); RefreshOrder(Math.Min(i,lines.Count-1)); }
    }
    private void RefreshOrder(int index)
    {
        dirty = true;
        syncing = true;
        Order.Items.Clear();
        for(int i=0; i<lines.Count; i++) Order.Items.Add($"{i+1:00}    {lines[i].Function}");
        Order.SelectedIndex = index;
        if (index >= 0) Order.ScrollIntoView(Order.SelectedItem);
        syncing = false;
        DisplayLine();
        ShowPreview();
    }
    private void PickLine(object sender,SelectionChangedEventArgs e) { if (!syncing) DisplayLine(); }
    private void DisplayLine()
    {
        int i = Order.SelectedIndex;
        Edit.IsEnabled = i >= 0;
        if (i < 0) return;
        syncing = true;
        var line = lines[i];
        Editing.Text = line.Function + (line.Function == "Text" ? "" : "  ·  Label");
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
    private static string ColorName(string color) => Colors.FirstOrDefault(p => p.Value.Equals(color,StringComparison.OrdinalIgnoreCase)).Key ?? "Ice";
    private static string Hex(ComboBox box) => Colors.GetValueOrDefault(box.SelectedItem as string ?? "Ice","#B9EDFF");
    private void Edited()
    {
        if (syncing) return;
        dirty = true;
        if (Order.SelectedIndex is int i && i >= 0)
        {
            lines[i] = lines[i] with { Label = Caption.Text, Style = (string)StyleChoice.SelectedItem,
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
        RefreshOrder(0);
        dirty = false;
    }
    private bool Confirm(string text) => MessageBox.Show(Window.GetWindow(this),text,"OCS-LCDs",
        MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes;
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
        ShowPreview();
    }
    private void ScreenChanged(object sender,SelectionChangedEventArgs e) => ShowPreview();
    private LogicScreen? Current => feed?.Screens.FirstOrDefault(s => s.Block == Target?.Block && s.Id == Target?.Id);
    private void ShowPreview()
    {
        if (syncing || ScreenSize.SelectedItem == null) return;
        var target = Current;
        int width = target?.Width ?? 512, height = target?.Height ?? 512;
        var layout = Layout();
        bool example = feed?.Readings == null;
        output = layout.Render(feed?.Readings ?? Demo,LcdLayout.Columns(width,layout.FontSize));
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
            : "Live while seated. SE2 shares one font and color across rows. Alerts turn the text amber. Existing images stay behind the text.";
        Recall.IsEnabled = target?.Layout != null;
        Stop.IsEnabled = target?.Layout != null && pendingId == null;
        bool available = target != null && feed?.Context != null && pendingId == null;
        Apply.Content = Snapshot ? "Apply snapshot" : "Apply to LCD";
        Apply.IsEnabled = available && layout.Valid() && (Snapshot ? !playtest && target!.Page == null && !clipped :
            target!.Page is null or LcdLayout.Page);
        Copy.IsEnabled = layout.Valid() && !example;
        Screen.ToolTip = target == null ? "Select a local LCD on the occupied grid." : target.Title;
        if (pendingId == null && target == null)
            Notice.Text = Screen.Items.Count == 0 ? "No writable LCD. Sit on the local grid with server access, or build a setup offline." :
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
                var value = new FormattedText(row.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,
                    size*(line.Style=="Heading"?1.35:1),new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),1);
                if (value.Width > width - 2*pad || y + value.Height > height-pad) overflow = true;
                dc.DrawText(value,new System.Windows.Point(pad,y)); y += value.Height + size * .32;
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
            try { File.WriteAllText(temp,JsonSerializer.Serialize(request)); File.Move(temp,path); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            pendingId = request.CommandId; pendingContext = context; sentAt = Environment.TickCount64;
            Notice.Text = "Waiting for SE2 to confirm the selected screen…";
            ShowPreview();
        }
    }
    private void CopyText(object sender,RoutedEventArgs e)
    {
        try { Clipboard.SetText(LcdLayout.NativeText(output)); Notice.Text = "Copied the current text. A pasted copy is static."; }
        catch (System.Runtime.InteropServices.COMException) { Notice.Text = "Clipboard busy. Try again."; }
    }
}
