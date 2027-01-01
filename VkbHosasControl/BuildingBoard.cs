using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class BuildingBoard
{
    private readonly Action<int,int,Guid?> choose;
    private readonly Grid grid = new() { Margin=new Thickness(4,2,4,3) };
    private readonly Dictionary<string, ImageSource?> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(int Page,int Slot,Button Button)> cells=[];
    private readonly List<Button> numbers=[];
    private BuildingTile[][]? rows;
    private (int Page,int Slot,bool Active)? last;
    private static readonly Brush Idle=ColorBrush("#112739"), Alternating=ColorBrush("#142D40"),
        Marked=ColorBrush("#18435A"), Chosen=ColorBrush("#57421E"), Empty=ColorBrush("#0A1824"),
        Rule=ColorBrush("#2B4B60"), SelectedBorder=ColorBrush("#FFC055");
    internal readonly TextBlock Status=new() {VerticalAlignment=VerticalAlignment.Center, TextAlignment=TextAlignment.Right,
        FontSize=13, Foreground=Accent, Margin=new Thickness(8,0,12,0), TextTrimming=TextTrimming.CharacterEllipsis};
    internal readonly TextBlock Caption=new() {VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,
        FontWeight=FontWeights.Bold,FontSize=19,Foreground=Brushes.Yellow,TextTrimming=TextTrimming.CharacterEllipsis};
    internal readonly Grid Host=new() {ClipToBounds=true};
    internal readonly ScrollViewer View;
    internal int SlotCount => cells.Count;
    internal int IconCount => images.Values.Count(s=>s!=null);
    internal BuildingBoard(Action<int,int,Guid?> select)
    {
        choose=select;
        View=new() { Content=grid, HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, PanningMode=PanningMode.Both };
        View.ScrollChanged+=(_,e)=>{
            if (e.ViewportWidthChange!=0 || e.ViewportHeightChange!=0) Fit();
        };
        View.SizeChanged+=(_,_)=>Fit();
        Host.Children.Add(View);
        Host.Children.Add(overlay);
        Host.Unloaded+=(_,_)=>EndPress();
        Host.SizeChanged+=(_,_)=>EndPress();
        Host.PreviewMouseWheel+=(_,e)=>{ if (pressed!=null) e.Handled=true; };
        Host.PreviewTouchDown+=(_,e)=>{ if (pressed!=null) e.Handled=true; };
        hold.Tick+=(_,_)=>OpenFlyout();
    }

    internal static bool Supported(BuildingTile[][] rows) =>
        rows is {Length:>0 and <=32} && rows.All(r=>r is {Length:>0 and <=32} &&
            r.All(t=>t is {Label.Length:<=256,Overlays.Length:<=32} &&
                (t.Variants==null || t.Variants.Length<=256 && t.Variants.All(v=>v is {Label.Length:<=256,Size.Length:<=32} && v.Id!=Guid.Empty))));
    private static string Key(int slot)=>slot==9 ? "0" : (slot+1).ToString();
    internal void Message(string text,bool warn)
    {
        Status.Text=text;
        Status.ToolTip=text;
        Status.Foreground=warn ? Amber : Accent;
    }
    internal void Clear(string reason)
    {
        EndPress();
        Caption.Text="";
        rows=null;
        last=null;
        cells.Clear();
        numbers.Clear();
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        grid.Width=grid.Height=double.NaN;
        Message(reason,true);
        grid.Children.Add(new TextBlock { Text=reason, Foreground=Muted, VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Center, Margin=new Thickness(12,20,12,12), TextWrapping=TextWrapping.Wrap });
    }

    private void Fit()
    {
        if (rows==null) return;
        double width=View.ViewportWidth>0 ? View.ViewportWidth : View.ActualWidth;
        double height=View.ViewportHeight>0 ? View.ViewportHeight : View.ActualHeight;
        if (width<1 || height<1) return;
        int columns=grid.ColumnDefinitions.Count-1;
        grid.Width=Math.Max(50+columns*34,width-8);
        grid.Height=Math.Max(rows.Length*27,height-5);
    }

    internal void Display(BuildingTile[][]? next,int page,int slot,bool active)
    {
        if (next!=null)
        {
            Clear("");
            if (images.Count>256) images.Clear();
            else foreach (var key in images.Where(i=>i.Value==null).Select(i=>i.Key).ToArray()) images.Remove(key);
            grid.Children.Clear();
            rows=next;
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(50)});
            for (int j=0;j<rows.Max(r=>r.Length);j++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int p=0;p<rows.Length;p++)
            {
                grid.RowDefinitions.Add(new RowDefinition());
                int pageIndex=p;
                var number=new Button { Margin=new Thickness(2,2,4,2), Padding=new Thickness(0),MinWidth=0,MinHeight=0,
                    BorderThickness=new Thickness(1),BorderBrush=Rule,
                    Content=new TextBlock {Text=(p+1).ToString("00"),FontWeight=FontWeights.SemiBold,FontSize=14,
                        VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center},
                    ToolTip="Switch to toolbar "+(p+1)};
                number.SetResourceReference(FrameworkElement.StyleProperty,"BuildingSlot");
                AutomationProperties.SetName(number,"Switch to toolbar "+(p+1));
                number.Click+=(_,_)=>{ if(number.IsEnabled && pressed==null) choose(pageIndex,-1,null); };
                numbers.Add(number);
                Grid.SetRow(number,p);
                grid.Children.Add(number);
                for(int i=0;i<rows[p].Length;i++) Add(p,i,rows[p][i]);
            }
            Fit();
        }
        if (rows==null || last==(page,slot,active)) return;
        if(last is {} prior && (prior.Page!=page || prior.Slot!=slot))activeTool=null;
        last=(page,slot,active);
        if (!active) EndPress();
        if (pressed==null && hoverName==null) RestoreCaption();
        for(int p=0;p<numbers.Count;p++)
        {
            numbers[p].Background=p==page ? Accent : Alternating;
            numbers[p].IsEnabled=numbers[p].Focusable=active;
            ((TextBlock)numbers[p].Content).Foreground=p==page ? Surface : Ink;
        }
        foreach (var (p,i,button) in cells)
        {
            bool empty=rows[p][i].Empty;
            bool selected=p==page && i==slot;
            button.BorderBrush=selected ? SelectedBorder : p==page ? Accent : Rule;
            button.BorderThickness=new Thickness(selected ? 2 : 1);
            button.Background=selected ? Chosen : empty ? Empty : p==page ? Marked : p%2==0 ? Idle : Alternating;
            button.IsEnabled=active && !empty;
            button.Focusable=active && !empty;
        }
    }

    private void Add(int page,int slot,BuildingTile tile)
    {
        var body=new Grid();
        var key=new TextBlock { Text=Key(slot),Foreground=Muted, FontSize=11, FontWeight=FontWeights.SemiBold,
            Margin=new Thickness(3,1,0,0), HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Top };
        body.Children.Add(key);
        var layers=new Grid { Margin=new Thickness(10,0,10,0), MaxHeight=96 };
        body.Children.Add(layers);
        // A badge without its base texture is not an identifiable button.
        // Use the HUD's name when a mod has no readable icon.
        if (!tile.Empty && Icon(tile.Icon) is { } art)
        {
            foreach (var source in tile.Overlays.Select(Icon).Prepend(art))
            {
                if (source==null) continue;
                var image=new Image {Source=source,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                layers.Children.Add(image);
            }
        }
        else if (!tile.Empty) layers.Children.Add(ItemName(tile.Label));
        var button=new Button {Content=body, HorizontalContentAlignment=HorizontalAlignment.Stretch,
            VerticalContentAlignment=VerticalAlignment.Stretch, Margin=new Thickness(2), Padding=new Thickness(0),
            MinWidth=0, MinHeight=0, ToolTip=tile.Empty ? null : tile.Label};
        button.SetResourceReference(FrameworkElement.StyleProperty,"BuildingSlot");
        ToolTipService.SetShowOnDisabled(button,true);
        AutomationProperties.SetName(button,$"Toolbar {page+1}, slot {Key(slot)}, "+(tile.Empty?"Empty":tile.Label));
        if (tile.IsGroup || tile.Variants is {Length:>1})
        {
            body.Children.Add(new TextBlock { Text="+", Foreground=Ink,FontWeight=FontWeights.Bold,FontSize=20,
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,0,4,0) });
            button.ToolTip=tile.Label+(tile.Variants is {Length:>1} ? "  ·  Hold and slide to choose a variant" : "  ·  SE2 group");
        }
        if (!tile.Empty) {WirePress(button,page,slot,tile);WireName(button,tile);}
        button.Click+=(_,_)=>{ if (button.IsEnabled && !tile.Empty && pressed==null) choose(page,slot,null); };
        cells.Add((page,slot,button));
        Grid.SetRow(button,page);
        Grid.SetColumn(button,slot+1);
        grid.Children.Add(button);
    }

    private static TextBlock ItemName(string label)=>new()
    {
        Text=label,Foreground=Ink,FontSize=12,FontWeight=FontWeights.SemiBold,
        VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,
        TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis
    };

    private ImageSource? Icon(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (images.TryGetValue(path,out var cached)) return cached;
        try
        {
            return images[path]=Se2ToolbarIcon.Read(path,96);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or
            NotSupportedException or FileFormatException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
        { return images[path]=null; }
    }
}
