using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ocs.Toolbars;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class BuildingBoard
{
    // A single pointer owns the gesture from down to release. The overlay is a
    // child of the instrument so it cannot open off-screen or take focus.
    private readonly Canvas overlay=new() {Background=ColorBrush("#8803101A"),Visibility=Visibility.Collapsed,ClipToBounds=true};
    private readonly DispatcherTimer hold=new() {Interval=TimeSpan.FromMilliseconds(500)};
    private readonly List<(Rect Bounds,Border Cell,BuildingVariant Variant)> options=[];
    private sealed record Press(Button Button,int Page,int Slot,BuildingTile Tile,TouchDevice? Finger);
    private Press? pressed;
    private System.Windows.Point pointer;
    private BuildingVariant? highlighted;
    private bool movedAway;

    internal void PreviewSelection(int page,int slot,Guid? variant)
    {
        if (variant!=null && rows!=null && rows[page][slot].Variants?.FirstOrDefault(v=>v.Id==variant) is { } choice)
        {
            var update=rows.Select(r=>r.ToArray()).ToArray();
            update[page][slot]=rows[page][slot] with {Label=choice.Title,Icon=choice.Icon,SelectedVariant=choice.Id};
            Display(update,page,slot,true);
        }
        else Display(null,page,slot,true);
    }

    private void RestoreCaption()
    {
        if(hoverName!=null){Caption.Text=hoverName;return;}
        if(activeTool!=null){Caption.Text=activeTool;return;}
        Caption.Text=rows!=null && last is {Page:>=0,Slot:>=0} selected &&
            selected.Page<rows.Length && selected.Slot<rows[selected.Page].Length
            ? rows[selected.Page][selected.Slot].Label : "";
    }

    private void WirePress(Button button,int page,int slot,BuildingTile tile)
    {
        button.PreviewMouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;
            if (pressed==null && button.CaptureMouse())
                StartPress(button,page,slot,tile,null,e.GetPosition(Host));
        };
        button.PreviewMouseMove+=(_,e)=>{
            if (pressed is not {Finger:null} down || down.Button!=button) return;
            e.Handled=true;
            if (e.LeftButton==MouseButtonState.Pressed) Track(e.GetPosition(Host));
            else EndPress();
        };
        button.PreviewMouseLeftButtonUp+=(_,e)=>{
            if (pressed is not {Finger:null} down || down.Button!=button) return;
            e.Handled=true;
            Release(e.GetPosition(Host));
        };
        button.LostMouseCapture+=(_,_)=>{ if (pressed is {Finger:null} down && down.Button==button) EndPress(); };
        button.PreviewTouchDown+=(_,e)=>{
            e.Handled=true;
            if (pressed==null && button.CaptureTouch(e.TouchDevice))
                StartPress(button,page,slot,tile,e.TouchDevice,e.GetTouchPoint(Host).Position);
        };
        button.PreviewTouchMove+=(_,e)=>{
            if (pressed?.Finger!=e.TouchDevice) return;
            e.Handled=true;
            Track(e.GetTouchPoint(Host).Position);
        };
        button.PreviewTouchUp+=(_,e)=>{
            if (pressed?.Finger!=e.TouchDevice) return;
            e.Handled=true;
            Release(e.GetTouchPoint(Host).Position);
        };
        button.LostTouchCapture+=(_,e)=>{ if (pressed?.Finger==e.TouchDevice) EndPress(); };
    }

    private void StartPress(Button button,int page,int slot,BuildingTile tile,TouchDevice? finger,System.Windows.Point location)
    {
        pressed=new(button,page,slot,tile,finger);
        View.PanningMode=PanningMode.None;
        pointer=location;
        movedAway=false;
        Caption.Text=tile.Label;
        ToolTipService.SetIsEnabled(button,false);
        if (page<0 && dragLibrary){BeginDrop(location);return;}
        if (tile.Variants is {Length:>1}) hold.Start();
    }

    private Rect SourceBounds(Button button)=>new(button.TranslatePoint(new System.Windows.Point(),Host),button.RenderSize);

    // Prefer a stack extending toward the center. Extra choices wrap into
    // columns. Constrain both axes to the available space, including at corners.
    internal static Rect[] StackBounds(Rect button,Size area,int count,int page,int pageCount)
    {
        const int edge=5;
        if (count<1 || area.Width<2*edge || area.Height<2*edge) return [];
        bool above=page>=pageCount/2;
        double top=button.Top-2*edge,bottom=area.Height-button.Bottom-2*edge;
        if ((above ? top : bottom)<54) above=top>bottom;
        double room=above ? top : bottom;
        double side=Math.Max(button.Left,area.Width-button.Right)-2*edge;
        bool sideways=room<54 && side>=64;
        double width=sideways ? side : area.Width-2*edge;
        double height=sideways ? area.Height-2*edge : room;
        if (height<=0 || width<=0) return [];
        int rows=Math.Min(count,Math.Max(1,(int)(height/Math.Max(68,button.Height*1.12))));
        int columns=(count+rows-1)/rows;
        rows=(count+columns-1)/columns;
        if (columns*52>width)
        {
            rows=Math.Min(count,Math.Max(rows,(int)Math.Ceiling(Math.Sqrt(count*height/width))));
            columns=(count+rows-1)/rows;
        }
        double w=Math.Min(Math.Max(104,button.Width*1.1),width/columns);
        double h=Math.Min(Math.Max(92,button.Height*1.18),height/rows);
        double x=sideways ? (button.Left>area.Width-button.Right ? button.Left-edge-columns*w : button.Right+edge)
            : button.Left+(button.Width-columns*w)/2;
        double y=sideways ? button.Top+(button.Height-rows*h)/2 : above ? button.Top-edge-rows*h : button.Bottom+edge;
        x=Math.Clamp(x,edge,Math.Max(edge,area.Width-columns*w-edge));
        y=Math.Clamp(y,edge,Math.Max(edge,area.Height-rows*h-edge));
        return Enumerable.Range(0,count).Select(i=>new Rect(x+i/rows*w,y+i%rows*h,w,h)).ToArray();
    }

    private void OpenFlyout()
    {
        hold.Stop();
        if (pressed is not {Tile.Variants:{Length:>1} variants} down || movedAway || !Host.IsVisible) return;
        var source=SourceBounds(down.Button);
        var bounds=StackBounds(source,Host.RenderSize,variants.Length,down.Page<0?
            (source.Top+source.Height/2<Host.ActualHeight/2?0:numbers.Count):down.Page,numbers.Count);
        if (bounds.Length==0) { EndPress(); return; }
        overlay.Visibility=Visibility.Visible;
        var frame=new Border {Background=Empty,BorderBrush=Accent,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(6),
            Width=bounds.Max(b=>b.Right)-bounds[0].Left+8,Height=bounds.Max(b=>b.Bottom)-bounds[0].Top+8};
        Canvas.SetLeft(frame,bounds[0].Left-4);
        Canvas.SetTop(frame,bounds[0].Top-4);
        overlay.Children.Add(frame);
        for (int i=0;i<bounds.Length;i++)
        {
            var box=bounds[i];
            var item=variants[i];
            var panel=new DockPanel();
            var icon=Icon(item.Icon);
            var label=new TextBlock {Text=item.Size.Length==0 ? item.Label : item.Size,
                FontWeight=FontWeights.SemiBold,FontSize=14,Foreground=Ink,Margin=new Thickness(4,0,3,0),
                TextTrimming=TextTrimming.CharacterEllipsis};
            DockPanel.SetDock(label,Dock.Top);
            if (icon!=null || item.Size.Length>0) panel.Children.Add(label);
            if (icon!=null)
                panel.Children.Add(new Image {Source=icon,Stretch=Stretch.Uniform,Margin=new Thickness(3,0,3,3)});
            else panel.Children.Add(ItemName(item.Label));
            var cell=new Border {Child=panel,Width=box.Width,Height=box.Height,ClipToBounds=true,
                BorderThickness=new Thickness(2),BorderBrush=Rule,Background=Idle,CornerRadius=new CornerRadius(4)};
            Canvas.SetLeft(cell,box.X);
            Canvas.SetTop(cell,box.Y);
            overlay.Children.Add(cell);
            options.Add((box,cell,item));
        }
        Track(pointer);
    }

    private void Track(System.Windows.Point position)
    {
        if (pressed is not { } down) return;
        pointer=position;
        if(down.Page<0 && dragLibrary){TrackDrop(position);return;}
        if (options.Count==0)
        {
            if (!SourceBounds(down.Button).Contains(position)) { movedAway=true; hold.Stop(); }
            return;
        }
        highlighted=options.FirstOrDefault(c=>c.Bounds.Contains(position)).Variant;
        foreach (var (_,cell,variant) in options)
        {
            bool focus=variant==highlighted;
            cell.Background=focus ? Chosen : Idle;
            cell.BorderBrush=focus ? SelectedBorder : variant.Id==down.Tile.SelectedVariant ? Accent : Rule;
        }
        Caption.Text=highlighted?.Title ?? down.Tile.Label;
    }

    private void Release(System.Windows.Point position)
    {
        if (pressed is not { } down) return;
        Track(position);
        var choice=highlighted;
        var drop=dropTarget;
        bool valid=down.Button.IsEnabled && (options.Count>0 ? choice!=null : !movedAway);
        EndPress();
        if(down.Page<0)
        {
            if(dragLibrary && drop!=null)UseEntry(down.Slot,null,drop.Value.Page,drop.Value.Slot);
            else if(valid && !dragLibrary)UseEntry(down.Slot,choice?.Id);
            return;
        }
        if (valid) { activeTool=null;choose(down.Page,down.Slot,choice?.Id); }
    }

    internal void EndPress()
    {
        hold.Stop();
        if (pressed is not { } down) return;
        pressed=null;
        hoverName=null;
        FinishDrop();
        View.PanningMode=PanningMode.Both;
        highlighted=null;
        options.Clear();
        overlay.Children.Clear();
        overlay.Visibility=Visibility.Collapsed;
        ToolTipService.SetIsEnabled(down.Button,down.Page>=0);
        if (down.Finger!=null && down.Finger.Captured==down.Button) down.Button.ReleaseTouchCapture(down.Finger);
        else if (down.Button.IsMouseCaptured) down.Button.ReleaseMouseCapture();
        RestoreCaption();
    }
}
