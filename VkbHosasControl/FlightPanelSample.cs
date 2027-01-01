using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;
using Vertex = VkbHosasControl.GroundRadarView.Vertex;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private void Sample()
    {
        if (!Samples || !Running) return;
        double time=Environment.TickCount64*.001;
        var data=FlightPanelSample.Frame(time,Selected.Id,Selected.Tiles.Any(t=>t is "Damage" or "3D ship"));
        if (playerTiles.Count>0)
        {
            var player=JsonSerializer.SerializeToElement(new { OnFoot=true, Alive=true, Vitals=new {
                Health=.96,Oxygen=.81,Hydrogen=.67,Energy=.89,Jetpack=false,Dampeners="On",Radio=true,
                Light=false,Speed=2+.3*Math.Sin(time),Gravity=.68,Equipment="Rifle",Ammo=17,Magazine=30 } });
            foreach (var tile in playerTiles) tile.Update(player);
        }
        foreach (var dial in gauges) dial.Update(data);
        foreach (var instrument in bridgePanels) instrument.Update(data,FlightPanelSample.Course,300);
        foreach (var display in displays)
        {
            display.Refresh(data,"Connected");
            if (display.ShowingGroundRadar)
                display.ShowPanelSample(FlightPanelSample.Terrain);
        }
    }
}

internal static class FlightPanelSample
{
    internal static readonly JsonElement Course=JsonSerializer.SerializeToElement(new {
        SeatId="demo/1/seat",Active=true,Status="Following course",EtaSeconds=129,LegMeters=31850,
        Survey=new { X=31850,Y=0,Z=0 } });
    // One synthetic survey ship for the Customizer's Bridge and Damage instruments.
    // Use the same inclusive cell bounds as the live damage feed. Index 0 is the reported fault.
    internal static readonly JsonElement PreviewCells=BuildSurveyShip();
    private static JsonElement BuildSurveyShip()
    {
        var cells=new List<int>();
        void Box(int x,int y,int z,int dx,int dy,int dz,int state=1) =>
            cells.AddRange([x,y,z,x+dx-1,y+dy-1,z+dz-1,state]);
        Box(-19,-2,15,6,5,6,2);
        Box(13,-2,15,6,5,6);

        // Stepped bow, keel and raised cockpit.
        for(int z=-28;z<24;z+=2)
        {
            int w=Math.Min(8,3+(z+28)/3);
            int h=Math.Clamp((z+26)/3,1,5);
            Box(-w,-3,z,w*2,5,2);
            Box(1-w,2,z,w*2-2,h,2);
            Box(2-w,-4,z,w*2-4,1,2);
        }
        for(int z=-18;z<2;z+=2)
        {
            int w=Math.Min(5,2+(z+18)/4);
            int deck=2+Math.Clamp((z+26)/3,1,5);
            Box(-w,deck,z,w*2,Math.Min(4,(z+18)/2+1),2);
        }
        Box(-3,7,2,6,2,18);
        Box(-1,9,3,2,1,12);
        foreach(int side in new[]{-1,1})
        {
            void Wing(int x,int y,int z,int dx,int dy,int dz) =>
                Box(side<0?-x-dx:x,y,z,dx,dy,dz);
            // Swept wings, paired engine nacelles, outboard fins and aft nozzles.
            for(int z=-12;z<16;z+=2)
                Wing(8,-1,z,Math.Min(5,1+(z+12)/4),3,2);
            for(int z=-6;z<15;z+=3)
            {
                Wing(13,-2,z,6,5,3);
                Wing(14,3,z,4,1,3);
                Wing(14,-3,z,4,1,3);
                if(z>=0) Wing(19,0,z,1+z/3,2,3);
            }
            Wing(14,-1,-10,4,3,4);
            Wing(20,2,9,1,4,6);
            Wing(20,6,12,1,2,3);
            Wing(14,-1,21,4,3,2);
            Wing(1,-2,24,6,6,3);
            Wing(2,-1,27,4,4,2);
            for(int z=4;z<20;z+=3) Wing(4,7,z,2,1,2);
        }
        return JsonSerializer.SerializeToElement(cells);
    }

    internal static JsonElement Frame(double time,string tab,bool includeHull=true)
    {
        double wave=Math.Sin(time*.45);
        double speed=tab is "Docking" or "Radar" ? .38+wave*.12 : 246+wave*13;
        return JsonSerializer.SerializeToElement(new
        {
            Status="",Ship="Scout 01", SeatId="demo/1/seat", GridId="demo/1", WorldId="demo", SeatOccupied=true,
            Seat="Control Seat 2.5 m",BridgeFlight=new {PitchDegrees=3,BankDegrees=8,Altitude=135},
            Gps=new { WorldId="demo",CurrentPosition=new {X=0,Y=0,Z=0},Points=new[]{new {Id="demo-home",Visible=true,Name="Base Camp",X=31850,Y=0,Z=0}} },
            BridgeControls=new {Thrusters="On",Lights="Off",Gear="Unlocked",AutoLock="Off"},
            BridgeFaults=new[]{new {Index=0,Name="Port thruster",Integrity=74}},
            SpeedLimitEnabled=true, FlightSpeed=speed,
            Details=new { Flight=new { MassKg=43820, GravityG=.68, StopMeters=Math.Round(speed*speed/33,1),
                Status="Mass OK",LiftMarginPercent=42 }, Battery=new { TimeToEmptySeconds=5260 },
                Hydrogen=new { TimeToEmptySeconds=3800 }, Drills=new[] {
                    new { Name="Port drill", Running=true, Collecting=true }, new { Name="Starboard drill", Running=false, Collecting=false } } },
            Systems=new[] {
                new { Name="Hydrogen", Detail="76%  ·  3 tanks", Percent=76 },
                new { Name="Battery", Detail="84%  ·  4 batteries", Percent=84 },
                new { Name="Oxygen", Detail="93%  ·  2 tanks", Percent=93 }
            },
            Radar=new { Range=2000, SpeedMetersPerSecond=speed, InGravity=true, AltitudeAgl=135,
                Contacts=new object[] {
                    new { X=-.46,Y=.22,Z=.14,Relation="Friendly",Name="Docking Test 01",Static=true },
                    new { X=.41+wave*.07,Y=-.28,Z=-.04,Relation="Friendly",Name="Surveyor" },
                    new { X=.24,Y=.59,Z=.11,Relation="Neutral", Name="Relay" },
                    new { X=-.34,Y=-.52,Z=.09,Relation="Neutral", Kind="Ore",Name="Iron" },
                    new { X=.66,Y=.19,Z=.21,Relation="Neutral", Kind="Ore",Name="Nickel" }
                } },
            Landing=new { Complete=true,Nearest=new { Name="Parking Connector",Target="Dock 01",Distance=1.22+wave*.16,
                Ahead=1.2+wave*.16, Right=.095,Up=-.06,Pitch=1.2,Yaw=.4,Roll=-.5,Ready=false } },
            Blocks=PreviewCells.GetArrayLength()/7,Damaged=1,Missing=0,Damage=new[]{"Port thruster  ·  74% integrity"},
            HullCells=includeHull ? PreviewCells : (JsonElement?)null,
            Cargo=new { Used=1490,Capacity=2500,Ore=new[] {new{Name="Iron",Amount=900},new{Name="Nickel",Amount=590}},
                Containers=new[] { new { Name="Forward cargo",Kind="Cargo",Used=900,Capacity=1250,Location="Bay 1",Items=new[]{new{Name="Iron",Amount=900}} },
                    new { Name="Aft cargo",Kind="Cargo",Used=590,Capacity=1250,Location="Bay 2",Items=new[]{new{Name="Nickel",Amount=590}} } } },
            Connected=new { Grids=new[]{new {Name="Survey drone",ExtentMeters=8,Ownership="Friendly",Used=132,Capacity=420,IsStatic=false}} }
        });
    }

    internal static readonly GroundRadarView.Snapshot Terrain=BuildTerrain();

    private static GroundRadarView.Snapshot BuildTerrain()
    {
        static Vertex[] Box(double x,double y,double z,double w,double d,double h) =>
            Enumerable.Range(0,8).Select(i=>new Vertex(x+(i&1)*w,y+((i>>1)&1)*d,z+((i>>2)&1)*h)).ToArray();
        Vertex[] hull=Box(-.19,-.32,0,.38,.64,3);
        Vertex[] deck=Box(-.6,-.34,-3,.94,.78,1);
        var dock=new GroundRadarView.DockingSnapshot(20,
            [new(deck,[],DockingParts:[deck,Box(-.5,.2,-2,.15,.2,3),Box(.02,-.02,-2,.08,.08,.7)])],
            [hull,Box(-.27,-.1,0,.54,.32,1.8),Box(-.11,-.18,3,.22,.23,1.3)],hull,new(0,0,0),new(.06,.02,-1.3));
        var hills=Enumerable.Range(0,33*33).Select(i=>
        {
            double x=i%33-16,y=i/33-16;
            return (double?)(40*Math.Sin(x*.26)+29*Math.Cos((x+y)*.29)+9*Math.Sin(y*.68)-29);
        }).ToArray();
        return new(135,33,1000,hills,[new(.34,-.24,22,"Grid","Friendly","Dock 01","demo")],0,0,
            GroundElevation:0,PatchId:1,Docking:dock,Flight:new(3,2,.38,135,.68));
    }

    internal static FrameworkElement Route(bool docking)
    {
        var body=new StackPanel { Margin=new Thickness(16) };
        void Line(string text,Brush ink,double size) => body.Children.Add(Label(text,ink,size));
        Line(docking ? "RECEIVING GRID" : "DESTINATION",Accent,12);
        Line(docking ? "Docking Test 01" : "Base Camp",Ink,21);
        Line(docking ? "Docking Connector 01" : "31.85 km    /    ETA  02:09",Ink,16);
        Line(" ",Ink,9);
        Line("Maximum autopilot speed",Muted,14);
        Line(docking ? "30 m/s" : "300 m/s",Ink,24);
        Line(docking ? "Aligning connectors" : "Following course",ColorBrush("#77E7BD"),16);
        return new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
    }
}

internal sealed class FlightDial : FrameworkElement
{
    private double? speed, gravity, hydrogen, battery;
    private static readonly Brush Mint=ColorBrush("#77E7BD"), Track=ColorBrush("#294355");
    private static readonly Typeface Regular=new("Segoe UI");
    private static readonly Typeface Bold=new("Segoe UI Semibold");
    internal void Update(JsonElement? data)
    {
        double? Fuel(string name) => OptionalNumber(Items(Member(data,"Systems")).FirstOrDefault(s=>String(s,"Name")==name),"Percent");
        speed=OptionalNumber(data,"FlightSpeed") ?? OptionalNumber(Member(data,"Radar"),"SpeedMetersPerSecond");
        gravity=OptionalNumber(Member(Member(data,"Details"),"Flight"),"GravityG");
        hydrogen=Fuel("Hydrogen");
        battery=Fuel("Battery");
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if (w<50 || h<50) return;
        double scale=Math.Clamp(Math.Min(w/300,h/265),.52,1.6);
        double x=w/2,r=Math.Min(w*.38,h*.30), y=h*.39;
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Caption(string value,double px,double py,double size,Brush color,double align=0,bool bold=false)
        {
            var text=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                bold ? Bold : Regular,size*scale,color,dpi);
            dc.DrawText(text,new System.Windows.Point(px-text.Width*align,py-text.Height*.5));
        }
        var on=new Pen(Accent,3*scale);
        var off=new Pen(Track,3*scale);
        for(int i=0;i<=60;i++)
        {
            double angle=(155+230*i/60d)*Math.PI/180;
            System.Windows.Point At(double factor)=>new(x+Math.Cos(angle)*r*factor,y+Math.Sin(angle)*r*factor);
            dc.DrawLine(speed>=i*5 ? on : off,At(i%15==0 ? .8 : .89),At(1));
            if (i%15==0)
            {
                var pos=At(1.16);
                Caption((i*5).ToString(),pos.X,pos.Y,11,Muted,.5);
            }
        }
        Caption(speed?.ToString(speed<10 ? "0.00" : "0") ?? "—",x,y-.07*r,43,Ink,.5,true);
        Caption("m/s",x,y+.33*r,15,Accent,.5,true);
        double left=16*scale;
        void Measure(string title,double? value,double row,Brush color,bool percent=true)
        {
            Caption(title,left,h*row,15,Ink);
            Caption(value==null ? "—" : percent ? $"{value:0}%" : $"{value:0.00} g",w-left,h*row,15,color,1,true);
            if (!percent) return;
            double step=(w-left*2)/28;
            for(int i=0;i<28;i++)
                dc.DrawRectangle(i*100<value*28 ? color : Track,null,
                    new Rect(left+i*step,h*row+14*scale,Math.Max(0,step-1.5),7*scale));
        }
        Measure("Gravity",gravity,.63,Ink,false);
        Measure("Hydrogen",hydrogen,.75,Accent);
        Measure("Battery",battery,.9,Mint);
    }
}
