using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vertex = VkbHosasControl.GroundRadarView.Vertex;

namespace VkbHosasControl;

// Exercise the real WPF cameras and rasterizers off screen with known geometry.
internal static class RadarRenderChecks
{
    private static void CheckHeatmap()
    {
        // Two disconnected surfaces almost touch. Only the source island may warm up.
        float[] points=[0,0,0, .15f,0,0, 0,.15f,0, 0,0,.01f, .15f,0,.01f, 0,.15f,.01f];
        int[] triangles=[0,1,2,3,4,5];
        Ocs.Lcd.RockRaster.SurfaceTint Map(params AsteroidHeatmap.Reading[] readings) =>
            new AsteroidHeatmap(points,triangles,1,readings).Surface;
        var empty=Map();
        var low=Map(new AsteroidHeatmap.Reading(default,.09f));
        var medium=Map(new AsteroidHeatmap.Reading(default,.3025f));
        var high=Map(new AsteroidHeatmap.Reading(default,.90f));
        if (empty.Values.Any(v=>v.X!=0) || low.Values[0].X>=medium.Values[0].X ||
            medium.Values[0].X>=high.Values[0].X || high.Values[1].X<=0 ||
            high.Values[1].X>=high.Values[0].X || high.Values.Skip(3).Any(v=>v.X!=0))
            throw new InvalidDataException("Heatmap leaked across a gap or lost the local ore gradient.");
        var hit=new AsteroidHeatmap.Reading(default,null);
        var pair=Map(hit,hit);
        var cluster=Map(hit,new(new(.01f,0,0),null),new(new(.02f,0,0),null));
        if (pair.Values[0].X!=Map(hit).Values[0].X || cluster.Values[0].X<.99f ||
            Map(hit,new(default,.09f)).Values[0].X!=low.Values[0].X)
            throw new InvalidDataException("Duplicate contacts changed a sample or the cluster count.");
        static (int R,int G,int B) Swatch(Ocs.Lcd.RockRaster.SurfaceTint tint)
        {
            int color=tint.Palette[((int)(tint.Values[0].X*255)<<8)+160];
            return ((color>>16)&255,(color>>8)&255,color&255);
        }
        if (Swatch(low) is not (<110,>150,<150) || Swatch(medium) is not (>180,>145,<100)
            || Swatch(high) is not (>180,<100,<100))
            throw new InvalidDataException("Heatmap should progress from green to yellow to red.");
    }

    internal static int[] Render(FrameworkElement panel, string? filename = null)
    {
        const int w = 480, h = 360;
        panel.Measure(new Size(w,h));
        panel.Arrange(new Rect(0,0,w,h));
        panel.UpdateLayout();
        var bitmap = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(panel);
        if (filename != null)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(filename);
            png.Save(stream);
        }
        var pixels = new int[w*h];
        bitmap.CopyPixels(pixels,w*4,0);
        return pixels;
    }

    internal static void Run(string screenshot, Window owner)
    {
        var names=new OreNameLayer();
        names.Add(new(164,114),"Copper",false);
        names.Add(new(165,115),"Nickel",false);
        names.Add(new(442,205),"Cobalt",false);
        names.Add(new(84,4),"Iron",true);
        var labeled=Render(names,screenshot+".ore-labels.png");
        names.Clear();
        if (labeled.Count(pixel=>pixel!=0)<850 || Render(names).Any(pixel=>pixel!=0))
            throw new InvalidDataException("Ore callouts did not draw or clear with their hotspots.");
#if OCS_DEVELOPER_SESSIONS
        if (File.Exists(screenshot+".scan")) FpsRadarWindow.MeasureScan(screenshot);
#endif
        FpsRadarWindow.CheckEngineers(screenshot);
        FpsRadarWindow.CheckDeck(screenshot);
        FpsRadarWindow.CheckEquipment(screenshot);
        MfdDisplayWindow.CheckModernDisplays(screenshot);
        static Vertex[] Box(double x, double y, double w, double d) =>
            Enumerable.Range(0,8).Select(i => new Vertex(x+(i&1)*w,y+((i>>1)&1)*d,((i>>2)&1)*2)).ToArray();
        var hull = Box(-.92,-.1,1.84,.2);
        var target = Box(.84,.19,.25,.1);
        var dock = new GroundRadarView.DockingSnapshot(20,
            [new(target,[],DockingParts:[target])],[hull],hull,new(.9,.1,1),new(.9,.19,1),
            RockOrigin:new(0,0,0),RockRadius:20);
        var rock = new GroundRadarView.Rock([-.08f,.02f,0, -.03f,.05f,0, -.05f,.02f,7],[0,1,2],Body:"left");
        var closer = new GroundRadarView.Rock([.02f,0,0, .04f,0,0, .035f,0,2],[0,1,2],Body:"right");
        var map = new GroundRadarView.Snapshot(null,0,100,[],[],0,0,Docking:dock,Asteroids:[closer,rock]);
        var panel = new GroundRadarView { DockingRange=20 };
        var now = DateTimeOffset.Now;
        panel.Update(map,now);
        var fit = Render(panel,screenshot+".dock.png");
        panel.Update(map with { Docking = dock with { RockOrigin = null } },now.AddMilliseconds(1));
        var noRock = Render(panel);
        panel.Update(map,now.AddMilliseconds(2));
        panel.ZoomCamera(720);
        var zoomed = Render(panel,screenshot+".dock-zoom.png");
        // Check the scene, excluding text and animation at the edges.
        int Changes(int[] a, int[] b) => Enumerable.Range(480*50,480*260).Count(i => a[i]!=b[i]);
        if (Changes(fit,zoomed) < 1500)
            throw new InvalidDataException("Large ship prevented docking zoom.");
        var unpanned = panel.DockingCamera;
        panel.PanBy(new(48,-32),false);
        var shifted = Render(panel,screenshot+".dock-pan.png");
        if (Changes(zoomed,shifted)<1000 || panel.DockingCamera.Yaw!=unpanned.Yaw ||
            panel.DockingCamera.Zoom!=unpanned.Zoom || panel.Orbit.Pan!=default)
            throw new InvalidDataException("Docking pan did not move the cached scene independently.");
        panel.ResetDockingCamera();
        var dockPoint=new System.Windows.Point(355,170);
        panel.ZoomCamera(600,dockPoint);
        var dockPan=panel.DockingCamera.Pan;
        if (dockPan==default) throw new InvalidDataException("Docking wheel ignored the pointer.");
        Render(panel);
        panel.MoveDockingCamera(.36,.18);
        if (panel.DockingCamera.Pan==dockPan || panel.Orbit.Pan!=default)
            throw new InvalidDataException("Docking rotation ignored zoom focus.");
        Render(panel,screenshot+".dock-focus.png");
        panel.ResetDockingCamera();
        panel.ClearDocking();
        panel.Update(map with { Docking=null }, now.AddSeconds(1));
        panel.ZoomCamera(1440);
        var close = Render(panel,screenshot+".space-zoom.png");
        if (panel.PickRock(new System.Windows.Point(180,146))!="left" || panel.PickRock(new System.Windows.Point(35,220))!=null)
            throw new InvalidDataException("Double-click targeted the wrong asteroid or empty space.");
        var savedOrbit=panel.Orbit;
        var focusPixel=new System.Windows.Point(180,146);
        panel.ZoomCamera(240,focusPixel);
        Render(panel);
        if (panel.PickRock(focusPixel)!="left") throw new InvalidDataException("Wheel lost zoom focus.");
        panel.MoveTopoOrbit(.75,.36);
        Render(panel,screenshot+".rock-focus.png");
        if (panel.PickRock(focusPixel)!="left") throw new InvalidDataException("Orbit lost asteroid focus.");
        panel.SetTopoOrbit(null);
        panel.SetTopoOrbit(savedOrbit);
        panel.PanBy(new(64,46),true);
        panel.Update(map with { Docking=null },now.AddMilliseconds(1100));
        Render(panel,screenshot+".space-pan.png");
        if (panel.PickRock(new System.Windows.Point(244,192))!="left" ||
            panel.PickRock(new System.Windows.Point(180,146))!=null ||
            panel.DockingCamera.Pan!=default || panel.Orbit.Yaw!=0)
            throw new InvalidDataException("Topo pan lost the asteroid pick target or changed Docking View.");
        panel.PanBy(new(-64,-46),true);
        Render(panel);
        // The left rock is further away. Verify that a targeted scan still
        // selects it, while the toolbar action opens the closest rock.
        static bool Selected(DependencyObject element, string bearing) =>
            element is System.Windows.Controls.ComboBox { SelectedItem: string text } && text.Contains(bearing) ||
            LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().Any(child => Selected(child,bearing));
        static System.Windows.Controls.Button? ScanButton(DependencyObject root,string label) =>
            root is System.Windows.Controls.Button b && Equals(b.Content,label) ? b :
            LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()
                .Select(child=>ScanButton(child,label)).FirstOrDefault(found=>found!=null);
        static void Press(Window scan,string name)
        {
            if (ScanButton(scan,name) is not { IsEnabled:true } action)
                throw new InvalidDataException("Missing scan navigation: "+name);
            action.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        CheckHeatmap();
        int[] bare=Render(panel);
        foreach (var (key,bearing) in new[] { ("left","Left"), ((string?)null,"Right") })
        {
            var scan = panel.Inspect(owner,key) ?? throw new InvalidDataException("Missing asteroid scan.");
            try
            {
                if (scan.Title!="Detailed Asteroid Scan" || !Selected(scan,bearing))
                    throw new InvalidDataException("Wrong asteroid in Detail Scan.");
                if (key==null) continue;
                var first=Render(panel,screenshot+".scan-left.png");
                if (Changes(first,bare)<100 || !Selected(scan,"Scan 2"))
                    throw new InvalidDataException("The selected rock needs its scan number and ring.");
                Press(scan,"Next");
                var second=Render(panel,screenshot+".scan-right.png");
                if (!Selected(scan,"Right") || !Selected(scan,"Scan 1") || Changes(first,second)<200)
                    throw new InvalidDataException("Next did not wrap to the nearest rock.");
                Press(scan,"Previous");
                if (!Selected(scan,"Left") || Changes(first,Render(panel))>10)
                    throw new InvalidDataException("Previous failed to restore the original selection.");
                panel.Update(map with { Docking=null,Asteroids=[rock,closer] },now.AddMilliseconds(1200));
                if (Changes(first,Render(panel))>10)
                    throw new InvalidDataException("Reordering telemetry moved the selection ring.");
                Render((FrameworkElement)scan.Content,screenshot+".scan-controls.png");
                Press(scan,"Heatmap");
                var stone=Render((FrameworkElement)scan.Content,screenshot+".scan-stone.png");
                Press(scan,"Solid");
                if (Changes(stone,Render((FrameworkElement)scan.Content))<100)
                    throw new InvalidDataException("Heatmap did not switch to stone shading.");
                panel.Update(map with { Docking=null,Asteroids=[closer] },now.AddMilliseconds(1300));
                var missing=Render(panel);
                Press(scan,"Next");
                if (!Selected(scan,"Right") || Changes(missing,Render(panel))<100 ||
                    ScanButton(scan,"Previous")!.IsEnabled || ScanButton(scan,"Next")!.IsEnabled)
                    throw new InvalidDataException("A lost scan must allow switching to the only available rock.");
            }
            finally { scan.Close(); }
            panel.Update(map with { Docking=null },now.AddMilliseconds(1400));
            if (Changes(bare,Render(panel))>10)
                throw new InvalidDataException("Scan ring remained visible after closing.");
        }
        var raster = new Ocs.Lcd.RockRaster();
        for (int mode=0; mode<=2; mode++)
        {
            raster.Begin(100,100,50,50,1,50,0,0,mode,enablePicking:true);
            raster.Add([-.2f,0,-10,.2f,0,-10,0,0,10],[0,1,2],50,id:1);
            raster.Add([-.2f,.2f,-10,.2f,.2f,-10,0,.2f,10],[0,1,2],50,id:0);
            if (raster.Pick(.5,.5)!=1) throw new InvalidDataException("Back asteroid hid front surface.");
        }
        panel.ZoomCamera(-1440);
        var far = Render(panel);
        // Compare rock coverage, independent of the size of the test triangle.
        static int Area(int[] frame) => frame.Count(pixel => (pixel&255) - ((pixel>>8)&255) >= 30);
        if (Area(close) <= 5 * Area(far) || Changes(fit,noRock) < 300)
            throw new InvalidDataException($"Asteroid coverage at 1× / 7×: {Area(far)} / {Area(close)}.");
        panel.ZoomCamera(1920);
        panel.ZoomCamera(1920);
        if (panel.Orbit.Zoom != 64) throw new InvalidDataException("Unexpected maximum Topo zoom.");
        panel.ZoomCamera(-3840);
        panel.ZoomCamera(-3840);
        if (panel.Orbit.Zoom != .25) throw new InvalidDataException("Unexpected minimum Topo zoom.");
        var pane=Ocs.Lcd.TopoShip.Build([],[(new(-.4f,-.4f,-.4f),new(.4f,-.4f,.4f),new(.4f,.4f,.4f))]);
        var populated=Enumerable.Range(0,12*12*12).Where(i=>(pane.Cells[i/8]&(1<<(i%8)))!=0).ToArray();
        if(populated.Length<30 || populated.Any(i=>i%12!=i/144))
            throw new InvalidDataException("Sloped glass was lost or filled as a solid box.");
        var ship=Ocs.Lcd.TopoShip.Build([
            (new(-.12f,-.43f,-.09f),new(.12f,.5f,.09f)),
            (new(-.34f,-.31f,-.06f),new(.34f,-.09f,.06f)),
            (new(-.07f,-.25f,.08f),new(.07f,.10f,.22f))]);
        var survey=map with { Range=7000, Docking=null, Asteroids=[], ShipModel=ship };
        panel.AltitudeLimit=7000;
        panel.Update(survey,now.AddSeconds(2));
        var wide=Render(panel,screenshot+".space-7km.png");
        panel.MoveTopoOrbit(.9,-.25);
        var rotated=Render(panel,screenshot+".ship-orbit.png");
        if (Changes(wide,rotated)<100 || !rotated.Any(p=>(p&0xffffff)==0xf1f7ff) ||
            !rotated.Any(p=>(p&0xffffff)==0x3556cd) || rotated.Any(p=>(p&0xffffff)==0xffe58b))
            throw new InvalidDataException("Missing hull geometry or camera orbit.");
        static int HullPixels(int[] pixels) => pixels.Count(p => (p&0xffffff) is
            0xf1f7ff or 0x709bff or 0xb3d4ff or 0x3556cd or 0x4877ff or 0x6594ff);
        panel.ZoomCamera(1920);
        panel.ZoomCamera(1920);
        panel.ZoomCamera(1920);
        var closeHull=Render(panel,screenshot+".ship-close.png");
        if (HullPixels(rotated)<35 || HullPixels(closeHull)<=2*HullPixels(rotated) ||
            Ocs.Lcd.TopoShip.MarkerScale(1)!=1 || Ocs.Lcd.TopoShip.MarkerScale(.25)<.75 ||
            Ocs.Lcd.TopoShip.MarkerScale(64)>1.7)
            throw new InvalidDataException("Topo hull did not scale within legible limits.");
    }
}

internal sealed partial class FpsRadarWindow
{
#if OCS_DEVELOPER_SESSIONS
    internal static void MeasureScan(string path)
    {
        var sample=System.Text.Json.JsonSerializer.Deserialize<RadarSample>(System.IO.File.ReadAllBytes(path+".scan"))!;
        var report=new List<string>();
        foreach(int scale in new[]{1,4,8})
        {
            var canvas=new RadarCanvas(new FpsSettings { StreamRate=60,GridTransparency=60,Camera=new(.22,.44,1.1) });
            canvas.RefreshColors();
            canvas.Reset();
            canvas.Measure(new System.Windows.Size(640,480));
            canvas.Arrange(new System.Windows.Rect(0,0,640,480));
            var scan=sample with { Blocks=Enumerable.Repeat(sample.Blocks,scale).SelectMany(b=>b).ToArray() };
            var elapsed=new List<double>();
            for(int i=0;i<60;i++)
            {
                canvas.SetFrame(scan with { CapturedUtc=sample.CapturedUtc.AddMilliseconds(i*100), Pose=sample.Pose! with { X=sample.Pose.X+i*.12 } });
                var visual=new System.Windows.Media.DrawingVisual();
                using var dc=visual.RenderOpen();
                if(i>=12) elapsed.Add(canvas.MeasureDraw(dc)); else canvas.MeasureDraw(dc);
            }
            elapsed.Sort();
            report.Add($"{scan.Blocks.Length} blocks, median {elapsed[24]:F2} ms, p95 {elapsed[45]:F2} ms");
        }
        System.IO.File.WriteAllLines(path+".timings",report);
    }
    private sealed partial class RadarCanvas
    {
        internal double MeasureDraw(System.Windows.Media.DrawingContext dc)
        {
            var start=System.Diagnostics.Stopwatch.GetTimestamp();
            OnRender(dc);
            return System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
    }
#endif
    internal static void CheckEquipment(string path)
    {
        var ports=new Ocs.Lcd.RadarPortIndex();
        ports.Add(1,2,3,1);
        ports.Add(1,2,3,1);
        ports.Add(1,2,3.25,2);
        if(ports.Touching(1,2,3)) throw new InvalidDataException("Phantom link to a separate port.");
        ports.Add(1,2,3.00001,3);
        if(!ports.Touching(1,2,3) || new Ocs.Lcd.RadarPortIndex().Touching(1,2,3))
            throw new InvalidDataException("Port contact failed or leaked to another grid.");
        var settings = new FpsSettings { Camera=new(.22,.44,1.35) };
        long clock=0;
        var canvas=new RadarCanvas(settings,()=>clock);
        canvas.RefreshColors();
        canvas.Reset();
        RadarBlock Box(string name,double x,double y,double w,double d,double h,bool damage=false) =>
            new(name,Enumerable.Range(0,8).Select(i=>new RadarPoint(x+(i&1)*w,y-((i>>2)&1)*d,
                ((i>>1)&1)*h-.12)).ToArray(),false,damage);
        var frame=new RadarSample(1,DateTimeOffset.Now,10,false,[],
            [Box("",-8,7,16,15,.1),Box("Assemblers",-6,4,2,2,3),Box("Refineries",2,5,3,3,3.5),
             Box("Doors",-.8,6,1.6,.3,2.5),Box("",-3,1,1.5,1.5,1.5,true)],
            Conveyors:[
                new(new(-4,3,1.2),new(0,3,1.2),.26,false),new(new(0,3,1.2),new(2,3,1.2),.26,false),
                new(new(0,3,1.2),new(0,5,1.2),.26,false),new(new(0,3,1.2),new(0,1,1.2),.26,false),
                new(new(-5,-2,.6),new(-1,-2,.6),.31,true),new(new(-3,-2,.6),new(-3,-4,.6),.31,true)]);
        int[] Draw(long ms,bool show,string? suffix=null)
        {
            clock=ms;
            settings.ShowDamagedBlocks=show;
            canvas.SetFrame(frame);
            canvas.InvalidateVisual();
            return RadarRenderChecks.Render(canvas,suffix==null ? null : path+suffix);
        }
        var bright=Draw(0,true,".equipment-bright.png");
        var normal=Draw(800,true,".equipment-normal.png");
        var off=Draw(0,false);
        var dim=Draw(700,false,".equipment-dim.png");
        static int Changes(int[] a,int[] b) => a.Zip(b).Count(p=>p.First!=p.Second);
        if (Changes(bright,normal)<100 || Changes(off,normal)!=0 || Changes(off,dim)<100)
            throw new InvalidDataException("Damage toggle or disconnected conveyor pulse did not render independently.");
        var baseline=frame;
        using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("SE2OCS.FpsPose.v1."+Environment.ProcessId,64))
        using(var data=map.CreateViewAccessor())
        {
            var probe=frame with {ProcessId=Environment.ProcessId,CapturedUtc=DateTimeOffset.UtcNow,Pose=new(0,0,0,0,0,0,1)};
            data.Write(0,1L);data.Write(8,Environment.TickCount64);data.Write(16,.25d);
            data.Write(52,1f);data.Write(56,10);
            if(RadarCanvas.ReadMotion(probe)!=null)throw new InvalidDataException("Read partial motion.");
            data.Write(0,2L);
            if(RadarCanvas.ReadMotion(probe)?.X!=.25 || RadarCanvas.ReadMotion(probe with { Range=20 })!=null ||
               RadarCanvas.ReadMotion(probe with { Seated=true })!=null)throw new InvalidDataException("Radar motion mismatch.");
            data.Write(8,Environment.TickCount64-500);
            if(RadarCanvas.ReadMotion(probe)!=null)throw new InvalidDataException("Stale motion.");
        }
        frame=baseline with { Blocks=[Box("Wheel0",-2,4,1.2,3,3),Box("Wheel0",2,4,1.2,3,3)],Conveyors=[] };
        var wheels=Draw(0,false,".wheels.png");
        frame=frame with { Blocks=[] };
        if(Changes(wheels,Draw(0,false))<1000)throw new InvalidDataException("Missing wheel silhouettes.");
        frame=baseline;
        if(Equipment.Length>64 || EquipmentPalette.Values.Distinct().Count()!=Equipment.Length)
            throw new InvalidDataException("FPS equipment colors or visibility bits overlap.");
        settings.GridTransparency=100;
        frame=baseline with { Blocks=[Box("Hydrogen tanks",-2,4,1.85,2,2.5),Box("Oxygen tanks",.1,4,1.85,2,2.5),
            Box("Cargo",-5,4,2,2,2.5),Box("Connectors",3,4,1.5,2,2.5)],
            Conveyors=[new(new(-3,3,1.2),new(-2,3,1.2),.24,false),new(new(1.95,3,1.2),new(3,3,1.2),.24,false)] };
        var initialCamera=settings.Camera;
        settings.Camera=new(.10,.74,2.3);
        canvas.Reset();
        var tubesOnly=Draw(0,false);
        frame=frame with { Conveyors=[..frame.Conveyors!,
            new(new(-3,3,1.2),new(-3.35,3,1.2),.24,false,"Cargo"),
            new(new(-2,3,1.2),new(-1.57,3,1.2),.24,false,"Hydrogen tanks"),
            new(new(1.95,3,1.2),new(1.55,3,1.2),.24,false,"Oxygen tanks"),
            new(new(3,3,1.2),new(3.35,3,1.2),.24,false,"Connectors")] };
        var pipes=Draw(0,false,".port-devices.png");
        if(Changes(tubesOnly,pipes)<10) throw new InvalidDataException("Missing equipment sockets on the conveyor view.");
        foreach(var part in frame.Blocks)
        {
            settings.DisabledHighlights.Add(part.Category);
            if(Changes(pipes,Draw(0,false))<100)throw new InvalidDataException("Hidden port equipment "+part.Category);
            settings.DisabledHighlights.Remove(part.Category);
        }
        settings.Camera=initialCamera;
        canvas.Reset();
        settings.GridTransparency=0;
        frame=baseline;
        var machines=EquipmentMesh.Models.Keys.Select((name,i)=>Box(name,
            -6.3+(i%5)*2.75, i<5 ? 5 : -.6,1.95,1.9,2.45)).ToArray();
        frame=frame with { Blocks=[baseline.Blocks[0],..machines],Conveyors=[] };
        var detail=Draw(0,false,".machinery.png");
        if (EquipmentMesh.Models.Values.Any(m=>m.Vertices.Any(v=>!float.IsFinite(v.LengthSquared()) ||
            v.X<-.001 || v.Y<-.001 || v.Z<-.001 || v.X>1.001 || v.Y>1.001 || v.Z>1.001)))
            throw new InvalidDataException("Equipment extends outside its measured block.");
        frame=frame with { Blocks=[baseline.Blocks[0],..machines.Select(m=>m with { Category="" })] };
        if (Changes(detail,Draw(0,false))<2000) throw new InvalidDataException("Missing equipment detail.");
        var machine=machines[0];
        var corners=machine.Corners;
        frame=frame with { Blocks=[machine] };
        var schematic=Draw(0,false);
        frame=frame with { Blocks=[machine with { Shape=[[corners[0],corners[1],corners[2]]], Damaged=true }] };
        var native=Draw(0,false);
        if (Changes(schematic,native)<100 || Changes(native,Draw(0,true))<20)
            throw new InvalidDataException("Equipment shape or damage flash missing.");
        frame=baseline;
        settings.Colors["Damaged blocks"]="#FF33EF";
        canvas.RefreshColors();
        var custom=Draw(0,true,".equipment-custom.png");
        if (Changes(custom,bright)<100 || Changes(Draw(0,false),off)!=0)
            throw new InvalidDataException("Custom damage color did not stay within the damage pulse.");
        var legacy=System.Text.Json.JsonSerializer.Deserialize<FpsSettings>("{}")!;
        if (!legacy.ShowDamagedBlocks || legacy.ShowBezel || legacy.GridTransparency!=0) throw new InvalidDataException("Legacy FPS options changed.");
        legacy.GridTransparency=30;
        legacy.ProfileTransparency=90;
        if (legacy.EffectiveTransparency!=90) throw new InvalidDataException("Missing FPS transparency override.");
        legacy.ProfileTransparency=null;
        if (legacy.EffectiveTransparency!=30) throw new InvalidDataException("Profile changed the FPS fallback.");
        settings.Colors.Remove("Damaged blocks");
        canvas.RefreshColors();
        frame=frame with { Conveyors = [.. frame.Conveyors!,new(new(-5,1,-1),new(5,1,-1),.26,false)] };
        var solid=Draw(0,true,".solid-grid.png");
        settings.GridTransparency=70;
        var faded=Draw(0,true,".faded-grid.png");
        settings.GridTransparency=100;
        var hidden=Draw(0,true);
        if (Changes(solid,faded)<2000 || Changes(faded,hidden)<1000 || Changes(hidden,Draw(0,false))<100)
            throw new InvalidDataException("Grid fade did not preserve damage alerts.");
        settings.GridTransparency=70;
        var clean=Draw(0,false);
        frame=frame with { Pose=new(0,0,0,0,0,0,1), CapturedUtc=DateTimeOffset.UtcNow,
            Players=[new(1,"Orion",new(-5,4,0)), new(2,"Lyra",new(5,2,2))] };
        var crew=Draw(0,false,".players.png");
        frame=frame with { Players=[new(1,"Orion",new(-2,1,0))], CapturedUtc=DateTimeOffset.UtcNow };
        if (Changes(crew,clean)<400 || Changes(crew,Draw(0,false))<400)
            throw new InvalidDataException("Missing or stale teammate marker.");
        frame=frame with { CapturedUtc=DateTimeOffset.UtcNow.AddSeconds(-3) };
        if (Changes(clean,Draw(0,false))!=0) throw new InvalidDataException("Stale radar player persisted.");
        frame=frame with { Players=[new(1,"Orion",new(8,8,0))], CapturedUtc=DateTimeOffset.UtcNow };
        if (Changes(clean,Draw(0,false))!=0) throw new InvalidDataException("Player outside scan sphere.");
        frame=frame with { Players=[] };
        if (Changes(clean,Draw(0,false))!=0) throw new InvalidDataException("Player survived faction filter.");
        settings.Colors["Damaged blocks"]="#FF33EF";
        foreach (var style in MfdBezel.Styles)
        {
            settings.ShowBezel=true;
            settings.BezelStyle=style.Style;
            var copy=System.Text.Json.JsonSerializer.Deserialize<FpsSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
            if (copy.GridTransparency!=70 || !copy.ShowBezel || copy.BezelStyle!=style.Style || copy.ShowDamagedBlocks || copy.Colors["Damaged blocks"]!="#FF33EF")
                throw new InvalidDataException("FPS bezel or damage setting not persisted.");
        }
    }

    internal static void CheckEngineers(string screenshot)
    {
        // Use a single renderer to catch a stale pose cache when Home changes mid-session.
        var renderer = new ScanSurface();
        if (OxygenLevel(null)!=-1 || OxygenLevel(double.NaN)!=-1 || OxygenLevel(0)!=0 ||
            OxygenLevel(.48)!=3 || OxygenLevel(1)!=5)
            throw new InvalidDataException("Incorrect tank level.");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<FpsCamera>("{\"Yaw\":0,\"Pitch\":0}");
        var options = new FpsSettings { Camera=legacy, Range=10 };
        var camera = new RadarCanvas(options);
        camera.Reset();
        if (legacy?.Zoom != 1 || camera.Camera.Zoom != 1) throw new InvalidDataException("Old camera zoom changed.");
        camera.ZoomCamera(960);
        RadarRenderChecks.Render(camera);
        camera.Drag(new(55,-26),true);
        var moved=camera.Camera;
        if ((moved.Pan.Offset(camera.RenderSize,moved.Zoom)-new Vector(55,-26)).Length>.01)
            throw new InvalidDataException("FPS pan did not match the pointer.");
        camera.Drag(new(20,10),false);
        var middle=new System.Windows.Point(240,180);
        OrbitProjection View(FpsCamera c)=>new(middle,360*.46*c.Zoom/10,c.Yaw,c.Pitch,10);
        var focus=View(moved).Pick(middle,moved.Pan.Offset(camera.RenderSize,moved.Zoom),0);
        var projected=View(camera.Camera).Project(focus)+camera.Camera.Pan.Offset(camera.RenderSize,camera.Camera.Zoom);
        if (camera.Camera.Yaw==moved.Yaw || (projected-middle).Length>.01)
            throw new InvalidDataException("FPS orbit moved the focused position.");
        options.Camera = camera.Camera;
        camera.ZoomCamera(-960);
        if (Math.Abs(camera.Camera.Zoom-1)>1e-6 || options.Camera.Zoom<=3 || options.Range!=10)
            throw new InvalidDataException("FPS wheel changed scanner range or failed to zoom.");
        camera.Reset();
        if (camera.Camera != options.Camera) throw new InvalidDataException("FPS saved zoom was lost.");
        camera.ZoomCamera(int.MaxValue);
        if (camera.Camera.Zoom!=64) throw new InvalidDataException("FPS zoom exceeded its upper limit.");
        camera.ZoomCamera(int.MinValue);
        camera.ZoomCamera(int.MinValue);
        if (camera.Camera.Zoom!=.25) throw new InvalidDataException("FPS zoom exceeded its lower limit.");
        // The game can change scan cadence without changing the desktop preference.
        foreach (int gap in new[] { 100, 67, 17 })
        {
            var view = new RadarCanvas(new FpsSettings { StreamRate = 60 });
            long origin = System.Diagnostics.Stopwatch.GetTimestamp();
            long Tick(int ms) => origin + System.Diagnostics.Stopwatch.Frequency * ms / 1000;
            RadarSample Scan(int ms, double x, float z) => new(1, DateTimeOffset.UnixEpoch.AddMilliseconds(ms),
                30, false, [], [], Pose: new(x,0,0,0,0,z,MathF.Sqrt(1-z*z)), WalkingSpeed: 1.55);
            view.SetFrame(Scan(0,0,0),Tick(0));
            view.SetFrame(Scan(gap,1,.5f),Tick(gap));
            int offset = gap * 3 / 4;
            var pose = view.DisplayPose(Tick(gap+offset));
            if (pose == null || Math.Abs(pose.X - (double)offset/gap) > .001 || pose.Qz is <= 0 or >= .5f)
                throw new InvalidDataException("FPS motion froze before the next scan.");
            view.SetFrame(Scan(gap+offset,2,0),Tick(gap+offset));
            if (view.DisplayPose(Tick(gap+offset)) != pose || view.DisplayPose(Tick(gap+offset+400))?.X != 2)
                throw new InvalidDataException("FPS motion jumped on arrival or overshot a held scan.");
        }
        var seen = new List<int[]>();
        foreach (var model in Enum.GetValues<EngineerModel>())
        {
            var canvas = new RadarCanvas(new FpsSettings { StreamRate = 20 }) { Engineer = model };
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long At(int ms) => start + System.Diagnostics.Stopwatch.Frequency * ms / 1000;
            void Sample(int ms, double x, double speed, bool seated = false, float rotation = 0) =>
                canvas.SetFrame(new RadarSample(1,DateTimeOffset.UnixEpoch.AddMilliseconds(ms),10,seated,[],[],
                    Pose:new(x,0,0,0,0,rotation,MathF.Sqrt(1-rotation*rotation)),WalkingSpeed:speed),At(ms));
            Sample(0,0,0);
            Sample(50,0,1.55,rotation:.1f);
            if (canvas.WalkFrame(At(60)) != -1) throw new InvalidDataException("Turn in place started a stride.");
            Sample(100,.08,1.55);
            if (canvas.WalkFrame(At(100)) < 0 || canvas.WalkFrame(At(100)) == canvas.WalkFrame(At(148)))
                throw new InvalidDataException("Walk cycle failed to advance.");
            Sample(150,.08,0);
            if (canvas.WalkFrame(At(155)) != -1) throw new InvalidDataException("Walking after stopping.");
            Sample(200,.16,1.55);
            if (canvas.WalkFrame(At(215)) < 0 || canvas.WalkFrame(At(560)) != -1)
                throw new InvalidDataException("Missing telemetry did not settle the walk cycle.");
            Sample(610,.2,1.55,true);
            Sample(660,.3,1.55,true);
            if (canvas.WalkFrame(At(675)) != -1) throw new InvalidDataException("Seated engineer is walking.");

            var air = new RadarSample(1,DateTimeOffset.UnixEpoch.AddMilliseconds(700),10,false,[],[],
                Pose:new(.4,0,0,0,0,0,1),WalkingSpeed:2,Jetpack:true);
            void CheckJet(RadarPoint? input, JetMode expected)
            {
                canvas.SetFrame(air with { JetInput=input },At(700));
                if (canvas.Flight(At(710)) != expected || canvas.WalkFrame(At(710))!=-1 ||
                    canvas.Flight(At(1060))!=JetMode.Hover)
                    throw new InvalidDataException($"Incorrect {model} flight state {expected}.");
            }
            CheckJet(null, JetMode.Hover);
            CheckJet(new(.003,0,0), JetMode.Hover);
            CheckJet(new(0,1,0), JetMode.Forward);
            CheckJet(new(0,-1,0), JetMode.Reverse);
            CheckJet(new(-1,0,0), JetMode.Left);
            CheckJet(new(1,0,0), JetMode.Right);
            CheckJet(new(0,0,1), JetMode.Rise);
            CheckJet(new(0,0,-1), JetMode.Descend);
            canvas.SetFrame(air with { Seated=true, JetInput=new(0,1,0) },At(700));
            if (canvas.Flight(At(710))!=JetMode.Off) throw new InvalidDataException("Seated pack fired.");
            canvas.SetFrame(air with { Jetpack=false, JetInput=new(0,1,0) },At(700));
            if (canvas.Flight(At(710))!=JetMode.Off) throw new InvalidDataException("Disabled pack fired.");

            int[] Pose(int frame, JetMode jet=JetMode.Off)
            {
                var image = renderer.EngineerPose(2.67,.13,model,frame,jet:jet);
                var pixels = new int[image.PixelWidth*image.PixelHeight];
                image.CopyPixels(pixels,image.PixelWidth*4,0);
                return pixels;
            }
            var rest = Pose(-1);
            if (rest.Count(p=>p!=0)<1000 || seen.Any(other=>rest.SequenceEqual(other)))
                throw new InvalidDataException($"Missing or repeated {model} engineer.");
            seen.Add(rest);
            var hover = Pose(-1,JetMode.Hover);
            if (rest.SequenceEqual(hover)) throw new InvalidDataException($"Missing {model} hover pose.");
            foreach (var dir in Enum.GetValues<JetMode>().Where(j=>j > JetMode.Hover))
            {
                var flare=renderer.EngineerPose(.8,.18,model,-1,jet:dir);
                var idle=renderer.EngineerPose(.8,.18,model,-1,jet:JetMode.Hover);
                var lit=new int[flare.PixelWidth*flare.PixelHeight];
                var dark=new int[lit.Length];
                flare.CopyPixels(lit,flare.PixelWidth*4,0);
                idle.CopyPixels(dark,idle.PixelWidth*4,0);
                if(lit.SequenceEqual(dark)) throw new InvalidDataException($"Missing {model} jets for {dir}.");
            }
            if (!hover.SequenceEqual(Pose(-1,JetMode.Hover))) throw new InvalidDataException("Lingering plume.");
            for (int step=0; step<StrideFrames; step++)
                if (Pose(step).SequenceEqual(rest) || Pose(step).SequenceEqual(Pose((step+1)%StrideFrames)))
                    throw new InvalidDataException($"Stalled {model} walk at frame {step}.");
            if (!Pose(-1).SequenceEqual(rest)) throw new InvalidDataException($"Lost {model} resting pose.");
            if (model is EngineerModel.AlienMale or EngineerModel.AlienFemale)
            {
                int[] Gauge(int level)
                {
                    var p = renderer.EngineerPose(0,.13,model,-1,level);
                    var rgba = new int[p.PixelWidth*p.PixelHeight];
                    p.CopyPixels(rgba,p.PixelWidth*4,0);
                    return rgba;
                }
                if (Gauge(-1).SequenceEqual(Gauge(0)) || Gauge(1).SequenceEqual(Gauge(5)))
                    throw new InvalidDataException($"Stale {model} oxygen gauge.");
            }
            canvas.Oxygen = 4;
            canvas.RefreshColors();
            canvas.Reset();
            Sample(710,.3,0);
            RadarRenderChecks.Render(canvas,screenshot + ".fps-" + model + ".png");
        }
    }

    internal static void CheckDeck(string screenshot)
    {
        var canvas = new RadarCanvas(new FpsSettings { Camera = new(.18,.53) });
        canvas.RefreshColors();
        canvas.Reset();
        // Compare a continuous slab against touching strips as the near plane
        // sweeps through their shared edges. A real gap must still show through.
        foreach (double walk in new[] { -.65, 0, .8, 1.7 })
        {
            RadarBlock Strip(double x, double width) => new("", Enumerable.Range(0,8)
                .Select(i => new RadarPoint(x+(i&1)*width-walk,8-((i>>2)&1)*20,((i>>1)&1)*.5-.52)).ToArray());
            int[] Draw(RadarBlock[] parts, string? file=null)
            {
                canvas.SetFrame(new(1,DateTimeOffset.Now,10,false,[],parts));
                canvas.InvalidateVisual();
                return RadarRenderChecks.Render(canvas,file);
            }
            var full = Draw([Strip(-8,16)]);
            var strips = Enumerable.Range(-8,16).Select(x=>Strip(x,1)).ToArray();
            var joined = Draw(strips,walk==0 ? screenshot+".deck.png" : null);
            var open = Draw(strips.Where((_,i)=>i!=5).ToArray());
            static int Missing(int[] reference, int[] sample) =>
                Enumerable.Range(0,sample.Length).Count(i=>(reference[i]&255)>80 && (sample[i]&255)<30);
            if (Missing(full,joined)>4 || Missing(full,open)<100)
                throw new InvalidDataException($"Deck at {walk} m lost {Missing(full,joined)} pixels or filled the opening.");
        }
    }
}
