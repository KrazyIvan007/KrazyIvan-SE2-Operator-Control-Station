using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SE2VkbHosas;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private sealed partial class BridgeInstrument
    {
        private static readonly Brush OnFill=ColorBrush("#10312F"),OnBorder=ColorBrush("#2A7068"),
            OffFill=ColorBrush("#112639"),OffBorder=ColorBrush("#345570"),WarningFill=ColorBrush("#302619");
        private readonly List<Action<JsonElement?>> readSwitches=[];
        private BridgeDial gauge=null!;
        private TextBlock altitude=null!,gravity=null!,pitch=null!,braking=null!,bank=null!,motion=null!;
        private UIElement Flight()
        {
            var card=Card("Flight instruments","Ship",out var body,motion=Txt("",11,Green,true));
            var metrics=new UniformGrid {Columns=2,Rows=2};
            void Metric(string title,out TextBlock number,TextBlock note)
            {
                var stack=Stack(Caption(title),number=Txt("",23,Paper,true),note);
                number.Margin=new Thickness(0,3,0,0);
                metrics.Children.Add(new Border {BorderBrush=Rim,BorderThickness=new Thickness(1,metrics.Children.Count>=2?1:0,0,0),
                    Padding=new Thickness(9,1,0,1),Child=stack});
            }
            Metric("Altitude",out altitude,Txt("Above ground",12,Soft));
            Metric("Gravity",out gravity,Txt("Local gravity",12,Soft));
            Metric("Pitch",out pitch,bank=Txt("",12,Soft));
            Metric("Braking",out braking,Txt("Stopping distance",12,Soft));
            var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=new GridLength(1.12,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
            row.Children.Add(gauge=new BridgeDial());
            Grid.SetColumn(metrics,1);row.Children.Add(metrics);body.Children.Add(row);
            return card;
        }
        private UIElement Controls(int index)
        {
            var keys=host.Selected.Buttons[index];
            var choices=PanelAction.Catalog(Application.Current.MainWindow as MainWindow).DistinctBy(a=>a.Token).ToArray();
            bool editing=host.draft!=null;
            void Configure(int pos)
            {
                if(!editing || host.draft==null) return;
                if(new PanelKeyEditor(host,choices,keys,pos).ShowDialog()==true) host.Rebuild();
            }
            void EditButtons()
            {
                void Begin(FlightPanelWindow editor)
                {
                    if(editor.draft!=null) return;
                    var tab=editor.layout.Tabs.Find(t=>t.Id==host.Selected.Id);
                    if(tab==null) return;
                    editor.SelectTab(tab);
                    editor.EditClick(editor,new());
                    editor.StatusLine("Choose a ship button to edit it. Save the design, then use Options to add a new copy to your profile.");
                }
                if(host.emulate) Begin(host);
                else host.TryLibrary(()=>{
                    host.ShowCustomizer();
                    if(host.customizer is { } editor) Begin(editor);
                });
            }
            var extra=editing?Small("+ Add button",()=>Configure(keys.Count)):Small("Edit buttons",EditButtons);
            extra.IsEnabled=!editing || keys.Count<24;
            extra.Background=Brushes.Transparent;
            extra.Foreground=Glow;
            extra.BorderThickness=new Thickness(0);
            extra.Padding=new Thickness(3,1,3,1);
            extra.FontSize=12;
            extra.MinHeight=26;
            var card=Card("Ship controls","Settings",out var body,extra);
            if(keys.Count==0)
            {
                body.Children.Add(Txt(editing?"Add a button to choose a control":"No controls assigned",13,Soft));
                return card;
            }
            var pad=new UniformGrid { Columns=3,Rows=(keys.Count+2)/3 };
            if(keys.Count>6)
            {
                pad.MinHeight=pad.Rows*86;
                body.Children.Add(new ScrollViewer { Content=pad,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly });
            }
            else body.Children.Add(pad);
            for(int n=0;n<keys.Count;n++)
            {
                int pos=n;
                var key=keys[pos];
                var action=choices.FirstOrDefault(a=>a.Token==key.Token);
                var title=Txt(key.Label,14,Paper,true);
                var state=Txt("",11,Soft,true);
                title.TextAlignment=state.TextAlignment=TextAlignment.Center;
                title.Margin=new Thickness(0,3,0,0);
                var slot=new Border { Height=22,Child=PanelIcon.Find(key.Icon).Draw(21,Soft),HorizontalAlignment=HorizontalAlignment.Center };
                var face=Stack(slot,title,state);
                face.MaxWidth=150;
                var b=new PanelButton { Style=(Style)host.FindResource("Touch"),Margin=new Thickness(3),
                    Padding=new Thickness(2),Content=face,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    ToolTip=editing?"Edit "+key.Label:action?.Label??"Action unavailable" };
                System.Windows.Automation.AutomationProperties.SetName(b,key.Label);
                if(editing) b.Click+=(_,_)=>Configure(pos);
                else if(host.Samples) b.IsHitTestVisible=b.Focusable=false;
                else if(action!=null)
                {
                    if(key.Hold && action.Holdable)
                        b.PressChanged=down=>{ if(down) host.PressPanelKey(b,key,action);
                            else if(host.heldButton==b) host.ReleasePanelKey(); };
                    else b.Click+=(_,_)=>host.PressPanelKey(b,key,action);
                }
                string? previous=null;
                readSwitches.Add(data=>
                {
                    var switches=Member(data,"BridgeControls");
                    string status=key.Token switch
                    {
                        "ShipThrustersToggle" or "ShipThrustersOn" or "ShipThrustersOff"=>String(switches,"Thrusters"),
                        "Lights"=>String(switches,"Lights"),
                        "ToggleLandingGear"=>String(switches,"Gear"),
                        "ToggleGearAutoLock"=>String(switches,"AutoLock"),
                        "Dampeners"=>host.Samples?"On":String(SystemRow(data,"Dampeners"),"Detail"),
                        "ToggleSpeedLimit"=>Bool(data,"SpeedLimitEnabled") switch {true=>"On",false=>"Off",_=>""},
                        _=>key.Hold?"Hold":"Tap"
                    };
                    bool restricted=ShipControls.Labels.ContainsKey(key.Token) && Bool(data,"GuestFlight")==true;
                    if (restricted) status="Host only";
                    else if(action==null) status="Unavailable";
                    bool blocked=restricted || action==null || status=="None fitted";
                    b.IsEnabled=editing || !blocked;
                    if(blocked && host.heldButton==b) host.ReleasePanelKey();
                    if(status==previous) return;
                    previous=status;
                    bool on=status is "On" or "Locked" or "Relative";
                    state.Text=editing?"EDIT":status==""?"—":status.ToUpperInvariant();
                    state.Foreground=on?Green:status=="Mixed"?Amber:Soft;
                    slot.Child=PanelIcon.Find(key.Icon).Draw(21,state.Foreground);
                    b.Background=on?OnFill:OffFill;
                    b.BorderBrush=on?OnBorder:OffBorder;
                });
                pad.Children.Add(b);
            }
            return card;
        }

        private void ReadControls(JsonElement? data,JsonElement? flight,int max)
        {
            var info=Member(Member(data,"Details"),"Flight");
            var attitude=Member(data,"BridgeFlight");
            double? speed=OptionalNumber(data,"FlightSpeed");
            gauge.Read(speed,max);
            motion.Text=speed switch {null=>"",<.1=>"STOPPED",_=>"IN FLIGHT"};
            altitude.Text=MeasureValue(OptionalNumber(attitude,"Altitude")??OptionalNumber(Member(data,"Radar"),"AltitudeAgl"),"N0"," m");
            gravity.Text=MeasureValue(OptionalNumber(info,"GravityG")??OptionalNumber(attitude,"GravityG"),"0.00"," g");
            pitch.Text=MeasureValue(OptionalNumber(attitude,"PitchDegrees"),"+0.0;-0.0;0.0","°");
            bank.Text=OptionalNumber(attitude,"BankDegrees") is double roll ? $"Bank  {Math.Abs(roll):0.0}° {(roll<0?"L":roll>0?"R":"")}" : "Bank  —";
            braking.Text=OptionalNumber(info,"StopMeters") is double stop?Distance(stop):"—";
            foreach(var read in readSwitches) read(data);
        }

        private sealed class BridgeDial : FrameworkElement
        {
            private double? speed;
            private int limit;
            internal void Read(double? value,int max)
            {
                if(value==speed && max==limit) return;
                speed=value;limit=max;InvalidateVisual();
            }
            protected override void OnRender(DrawingContext dc)
            {
                double r=Math.Min(ActualWidth,ActualHeight)*.425;
                if(r<15) return;
                var center=new System.Windows.Point(ActualWidth/2,ActualHeight*.49);
                var bright=new Pen(Glow,r*.078);var dim=new Pen(Track,r*.078);
                bright.StartLineCap=bright.EndLineCap=dim.StartLineCap=dim.EndLineCap=PenLineCap.Round;
                var tick=new Pen(Soft,1);
                for(int i=0;i<120;i++)
                {
                    System.Windows.Point At(double offset,double radius)
                    {
                        var a=(-135+(i+offset)*2.25)*Math.PI/180;
                        return center+new Vector(Math.Sin(a),-Math.Cos(a))*r*radius;
                    }
                    dc.DrawLine(speed>i*2.5?bright:dim,At(0,1),At(1.04,1));
                    if(i%2==0) dc.DrawLine(tick,At(0,.90),At(0,i%10==0?.78:.84));
                }
                void Write(string label, double offset,double size,Brush color)
                {
                    var text=new FormattedText(label,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                        new Typeface(DisplayFont,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),
                        size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    dc.DrawText(text,new System.Windows.Point(center.X-text.Width/2,center.Y+r*offset-text.Height/2));
                }
                if(speed is double v)
                {
                    double angle=(-135+Math.Clamp(v,0,300)*.9)*Math.PI/180;
                    dc.DrawEllipse(Paper,null,center+new Vector(Math.Sin(angle),-Math.Cos(angle))*r,r*.054,r*.054);
                }
                Write(MeasureValue(speed,speed<10?"0.0":"0"),-.06,Math.Min(52,r*.52),Paper);
                Write("m/s",.29,Math.Clamp(r*.18,11,16),Soft);
                Write("AP MAX  "+limit,.61,Math.Clamp(r*.15,10,14),Glow);
            }
        }
    }
}
