using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private sealed partial class BridgeInstrument
    {
        private readonly List<Action<JsonElement?>> readLevels=[];
        private TextBlock mode=null!,target=null!,routeState=null!,remaining=null!,eta=null!,limitValue=null!,distanceLabel=null!;
        private Button cancel=null!;

        private UIElement ResourceCard()
        {
            var card=Card("Resources","Battery",out var body);
            var rows=new UniformGrid {Rows=4,Columns=1};
            void Meter(string label,string icon,Brush ink)
            {
                var line=new DockPanel();
                var amount=Txt("—",16,ink,true);
                Docked(line,amount,Dock.Right);
                Docked(line,new Border {Child=PanelIcon.Find(icon).Draw(15,ink),Margin=new Thickness(0,0,7,0)},Dock.Left);
                line.Children.Add(Txt(label,14,Paper,true));
                var bar=new UniformGrid {Columns=30,Rows=1,Height=8,Margin=new Thickness(0,3,0,0)};
                for(int i=0;i<30;i++) bar.Children.Add(new Border { Background=Track,Margin=new Thickness(0,0,2,0) });
                rows.Children.Add(Stack(line,bar));
                readLevels.Add(data=>
                {
                    var sys=SystemRow(data,label);
                    double? percent=OptionalNumber(sys,"Percent");
                    if(label=="Oxygen") percent??=OptionalNumber(data,"BridgeOxygen");
                    if(label=="Cargo")
                    {
                        var cargo=Member(data,"Cargo");
                        percent=OptionalNumber(cargo,"Capacity") is double max && max>0 ?
                            OptionalNumber(cargo,"Used")*100/max:null;
                    }
                    amount.Text=MeasureValue(percent,"0","%");
                    line.ToolTip=label=="Cargo"?"Cargo capacity in use":String(sys,"Detail");
                    int level=(int)Math.Round(Math.Clamp(percent??0,0,100)*.3);
                    for(int i=0;i<30;i++) ((Border)bar.Children[i]).Background=i<level?ink:Track;
                });
            }
            Meter("Hydrogen","Thrusters",Glow); Meter("Battery","Battery",Green);
            Meter("Oxygen","Orbit",ColorBrush("#87BEFF")); Meter("Cargo","Cargo",ColorBrush("#B9B4FC"));
            body.Children.Add(rows);
            return card;
        }
        private UIElement Route()
        {
            var card=Card("Autopilot","Autopilot",out var body,mode=Txt("",11,Green,true));
            cancel=Small("Cancel Autopilot",()=>{ if(!host.Samples && host.Live) host.CancelFlightClick(host,new()); });
            cancel.Background=ColorBrush("#321F2B");cancel.BorderBrush=ColorBrush("#995058");
            cancel.Foreground=ColorBrush("#FFADAC");
            Docked(body,cancel,Dock.Bottom);
            var limit=new DockPanel{ Margin=new Thickness(0,4,0,5) };
            Docked(limit,limitValue=Txt("",13,Paper,true),Dock.Right);
            limit.Children.Add(Txt("Maximum speed",12,Soft));
            Docked(body,limit,Dock.Bottom);
            var content=new UniformGrid {Columns=1,Rows=2};
            content.Children.Add(Stack(routeState=Txt("",12,Soft),target=Txt("",18,Paper,true)));
            content.Children.Add(Row(Stack(distanceLabel=Caption("Distance"),remaining=Txt("",18,Paper,true)),
                Stack(Caption("ETA"),eta=Txt("",18,Paper,true))));
            body.Children.Add(content);
            return card;
        }
        private static string Distance(double m)=>m>=1000?$"{m/1000:N2} km":$"{m:N0} m";
        private void ReadRoute(JsonElement? data,JsonElement? report,int max)
        {
            foreach(var read in readLevels) read(data);
            if(String(report,"SeatId")!=String(data,"SeatId")) report=null;
            bool active=Bool(report,"Active")==true;
            mode.Text=active?"ACTIVE":"IDLE";mode.Foreground=active?Green:Soft;
            cancel.Visibility=active?Visibility.Visible:Visibility.Collapsed;
            cancel.IsHitTestVisible=cancel.Focusable=!host.Samples;
            limitValue.Text=$"{max} m/s";
            var status=String(report,"Status");
            routeState.Text=status.Length!=0?status:"Destination";
            routeState.ToolTip=status;
            var gps=Member(data,"Gps");var survey=Member(report,"Survey");
            string name=String(report,"DockTarget");
            if(name.Length==0) name=String(report,"MemberName");
            var distance=OptionalNumber(report,"LegMeters");
            distanceLabel.Text="CURRENT LEG";
            if(active && name.Length==0 && Bool(report,"Docking")!=true &&
                OptionalNumber(survey,"X") is double x && OptionalNumber(survey,"Y") is double y && OptionalNumber(survey,"Z") is double z)
            {
                var point=Items(Member(gps,"Points")).FirstOrDefault(p=>OptionalNumber(p,"X")==x &&
                    OptionalNumber(p,"Y")==y && OptionalNumber(p,"Z")==z);
                name=String(point,"Name");
                var pos=Member(gps,"CurrentPosition");
                if(name.Length>0 && OptionalNumber(pos,"X") is double px && OptionalNumber(pos,"Y") is double py &&
                    OptionalNumber(pos,"Z") is double pz)
                {
                    distance=Math.Sqrt((px-x)*(px-x)+(py-y)*(py-y)+(pz-z)*(pz-z));
                    distanceLabel.Text="DISTANCE";
                }
            }
            target.Text=!active?"No active flight":name.Length>0?name:"Following route";
            target.ToolTip=target.Text;
            remaining.Text=active && distance is double m?Distance(m):"—";
            eta.Text=active && OptionalNumber(report,"EtaSeconds") is double seconds && seconds is >=0 and <8640000 ?
                $"{(int)seconds/60:00}:{(int)seconds%60:00}":"—";
        }
    }
}
