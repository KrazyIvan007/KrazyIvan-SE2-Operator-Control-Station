using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

// The session tick is the only clock. Duplicate frames never move the plot or advance the time.
internal sealed class PlayerLiveStatus : StackPanel
{
    private static readonly Brush Ice=ColorBrush("#7CDFFF"), Green=ColorBrush("#74E7BB"), Muted=ColorBrush("#B2C9DE"),
        Gold=ColorBrush("#FFCD70"), Violet=ColorBrush("#C2B5FF"), White=ColorBrush("#F2F9FF"), Rail=ColorBrush("#30475E");
    private readonly TextBlock state=Label(12),location=Label(15),equipment=Label(14),rounds=Label(16,Ice);
    private readonly TextBlock time=Label(21),total=Label(21),gravity=Label(21);
    private readonly TextBlock[] controls=[Label(15),Label(15),Label(15),Label(15)];
    private readonly TextBlock speed=Label(20),altitude=Label(20);
    private readonly Trend motion=new(Ice),height=new(Violet);
    private readonly Meter[] bars=[new("Health",Green),new("Oxygen",Ice),new("Hydrogen",Violet),new("Suit energy",Gold)];
    private readonly Meter foot=new("On foot",Ice),zero=new("Zero gravity",Violet);
    private string context="";
    private long tick;
    private bool live;
    private static TextBlock Label(double size,Brush? color=null,string text="")=>new(){FontSize=size,Text=text,Foreground=color??White,
        FontWeight=size>=14?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    private static Border Card(UIElement child)=>new(){Child=child,Margin=new Thickness(0,0,8,8),Padding=new Thickness(12,9,12,10),
        CornerRadius=new CornerRadius(6),Background=ColorBrush("#162638"),BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#284159")};
    private static StackPanel Pair(string caption,TextBlock readout)
    {
        var p=new StackPanel(); p.Children.Add(Label(12,Muted,caption)); p.Children.Add(readout); return p;
    }

    private sealed class Meter : StackPanel
    {
        private readonly TextBlock value=Label(14);
        private readonly Border fill=new(){CornerRadius=new CornerRadius(3)};
        private readonly Brush color;
        internal Meter(string title,Brush ink)
        {
            color=ink;
            Margin=new Thickness(5,3,11,5);
            var row=new DockPanel();
            DockPanel.SetDock(value,Dock.Right); row.Children.Add(value);
            row.Children.Add(Label(13,White,title)); Children.Add(row);
            var rail=new Border {Background=Rail,CornerRadius=new CornerRadius(3),Height=6,Margin=new Thickness(0,5,0,0),Child=fill};
            fill.RenderTransformOrigin=new System.Windows.Point(0,.5); fill.RenderTransform=new ScaleTransform(0,1);
            Children.Add(rail);
        }
        internal void Set(double? ratio,bool warn=true)
        {
            double n=Math.Clamp(ratio??0,0,1);
            value.Text=ratio.HasValue?$"{100*n:0.#}%":"—";
            fill.Background=value.Foreground=ratio==null?Muted:warn && n<.2?Brushes.Salmon:color;
            ((ScaleTransform)fill.RenderTransform).ScaleX=n;
        }
    }

    private sealed class Trend(Brush color) : FrameworkElement
    {
        private readonly Queue<(long T,double? Value)> samples=new();
        private readonly Pen stroke=new(color,1.7),grid=new(Rail,1);
        internal void Push(long t,double? value,bool reset)
        {
            if(reset) samples.Clear();
            while(samples.Count>0 && (t-samples.Peek().T>30000 || samples.Count>=360)) samples.Dequeue();
            samples.Enqueue((t,value));
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight-4;
            if(w<1 || h<1 || samples.Count==0) return;
            foreach(double y in new[]{2,h/2+2,h+2}) dc.DrawLine(grid,new(0,y),new(w,y));
            var last=samples.Last().T;
            double min=samples.Min(s=>s.Value)??0,max=samples.Max(s=>s.Value)??0;
            System.Windows.Point? previous=null;
            foreach(var (t,v) in samples)
            {
                if (v==null) {previous=null;continue;}
                var p=new System.Windows.Point(w*(1-(last-t)/30000d),2+h*(.5-(v.Value-(max+min)*.5)/Math.Max(1,max-min)));
                if(previous is { } start) dc.DrawLine(stroke,start,p);
                previous=p;
            }
            if(previous.HasValue) dc.DrawEllipse(color,null,previous.Value,3,3);
            ToolTip=$"Last 30 s   ·   Low {min:0.##}   High {max:0.##}";
        }
    }

    internal PlayerLiveStatus()
    {
        var title=new DockPanel {Margin=new Thickness(0,0,10,10)};
        DockPanel.SetDock(state,Dock.Right); title.Children.Add(state); title.Children.Add(location); Children.Add(title);
        var clocks=new UniformGrid {Columns=3};
        foreach(var item in new[]{Pair("CURRENT SESSION",time),Pair("SAVE TOTAL  ·  OCS",total),Pair("LOCAL GRAVITY",gravity)})
            clocks.Children.Add(Card(item));
        Children.Add(clocks);
        var suit=new UniformGrid {Columns=2};
        foreach(var b in bars) suit.Children.Add(b);
        Children.Add(Card(suit));
        var switches=new UniformGrid {Columns=4};
        int i=0;
        foreach(var label in new[]{"Jetpack","Jetpack dampeners","Suit radio","Headlights"})
            switches.Children.Add(Pair(label,controls[i++]));
        Children.Add(Card(switches));
        var tool=new DockPanel(); DockPanel.SetDock(rounds,Dock.Right); tool.Children.Add(rounds); tool.Children.Add(equipment);
        Children.Add(Card(tool));
        var charts=new UniformGrid {Columns=2};
        foreach(var (caption,number,plot) in new[]{("SPEED   /   30 s",speed,motion),("ABOVE GROUND   /   30 s",altitude,height)})
        {
            var box=Pair(caption,number); plot.Height=42;plot.Margin=new Thickness(0,6,3,0);box.Children.Add(plot);
            charts.Children.Add(Card(box));
        }
        Children.Add(charts);
        Children.Add(Label(12,Muted,"SHARE OF TRACKED SAVE TIME"));
        var share=new UniformGrid {Columns=2,Margin=new Thickness(0,2,0,8)};
        share.Children.Add(foot); share.Children.Add(zero); Children.Add(share);
        Update(null,null,"",false);
    }
    private static string Timer(double? seconds)
    {
        if(seconds==null) return "—";
        var span=TimeSpan.FromSeconds(seconds.Value);
        return $"{(long)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
    }
    internal void Update(JsonElement? player,PlayerHistory.Activity? activity,string world,bool fresh)
    {
        var now=(long)Number(player,"Sample");
        string key=world+"/"+String(player,"Identity")+"/"+String(player,"Grid");
        bool valid=fresh && activity!=null && player!=null;
        if (now==tick && key==context && valid==live && state.Text!="") return;
        bool reset=!valid || !live || key!=context || now<=tick || now-tick>3000;
        tick=now; context=key; live=valid;
        var data=valid?Member(player,"Vitals"):null;
        var save=activity?.Seconds.GetValueOrDefault("Save");
        time.Text=Timer(activity?.Sessions.LastOrDefault()?.Seconds);total.Text=Timer(save);
        foot.Set(save>0?activity!.Seconds.GetValueOrDefault("On foot")/save:null,false);
        zero.Set(save>0?activity!.Seconds.GetValueOrDefault("Zero gravity")/save:null,false);
        state.Text=valid?"●  LIVE":"●  WAITING FOR SE2";
        state.Foreground=valid?Green:Gold;
        static string Display(JsonElement? obj,string field)=>String(obj,field) is { Length:>0 } text?text:"—";
        string life=Member(player,"Alive")?.ValueKind switch {JsonValueKind.False=>"Down",JsonValueKind.True=>"Alive",_=>"—"};
        string place=Member(player,"OnFoot")?.ValueKind==JsonValueKind.True?"On foot":Display(player,"Grid");
        location.Text=valid?$"{Display(player,"SaveName")}   /   {place}   ·   {life}":"Waiting for fresh player telemetry";
        gravity.Text=OptionalNumber(data,"Gravity") is { } g?$"{g:0.000} g":"—";
        int i=0;
        foreach(var field in new[]{"Health","Oxygen","Hydrogen","Energy"}) bars[i++].Set(OptionalNumber(data,field));
        i=0;
        foreach(var field in new[]{"Jetpack","Dampeners","Radio","Light"})
        {
            string s=Member(data,field)?.ValueKind switch {JsonValueKind.True=>"On",JsonValueKind.False=>"Off",_=>Display(data,field)};
            var text=controls[i++]; text.Text=s; text.Foreground=s=="On"?Green:s=="Relative"?Ice:Muted;
        }
        controls[2].ToolTip=OptionalNumber(data,"AntennaMeters") is { } range?$"Rated range {range:0} m":null;
        equipment.Text="Equipped    "+Display(data,"Equipment");
        rounds.Text=Member(data,"Unlimited")?.ValueKind==JsonValueKind.True?"Unlimited ammo":
            OptionalNumber(data,"Ammo") is { } ammo?$"{ammo:0} / {Display(data,"Magazine")} rounds":"";
        if (Member(data,"Reloading")?.ValueKind==JsonValueKind.True) rounds.Text="Reloading   "+rounds.Text;
        var v=OptionalNumber(data,"Speed");
        var h=valid?OptionalNumber(player,"AltitudeAgl"):null;
        speed.Text=v.HasValue?$"{v:0.0} m/s":"—";
        altitude.Text=h.HasValue?$"{h:0.0} m":"—";
        motion.Push(now,v,reset);
        height.Push(now,h,reset);
    }
    internal static void Check(Action<Window> render)
    {
        var view=new PlayerLiveStatus {Margin=new Thickness(14)};
        var w=new Window {Content=view,Width=700,Height=610,Title="Player Management · Live Status",Background=ColorBrush("#101722"),
            ShowActivated=false,ShowInTaskbar=false,Left=-3300,Top=20,WindowStartupLocation=WindowStartupLocation.Manual};
        try
        {
            var activity=new PlayerHistory.Activity { Sessions=[new(DateTimeOffset.Now){Seconds=1347}],Seconds=new(){{"Save",97558},{"On foot",18730},{"Zero gravity",35174}} };
            JsonElement frame=default;
            for(int i=0;i<=120;i++)
            {
                frame=JsonSerializer.SerializeToElement(new {Sample=1000+i*250,SaveName="Kemik base",Identity="test",OnFoot=true,Alive=true,
                    AltitudeAgl=131+i/4d+4*Math.Cos(i/7d),Vitals=new {Health=.96,Oxygen=.71,Hydrogen=.38,Energy=.89,Radio=true,
                    Jetpack=true,Dampeners="Relative",Light=false,Speed=10+6*Math.Sin(i/10d)+1.2*Math.Sin(i/3d),Gravity=.824,Equipment="Rifle",Ammo=17,Magazine=30}});
                view.Update(frame,activity,"world",true);
            }
            w.Show(); w.UpdateLayout();render(w);
            if(view.total.Text!="27:05:58" || view.time.Text!="00:22:27" || !view.rounds.Text.Contains("17 / 30") || view.controls[1].Text!="Relative")
                throw new InvalidDataException("Player status or timers failed");
            view.Update(frame,activity,"world",false);
            if(view.live || view.rounds.Text!="" || view.speed.Text!="—" || view.controls[2].Text!="—") throw new InvalidDataException("Stale telemetry retained");
        }
        finally { w.Close(); }
    }
}
