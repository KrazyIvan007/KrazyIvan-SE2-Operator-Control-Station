using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

// The standard tab, custom instruments and offline designer share the same board and gesture code.
internal sealed partial class BuildingBoard
{
    private sealed record Entry(LibraryItem Item,int Row=-1,int Col=-1);
    private Entry[] catalog=[],visible=[];
    private readonly DockPanel library=new(){Background=Surface,Margin=new Thickness(7,0,0,0)};
    private readonly Grid libraryGrid=new(){Margin=new Thickness(4,0,4,2),ClipToBounds=true};
    private readonly TextBox query=new(){MinWidth=60,MinHeight=30,Margin=new Thickness(4),Padding=new Thickness(5,1,3,1),
        VerticalContentAlignment=VerticalAlignment.Center,ToolTip="Search names and categories",
        Foreground=Ink,CaretBrush=Ink,Background=Empty,BorderBrush=Rule};
    private readonly TextBlock libraryName=Label("Item library",15),hint=Label("",13),feedback=Label("",13),pageText=Label("",13);
    private readonly ScrollViewer strip=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
    private readonly StackPanel categories=new(){Orientation=Orientation.Horizontal};
    private readonly Button use=ControlButton("Use Tool"),drag=ControlButton("Drag to Toolbar"),undo=ControlButton("Undo"),
        states=ControlButton("Toolbar States"),before=ControlButton("‹"),after=ControlButton("›"),
        left=ControlButton("‹"),right=ControlButton("›");
    private string filter="All";
    private string? hoverName;
    private int libraryPage,columns,lines;
    private bool dragLibrary,gridMode,examples,isReady;
    private Action<LibraryCommand>? send;
    private BuildingTile[][]? sampleUndo;
    private (int Page,int Slot)? dropTarget;
    private Border? dropOutline,ghost;
    private System.Windows.Point dragStart;
    private string? activeTool;
    private static Button ControlButton(string text)=>new(){Content=text,Foreground=Ink,Background=Idle,BorderBrush=Rule,
        Padding=new Thickness(7,2,7,2),Margin=new Thickness(2),FontSize=13,MinWidth=32,MinHeight=36};
    private static TextBlock Label(string text,int size)=>new(){Text=text,Foreground=Ink,FontSize=size,
        Margin=new Thickness(5,0,5,0),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    private static void Pin(DockPanel parent,UIElement item,Dock side)
    {
        DockPanel.SetDock(item,side);parent.Children.Add(item);
    }
    private static void SelectControl(Button button,bool selected)
    {
        button.Background=selected?Marked:Idle;button.BorderBrush=selected?Accent:Rule;
        button.FontWeight=selected?FontWeights.Bold:FontWeights.Normal;
    }
    private void WireName(Button button,BuildingTile tile)
    {
        button.MouseEnter+=(_,_)=>{if(pressed==null){hoverName=tile.Label;Caption.Text=tile.Label;}};
        button.MouseLeave+=(_,_)=>{hoverName=null;if(pressed==null)RestoreCaption();};
    }
    internal void EnableLibrary(bool sample,Action<LibraryCommand> dispatch,Action openStates)
    {
        examples=sample;send=dispatch;
        Host.Children.Remove(View);
        Host.ColumnDefinitions.Add(new());Host.ColumnDefinitions.Add(new());
        Host.RowDefinitions.Add(new());Host.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var board=new DockPanel();
        var footer=new DockPanel{Background=Alternating,Margin=new Thickness(3,2,0,2),Height=44};
        Pin(board,footer,Dock.Bottom);board.Children.Add(View);
        Pin(footer,states,Dock.Left);Pin(footer,undo,Dock.Right);
        feedback.Foreground=Muted;footer.Children.Add(feedback);
        states.Click+=(_,_)=>openStates();
        states.IsEnabled=!sample;
        states.ToolTip=sample?"Open Toolbar States from the live Command Panel.":"Save your personal toolbar or load a template.";
        undo.IsEnabled=false;
        undo.Click+=(_,_)=>{
            if(!examples){send(new(Guid.Empty,Undo:true));return;}
            if(sampleUndo==null)return;
            Display(sampleUndo,-1,-1,true);sampleUndo=null;undo.IsEnabled=false;ShowFeedback("Sample slot restored.");
        };
        Host.Children.Insert(0,board);
        Host.Children.Insert(1,library);
        Grid.SetColumnSpan(overlay,2);Grid.SetRowSpan(overlay,2);
        var top=new DockPanel{Background=Alternating,Height=40};
        libraryName.FontWeight=FontWeights.SemiBold;libraryName.Foreground=Accent;
        Pin(top,libraryName,Dock.Left);
        var search=new Grid();
        AutomationProperties.SetName(query,"Search item library");
        var placeholder=Label("Search items",13);placeholder.Foreground=Muted;
        placeholder.Margin=new Thickness(11,0,0,0);placeholder.IsHitTestVisible=false;
        search.Children.Add(query);search.Children.Add(placeholder);top.Children.Add(search);
        Pin(library,top,Dock.Top);
        query.TextChanged+=(_,_)=>{
            placeholder.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            libraryPage=0;DrawItems();
        };
        var row=new DockPanel{Height=42,Margin=new Thickness(2,3,2,0)};
        Pin(row,left,Dock.Left);Pin(row,right,Dock.Right);row.Children.Add(strip);strip.Content=categories;
        foreach(var b in new[]{left,right,before,after}){
            b.FontSize=20;b.Padding=new Thickness(1,0,1,3);
            AutomationProperties.SetName(b,b==left?"Previous categories":b==right?"Next categories":b==before?"Previous items":"Next items");
        }
        left.Click+=(_,_)=>Slide(-1);right.Click+=(_,_)=>Slide(1);
        strip.ScrollChanged+=(_,_)=>{
            left.IsEnabled=strip.HorizontalOffset>0.5;right.IsEnabled=strip.HorizontalOffset+0.5<strip.ScrollableWidth;
        };
        strip.PreviewMouseWheel+=(_,e)=>{Slide(e.Delta<0?1:-1);e.Handled=true;};
        Pin(library,row,Dock.Top);
        hint.Foreground=Muted;hint.Height=25;Pin(library,hint,Dock.Top);
        var tools=new DockPanel{Background=Alternating,Height=44,Margin=new Thickness(2)};
        Pin(tools,drag,Dock.Right);Pin(tools,use,Dock.Right);
        var pages=new StackPanel{Orientation=Orientation.Horizontal};
        pages.Children.Add(before);pages.Children.Add(pageText);pages.Children.Add(after);
        tools.Children.Add(pages);Pin(library,tools,Dock.Bottom);library.Children.Add(libraryGrid);
        before.Click+=(_,_)=>PageBy(-1);after.Click+=(_,_)=>PageBy(1);
        libraryGrid.PreviewMouseWheel+=(_,e)=>{if(pressed==null)PageBy(e.Delta<0?1:-1);e.Handled=true;};
        use.Click+=(_,_)=>Mode(false);drag.Click+=(_,_)=>Mode(true);
        Host.SizeChanged+=(_,_)=>SizeLibrary();
        libraryGrid.SizeChanged+=(_,_)=>{
            var x=Math.Max(1,(int)Math.Round(libraryGrid.ActualWidth/58));
            var y=Math.Max(1,(int)Math.Round(libraryGrid.ActualHeight/56));
            if(columns==x && lines==y)return;
            int first=libraryPage*columns*lines;
            columns=x;lines=y;libraryPage=first/(x*y);DrawItems();
        };
        Host.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape && pressed!=null){EndPress();e.Handled=true;}};
        Stylus.SetIsPressAndHoldEnabled(library,false);
        ResetLibrary();
    }

    private void SizeLibrary()
    {
        bool narrow=Host.ActualWidth<720;
        double width=Host.ActualWidth;
        double square=(Host.ActualHeight-51)*10/9+50;
        double rightWidth=Math.Clamp((width-square)*2/3,Math.Max(331,width*.287),Math.Max(331,width*.34));
        Host.ColumnDefinitions[1].Width=new GridLength(narrow?0:rightWidth);
        Grid.SetColumn(library,narrow?0:1);Grid.SetRow(library,narrow?1:0);
        library.Height=narrow?Math.Min(265,Host.ActualHeight*.54):double.NaN;
        library.Margin=narrow?new Thickness(0,3,0,0):new Thickness(7,0,0,0);
        hint.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        pageText.Visibility=narrow && width<322?Visibility.Collapsed:Visibility.Visible;
        foreach(var button in new[]{drag,use})button.Padding=new Thickness(narrow?3:7,2,narrow?3:7,2);
    }
    private void ShowFeedback(string value){feedback.Text=value;feedback.ToolTip=value;}
    private void Mode(bool edit)
    {
        EndPress();dragLibrary=edit && !gridMode;
        SelectControl(use,!dragLibrary);SelectControl(drag,dragLibrary);
        hint.Text=gridMode?"Use an action from this seat’s toolbar.":dragLibrary?"Drop onto a numbered slot to replace it.":"Tap to equip. Hold + and slide to a variant.";
        ShowFeedback(examples?"Sample data only":gridMode?"Actions from the current seat":dragLibrary?
            "Only the slot you drop onto changes.":"Use Tool leaves all nine rows unchanged.");
    }

    private void Slide(int direction)=>strip.ScrollToHorizontalOffset(strip.HorizontalOffset+direction*strip.ViewportWidth*.8);
    private void Filter(string name)
    {
        filter=name;libraryPage=0;
        foreach(Button b in categories.Children)SelectControl(b,(string)b.Content==name);
        DrawItems();
    }
    private void AddCategory(string name)
    {
        var b=ControlButton(name);
        double start=0,offset=0;
        bool moving=false;
        void Begin(double x){start=x;offset=strip.HorizontalOffset;moving=false;}
        void Move(double x){
            if(Math.Abs(x-start)>6)moving=true;
            if(moving)strip.ScrollToHorizontalOffset(offset+start-x);
        }
        b.PreviewMouseLeftButtonDown+=(_,e)=>{if(b.CaptureMouse())Begin(e.GetPosition(strip).X);e.Handled=true;};
        b.PreviewMouseMove+=(_,e)=>{if(b.IsMouseCaptured){Move(e.GetPosition(strip).X);e.Handled=true;}};
        b.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(b.IsMouseCaptured){Move(e.GetPosition(strip).X);b.ReleaseMouseCapture();if(!moving && b.IsMouseOver)Filter(name);}
            e.Handled=true;
        };
        b.PreviewTouchDown+=(_,e)=>{if(b.CaptureTouch(e.TouchDevice))Begin(e.GetTouchPoint(strip).Position.X);e.Handled=true;};
        b.PreviewTouchMove+=(_,e)=>{if(e.TouchDevice.Captured==b)Move(e.GetTouchPoint(strip).Position.X);e.Handled=true;};
        b.PreviewTouchUp+=(_,e)=>{
            if(e.TouchDevice.Captured==b){
                Move(e.GetTouchPoint(strip).Position.X);var p=e.GetTouchPoint(b).Position;
                b.ReleaseTouchCapture(e.TouchDevice);if(!moving && new Rect(b.RenderSize).Contains(p))Filter(name);
            }
            e.Handled=true;
        };
        b.Click+=(_,_)=>Filter(name);
        categories.Children.Add(b);
    }
    private void Populate(Entry[] entries,bool seat)
    {
        EndPress();hoverName=null;
        bool changed=gridMode!=seat;
        gridMode=seat;catalog=entries;
        libraryName.Text=seat?"Grid actions":"Item library";
        states.Visibility=drag.Visibility=undo.Visibility=seat?Visibility.Collapsed:Visibility.Visible;
        use.Content=seat?"Use Action":"Use Tool";
        var cats=entries.Select(e=>e.Item.Category).Distinct().OrderBy(k=>k,StringComparer.CurrentCultureIgnoreCase).ToArray();
        if(!cats.Contains(filter))filter="All";
        double old=changed?0:strip.HorizontalOffset;
        categories.Children.Clear();AddCategory("All");
        foreach(var cat in cats)AddCategory(cat);
        strip.ScrollToHorizontalOffset(old);
        if(changed){query.Clear();libraryPage=0;}
        Mode(!changed && dragLibrary);
        int savedPage=libraryPage;
        Filter(filter);if(savedPage>0){libraryPage=savedPage;DrawItems();}
    }
    internal void ResetLibrary()
    {
        EndPress();hoverName=activeTool=null;
        catalog=[];visible=[];categories.Children.Clear();libraryGrid.Children.Clear();
        libraryPage=0;isReady=false;filter="All";query.Clear();Mode(false);
        library.IsEnabled=false;undo.IsEnabled=false;ShowFeedback("");
    }
    internal static bool ValidLibrary(LibraryItem[] items)=>items.Length<=2048 &&
        items.All(i=>i is {Category.Length:>0 and <=96,Tile:{Empty:false}} && i.Id!=Guid.Empty && Supported([[i.Tile]]));
    internal void UpdateLibrary(BuildingReply response,LibraryCommand? command)
    {
        isReady=response.Active;
        if(response.Grid && response.Rows!=null)
            Populate(response.Rows.SelectMany((row,r)=>row.Select((t,c)=>new Entry(new(Guid.Empty,"Row "+(r+1),t),r,c)))
                .Where(e=>!e.Item.Tile.Empty).ToArray(),true);
        else if(!response.Grid && response.Library!=null)
            Populate(response.Library.Select(i=>new Entry(i)).ToArray(),false);
        library.IsEnabled=isReady && catalog.Length>0;
        undo.IsEnabled=isReady && response.CanUndo && !gridMode;
        if(response.Notice!=null)ShowFeedback(response.Notice);
        else if(!gridMode && response.LibraryVersion==Guid.Empty)ShowFeedback("Use the matching OCS plugin to enable the item library.");
        if(command is {Drop:false,Undo:false} useItem && response.Notice==null &&
            catalog.FirstOrDefault(e=>e.Item.Id==useItem.Item)?.Item.Tile is {} picked)
        {
            activeTool=picked.Variants?.FirstOrDefault(v=>v.Id==useItem.Variant)?.Title??picked.Label;
            Caption.Text=activeTool;
        }
    }
    internal void SampleLibrary()
    {
        string[] groups=["Tools","Armor","Armor","Structural","Logistics","Energy","Movement","Communication","Character Gear"];
        isReady=library.IsEnabled=true;
        Populate(BuildingPreview.Rows.SelectMany((row,r)=>row.Take(9).Where(tile=>!tile.Empty)
            .Select(tile=>new Entry(new(Guid.NewGuid(),groups[r],tile)))).OrderBy(e=>e.Item.Category).ToArray(),false);
    }
    private void PageBy(int change){if(pressed==null){libraryPage+=change;DrawItems();}}
    private void DrawItems()
    {
        if(columns<1 || lines<1)return;
        if(pressed is {Page:<0})EndPress();
        hoverName=null;
        libraryGrid.Children.Clear();libraryGrid.ColumnDefinitions.Clear();libraryGrid.RowDefinitions.Clear();
        var words=query.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var all=catalog.Where(e=>(filter=="All" || e.Item.Category==filter) &&
            words.All(w=>e.Item.Tile.Label.Contains(w,StringComparison.CurrentCultureIgnoreCase) ||
                e.Item.Category.Contains(w,StringComparison.CurrentCultureIgnoreCase) ||
                e.Item.Tile.Variants?.Any(v=>v.Title.Contains(w,StringComparison.CurrentCultureIgnoreCase))==true))
            .DistinctBy(e=>(e.Item.Id,e.Row,e.Col)).ToArray();
        int count=columns*lines,total=Math.Max(1,(all.Length+count-1)/count);
        libraryPage=Math.Clamp(libraryPage,0,total-1);
        pageText.Text=$"{libraryPage+1} / {total}";before.IsEnabled=libraryPage>0;after.IsEnabled=libraryPage+1<total;
        visible=all.Skip(count*libraryPage).Take(count).ToArray();
        if(visible.Length==0){libraryGrid.Children.Add(Label(catalog.Length==0?"No items available":"No matching items",13));return;}
        for(int i=0;i<columns;i++)libraryGrid.ColumnDefinitions.Add(new());
        for(int i=0;i<lines;i++)libraryGrid.RowDefinitions.Add(new());
        for(int i=0;i<visible.Length;i++){
            int index=i;var tile=visible[i].Item.Tile;
            var body=new Grid();
            if(Icon(tile.Icon) is {} art)body.Children.Add(new Image{Source=art,Margin=new Thickness(5)});
            else body.Children.Add(new TextBlock{Text="◇",Foreground=Accent,FontSize=24,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            foreach(var path in tile.Overlays)if(Icon(path) is {} layer)body.Children.Add(new Image{Source=layer,Margin=new Thickness(5)});
            if(tile.Variants is {Length:>1} || tile.IsGroup)
                body.Children.Add(new TextBlock{Text="+",Foreground=Accent,FontSize=17,FontWeight=FontWeights.Bold,
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,-3,2,0)});
            var button=ControlButton("");button.Content=body;button.Padding=new Thickness(0);button.MinHeight=button.MinWidth=0;
            button.SetResourceReference(FrameworkElement.StyleProperty,"BuildingSlot");button.Cursor=Cursors.Hand;
            AutomationProperties.SetName(button,tile.Label);
            WireName(button,tile);WirePress(button,-1,index,tile);
            button.Click+=(_,_)=>{if(!dragLibrary && pressed==null)UseEntry(index,null);};
            Grid.SetRow(button,i/columns);Grid.SetColumn(button,i%columns);libraryGrid.Children.Add(button);
        }
    }
    private void UseEntry(int index,Guid? variant,int page=-1,int slot=-1)
    {
        if(!isReady || index<0 || index>=visible.Length)return;
        var entry=visible[index];
        if(gridMode){choose(entry.Row,entry.Col,null);return;}
        if(!examples){send?.Invoke(new(entry.Item.Id,page,slot,variant));return;}
        if(rows==null)return;
        if(page>=0){
            sampleUndo=rows;var changed=rows.Select(r=>r.ToArray()).ToArray();
            changed[page][slot]=entry.Item.Tile;Display(changed,page,slot,true);
            undo.IsEnabled=true;ShowFeedback("Sample slot updated.");return;
        }
        activeTool=entry.Item.Tile.Variants?.FirstOrDefault(v=>v.Id==variant)?.Title??entry.Item.Tile.Label;
        Caption.Text=activeTool;
    }
    private void BeginDrop(System.Windows.Point start)
    {
        dragStart=start;dropTarget=null;
    }
    private void TrackDrop(System.Windows.Point point)
    {
        if(pressed==null || rows==null || (ghost==null && (point-dragStart).Length<6))return;
        if(ghost==null){
            overlay.Background=Brushes.Transparent;overlay.Visibility=Visibility.Visible;
            dropOutline=new Border{Background=ColorBrush("#483CDEFF"),BorderBrush=Accent,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(4)};
            ghost=new Border{Background=Marked,BorderBrush=Accent,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(5),
                Width=60,Height=60,Child=Icon(pressed.Tile.Icon) is {} art?new Image{Source=art,Margin=new Thickness(4)}:ItemName(pressed.Tile.Label)};
            overlay.Children.Add(dropOutline);overlay.Children.Add(ghost);
        }
        Canvas.SetLeft(ghost,Math.Clamp(point.X+12,0,Math.Max(0,Host.ActualWidth-62)));
        Canvas.SetTop(ghost,Math.Max(0,point.Y-65));
        dropOutline!.Visibility=Visibility.Hidden;dropTarget=null;
        if(!new Rect(View.TranslatePoint(new(),Host),View.RenderSize).Contains(point))return;
        foreach(var (page,slot,b) in cells){
            if(slot==9)continue;
            var rect=SourceBounds(b);if(!rect.Contains(point))continue;
            dropTarget=(page,slot);dropOutline.Visibility=Visibility.Visible;
            Canvas.SetLeft(dropOutline,rect.Left);Canvas.SetTop(dropOutline,rect.Top);
            dropOutline.Width=rect.Width;dropOutline.Height=rect.Height;
            ShowFeedback($"Row {page+1}  ·  Slot {slot+1}  ·  "+(rows[page][slot].Empty?"Empty":"Replace "+rows[page][slot].Label));
            break;
        }
    }
    private void FinishDrop()
    {
        if(ghost==null)return;
        ghost=dropOutline=null;dropTarget=null;overlay.Background=ColorBrush("#8803101A");
        ShowFeedback(examples?"Sample data only":"Only the slot you drop onto changes.");
    }
}
