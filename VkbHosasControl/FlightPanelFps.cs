using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class MfdCoordinator
{
    private FpsRadarWindow? panelFeed;
    private static EngineerModel PanelEngineer => (Application.Current?.MainWindow as MainWindow)?.SelectedEngineer ?? default;
    internal FpsRadarWindow.PanelView PanelRadar(bool preview) => new(fpsSettings,PanelEngineer,preview);

    // Only one reader follows fps-radar.json. When the standalone view is
    // closed, paused for orbit, hidden or minimized the panel can take over.
    private void SyncFlightRadar()
    {
        if (flightPanelWindow==null && panelFeed==null) return;
        int? pid=!IsSelfCheck && flightPanelWindow?.WantsFpsRadar==true ? connectedTelemetryProcess : null;
        var shared=fpsRadar is {Streaming:true} && fpsRadar.TelemetryProcess==pid ? fpsRadar : null;
        if (panelFeed!=null && (panelFeed.TelemetryProcess!=pid || shared!=null))
        {
            panelFeed.TelemetryProcess=null;
            panelFeed.Close();
            panelFeed=null;
        }
        if (pid!=null && shared==null)
            panelFeed??=FpsRadarWindow.ReadForPanel(fpsSettings,Path.GetDirectoryName(telemetryPath)!,pid.Value);
        flightPanelWindow?.BindRadar(pid!=null ? shared ?? panelFeed : null,PanelEngineer);
    }
}

internal sealed partial class FpsRadarWindow
{
    private bool panelReader;
    internal static FpsRadarWindow ReadForPanel(FpsSettings settings,string directory,int pid)
    {
        var feed=new FpsRadarWindow(settings,directory,()=>{},()=>{},()=>{})
            { panelReader=true,TelemetryProcess=pid };
        feed.StartReader();
        feed.ReadFrame();
        return feed;
    }

    // Reuse the same geometry, faction restrictions and marker renderer.
    // The panel camera is independent and cannot edit the standalone view.
    internal sealed class PanelView : DockPanel
    {
        private readonly RadarCanvas view;
        private readonly TextBlock legend=new() { Margin=new Thickness(9,3,6,5),Foreground=Muted,FontSize=12,
            TextTrimming=TextTrimming.CharacterEllipsis };
        private FpsRadarWindow? source;
        private RadarSample? shown;
        internal FpsRadarWindow? Source
        {
            set
            {
                if (ReferenceEquals(source,value)) return;
                if (source!=null) CompositionTarget.Rendering-=RenderFrame;
                source=value;
                if (source!=null) CompositionTarget.Rendering+=RenderFrame;
                Show(null);
            }
        }

        internal PanelView(FpsSettings settings,EngineerModel engineer,bool preview)
        {
            ClipToBounds=true;
            SetDock(legend,Dock.Bottom);
            Children.Add(legend);
            var camera=preview ? new FpsSettings {Range=10,Camera=new(.36,.66,1.16)} : settings;
            view=new RadarCanvas(camera) { Engineer=engineer,ClipToBounds=true };
            view.RefreshColors();
            view.Reset();
            Children.Add(view);
            if (preview)
            {
                static RadarBlock Box(string kind,double x,double y,double w,double d,double h,bool damage=false) =>
                    new(kind,Enumerable.Range(0,8).Select(i=>new RadarPoint(x+(i&1)*w,y-((i>>2)&1)*d,
                        ((i>>1)&1)*h-.12)).ToArray(),false,damage);
                Show(new RadarSample(0,DateTimeOffset.UtcNow,10,false,[],
                    [Box("",-8,7,16,15,.1),Box("",-8,7,7,.3,4),Box("",1,7,7,.3,4),
                    Box("Assemblers",-6,4,2,2,3),Box("Refineries",2,5,3,3,3.5),
                    Box("Doors",-1,7,2,.3,2.5),Box("",-3,1,1.5,1.5,1.5,true)],
                    Conveyors:[new(new(-4,3,1.2),new(2,3,1.2),.26,false),
                        new(new(-5,-2,.6),new(-1,-2,.6),.31,true)]));
            }
            else Show(null);
        }

        internal void Pilot(EngineerModel model,double? oxygen)
        {
            int level=OxygenLevel(oxygen);
            if (view.Engineer==model && view.Oxygen==level) return;
            view.Engineer=model;
            view.Oxygen=level;
            view.InvalidateVisual();
        }

        private void RenderFrame(object? sender, EventArgs args)
        {
            var next=source?.sample;
            if (next?.Seated==true || next?.ProcessId!=source?.TelemetryProcess) next=null;
            if (!ReferenceEquals(next,shown)) Show(next);
            view.RefreshAnimation();
        }

        private void Show(RadarSample? next)
        {
            shown=next;
            view.AcceptFrame(next);
            string text=next==null ? "Waiting for FPS Radar" : $"{next.Range} m   ·   Drag to orbit   ·   Right-drag to pan   ·   Scroll to zoom";
            if (legend.Text!=text) legend.Text=text;
        }
    }
}

internal partial class FlightPanelWindow
{
    private readonly List<FpsRadarWindow.PanelView> footRadars=[];
    private readonly List<FlightPlayerData> playerTiles=[];

    internal void BindRadar(FpsRadarWindow? source,EngineerModel engineer)
    {
        if (Samples) return;
        foreach (var radar in footRadars)
        {
            radar.Source=source;
            radar.Pilot(engineer,OptionalNumber(Member(Member(frame,"Player"),"Vitals"),"Oxygen"));
        }
    }

    private void UpdatePlayer()
    {
        foreach (var tile in playerTiles) tile.Update(playerFresh ? Member(frame,"Player") : null);
    }
}

internal sealed class FlightPlayerData : Viewbox
{
    private readonly TextBlock speed=Text(24), gravity=Text(24), item=Text(15), ammo=Text(15);
    private readonly TextBlock[] readings=new TextBlock[4], switches=new TextBlock[4];
    private readonly Border[] levels=new Border[4];
    private static TextBlock Text(double size,string title="") => new() { Text=title, FontSize=size,Foreground=Ink,
        FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis };
    internal FlightPlayerData()
    {
        Margin=new Thickness(12);
        var body=new StackPanel { Width=400 };
        Child=body;
        var figures=new UniformGrid {Columns=2};
        body.Children.Add(figures);
        void Figure(string name,TextBlock value)
        {
            var box=new StackPanel();
            var title=Text(12,name);
            title.Foreground=Muted;
            box.Children.Add(title);
            box.Children.Add(value);
            figures.Children.Add(box);
        }
        Figure("SPEED",speed);
        Figure("GRAVITY",gravity);
        string[] headings=["Health","Oxygen","Hydrogen","Suit energy"];
        string[] colors=["#76EDBA","#74DDFF","#BDACFF","#FFCB70"];
        for(int i=0;i<4;i++)
        {
            var row=new DockPanel { Margin=new Thickness(0,12,0,0) };
            var name=Text(14,headings[i]);
            name.Width=93;
            row.Children.Add(name);
            var value=readings[i]=Text(14);
            value.Width=64;
            value.TextAlignment=TextAlignment.Right;
            SetDockRight(row,value);
            levels[i]=new Border { CornerRadius=new CornerRadius(4), Background=ColorBrush(colors[i]),
                RenderTransform=new ScaleTransform(0,1) };
            row.Children.Add(new Border { Height=8,Background=ColorBrush("#29435C"),CornerRadius=new CornerRadius(4),Child=levels[i] });
            body.Children.Add(row);
        }
        var controls=new UniformGrid { Columns=4,Margin=new Thickness(0,18,0,14) };
        body.Children.Add(controls);
        int index=0;
        foreach(string label in new[]{"Jetpack","Dampeners","Radio","Light"})
        {
            var cell=new StackPanel();
            var caption=Text(13,label);
            caption.Foreground=Muted;
            cell.Children.Add(caption);
            cell.Children.Add(switches[index++]=Text(15));
            controls.Children.Add(cell);
        }
        var tool=new DockPanel();
        SetDockRight(tool,ammo);
        tool.Children.Add(item);
        body.Children.Add(tool);
        Update(null);
        static void SetDockRight(DockPanel row,TextBlock value)
        {
            DockPanel.SetDock(value,Dock.Right);
            row.Children.Add(value);
        }
    }
    internal void Update(JsonElement? player)
    {
        var vitals=Member(player,"Vitals");
        speed.Text=OptionalNumber(vitals,"Speed") is { } v ? $"{v:0.0} m/s" : "—";
        gravity.Text=OptionalNumber(vitals,"Gravity") is { } g ? $"{g:0.00} g" : "—";
        int i=0;
        foreach(var key in new[]{"Health","Oxygen","Hydrogen","Energy"})
        {
            var ratio=OptionalNumber(vitals,key);
            readings[i].Text=ratio.HasValue ? $"{ratio.Value:P0}" : "—";
            readings[i].Foreground=ratio is < .2 ? Brushes.Salmon : Ink;
            ((ScaleTransform)levels[i++].RenderTransform).ScaleX=Math.Clamp(ratio??0,0,1);
        }
        i=0;
        foreach(var field in new[]{"Jetpack","Dampeners","Radio","Light"})
        {
            var label=Member(vitals,field)?.ValueKind switch {
                JsonValueKind.True=>"On", JsonValueKind.False=>"Off", JsonValueKind.String=>String(vitals,field), _=>"—" };
            switches[i].Text=label;
            switches[i++].Foreground=label=="On" ? ColorBrush("#76EDBA") : label=="Relative" ? Accent : Muted;
        }
        item.Text=String(vitals,"Equipment") is {Length:>0} name ? name : vitals==null ? "Waiting for player data" : "Hands free";
        ammo.Text=Bool(vitals,"Unlimited")==true ? "Unlimited ammo" :
            OptionalNumber(vitals,"Ammo") is { } rounds ? $"{rounds:0} / {OptionalNumber(vitals,"Magazine"):0} rounds" : "";
        if (Bool(vitals,"Reloading")==true) ammo.Text="Reloading  "+ammo.Text;
    }
}
