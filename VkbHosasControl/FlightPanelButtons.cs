using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using SE2VkbHosas;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed record PanelKey(string Token,string Label,string Icon,bool Hold)
{
    internal bool Valid=>Token is {Length:>0 and <160} && !string.IsNullOrWhiteSpace(Label) &&
        Label.Length<=32 && Icon is {Length:>0 and <80};
}

internal sealed record PanelAction(string Group,string Token,string Label,DisplayShortcut? Shortcut=null)
{
    internal static readonly string[] Tools=["Grid Management","Docking Manager","Player Management","MFD setup","Project Manager","OCS Keybindings"];
    internal bool Custom=>Token.StartsWith(CustomAction.Prefix,StringComparison.Ordinal);
    internal bool InGame=>Shortcut==null && !Token.StartsWith("tool:",StringComparison.Ordinal);
    internal bool Holdable=>InGame && !Custom && !ShipControls.Labels.ContainsKey(Token);
    internal bool UsuallyHeld=>Token is "Boost" or "ThirdPersonZoomIn" or "ThirdPersonZoomOut" ||
        Token.StartsWith("game:",StringComparison.Ordinal) && Label.Contains("Analog") && !Label.Contains("SelectAdjacentTile") ||
        Label.StartsWith("Move ") || Label.StartsWith("Strafe ") || Label.StartsWith("Lift ") ||
        Label.StartsWith("Roll ") || Label.StartsWith("Yaw ") || Label.StartsWith("Pitch ") || Label.StartsWith("Steer ");
    internal static string Words(string name)=>Regex.Replace(name,@"(?<=[a-z])(?=[A-Z])"," ");
    internal static IEnumerable<PanelAction> Catalog(MainWindow? main)
    {
        foreach (var tool in Tools) yield return new("OCS tools","tool:"+tool,tool);
        foreach (var display in DisplayShortcut.All.Where(d=>d.Action!="OrbitDockingHat"))
            yield return new("OCS displays",$"mfd:{display.Display}:{display.Action}",display.Name,display);
        foreach (var label in Profile.Functions(null,"Keyboard"))
        {
            string token=GameActions.Token(label);
            if (!FlightPanelInput.Allowed(token)) continue;
            bool native=token.StartsWith("game:",StringComparison.Ordinal);
            yield return new(native ? "SE2":"OCS controls",token,ShipControls.Labels.TryGetValue(token,out var ship) ? ship : Words(native ? label[6..]:label));
        }
        if (main!=null)
            foreach (var name in main.PanelMacros()) yield return new("Profile macros",name,name[CustomAction.Prefix.Length..]);
    }
}

public partial class MainWindow
{
    internal IEnumerable<string> PanelMacros()=>profile.ReadCustomActions().Where(kv=>kv.Value.Valid).Select(kv=>kv.Key);
    internal bool RunLocalKey(PanelAction action)
    {
        if (action.Shortcut is { } display) MfdCommand(display.Display,display.Action);
        else if (action.Token.StartsWith("tool:",StringComparison.Ordinal) && PanelAction.Tools.Contains(action.Label))
            OpenFlightTool(action.Label);
        else return false;
        return true;
    }

    internal bool StartPanelMacro(string token)
    {
        if (!desktopActions.TryGetValue(token,out var macro)) return false;
        desktopRun.Start(macro,Environment.TickCount64);
        return true;
    }
}

internal partial class FlightPanelWindow
{
    private sealed class PanelButton : Button
    {
        internal Action<bool>? PressChanged;
        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            PressChanged?.Invoke(IsPressed);
        }
    }
    private FlightPanelInput? heldInput;
    private PanelButton? heldButton;
    private int? heldPid;
    private readonly DispatcherTimer renew=new() { Interval=TimeSpan.FromMilliseconds(65) };

    private void ReleasePanelKey()
    {
        if (heldInput==null) return;
        renew.Stop();
        renew.Tick-=RefreshHold;
        heldInput.Release();
        heldInput.Dispose();
        heldInput=null;
        heldButton=null;
        heldPid=null;
    }
    private void RefreshHold(object? sender,EventArgs args)
    {
        if (heldButton is not {IsPressed:true,IsVisible:true} || !Running || owner.PanelInputProcess!=heldPid ||
            Samples || !(Live || PlayerLive)) ReleasePanelKey();
        else heldInput?.Renew(Environment.TickCount64);
    }

    private void PressPanelKey(PanelButton button,PanelKey key,PanelAction action)
    {
        if (Samples || !Running || MfdCoordinator.IsSelfCheck || Application.Current.MainWindow is not MainWindow main) return;
        if (main.RunLocalKey(action)) return;
        if (!(Live || PlayerLive) || owner.PanelInputProcess is not int pid)
        {
            FlashMessage("Waiting for live SE2 controls.");
            return;
        }
        if (action.Custom)
        {
            if (!GameFocus.IsSE2(out uint focused) || focused!=pid)
            {
                FlashMessage("Keep SE2 focused to use a profile macro.");
                return;
            }
            if (main.StartPanelMacro(key.Token)) return;
        }
        if (action.Group=="OCS controls" && !Live && !key.Token.StartsWith("Tobii") &&
            !key.Token.StartsWith("ThirdPerson"))
        {
            FlashMessage("This control requires a pilot seat.");
            return;
        }
        if (ShipControls.Labels.ContainsKey(key.Token) && Bool(frame,"GuestFlight")==true)
        {
            FlashMessage("Ship equipment controls require the Multiplayer Play Test host.");
            return;
        }
        ReleasePanelKey();
        var input=FlightPanelInput.Open(pid,false);
        if (input==null) { FlashMessage("Panel input unavailable. Start SE2 with the matching OCS plugin."); return; }
        if (key.Hold && action.Holdable)
        {
            if (input.Press(key.Token,Live,Environment.TickCount64))
            {
                heldButton=button;
                heldInput=input;
                heldPid=pid;
                renew.Tick+=RefreshHold;
                renew.Start();
                return;
            }
            FlashMessage("This control is unavailable.");
        }
        else if (!input.Tap(key.Token,Live,Environment.TickCount64)) FlashMessage("SE2 input is busy. Try again.");
        input.Dispose();
    }

    // Only draft buttons participate. ButtonBase keeps its normal click capture
    // until the pointer moves past the Windows drag threshold.
    private sealed class KeyDrag
    {
        private readonly UniformGrid grid;
        private readonly ScrollViewer scroll;
        private readonly List<PanelKey> keys;
        private readonly DispatcherTimer edge=new(){Interval=TimeSpan.FromMilliseconds(45)};
        private PanelButton? source;
        private System.Windows.Point origin;
        private bool moving;
        private int from,to;
        internal KeyDrag(UniformGrid grid,ScrollViewer scroll,List<PanelKey> keys)
        {
            this.grid=grid;this.scroll=scroll;this.keys=keys;
            foreach(PanelButton button in grid.Children)
            {
                button.PreviewMouseLeftButtonDown+=(_,e)=>{
                    source=button;origin=e.GetPosition(grid);from=to=grid.Children.IndexOf(button);
                };
                button.PreviewMouseMove+=(_,e)=>{
                    if(source!=button || !button.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed)return;
                    var delta=e.GetPosition(grid)-origin;
                    if(!moving && Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                    if(!moving)
                    {
                        moving=true;
                        Panel.SetZIndex(button,1);
                        button.Opacity=.78;
                        button.Cursor=Cursors.SizeAll;
                        edge.Start();
                    }
                    Preview(e.GetPosition(grid));
                    e.Handled=true;
                };
                button.PreviewMouseLeftButtonUp+=(_,e)=>{
                    if(source!=button || !moving)return;
                    e.Handled=true;
                    Preview(e.GetPosition(grid));
                    int target=to;
                    Cancel();
                    if(target>=0 && target!=from)
                    {
                        Move(grid,keys,from,target);
                        button.Focus();
                        button.BringIntoView();
                    }
                };
                button.LostMouseCapture+=(_,_)=>{if(source==button)Cancel();};
                button.PreviewKeyDown+=(_,e)=>{
                    if(source==button && moving && e.Key==Key.Escape){e.Handled=true;Cancel();}
                };
            }
            grid.Unloaded+=(_,_)=>Cancel();
            edge.Tick+=(_,_)=>{
                var p=Mouse.GetPosition(scroll);
                if(!moving || p.X<0 || p.X>=scroll.ViewportWidth || p.Y<0 || p.Y>scroll.ViewportHeight)return;
                double step=p.Y<24?-18:p.Y>scroll.ViewportHeight-24?18:0;
                if(step!=0){scroll.ScrollToVerticalOffset(scroll.VerticalOffset+step);Preview(Mouse.GetPosition(grid));}
            };
        }

        internal static int Slot(System.Windows.Point p,double width,double height,int columns,int count)
        {
            if(width<=0 || height<=0 || p.X<0 || p.X>=width || p.Y<0 || p.Y>=height)return -1;
            int rows=(count+columns-1)/columns;
            return Math.Min(count-1,(int)(p.Y*rows/height)*columns+(int)(p.X*columns/width));
        }

        private void Preview(System.Windows.Point p)
        {
            int cols=grid.Columns;
            int rows=(keys.Count+cols-1)/cols;
            var viewport=grid.TranslatePoint(p,scroll);
            to=viewport.Y<0 || viewport.Y>=scroll.ViewportHeight ? -1 :
                Slot(p,grid.ActualWidth,grid.ActualHeight,cols,keys.Count);
            for(int i=0;i<keys.Count;i++)
            {
                var child=grid.Children[i];
                int slot=to<0?i:i>from && i<=to?i-1:i<from && i>=to?i+1:i;
                child.RenderTransform=i==from ? new TranslateTransform(p.X-origin.X,p.Y-origin.Y) :
                    slot==i ? Transform.Identity : new TranslateTransform((slot%cols-i%cols)*grid.ActualWidth/cols,
                        (slot/cols-i/cols)*grid.ActualHeight/rows);
            }
        }

        private void Cancel()
        {
            var button=source;
            source=null;
            if(!moving || button==null)return;
            moving=false;
            edge.Stop();
            foreach(UIElement child in grid.Children)child.ClearValue(RenderTransformProperty);
            button.ClearValue(Panel.ZIndexProperty);
            button.ClearValue(OpacityProperty);
            button.ClearValue(CursorProperty);
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
        }

        internal static void Move(UniformGrid grid,List<PanelKey> keys,int from,int to)
        {
            var key=keys[from];
            var child=grid.Children[from];
            keys.RemoveAt(from);
            keys.Insert(to,key);
            grid.Children.RemoveAt(from);
            grid.Children.Insert(to,child);
        }
    }

    private void AddButtons(DockPanel content,int index)
    {
        var keys=Selected.Buttons[index];
        var main=Application.Current.MainWindow as MainWindow;
        var choices=PanelAction.Catalog(main).DistinctBy(a=>a.Token).ToArray();
        void EditKey(int position)
        {
            if (draft==null) return;
            var dialog=new PanelKeyEditor(this,choices,keys,position);
            if (dialog.ShowDialog()==true || dialog.Changed) Rebuild();
        }
        if (draft!=null)
        {
            var add=ActionButton("＋ Add button",()=>EditKey(keys.Count));
            add.IsEnabled=keys.Count<24;
            add.Margin=new Thickness(5);
            DockPanel.SetDock(add,Dock.Bottom);
            content.Children.Add(add);
        }
        if (keys.Count==0)
        {
            content.Children.Add(new TextBlock { Text=draft==null ? "No buttons assigned" : "Choose an action and an icon",
                TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Foreground=Muted });
            return;
        }
        var grid=new UniformGrid { Columns=1, Margin=new Thickness(3) };
        var scroll=new ScrollViewer { Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly };
        scroll.SizeChanged+=(_,_)=>{
            int capacity=Math.Clamp((int)((scroll.ActualWidth-22)/102),1,Math.Min(keys.Count,6));
            int rows=(keys.Count+capacity-1)/capacity;
            grid.Columns=(keys.Count+rows-1)/rows;
            grid.Height=Math.Max(102*rows,scroll.ActualHeight-8);
        };
        for(int i=0;i<keys.Count;i++)
        {
            var key=keys[i];
            var action=choices.FirstOrDefault(c=>c.Token==key.Token);
            var button=new PanelButton {Style=(Style)FindResource("Touch"), Margin=new Thickness(3),Padding=new Thickness(4),
                ToolTip=action==null ? "Unavailable in this profile or game version" :
                    action.Group+" · "+action.Label+(key.Hold?" · Hold":" · Tap") };
            System.Windows.Automation.AutomationProperties.SetName(button,key.Label);
            var stack=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            stack.Children.Add(PanelIcon.Find(key.Icon).Draw(28,action==null ? Muted:Accent));
            stack.Children.Add(new TextBlock { Text=key.Label,TextAlignment=TextAlignment.Center, Margin=new Thickness(0,4,0,0),
                FontSize=13,MaxHeight=34,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis });
            if (key.Hold) stack.Children.Add(new TextBlock { Text="HOLD",FontSize=10,Foreground=Amber,TextAlignment=TextAlignment.Center });
            button.Content=stack;
            if (draft!=null)
            {
                button.ToolTip+="\nClick to edit · Drag to reorder";
                button.Click+=(_,_)=>EditKey(grid.Children.IndexOf(button));
            }
            else if (Samples || action==null) button.IsEnabled=false;
            else if (key.Hold && action.Holdable)
            {
                button.PressChanged=down=>{
                    if (down) PressPanelKey(button,key,action);
                    else if (heldButton==button) ReleasePanelKey();
                };
            }
            else button.Click+=(_,_)=>PressPanelKey(button,key,action);
            grid.Children.Add(button);
        }
        if(draft!=null && keys.Count>1)new KeyDrag(grid,scroll,keys);
        content.Children.Add(scroll);
    }
}
