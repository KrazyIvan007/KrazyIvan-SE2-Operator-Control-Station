using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private static void AddHeading(DockPanel parent,string title)
    {
        string icon=title switch
        {
            "Radar" or "FPS Radar"=>"Radar", "Topo Radar"=>"Orbit","Docking View"=>"Docking",
            "Landing Assist" or "Landing View"=>"Landing gear","Player data"=>"Cockpit",
            "Systems"=>"Battery","Flight data"=>"Speed limiter","Autopilot"=>"Autopilot",
            "OCS tools"=>"Tools","Button Panel"=>"Settings","Damage"=>"Brake",_=>"Cargo"
        };
        parent.Children.Add(new Border { Margin=new Thickness(11,0,9,0),Child=PanelIcon.Find(icon).Draw(18,Accent),
            VerticalAlignment=VerticalAlignment.Center });
        parent.Children.Add(new TextBlock { Text=title=="Damage" ? "DAMAGE / GRID INTEGRITY" : title.ToUpperInvariant(),FontFamily=new FontFamily("Bahnschrift"),
            FontWeight=FontWeights.SemiBold,FontSize=15,Foreground=Ink,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis });
    }

    private void AddBridge(DockPanel content,string title,int index)
    {
        var instrument=new BridgeInstrument(this,title,index);
        bridgePanels.Add(instrument);
        content.Children.Add(instrument);
    }

    // Each part can also be placed on a custom tab. The common telemetry dispatcher
    // supplies one frame for all visible readers, including any independent MFDs.
    private sealed partial class BridgeInstrument : Decorator, IDisposable
    {
        private static readonly Brush Green=ColorBrush("#65E6B5"),Track=ColorBrush("#203747"),
            Soft=ColorBrush("#A9C4D9"),Paper=ColorBrush("#EDF7FF"),Night=ColorBrush("#0B1927"),
            Rim=ColorBrush("#264052"),Glow=ColorBrush("#65E4FC");
        private static readonly FontFamily DisplayFont=new("Bahnschrift");
        private readonly ScaleTransform transform=new();
        private readonly FlightPanelWindow host;
        private readonly double minWidth,minHeight;
        private readonly Action<JsonElement?,JsonElement?,int> update;
        private readonly List<Action> cleanup=[];
        internal readonly string[] Pages;
        internal static bool Supports(string name)=>name is "3D ship" or "Flight & controls" or "Resources & route";

        internal BridgeInstrument(FlightPanelWindow host,string title,int slot)
        {
            this.host=host;
            ClipToBounds=true;
            if(title=="3D ship")
            {
                Pages=["3D ship","Damage","Systems"];
                minWidth=308; minHeight=396;
                Child=Ship(); update=ReadHull;
            }
            else if(title=="Flight & controls")
            {
                Pages=["Flight data","Systems","Bridge controls"];
                minWidth=388; minHeight=393;
                Child=Pair(Flight(),Controls(slot)); update=ReadControls;
            }
            else
            {
                Pages=["Systems","Cargo","Bridge resources"];
                minWidth=261; minHeight=394;
                Child=Pair(ResourceCard(),Route()); update=ReadRoute;
            }
            Child.RenderTransform=transform;
        }

        public void Dispose()
        {
            foreach(var stop in cleanup) stop();
            cleanup.Clear();
        }
        internal void Update(JsonElement? data,JsonElement? report,int limit) => update(data,report,limit);
        private double Scale(Size s)=>Math.Min(1.72,Math.Min(s.Width/minWidth,Math.Min(s.Height/minHeight,
            Math.Max(1,Math.Min(s.Height/531,s.Width/(minWidth*1.16))))));
        protected override Size MeasureOverride(Size size)
        {
            if (!double.IsFinite(size.Width) || !double.IsFinite(size.Height)) size=new(minWidth,minHeight);
            double k=Math.Max(.001,Scale(size));
            Child.Measure(new Size(size.Width/k,size.Height/k));
            return size;
        }
        protected override Size ArrangeOverride(Size size)
        {
            double k=Math.Max(.001,Scale(size));
            transform.ScaleX=transform.ScaleY=k;
            Child.Arrange(new Rect(0,0,size.Width/k,size.Height/k));
            return size;
        }

        private static Grid Pair(UIElement top,UIElement bottom)
        {
            var pair=new Grid {Background=ColorBrush("#040C14")};
            pair.RowDefinitions.Add(new());
            pair.RowDefinitions.Add(new() { Height=new GridLength(7) });
            pair.RowDefinitions.Add(new());
            Grid.SetRow(bottom,2);
            pair.Children.Add(top); pair.Children.Add(bottom);
            return pair;
        }
        private static TextBlock Txt(string value="",double size=14,Brush? color=null,bool display=false) =>
            new() { Text=value, FontSize=size,Foreground=color??Paper,FontFamily=display?DisplayFont:new FontFamily("Segoe UI"),
                FontWeight=display ? FontWeights.SemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center };
        private static TextBlock Caption(string value)=>Txt(value.ToUpperInvariant(),11.5,Soft,true);
        private static void Docked(DockPanel panel,UIElement child,Dock side=Dock.Top)
        {
            DockPanel.SetDock(child,side);
            panel.Children.Add(child);
        }
        private static Border Card(string name,string icon,out DockPanel body,FrameworkElement? end=null)
        {
            body=new DockPanel {Margin=new Thickness(12,9,12,10)};
            var heading=new DockPanel {MinHeight=23,Margin=new Thickness(0,0,0,5)};
            if(end!=null) Docked(heading,end,Dock.Right);
            Docked(heading,new Border { Child=PanelIcon.Find(icon).Draw(17,Glow),Margin=new Thickness(0,0,8,0),
                VerticalAlignment=VerticalAlignment.Center },Dock.Left);
            heading.Children.Add(Txt(name.ToUpperInvariant(),14,Paper,true));
            Docked(body,heading);
            return new Border { Background=Night,BorderBrush=Rim,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(6),Child=body,ClipToBounds=true };
        }
        private static StackPanel Stack(params UIElement[] children)
        {
            var p=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            foreach(var child in children) p.Children.Add(child);
            return p;
        }
        private static UniformGrid Row(params UIElement[] children)
        {
            var p=new UniformGrid {Rows=1};
            foreach(var child in children) p.Children.Add(child);
            return p;
        }
        private Button Small(string text,Action click)
        {
            var b=host.ActionButton(text,click);
            b.MinHeight=34; b.MinWidth=0;b.Padding=new Thickness(8,3,8,3);
            b.FontSize=13;b.Margin=new Thickness(1);
            return b;
        }
        private static string MeasureValue(double? x,string format,string unit="")=>x?.ToString(format) is { } n ? n+unit : "—";
        private static JsonElement SystemRow(JsonElement? data,string name)=>
            Items(Member(data,"Systems")).FirstOrDefault(i=>String(i,"Name")==name);
    }
}
