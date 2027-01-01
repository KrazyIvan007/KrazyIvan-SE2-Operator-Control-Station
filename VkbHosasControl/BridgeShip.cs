using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private sealed partial class BridgeInstrument
    {
        internal GridOrbitView? Camera {get;private set;}
        private TextBlock shipName=null!,seatName=null!,mass=null!,lift=null!,missing=null!,condition=null!,
            shipMessage=null!,faultTitle=null!,faultSub=null!,faultList=null!;
        private ScrollViewer reportView=null!;
        private Border statusBox=null!;
        private Button reportButton=null!;
        private readonly List<Button> presets=[];
        private string? cellKey,faultKey;
        private bool dropped;
        private long lastScan;
        private int generation;
        private DispatcherTimer? expiry;
        private UIElement Ship()
        {
            var card=Card("Active grid","Cargo",out var body,condition=Txt("",12,Amber,true));
            Docked(body,shipName=Txt("",25,Paper,true));
            Docked(body,seatName=Txt("",12,Soft));
            var bottom=new DockPanel {Margin=new Thickness(8,5,7,5)};
            reportButton=Small("View damage",ToggleReport);
            Docked(bottom,reportButton,Dock.Right);
            bottom.Children.Add(Stack(faultTitle=Txt("",14,Paper,true),faultSub=Txt("",12,Amber)));
            statusBox=new Border { BorderBrush=Amber,BorderThickness=new Thickness(3,0,0,0),CornerRadius=new CornerRadius(3),
                Background=ColorBrush("#2B251D"),Child=bottom };
            Docked(body,statusBox,Dock.Bottom);
            mass=Txt("",16,Paper,true);lift=Txt("",16,Green,true);missing=Txt("",16,Paper,true);
            var stats=new Grid();
            foreach(double w in new[]{1.28,1,.72}) stats.ColumnDefinitions.Add(new(){Width=new GridLength(w,GridUnitType.Star)});
            foreach(var child in new[]{Stack(Caption("Ship mass"),mass),Stack(Caption("Lift margin"),lift),Stack(Caption("Missing"),missing)})
            {
                Grid.SetColumn(child,stats.Children.Count);
                stats.Children.Add(child);
            }
            Docked(body,new Border {BorderBrush=Rim,BorderThickness=new Thickness(0,1,0,0),Child=stats,
                Padding=new Thickness(0,7,0,7),Margin=new Thickness(0,6,0,0)},Dock.Bottom);
            var tools=new StackPanel {HorizontalAlignment=HorizontalAlignment.Center,Orientation=Orientation.Horizontal};
            Camera=new GridOrbitView(angled:true){ShowFaultLabels=true};
            foreach(var label in new[]{"3D view","Top","Side"})
            {
                var b=Small(label,()=>SelectAngle(label));
                b.MinWidth=66;
                b.ToolTip=GridOrbitView.Help;
                presets.Add(b); tools.Children.Add(b);
            }
            SelectAngle("3D view");
            Docked(body,tools,Dock.Bottom);
            var scene=new Grid {ClipToBounds=true};
            scene.Children.Add(new HullRings {IsHitTestVisible=false});
            scene.Children.Add(Camera);
            scene.Children.Add(shipMessage=Txt("Waiting for hull scan",13,Soft));
            shipMessage.HorizontalAlignment=HorizontalAlignment.Center;
            shipMessage.IsHitTestVisible=false;
            faultList=Txt("",14,Paper);
            faultList.TextWrapping=TextWrapping.Wrap;
            reportView=new ScrollViewer { Background=Night,Padding=new Thickness(10),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                PanningMode=PanningMode.VerticalOnly,Content=faultList,Visibility=Visibility.Collapsed };
            scene.Children.Add(reportView);
            body.Children.Add(scene);
            cleanup.Add(()=>{dropped=true;expiry?.Stop();});
            return card;
        }

        private void SelectAngle(string label)
        {
            Camera!.Preset(label=="3D view",label=="Side");
            foreach(var b in presets)
            {
                bool current=Equals(b.Content,label);
                b.Foreground=current ? Glow : Soft;
                b.Background=current ? ColorBrush("#17374A") : Brushes.Transparent;
                b.BorderBrush=current ? ColorBrush("#347186") : Brushes.Transparent;
            }
            if(reportView!=null && reportView.Visibility==Visibility.Visible) ToggleReport();
        }

        private void ToggleReport()
        {
            bool show=reportView.Visibility!=Visibility.Visible;
            reportView.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
            reportButton.Content=show ? "Back to ship" : "View damage";
            if(show) reportView.ScrollToTop();
        }

        private void ReadHull(JsonElement? data,JsonElement? _,int limit)
        {
            string grid=String(data,"GridId");
            shipName.Text=String(data,"Ship");shipName.ToolTip=shipName.Text;
            seatName.Text=String(data,"Seat");
            var flight=Member(Member(data,"Details"),"Flight");
            mass.Text=MeasureValue(OptionalNumber(flight,"MassKg"),"N0"," kg");
            var margin=OptionalNumber(flight,"LiftMarginPercent");
            lift.Text=MeasureValue(margin,"+0;-0;0","%");lift.Foreground=margin<0?Amber:Green;
            var cells=Member(data,"HullCells");
            if(Bool(data,"HullScanIncomplete")==true || cells is not {ValueKind:JsonValueKind.Array} map ||
                map.GetArrayLength() is 0 or >280000 || map.GetArrayLength()%7!=0)
            {
                if(Camera!.HasData && Environment.TickCount64-lastScan<2500)
                {
                    condition.Text="LAST SCAN";condition.Foreground=Amber;
                    if(expiry==null)
                    {
                        expiry=new DispatcherTimer(DispatcherPriority.Background);
                        expiry.Tick+=(_,_)=>ClearScan();
                    }
                    if(!expiry.IsEnabled)
                    {
                        expiry.Interval=TimeSpan.FromMilliseconds(Math.Max(1,2500-(Environment.TickCount64-lastScan)));
                        expiry.Start();
                    }
                }
                else ClearScan();
                return;
            }
            lastScan=Environment.TickCount64;
            expiry?.Stop();
            int count=(int)Number(data,"Damaged"),lost=(int)Number(data,"Missing");
            missing.Text=lost.ToString("N0");missing.Foreground=lost>0?Red:Paper;
            var faults=Items(Member(data,"BridgeFaults")).ToArray();
            string Describe(JsonElement f)=>$"{String(f,"Name")}  ·  {Number(f,"Integrity"):0}% integrity";
            string[] lines=faults.Length>0?faults.Select(Describe).ToArray():Items(Member(data,"Damage")).Select(i=>i.ToString()).ToArray();
            bool warn=count+lost>0;
            condition.Text=count>0?$"{count} DAMAGED":lost>0?$"{lost} MISSING":"HULL CLEAR";
            condition.Foreground=warn?Amber:Green;
            statusBox.BorderBrush=condition.Foreground;
            statusBox.Background=warn?WarningFill:OnFill;
            reportButton.Background=warn?WarningFill:OnFill;
            reportButton.Foreground=condition.Foreground;
            reportButton.BorderBrush=warn?Amber:OnBorder;
            faultTitle.Text=lines.FirstOrDefault()?.Split("  ·  ")[0] ?? (warn?"Check hull":"No damage reported");
            faultSub.Foreground=condition.Foreground;
            faultSub.Text=faults.Length==1?$"{Number(faults[0],"Integrity"):0}% integrity":$"{count} damaged  ·  {lost} recently missing";
            faultList.Text=$"{Number(data,"Blocks"):N0} present    {count} damaged    {lost} recently missing\n\n"+string.Join("\n\n",lines);
            if(faults.Length>0 && count>faults.Length) faultList.Text+="\n\nShowing the first "+faults.Length+" damaged blocks.";
            faultTitle.ToolTip=faultTitle.Text;
            var panes=Member(data,"HullPanes");
            string raw=map.GetRawText()+panes?.GetRawText(), notes=Member(data,"BridgeFaults")?.GetRawText()??"";
            if(cellKey==raw && faultKey==notes) return;
            cellKey=raw;faultKey=notes;
            var names=faults.GroupBy(f=>(int)Number(f,"Index")).ToDictionary(g=>g.Key,g=>Describe(g.First()));
            MakeHull(map,panes,grid,names,++generation);
        }

        private void ClearScan()
        {
            expiry?.Stop();
            if(cellKey!=null) Camera!.SetHull("",null,[]);
            generation++;
            cellKey=faultKey=null;
            condition.Text="SCAN PENDING";condition.Foreground=Amber;
            missing.Text="—";shipMessage.Text="Waiting for hull scan";
            faultTitle.Text="Hull unavailable";faultSub.Text="Waiting for a complete scan";
            faultList.Text="No complete scan available.";
            statusBox.Background=WarningFill; statusBox.BorderBrush=Amber;faultSub.Foreground=Amber;
        }

        private async void MakeHull(JsonElement map,JsonElement? panes,string grid,Dictionary<int,string> names,int revision)
        {
            // Large hulls are built off the dispatcher. Freeze the model before handing it back.
            (OrbitHull? model,HullPin[] pins) Build(JsonElement cells,Dictionary<int,string> names)
            {
                var shapes=OrbitHull.ReadPanes(panes);
                var boxes=new HullBox[cells.GetArrayLength()/7];
                var pins=new List<HullPin>();
                Span<int> r=stackalloc int[7];
                int i=0,n=0;
                foreach(var value in cells.EnumerateArray())
                {
                    if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out r[i++])) return (null,[]);
                    if(i!=7) continue;
                    i=0;
                    if(r[0]>r[3] || r[1]>r[4] || r[2]>r[5] || r[6] is <1 or >3) return (null,[]);
                    var box=boxes[n]=new(r[0],r[1],r[2],r[3],r[4],r[5],r[6]) { Pane=shapes?.GetValueOrDefault(n) };
                    if(r[6]>1 && pins.Count<512)
                        pins.Add(new(box.Center,r[6]==2?Amber:Red,6,names.GetValueOrDefault(n,r[6]==2?"Damaged":"Recently missing")));
                    n++;
                }
                return (new OrbitHull(boxes,PanelHull,Amber,Red,panel:true),pins.ToArray());
            }
            (OrbitHull? model,HullPin[] pins) result;
            try
            {
                result=map.GetArrayLength()<=7*640 ? Build(map,names) :
                    await Task.Run(()=>Build(map,names));
            }
            catch(Exception error) when(error is InvalidOperationException or ArgumentException or OverflowException)
            {
                if(!dropped && revision==generation) ClearScan();
                return;
            }
            if(dropped || revision!=generation) return;
            if(result.model==null) { ClearScan();return; }
            shipMessage.Text="";
            Camera!.SetHull(grid,result.model,result.pins);
        }
        private sealed class HullRings : FrameworkElement
        {
            protected override void OnRender(DrawingContext dc)
            {
                var center=new System.Windows.Point(ActualWidth/2,ActualHeight*.61);
                double r=Math.Min(ActualWidth*.475,ActualHeight*.76);
                var pen=new Pen(ColorBrush("#28546A"),1);
                foreach(double s in new[]{.55,.79,1}) dc.DrawEllipse(null,pen,center,r*s,r*s*.46);
                for(int i=0;i<96;i++)
                {
                    double a=i*Math.PI/48;
                    var v=new Vector(Math.Sin(a),Math.Cos(a)*.46);
                    dc.DrawLine(pen,center+v*r,center+v*(r+(i%4==0?8:3)));
                }
            }
        }
    }
}
