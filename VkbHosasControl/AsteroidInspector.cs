using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ocs.Lcd;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class GroundRadarView
{
    // This window already has per-profile placement, independent of the desktop workspace.
    internal sealed class ScanWindow : Window { }
    private (ScanWindow Owner, string Key, int Number)? highlightedScan;

    internal bool CanInspect => (!DockingActive || dockingMap != null) && latest is {Altitude:null,Asteroids:{Length:>0}} data &&
        data.Asteroids.Any(r=>r.Points.Length>=9 && r.Indices.Length>=3 && DistanceTo(r,data.Range)<=altitudeLimit);

    private static double DistanceTo(Rock rock,double range)
    {
        double nearest=double.PositiveInfinity;
        var p=rock.Points;
        for(int i=0;i+2<p.Length;i+=3)
            nearest=Math.Min(nearest,(p[i]*p[i]+p[i+1]*p[i+1])*range*range+p[i+2]*p[i+2]);
        return Math.Sqrt(nearest);
    }

    private static string RockKey(Rock rock,int id) => rock.Body ?? (rock.Partial ? "partial" : $"legacy/{id}");

    private sealed record ScanChoice(Rock Rock,int Id,double Distance,Snapshot Frame,DateTimeOffset Captured)
    {
        // Older plugins only supplied an ordered list. New scans carry a body ID.
        internal string Key => RockKey(Rock,Id);
    }

    internal Window? Inspect(Window owner, string? requestedKey=null)
    {
        if (!CanInspect) return null;
        string? selectedKey=null;
        bool partial=false;
        long missingMs=-1;
        var root=new DockPanel { Margin=new Thickness(14) };
        var window=new ScanWindow { Title="Detailed Asteroid Scan",Owner=owner,Width=640,Height=540,
            MinWidth=460,MinHeight=330,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Shell,Foreground=Ink,Content=root };
        var display=owner as MfdDisplayWindow;
        bool multiplayer=display?.PlayTestSession==true;
        var preferences=display?.TopoViews ?? new TopoViewSettings();
        var gps=display==null ? null : new ScanGpsEditor(display);
        if (preferences.InspectorPlacement is { } saved && double.IsFinite(saved.Left) &&
            double.IsFinite(saved.Top) && double.IsFinite(saved.Width) && double.IsFinite(saved.Height) &&
            saved.Width>=window.MinWidth && saved.Height>=window.MinHeight &&
            WindowMonitors.Restore(new Rect(saved.Left,saved.Top,saved.Width,saved.Height),saved.Monitor) is { } bounds)
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=bounds.Left;
            window.Top=bounds.Top;
            window.Width=bounds.Width;
            window.Height=bounds.Height;
            if (saved.Maximized) window.Loaded+=(_,_)=>window.WindowState=WindowState.Maximized;
        }
        var previous=new Button { Content="Previous", Padding=new Thickness(9,4,9,4) };
        var nextScan=new Button { Content="Next", Padding=new Thickness(9,4,9,4) };
        previous.ToolTip="Show the previous asteroid on Topo Radar. Wraps to the last scan.";
        nextScan.ToolTip="Show the next asteroid on Topo Radar. Wraps to the first scan.";
        previous.IsEnabled=nextScan.IsEnabled=false;
        previous.MinWidth=nextScan.MinWidth=76;
        previous.Margin=nextScan.Margin=new Thickness(6,0,0,0);
        static string Bearing(Rock rock,double range)
        {
            double x=0,y=0,z=0;
            var p=rock.Points;
            for (int i=0;i+2<p.Length;i+=3) { x+=p[i]*range; y+=p[i+1]*range; z+=p[i+2]; }
            if (Math.Abs(z)>Math.Max(Math.Abs(x),Math.Abs(y))) return z>0 ? "Above" : "Below";
            if (Math.Abs(x)>Math.Abs(y)) return x>0 ? "Right" : "Left";
            return y>0 ? "Ahead" : "Behind";
        }
        const double styleWidth=304;
        var select=new ComboBox { MinHeight=28, VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="The cyan ring on Topo Radar follows this scan number. Distance is to the nearest sampled surface." };
        var picker=new Grid();
        picker.ColumnDefinitions.Add(new ColumnDefinition());
        picker.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        picker.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        Grid.SetColumn(previous,1);
        Grid.SetColumn(nextScan,2);
        picker.Children.Add(select);
        picker.Children.Add(previous);
        picker.Children.Add(nextScan);
        var warning=new TextBlock { Foreground=Paint("#FFD071"),TextWrapping=TextWrapping.Wrap,
            FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed };
        int scanStyle=preferences.InspectorStyle is >=0 and <=3 ? preferences.InspectorStyle.Value : Math.Clamp(AsteroidStyle,0,2);
        var detail=new TextBlock { TextWrapping=TextWrapping.Wrap,Foreground=Accent,Margin=new Thickness(0,8,0,8) };
        var hint=new TextBlock { Text="Drag to orbit    ·    Scroll to zoom    ·    Double-click to reset",
            Foreground=Ink,Margin=new Thickness(0,8,0,0),TextWrapping=TextWrapping.Wrap };
        var area=new Image { Stretch=Stretch.Fill,Cursor=Cursors.SizeAll };
        var oreNames=new OreNameLayer { IsHitTestVisible=false };
        var scene=new Grid();
        scene.Children.Add(area);
        scene.Children.Add(oreNames);
        var panel=new Border { Background=Surface,Child=scene,ClipToBounds=true };
        var raster=new RockRaster();
        WriteableBitmap? image=null;
        double yaw=0, tilt=0, zoom=1, extent=1;
        System.Windows.Point? last=null;
        float[] vertices=[];
        int[] indices=[];
        var deposits=new List<(double X,double Y,double Z,bool Estimate,string Name,double Distance,float? Fraction)>();
        AsteroidHeatmap? heatmap=null;
        var labels=new List<(System.Windows.Point Pixel,string Text)>();
        bool showOre=display?.RadarOreEnabled ?? kinds.HasFlag(RadarContactKinds.Ore);
        string summary="", materials="";
        var oreRow=new DockPanel { Margin=new Thickness(0,5,0,0) };
        var legend=new TextBlock { TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(4,0,0,0) };
        Button? oreButton=null;
        if (display!=null)
        {
            oreButton=NavigationButton("Show Ore Hotspots",()=>
            {
                display.RadarOreEnabled=!display.RadarOreEnabled;
                SyncOre();
            });
            oreButton.ToolTip="Also changes the Ore filter on this MFD’s Radar page.";
            oreRow.Children.Add(oreButton);
        }
        oreRow.Children.Add(legend);
        void DescribeScan()
        {
            if (oreButton!=null) oreButton.Content=showOre ? "Hide Ore Hotspots" : "Show Ore Hotspots";
            legend.Foreground=showOre ? Ink : Paint("#FFE36D");
            legend.Text=!showOre ? "Ore Detection is disabled in OCS Radar. Enable to see Ore deposits." :
                selectedKey==null ? "" : multiplayer ? (deposits.Count==0 ?
                "No detector contacts on this asteroid. Topo range does not extend ore detection." :
                "Green · SE2 detector contacts only     Hover for details") : deposits.Count==0 ? "No ore signals in this scan" :
                "Green · Detected     Amber ? · Possible ore     Hover for details";
            legend.ToolTip=null;
            if (scanStyle==3 && showOre && deposits.Count>0)
            {
                bool measured=deposits.Any(d=>d.Fraction.HasValue);
                legend.Text=measured ? "Local ore estimate    " : multiplayer ? "Detector clusters    " : "Signal clusters    ";
                void Key(string label,string color) =>
                    legend.Inlines.Add(new System.Windows.Documents.Run(label) { Foreground=Paint(color) });
                Key("Low   ","#66F39B");
                Key("Medium   ","#FFE36D");
                Key("High","#FF8374");
                legend.Inlines.Add("    ·    Orbit to see all sides");
                legend.ToolTip=measured
                    ? "Colors estimate the share of nearby solid samples containing this ore. Amber ? marks estimates. Green labels mark detector contacts. Colors do not measure yield."
                    : "Green shows an isolated reading. Yellow and red show more overlapping readings. Ore concentration is unavailable.";
            }
            detail.Text=summary+(showOre ? materials : "");
        }
        void SyncOre()
        {
            if (display==null || display.RadarOreEnabled==showOre) return;
            showOre=display.RadarOreEnabled;
            heatmap=null;
            area.ToolTip=null;
            DescribeScan();
            Draw();
        }
        ToolTipService.SetInitialShowDelay(area,120);
        area.MouseMove+=(_,e)=>
        {
            var cursor=e.GetPosition(area);
            var hit=labels.FirstOrDefault(l=>(cursor-l.Pixel).LengthSquared<=121);
            if (!Equals(area.ToolTip,hit.Text)) area.ToolTip=hit.Text;
        };
        void Draw()
        {
            if (vertices.Length==0 || panel.ActualWidth<2 || panel.ActualHeight<2) return;
            double ratio=Math.Min(VisualTreeHelper.GetDpi(panel).DpiScaleX,1920/Math.Max(panel.ActualWidth,panel.ActualHeight));
            int w=(int)(panel.ActualWidth*ratio),h=(int)(panel.ActualHeight*ratio);
            double scale=.46*Math.Min(w,h)/extent*zoom;
            bool heated=scanStyle==3 && showOre && deposits.Count>0;
            if (scanStyle==3 && heatmap==null)
            {
                heatmap=new AsteroidHeatmap(vertices,indices,extent,heated ? deposits.Select(v=>
                    new AsteroidHeatmap.Reading(new((float)(v.X/extent),(float)(v.Y/extent),(float)(v.Z/extent)),v.Fraction)).ToArray() : []);
            }
            raster.Begin(w,h,w*.5,h*.5,scale,extent,yaw,tilt,scanStyle,enablePicking:heated);
            raster.Add(vertices,indices,extent,partial,id:0,tint:scanStyle==3 ? heatmap?.Surface : null);
            labels.Clear();
            oreNames.Clear();
            if (showOre) for (int i=0;i<deposits.Count;i++)
            {
                var v=deposits[i];
                double x=v.X,y=v.Y,z=v.Z;
                if (heated)
                {
                    var surface=heatmap!.Anchors[i];
                    x=surface.X*extent; y=surface.Y*extent; z=surface.Z*extent;
                }
                double across=x*Math.Cos(yaw)-y*Math.Sin(yaw);
                double ahead=x*Math.Sin(yaw)+y*Math.Cos(yaw);
                int px=(int)(w*.5+across*scale),py=(int)(h*.5-(ahead*Math.Sin(tilt)+z*Math.Cos(tilt))*scale);
                if ((uint)px>=w || (uint)py>=h) continue;
                // In Heatmap the labels follow the visible crust. Orbit to see the far side.
                if (heated && raster.DepthAt((px+.5)/w,(py+.5)/h) is double front &&
                    ahead*Math.Cos(tilt)-z*Math.Sin(tilt)>front+Math.Max(extent*.025,2/scale)) continue;
                var sample=heated && v.Fraction is float fraction ? $"  ·  Local sample ≈ {fraction:P0}" : "";
                labels.Add((new(px/ratio,py/ratio),$"{(v.Estimate ? "Possible" : "Detected")} {v.Name}  ·  ≈ {v.Distance:N0} m at capture{sample}"));
                oreNames.Add(new(px/ratio,py/ratio),v.Name,v.Estimate);
                int color=v.Estimate ? unchecked((int)0xFFFFB84C) : unchecked((int)0xFF76FFAD);
                for (int dy=-8;dy<=8;dy++)
                for (int dx=-8;dx<=8;dx++)
                {
                    int r=dx*dx+dy*dy;
                    if ((uint)(px+dx)>=w || (uint)(py+dy)>=h) continue;
                    if (heated)
                    {
                        if (r is >=9 and <=30)
                            raster.Pixels[(py+dy)*w+px+dx]=r is >=13 and <=21 ? unchecked((int)0xFFFFFFFF) : unchecked((int)0xFF10212D);
                        continue;
                    }
                    if (r>64 || r is >16 and <25) continue;
                    raster.Pixels[(py+dy)*w+px+dx]=r is <=9 or >=29 and <=49 ? color : unchecked((int)0xFF10212D);
                }
            }
            if (image==null || image.PixelWidth!=w || image.PixelHeight!=h)
                area.Source=image=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);
            image.WritePixels(new Int32Rect(0,0,w,h),raster.Pixels,w*4,0);
        }
        void Reset() { yaw=0; tilt=.6; zoom=1; Draw(); }
        void Choose(ScanChoice choice)
        {
            var rock=choice.Rock;
            selectedKey=choice.Key;
            highlightedScan=(window,choice.Key,Number(choice.Key));
            InvalidateVisual();
            gps?.Select(rock.Marker);
            missingMs=-1;
            warning.Visibility=Visibility.Collapsed;
            partial=rock.Partial;
            var data=choice.Frame;
            var captured=choice.Captured.ToLocalTime();
            double scanRange=altitudeLimit;
            var p=rock.Points;
            double loX=double.PositiveInfinity,loY=loX,loZ=loX,hiX=-loX,hiY=-loX,hiZ=-loX;
            for(int i=0;i+2<p.Length;i+=3)
            {
                double x=p[i]*data.Range,y=p[i+1]*data.Range,z=p[i+2];
                loX=Math.Min(loX,x); hiX=Math.Max(hiX,x);
                loY=Math.Min(loY,y); hiY=Math.Max(hiY,y);
                loZ=Math.Min(loZ,z); hiZ=Math.Max(hiZ,z);
            }
            double cx=(hiX+loX)*.5,cy=(hiY+loY)*.5,cz=(hiZ+loZ)*.5;
            extent=1;
            for(int i=0;i+2<p.Length;i+=3)
            {
                double x=p[i]*data.Range-cx,y=p[i+1]*data.Range-cy,z=p[i+2]-cz;
                extent=Math.Max(extent,Math.Sqrt(x*x+y*y+z*z)+.1);
            }
            vertices=new float[p.Length];
            indices=rock.Indices;
            for(int i=0;i+2<p.Length;i+=3)
            {
                vertices[i]=(float)((p[i]*data.Range-cx)/extent);
                vertices[i+1]=(float)((p[i+1]*data.Range-cy)/extent);
                vertices[i+2]=(float)(p[i+2]-cz);
            }
            heatmap=null;
            deposits.Clear();
            var names=new HashSet<string>();
            // Keep these positions in the captured model's coordinate frame even when hidden.
            foreach(var t in data.Contacts.Where(t=>t.Kind=="Ore"))
            {
                double x=t.X*data.Range,y=t.Y*data.Range,z=t.Elevation;
                bool estimate=t.Relation=="Sample";
                if (!double.IsFinite(x+y+z) || (estimate && multiplayer)) continue;
                if (estimate ? t.Id!=$"rock/{choice.Id}" :
                    x<loX || x>hiX || y<loY || y>hiY || z<loZ || z>hiZ) continue;
                double distance=Math.Sqrt(x*x+y*y+z*z);
                if (distance>scanRange) continue;
                string mineral=string.IsNullOrWhiteSpace(t.Name) ? "Ore" : t.Name.Trim();
                float? fraction=estimate && t.OreFraction is >=0 and <=1 ? t.OreFraction : null;
                deposits.Add((x-cx,y-cy,z-cz,estimate,mineral,distance,fraction));
                names.Add(mineral);
            }
            summary=(rock.Partial ? "Partial surface" : "Snapshot") + $"   ·   {captured:HH:mm:ss}   ·   Approx. span {hiX-loX:N0} × {hiY-loY:N0} × {hiZ-loZ:N0} m";
            materials=names.Count>0 ? "   ·   "+string.Join(", ",names.Take(5)) : "";
            area.ToolTip=null;
            DescribeScan();
            Reset();
        }
        void RemoveHighlight()
        {
            // A replacement window picks its rock before the old window closes.
            if (highlightedScan?.Owner!=window) return;
            highlightedScan=null;
            InvalidateVisual();
        }
        void ClearScan()
        {
            selectedKey=null;
            RemoveHighlight();
            gps?.Select(null);
            vertices=[];
            indices=[];
            labels.Clear();
            oreNames.Clear();
            heatmap=null;
            deposits.Clear();
            area.Source=image=null;
            area.ToolTip=null;
            summary="No asteroids in range";
            materials="";
            DescribeScan();
            warning.Visibility=Visibility.Collapsed;
        }

        bool updating=false;
        ScanChoice[] available=[];
        string[] keys=[];
        var numbers=new Dictionary<string,int>();
        int nextNumber=1;
        int Number(string key)
        {
            if (!numbers.TryGetValue(key,out int n)) numbers[key]=n=nextNumber++;
            return n;
        }
        void Step(int direction)
        {
            select.IsDropDownOpen=false;
            RefreshScans();
            if (available.Length==0) return;
            int index=Array.FindIndex(available,c=>c.Key==selectedKey);
            // During the grace period the missing scan is not a navigation target.
            int target=index<0 ? (direction>0 ? 0 : available.Length-1)
                : (index+direction+available.Length)%available.Length;
            if (available[target].Key==selectedKey) return;
            Choose(available[target]);
            UpdatePicker();
        }
        void UpdatePicker()
        {
            previous.IsEnabled=nextScan.IsEnabled=available.Any(item=>item.Key!=selectedKey);
            // Keep the open list stable while a pilot points at a row. Resolve a
            // click by body identity against the newest scan, never by row number.
            if (select.IsDropDownOpen) return;
            var rows=available.Select(item=>(item.Key,
                Text:$"Scan {Number(item.Key)}  ·  {Bearing(item.Rock,item.Frame.Range)}  ·  ≈ {item.Distance:N0} m")).ToList();
            if (selectedKey!=null && !rows.Any(row=>row.Key==selectedKey))
                rows.Insert(0,(selectedKey,$"Scan {Number(selectedKey)}  ·  Out of range"));
            updating=true;
            try
            {
                keys=rows.Select(r=>r.Key).ToArray();
                if (select.ItemsSource is not string[] old || !old.SequenceEqual(rows.Select(r=>r.Text)))
                    select.ItemsSource=rows.Select(r=>r.Text).ToArray();
                select.SelectedIndex=Array.IndexOf(keys,selectedKey);
                select.IsEnabled=rows.Count!=0;
            }
            finally { updating=false; }
        }
        select.SelectionChanged+=(_,_)=>
        {
            int index=select.SelectedIndex;
            if (updating || index<0 || index>=keys.Length || keys[index]==selectedKey) return;
            if (available.FirstOrDefault(item=>item.Key==keys[index]) is { } next) Choose(next);
            UpdatePicker();
        };
        select.DropDownClosed+=(_,_)=>UpdatePicker();

        // Only new Topo reports count. A missing frame or suspended stream
        // must not evict a scan simply because time passed on the desktop.
        DateTimeOffset lastReport=default;
        long lastTick=0;
        void RefreshScans()
        {
            if (latest is not { Range:>0 } report || timestamp==lastReport ||
                DateTimeOffset.UtcNow-timestamp>TimeSpan.FromSeconds(1.5) ||
                report is { Asteroids:null, Altitude:null }) return;
            lastReport=timestamp;
            long now=Environment.TickCount64;
            long elapsed=now-lastTick;
            lastTick=now;
            available=report.Altitude!=null ? [] : (report.Asteroids ?? [])
                .Select((rock,id)=>new ScanChoice(rock,id,DistanceTo(rock,report.Range),report,timestamp))
                .Where(item=>item.Distance<=altitudeLimit && item.Rock.Points.Length>=9 && item.Rock.Indices.Length>=3)
                .OrderBy(item=>item.Distance).DistinctBy(item=>item.Key).ToArray();
            foreach (var item in available) Number(item.Key);

            if (selectedKey!=null && !available.Any(item=>item.Key==selectedKey))
            {
                if (missingMs<0) missingMs=0;
                else if (elapsed is >0 and <1500) missingMs+=elapsed;
                if (missingMs>=15000)
                {
                    select.IsDropDownOpen=false;
                    ClearScan();
                }
                else
                {
                    int seconds=15-(int)(missingMs/1000);
                    warning.Text=$"Selected Asteroid has moved beyond scan range. View will disappear in {seconds} " +
                        (seconds==1 ? "second" : "seconds");
                    warning.Visibility=Visibility.Visible;
                }
            }
            else
            {
                missingMs=-1;
                warning.Visibility=Visibility.Collapsed;
            }
            if (selectedKey==null && available.Length!=0)
            {
                var target = requestedKey==null ? available[0] : available.FirstOrDefault(c=>c.Key==requestedKey);
                if (target != null) Choose(target);
                requestedKey=null;
            }
            UpdatePicker();
        }
        previous.Click+=(_,_)=>Step(-1);
        nextScan.Click+=(_,_)=>Step(1);
        var monitor=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(250) };
        monitor.Tick+=(_,_)=>{ SyncOre(); RefreshScans(); gps?.Refresh(); };
        window.Loaded+=(_,_)=>monitor.Start();
        window.Closed+=(_,_)=> { monitor.Stop(); RemoveHighlight(); };
        var styles=new UniformGrid { Columns=4,Width=styleWidth,HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,0,8,0) };
        void HighlightStyle()
        {
            for (int i=0;i<styles.Children.Count;i++)
            {
                var button=(Button)styles.Children[i];
                Selector.SetIsSelected(button,i==scanStyle);
                System.Windows.Automation.AutomationProperties.SetItemStatus(button,i==scanStyle ? "Selected" : "");
            }
        }
        foreach (var label in new[] { "Solid","Contour","Wireframe","Heatmap" })
        {
            int index=styles.Children.Count;
            var button=new Button { Content=label,Padding=new Thickness(3,3,3,3),
                Margin=new Thickness(index==0 ? 0 : 2,0,index==styles.Columns-1 ? 0 : 2,0) };
            button.Click+=(_,_)=>
            {
                if (index==scanStyle) return;
                scanStyle=index;
                HighlightStyle();
                preferences.InspectorStyle=index;
                display?.InspectorChanged?.Invoke();
                area.ToolTip=null;
                DescribeScan();
                Draw();
            };
            styles.Children.Add(button);
        }
        HighlightStyle();
        var save=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(180) };
        void Remember()
        {
            save.Stop();
            if (window.WindowState==WindowState.Minimized) return;
            var rect=window.WindowState==WindowState.Maximized ? window.RestoreBounds :
                new Rect(window.Left,window.Top,window.ActualWidth,window.ActualHeight);
            if (rect.IsEmpty || !double.IsFinite(rect.Left) || !double.IsFinite(rect.Top) ||
                rect.Width<window.MinWidth || rect.Height<window.MinHeight) return;
            var placement=new ScanPlacement(rect.Left,rect.Top,rect.Width,rect.Height,
                window.WindowState==WindowState.Maximized,WindowMonitors.Locate(rect));
            if (preferences.InspectorPlacement==placement) return;
            preferences.InspectorPlacement=placement;
            display?.InspectorChanged?.Invoke();
        }
        void Queue(object? sender,EventArgs args)
        {
            if (!window.IsLoaded) return;
            save.Stop();
            save.Start();
        }
        save.Tick+=(_,_)=>Remember();
        window.LocationChanged+=Queue;
        window.SizeChanged+=Queue;
        window.StateChanged+=Queue;
        window.Closing+=(_,_)=>{ if (save.IsEnabled) Remember(); };
        window.Closed+=(_,_)=>save.Stop();
        panel.SizeChanged+=(_,_)=>Draw();
        panel.MouseLeftButtonDown+=(_,e)=>
        {
            if(e.ClickCount==2) { Reset(); return; }
            if(panel.CaptureMouse()) last=e.GetPosition(panel);
        };
        panel.MouseMove+=(_,e)=>
        {
            if(last is not { } start || !panel.IsMouseCaptured) return;
            var pos=e.GetPosition(panel);
            yaw+=(pos.X-start.X)*.012;
            tilt=Math.Clamp(tilt+(pos.Y-start.Y)*.012,-Math.PI/2,Math.PI/2);
            last=pos; Draw();
        };
        panel.MouseLeftButtonUp+=(_,_)=>panel.ReleaseMouseCapture();
        panel.LostMouseCapture+=(_,_)=>last=null;
        panel.MouseWheel+=(_,e)=>{ zoom=Math.Clamp(zoom*Math.Pow(1.16,e.Delta/120d),.35,8); Draw(); e.Handled=true; };
        DockPanel.SetDock(picker,Dock.Top);
        root.Children.Add(picker);
        var tools=new WrapPanel { Margin=new Thickness(0,6,0,0) };
        tools.Children.Add(styles);
        tools.Children.Add(NavigationButton("Reset view",Reset));
        if (gps!=null) tools.Children.Add(gps.Add);
        DockPanel.SetDock(tools,Dock.Top); root.Children.Add(tools);
        DockPanel.SetDock(oreRow,Dock.Top); root.Children.Add(oreRow);
        if (gps!=null) { DockPanel.SetDock(gps.Content,Dock.Top); root.Children.Add(gps.Content); }
        DockPanel.SetDock(warning,Dock.Top); root.Children.Add(warning);
        DockPanel.SetDock(detail,Dock.Top); root.Children.Add(detail);
        DockPanel.SetDock(hint,Dock.Bottom); root.Children.Add(hint);
        root.Children.Add(panel);
        DescribeScan();
        bool targeted=requestedKey!=null;
        RefreshScans();
        // Don't silently select a different rock when the clicked body just left range.
        if (targeted && selectedKey==null) { window.Close(); return null; }
        return window;
    }
}
