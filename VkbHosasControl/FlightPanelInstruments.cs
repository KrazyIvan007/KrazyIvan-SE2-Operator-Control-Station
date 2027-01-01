using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private void AddTile(int index)
    {
        string title=FlightPanelTab.InstrumentName(Selected.Tiles[index]);
        var content=new DockPanel();
        var card=new Border { Tag=index, Child=content, Margin=new Thickness(0,Samples ? 4 : 2,0,Samples ? 4 : 2), CornerRadius=new CornerRadius(6),
            Background=ColorBrush("#0A1622"),BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#284256"),ClipToBounds=true };
        cards.Add(card);
        var header=new DockPanel { Background=ColorBrush("#0D1D2C"), MinHeight=Samples ? 38 : 33 };
        DockPanel.SetDock(header,Dock.Top);
        content.Children.Add(header);
        if (draft!=null)
        {
            var remove=ActionButton("×",()=>RemovePanel(index));
            remove.FontSize=21;
            remove.Padding=new Thickness(4,0,4,2);
            remove.Foreground=ColorBrush("#FFB8AE");
            remove.ToolTip="Remove this panel. Discard cancels unsaved changes.";
            remove.IsEnabled=editPanels>1 || title!="Empty";
            System.Windows.Automation.AutomationProperties.SetName(remove,$"Remove panel {index+1} · {title}");
            DockPanel.SetDock(remove,Dock.Right);
            header.Children.Add(remove);
            var wide=ActionButton(Selected.Wide==index ? "Equal" : "Wider",()=>{
                Selected.ResetWidths(Selected.Wide==index ? -1 : index);
                Rebuild();
            });
            wide.Padding=new Thickness(6,4,6,4);
            wide.ToolTip=Selected.Wide==index ? "Restore equal widths." : "Give this instrument more horizontal space.";
            wide.Visibility=Visibility.Collapsed;
            if (editPanels>1 && title!="Empty")
                header.SizeChanged+=(_,e)=>wide.Visibility=e.NewSize.Width>=325 ? Visibility.Visible : Visibility.Collapsed;
            DockPanel.SetDock(wide,Dock.Right);
            header.Children.Add(wide);
            var move=ActionButton("⇄",()=>Swap(index));
            move.ToolTip="Tap two swap buttons or drag this handle onto another instrument.";
            System.Windows.Automation.AutomationProperties.SetName(move,$"Swap instrument {index+1}");
            move.Cursor=Cursors.SizeAll;
            move.PreviewMouseLeftButtonDown+=(_,e)=>{ dragFrom=index; origin=e.GetPosition(Tiles); };
            move.PreviewMouseLeftButtonUp+=(_,e)=>
            {
                if (dragFrom!=index) return;
                dragFrom=null;
                var point=e.GetPosition(Tiles);
                if ((point-origin).Length<6) return;
                var other=cards.FirstOrDefault(c=>new Rect(c.TranslatePoint(new System.Windows.Point(),Tiles),c.RenderSize).Contains(point));
                if (other==null || other==card) return;
                move.ReleaseMouseCapture();
                e.Handled=true;
                swapFrom=index;
                Swap((int)other.Tag);
            };
            DockPanel.SetDock(move,Dock.Left);
            header.Children.Add(move);
            var picker=new ComboBox { ItemsSource=FlightPanelTab.Instruments.Skip(1).Select(FlightPanelTab.InstrumentName),SelectedItem=title, MinHeight=38,Margin=new Thickness(2),
                ToolTip=title=="Empty" ? "Choose an instrument" : title };
            System.Windows.Automation.AutomationProperties.SetName(picker,$"Instrument {index+1}");
            picker.SelectionChanged+=(_,_)=>{
                if (updating || draft==null || picker.SelectedItem is not string kind) return;
                Selected.Tiles[index]=kind=="Toolbar" ? "Building" : kind;
                if(kind=="Flight & controls" && Selected.Buttons[index].Count==0)
                    Selected.Buttons[index]=FlightPanelLayout.BridgeKeys();
                Rebuild();
            };
            header.Children.Add(picker);
        }
        else
        {
            if (BridgeInstrument.Supports(title) && (Samples || seatGrid.Length>0))
            {
                header.Visibility=Visibility.Collapsed;
                card.BorderThickness=new Thickness(0);
                card.Background=Brushes.Transparent;
            }
            else AddHeading(header,title);
        }
        if (BridgeInstrument.Supports(title) && (Samples || seatGrid.Length>0))
        {
            AddBridge(content,title,index);
            return;
        }
        if (title=="Button Panel")
        {
            AddButtons(content,index);
            return;
        }
        if (title=="Empty")
        {
            var choose=ActionButton("Choose instrument",()=>header.Children.OfType<ComboBox>().Single().IsDropDownOpen=true);
            choose.HorizontalAlignment=HorizontalAlignment.Center;
            choose.VerticalAlignment=VerticalAlignment.Center;
            content.Children.Add(choose);
            return;
        }
        if (title=="Toolbar")
        {
            AddBuilding(content,header);
            return;
        }
        if (title=="Player data")
        {
            var tile=new FlightPlayerData();
            playerTiles.Add(tile);
            content.Children.Add(tile);
            return;
        }
        if (title=="FPS Radar" && (Samples || onFoot))
        {
            var radar=owner.PanelRadar(Samples);
            footRadars.Add(radar);
            content.Children.Add(radar);
            return;
        }
        if (!Samples && (seatGrid.Length==0 || title=="FPS Radar"))
        {
            content.Children.Add(new TextBlock { Text=title=="FPS Radar" ? "Available on foot" : "Waiting for a control seat",
                FontSize=15, Foreground=Muted,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center });
            return;
        }
        if (title=="Flight data")
        {
            var dial=new FlightDial();
            gauges.Add(dial);
            content.Children.Add(dial);
            if (!Samples) dial.Update(frame);
            return;
        }
        if (title=="OCS tools")
        {
            var tools=new UniformGrid { Columns=2, Rows=3, Margin=new Thickness(6) };
            foreach (string label in PanelAction.Tools)
            {
                var button=ActionButton(label,()=>{
                    if (Live && Application.Current.MainWindow is MainWindow main) main.OpenFlightTool(label);
                });
                button.Content=new TextBlock { Text=label,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center };
                button.Margin=new Thickness(4);
                button.IsEnabled=!Samples;
                tools.Children.Add(button);
            }
            content.Children.Add(tools);
            return;
        }
        if (Samples && title=="Autopilot")
        {
            content.Children.Add(FlightPanelSample.Route(Selected.Id=="Docking"));
            return;
        }

        bool docking=title is "Docking View" or "Landing View";
        var settings=new MfdDisplaySettings
        {
            Page=docking || title=="Topo Radar" ? "Ground Radar" : title,
            RadarZoom=2000, RadarDetails=RadarContactKinds.Friendly | RadarContactKinds.Hostile,
            TopoDockingView=false, TopoManualDocking=docking, ManualDockingActive=docking,
            DockingCamera=title=="Landing View" ? new(0,Math.PI/2,1) :
                !Samples && (title is "Docking View" or "Topo Radar")
                    ? owner.TopoViews.PanelDockingBySeat?.GetValueOrDefault(toolbarSeat) : null
        };
        // A preview has no navigation service, PID, writer or shared settings.
        // Never repurpose a live instrument for a sample frame or vice versa.
        var display=Samples ? new MfdDisplayWindow(0,settings,()=>{},panelHost:this)
            : owner.CreateInstrument(settings,-1,this);
        displays.Add(display);
        display.LandingPerspective=title=="Landing View";
        if (Samples) display.SetDockingViewRange(20);
        else
        {
            display.MotionDemandChanged+=Request;
            display.Refresh(frame,connection);
        }
        display.Instrument.IsHitTestVisible=draft==null;
        display.Instrument.IsEnabled=!Samples || title is "Radar" or "Topo Radar" or "Docking View" or "Landing View" or "Damage" or "Cargo" or "Systems" or "Mining" or "Connected Grids";
        content.Children.Add(new FitInstrument { Child=display.Instrument, ClipToBounds=true });
    }

    private void Swap(int index)
    {
        if (draft==null) return;
        if (swapFrom>=0)
        {
            Selected.Swap(swapFrom,index);
            Rebuild();
            return;
        }
        swapFrom=index;
        cards.First(c=>(int)c.Tag==index).BorderBrush=Accent;
        StatusLine("Tap another ⇄ to swap instruments, or the same one to cancel.");
    }

    private int Columns=>cards.Count==3 && cards.All(c=>BridgeInstrument.Supports(Selected.Tiles[(int)c.Tag]))
        ? 3 : cards.Count>2 && Viewport.ActualWidth<320*cards.Count ? 2 : cards.Count;
    private void ViewportChanged(object sender,SizeChangedEventArgs args)
    {
        if (cards.Count>0 && Tiles.RowDefinitions.Count!=(cards.Count+Columns-1)/Columns) ArrangeTiles();
    }
    private void ArrangeTiles()
    {
        if (cards.Count==0) return;
        // One grid per row keeps a drag on the upper row from moving the lower pair.
        int columns=Columns;
        foreach (Grid old in Tiles.Children) old.Children.Clear();
        Tiles.Children.Clear();
        Tiles.RowDefinitions.Clear();
        foreach(var group in cards.Chunk(columns))
        {
            var row=new Grid();
            Grid.SetRow(row,Tiles.RowDefinitions.Count);
            Tiles.RowDefinitions.Add(new RowDefinition());
            Tiles.Children.Add(row);
            var slots=group.Select(c=>(int)c.Tag).ToArray();
            for(int i=0;i<group.Length;i++)
            {
                if(i>0)
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(draft!=null ? 14 : 8)});
                    if(draft!=null) AddDivider(row,slots,i-1);
                }
                row.ColumnDefinitions.Add(new ColumnDefinition { MinWidth=columns==3 && cards.All(c=>BridgeInstrument.Supports(Selected.Tiles[(int)c.Tag])) ? 223 : 236,
                    Width=new GridLength(Selected.Weight(slots[i]),GridUnitType.Star) });
                Grid.SetColumn(group[i],i*2);
                row.Children.Add(group[i]);
            }
        }
    }

    private void AddDivider(Grid row,int[] slots,int left)
    {
        var grip=new Thumb { Cursor=Cursors.SizeWE, Focusable=true, Template=(ControlTemplate)FindResource("MfdSideDivider"),
            ToolTip="Drag to resize both panels. Double-click to give them equal widths." };
        System.Windows.Automation.AutomationProperties.SetName(grip,$"Resize panels {slots[left]+1} and {slots[left+1]+1}");
        Grid.SetColumn(grip,left*2+1);
        row.Children.Add(grip);
        var tab=Selected;
        ColumnDefinition Column(int i)=>row.ColumnDefinitions[2*i];
        void Apply()
        {
            for(int i=0;i<slots.Length;i++)
                Column(i).Width=new GridLength(tab.Weight(slots[i]),GridUnitType.Star);
        }
        void Resize(double? delta)
        {
            if (draft==null || Selected!=tab || row.Parent!=Tiles) return;
            var sizes=slots.Select((_,i)=>Column(i).ActualWidth).ToArray();
            double pair=sizes[left]+sizes[left+1];
            double min=Column(left).MinWidth, max=pair-Column(left+1).MinWidth;
            if (min>max) return;
            double target=Math.Clamp(delta==null ? pair/2 : sizes[left]+delta.Value,min,max);
            if (Math.Abs(sizes[left]-target)<.01) return;
            sizes[left]=target;
            sizes[left+1]=pair-target;
            tab.SetWidths(slots,sizes);
            Apply();
        }
        double[]? original=null;
        int wide=-1;
        grip.DragStarted+=(_,_)=>{ original=tab.Widths?.ToArray(); wide=tab.Wide; };
        grip.DragDelta+=(_,e)=>Resize(e.HorizontalChange);
        grip.DragCompleted+=(_,e)=>{
            if (!e.Canceled) return;
            tab.Widths=original;
            tab.Wide=wide;
            Apply();
        };
        grip.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount!=2) return;
            e.Handled=true;
            Resize(null);
        };
        grip.KeyDown+=(_,e)=>{
            if (e.Key==Key.Escape && grip.IsDragging) grip.CancelDrag();
            else if (e.Key is Key.Left or Key.Right) Resize(e.Key==Key.Left ? -10 : 10);
            else return;
            e.Handled=true;
        };
    }

    // The original instruments include scrollable forms. Give each a finite
    // viewport and scale its hit-testing and graphics together at narrow sizes.
    private sealed class FitInstrument : Decorator
    {
        private readonly ScaleTransform zoom=new();
        private double Scale(Size size) => Math.Clamp(Math.Min(size.Width/340,size.Height/290),.15,1.4);
        protected override Size MeasureOverride(Size available)
        {
            if (!double.IsFinite(available.Width) || !double.IsFinite(available.Height)) return new(340,290);
            var scale=Scale(available);
            Child.Measure(new Size(available.Width/scale,available.Height/scale));
            return available;
        }
        protected override Size ArrangeOverride(Size size)
        {
            double scale=Scale(size);
            zoom.ScaleX=zoom.ScaleY=scale;
            Child.RenderTransform=zoom;
            Child.Arrange(new Rect(0,0,size.Width/scale,size.Height/scale));
            return size;
        }
    }
}
