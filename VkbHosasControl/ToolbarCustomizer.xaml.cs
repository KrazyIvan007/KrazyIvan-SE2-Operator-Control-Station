using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed class ToolbarDraft
{
    internal static readonly ToolbarSlot Empty=new("Empty",[],null,"Empty");
    internal static readonly ToolbarSlot Keep=new("Keep",[],null,"Keep in game");
    internal static ToolbarLayout Blank(ToolbarLayout? sample)
    {
        var sizes=sample?.Pages.Select(p=>p.Length) ?? Enumerable.Repeat(10,9);
        return new(sizes.Select(n=>Enumerable.Range(0,n).Select(i=>Locked(i,n)?Keep:Empty).ToArray()).ToArray());
    }
    // SE2's 0 key is reserved for free hands on the standard personal bar.
    internal static bool Locked(int col,int length)=>length==10 && col==9;
    private readonly List<ToolbarLayout> history=[];
    private ToolbarLayout basis;
    internal ToolbarLayout Layout { get; private set; }
    internal bool Dirty => !Layout.Matches(basis);
    internal bool CanUndo => history.Count>0;
    internal ToolbarDraft(ToolbarLayout initial) => Layout=basis=initial;
    internal void Saved()=>basis=Layout;
    internal void Undo()
    {
        if(!CanUndo) return;
        Layout=history[^1];
        history.RemoveAt(history.Count-1);
    }
    internal void Put(int row,int col,ToolbarSlot value,(int row,int col)? from=null)
    {
        if(!value.Valid || Locked(col,Layout.Pages[row].Length)) return;
        var copy=new ToolbarLayout(Layout.Pages.Select(p=>p.ToArray()).ToArray());
        if(from is { } origin)
        {
            if(Locked(origin.col,copy.Pages[origin.row].Length)) return;
            copy.Pages[origin.row][origin.col]=Layout.Pages[row][col];
        }
        copy.Pages[row][col]=value;
        if(Layout.Matches(copy)) return;
        if(history.Count==40) history.RemoveAt(0);
        history.Add(Layout);
        Layout=copy;
    }
}

internal partial class ToolbarCustomizer : Window
{
    private readonly ToolbarLibrary library;
    private readonly Func<ToolbarLayout,ToolbarLayout,Action<string,bool>,Task> apply;
    private ToolbarLayout? live;
    private ToolbarDraft draft;
    private SavedToolbar? opened;
    private bool following, applying, closed;
    private int row,col;
    private ToolbarChoice[] installed=[];
    private readonly Dictionary<Guid,string> paths=[];
    private readonly Dictionary<string,ImageSource?> icons=[];
    private readonly Dictionary<(int,int),Button> cells=[];
    private readonly Brush selected=ColorBrush("#164A65");
    private System.Windows.Point anchor;
    private sealed record DragItem(ToolbarCustomizer Owner,ToolbarSlot Value,(int,int)? Origin);
    private DragItem? dragging;
    internal string? SavedName { get; private set; }

    internal ToolbarCustomizer(ToolbarLibrary library,SavedToolbar? saved,ToolbarLayout? live,
        Func<ToolbarLayout,ToolbarLayout,Action<string,bool>,Task> apply)
    {
        this.library=library;
        this.apply=apply;
        this.live=live;
        draft=new(saved?.Layout ?? live ?? ToolbarDraft.Blank(null));
        InitializeComponent();
        Filter.ItemsSource=new[]{"All items","Blocks","Groups","Variants","Tools","Consumables","From toolbars"};
        Filter.SelectedIndex=0;
        Begin(saved,saved?.Layout ?? draft.Layout,saved==null && live!=null);
        LiveChanged(live);
        Loaded+=async (_,_)=>{
            try
            {
                installed=await ToolbarCatalog.Installed.Value;
                if(closed) return;
                foreach(var item in installed)
                    if(item.Icon!=null) paths.TryAdd(item.Slot.Variant ?? item.Slot.Definitions.FirstOrDefault(),item.Icon);
                FilterItems();
                Paint();
                if(installed.Length==0) Report("No SE2 item catalog found. You can still use items from your toolbars.",true);
            }
            catch(Exception ex) { Report("Using saved toolbar items. "+ex.Message,true); }
        };
        Closing+=(_,e)=> e.Cancel=applying || !CanDiscard();
        Closed+=(_,_)=>closed=true;
    }

    private void Begin(SavedToolbar? template,ToolbarLayout layout,bool useLive=false)
    {
        opened=template;
        following=useLive;
        draft=new(layout);
        row=col=0;
        Reload();
        BuildGrid();
        Report("Save stores a template for all profiles. Only Apply to SE2 changes the game.",false);
    }
    private void Reload()
    {
        var items=library.Read();
        Templates.ItemsSource=items;
        Templates.SelectedItem=items.FirstOrDefault(s=>ToolbarLibrary.Same(s.Name,opened?.Name ?? "")) ?? items.FirstOrDefault();
        OpenButton.IsEnabled=items.Length!=0;
        FilterItems();
    }
    private void Report(string text,bool warning)
    {
        Message.Text=text;
        Message.Foreground=warning ? Amber : Ink;
    }
    internal void LiveChanged(ToolbarLayout? incoming)
    {
        live=incoming;
        ApplyButton.IsEnabled=LiveButton.IsEnabled=incoming!=null && !applying;
        LiveStatus.Text=incoming==null ? "Offline  ·  You can design and save templates without SE2." :
            $"SE2 copy  ·  Unsaved  ·  Updated {DateTime.Now:T}. Open it to work from the game’s current toolbar.";
        if(following && !draft.Dirty && !applying && incoming!=null && !draft.Layout.Matches(incoming))
        {
            bool resize=!draft.Layout.SameSize(incoming);
            draft=new(incoming);
            if(resize) { row=col=0; BuildGrid(); }
            else Paint();
        }
        if(incoming==null && following) { following=false; Paint(); }
        FilterItems();
    }

    private void SearchChanged(object sender,TextChangedEventArgs args)=>FilterItems();
    private void FilterChanged(object sender,SelectionChangedEventArgs args)=>FilterItems();
    private void FilterItems()
    {
        if(Filter?.SelectedItem is not string category || Library==null) return;
        string[] query=Search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var source=Templates.Items.OfType<SavedToolbar>().Select(x=>x.Layout);
        if(live!=null) source=source.Prepend(live);
        var saved=source.SelectMany(x=>x.Pages).SelectMany(x=>x).Where(s=>s.Kind is not ("Empty" or "Keep"))
            .DistinctBy(s=>(s.Kind,string.Join(",",s.Definitions),s.Variant)).Select(s=>new ToolbarChoice("From toolbars",s));
        var matches=saved.Concat(installed).Where(i=>i.Category!="Reserved" && (category=="All items" || i.Category==category) &&
            query.All(word=>i.Slot.Label.Contains(word,StringComparison.OrdinalIgnoreCase))).ToArray();
        var selectedItem=Library.SelectedItem as ToolbarChoice;
        Library.ItemsSource=matches;
        Library.SelectedItem=matches.FirstOrDefault(c=>selectedItem!=null && c.Slot.Matches(selectedItem.Slot)) ?? matches.FirstOrDefault();
        AssignButton.IsEnabled=matches.Length>0 && !ToolbarDraft.Locked(col,draft.Layout.Pages[row].Length);
        Count.Text=matches.Length==0 ? "No matching items" : $"{matches.Length} items";
    }

    private void BuildGrid()
    {
        Slots.Children.Clear(); Slots.RowDefinitions.Clear(); Slots.ColumnDefinitions.Clear(); cells.Clear();
        var pages=draft.Layout.Pages;
        Slots.MinWidth=30+pages.Max(p=>p.Length)*46;
        Slots.MinHeight=pages.Length*35;
        Slots.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(30)});
        for(int j=0;j<pages.Max(p=>p.Length);j++)
            Slots.ColumnDefinitions.Add(new ColumnDefinition());
        for(int r=0;r<pages.Length;r++)
        {
            Slots.RowDefinitions.Add(new RowDefinition());
            var number=new TextBlock{ Text=(r+1).ToString("00"), Foreground=Accent, VerticalAlignment=VerticalAlignment.Center };
            Grid.SetRow(number,r);
            Slots.Children.Add(number);
            for(int c=0;c<pages[r].Length;c++)
            {
                int y=r,x=c;
                var b=new Button { Style=(Style)FindResource("SlotButton"),Margin=new Thickness(2),Foreground=Ink,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch, VerticalContentAlignment=VerticalAlignment.Stretch };
                b.Click+=(_,_)=>Select(y,x);
                if(!ToolbarDraft.Locked(c,pages[r].Length))
                {
                    b.AllowDrop=true;
                    b.DragOver+=(_,e)=>{
                        e.Effects=e.Data.GetData(typeof(DragItem)) is DragItem drag && drag.Owner==this
                            ? drag.Origin==null ? DragDropEffects.Copy : DragDropEffects.Move : DragDropEffects.None;
                        e.Handled=true;
                    };
                    b.PreviewMouseLeftButtonDown+=(_,e)=>Start(e,new(this,draft.Layout.Pages[y][x],(y,x)));
                    b.PreviewMouseMove+=Drag;
                    b.Drop+=(_,e)=>{
                        if(e.Data.GetData(typeof(DragItem)) is not DragItem item || item.Owner!=this) return;
                        row=y; col=x;
                        Change(item.Value,item.Origin);
                        e.Handled=true;
                    };
                }
                Grid.SetRow(b,r); Grid.SetColumn(b,c+1); Slots.Children.Add(b);
                cells.Add((r,c),b);
            }
        }
        Paint();
    }

    private void Start(MouseEventArgs e,DragItem? item) { anchor=e.GetPosition(this); dragging=item; }
    private void StartDrag(object sender,MouseButtonEventArgs e)
    {
        var item=ItemsControl.ContainerFromElement(Library,e.OriginalSource as DependencyObject) as ListBoxItem;
        Start(e,item?.DataContext is ToolbarChoice choice ? new(this,choice.Slot,null) : null);
    }
    private void DragLibrary(object sender,MouseEventArgs args)=>Drag(sender,args);
    private void Drag(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed || dragging==null || (e.GetPosition(this)-anchor).Length<7) return;
        var item=dragging; dragging=null;
        e.Handled=true;
        DragDrop.DoDragDrop((DependencyObject)sender,item,item.Origin==null ? DragDropEffects.Copy : DragDropEffects.Move);
    }

    private void Paint()
    {
        Current.Text=(opened?.Name ?? (following ? "SE2 copy" : "New template"))+
            (draft.Dirty || opened==null ? "  ·  Unsaved" : "");
        UndoButton.IsEnabled=draft.CanUndo;
        foreach(var ((y,x),button) in cells)
        {
            var slot=draft.Layout.Pages[y][x];
            bool locked=ToolbarDraft.Locked(x,draft.Layout.Pages[y].Length);
            string title=locked ? "Free hands" : slot.Kind=="Keep" ? "Keep in game" : slot.Label;
            button.ToolTip=title;
            System.Windows.Automation.AutomationProperties.SetName(button,$"Toolbar {y+1}, slot {(x+1)%10}, {title}");
            var body=new Grid();
            body.Children.Add(new TextBlock{Text=((x+1)%10).ToString(),FontSize=11,Foreground=Muted,Margin=new Thickness(3,0,0,0),
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top});
            var path=locked ? paths.GetValueOrDefault(Guid.Empty) : slot.Definitions.Length==0 ? null :
                paths.GetValueOrDefault(slot.Variant ?? slot.Definitions[0]) ?? paths.GetValueOrDefault(slot.Definitions[0]);
            if(path!=null && !icons.ContainsKey(path))
            {
                try { icons[path]=Se2ToolbarIcon.Read(path,72); }
                catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException
                    or FileFormatException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
                { icons[path]=null; }
            }
            if(path!=null && icons[path] is { } icon)
                body.Children.Add(new Image{Source=icon,Margin=new Thickness(7,3,6,3),Stretch=Stretch.Uniform});
            else if(slot.Kind!="Empty" || locked)
                body.Children.Add(new TextBlock {Text=title,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.Wrap,
                    FontSize=11,Foreground=slot.Kind=="Keep"?Muted:Ink,TextAlignment=TextAlignment.Center,MaxHeight=31,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,9,2,0)});
            if(slot.Kind=="Group")
                body.Children.Add(new TextBlock{Text="+",Foreground=Accent,HorizontalAlignment=HorizontalAlignment.Right});
            button.Content=body;
        }
        Select(row,col);
    }

    private void Select(int y,int x)
    {
        row=y; col=x;
        foreach(var (position,button) in cells)
        {
            bool current=position==(row,col);
            button.Background=current?selected:Surface;
            if(current) button.BorderBrush=Accent;
            else button.ClearValue(BorderBrushProperty);
        }
        bool locked=ToolbarDraft.Locked(x,draft.Layout.Pages[y].Length);
        ClearButton.IsEnabled=KeepButton.IsEnabled=!locked;
        AssignButton.IsEnabled=!locked && Library.SelectedItem!=null;
        Selection.Text=$"Toolbar {y+1}  ·  Slot {(x+1)%10}  ·  "+cells[(y,x)].ToolTip;
    }

    private void Change(ToolbarSlot slot,(int,int)? from=null)
    {
        if(ToolbarDraft.Locked(col,draft.Layout.Pages[row].Length)) return;
        following=false;
        draft.Put(row,col,slot,from);
        Paint();
        Report("Local edits only. Save As creates another template. Apply to SE2 requires confirmation.",false);
    }
    private void AssignDouble(object sender,MouseButtonEventArgs e)
    {
        if(ItemsControl.ContainerFromElement(Library,e.OriginalSource as DependencyObject) is ListBoxItem)
            AssignClick(sender,e);
    }
    private void AssignClick(object sender,RoutedEventArgs e)
    {
        if(Library.SelectedItem is ToolbarChoice choice) Change(choice.Slot);
    }
    private void ClearClick(object sender,RoutedEventArgs e)=>Change(ToolbarDraft.Empty);
    private void KeepClick(object sender,RoutedEventArgs e)=>Change(ToolbarDraft.Keep);
    private void UndoClick(object sender,RoutedEventArgs e) { draft.Undo(); Paint(); }
    private void Shortcut(object sender,KeyEventArgs e)
    {
        if(applying || e.OriginalSource is TextBox) return;
        if(e.Key==Key.Z && Keyboard.Modifiers==ModifierKeys.Control) { UndoClick(sender,e); e.Handled=true; }
        if(e.Key==Key.Delete && Slots.IsKeyboardFocusWithin) { ClearClick(sender,e); e.Handled=true; }
        if(e.Key==Key.Enter && Library.IsKeyboardFocusWithin) { AssignClick(sender,e); e.Handled=true; }
    }

    private bool Confirm(string message)=>MessageBox.Show(this,message,Title,MessageBoxButton.YesNo,
        MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    private bool CanDiscard()=>!draft.Dirty || Confirm("Discard your unsaved edits to this template?");
    private void NewClick(object sender,RoutedEventArgs e)
    {
        if(CanDiscard()) Begin(null,ToolbarDraft.Blank(live));
    }
    private void OpenClick(object sender,RoutedEventArgs e)
    {
        if(Templates.SelectedItem is SavedToolbar state && CanDiscard()) Begin(state,state.Layout);
    }
    private void UseLive(object sender,RoutedEventArgs e)
    {
        if(CanDiscard() && live!=null) Begin(null,live,true);
    }
    private void CloseClick(object sender,RoutedEventArgs e)=>Close();
    private void SaveClick(object sender,RoutedEventArgs e)
    {
        if(opened==null || opened.Backup) SaveAsClick(sender,e);
        else if(Confirm($"Replace the shared template “{opened.Name}”? This changes the saved copy for all profiles."))
            Store(opened.Name,false);
    }
    private void SaveAsClick(object sender,RoutedEventArgs e)
    {
        var body=new StackPanel { Margin=new Thickness(18) };
        Add(body,"New template name",Accent,16);
        var input=new TextBox{MaxLength=60,Padding=new Thickness(6),Background=Brushes.White,Foreground=Brushes.Black};
        body.Children.Add(input);
        Add(body,"This copy will be available in every OCS profile.",Muted);
        var dialog=new Window{Owner=this,Title="Save Toolbar Template As",Content=body,Width=435,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Shell,Foreground=Ink};
        var error=Label("",Amber,13); body.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var save=Button("Save As","Save a new template",(_,_)=>{
            try { Store(input.Text.Trim(),true); dialog.DialogResult=true; }
            catch(Exception ex) { error.Text=ex.Message; }
        });
        save.IsDefault=true;
        var cancel=Button("Cancel","Return to the editor",(_,_)=>dialog.DialogResult=false);
        cancel.IsCancel=true;
        buttons.Children.Add(save); buttons.Children.Add(cancel); body.Children.Add(buttons);
        dialog.Loaded+=(_,_)=>input.Focus();
        dialog.ShowDialog();
    }
    private void Store(string name,bool create)
    {
        try
        {
            if(create && library.Read().Any(s=>ToolbarLibrary.Same(s.Name,name)))
                throw new InvalidDataException("That name is already in use. Choose another name.");
            if(string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Enter a template name.");
            library.Store(name,draft.Layout);
            SavedName=name;
            opened=new(name,DateTimeOffset.Now,draft.Layout);
            following=false;
            draft.Saved();
            Reload(); Paint();
            Report($"Saved “{name}” for all profiles. SE2 is unchanged.",false);
        }
        catch(Exception ex) when(!create) { Report(ex.Message,true); }
    }

    private async void Push(object sender,RoutedEventArgs e)
    {
        if(applying || live is not { } expected) return;
        var desired=draft.Layout;
        if(!expected.SameSize(desired)) { Report("Toolbar sizes differ. Start from the current SE2 copy.",true); return; }
        var edits=expected.Changes(desired).Where(c=>c.Before.Kind!="Keep" && c.After.Kind!="Keep").ToArray();
        if(edits.Length==0) { Report("There are no applicable changes.",false); return; }
        if(!Confirm($"Apply this layout to your personal toolbar in SE2?\n\n{edits.Length} slots may change, including {edits.Count(c=>c.After.Kind=="Empty")} to clear. OCS backs up the current layout as “Before last load”. Saved templates and cockpit controls stay unchanged.")) return;
        Workspace.IsEnabled=ApplyButton.IsEnabled=CloseButton.IsEnabled=false;
        applying=true;
        try { await apply(desired,expected,Report); }
        catch(Exception ex) { Report(ex.Message,true); }
        finally
        {
            applying=false;
            Workspace.IsEnabled=CloseButton.IsEnabled=true;
            ApplyButton.IsEnabled=LiveButton.IsEnabled=live!=null;
            Reload();
        }
    }
}
