using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ocs.Lcd;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class GroundRadarView
{
    internal bool CanInspect => !DockingActive && latest is {Altitude:null,Asteroids:{Length:>0}} data &&
        data.Asteroids.Any(r=>r.Points.Length>=9 && r.Indices.Length>=3 && DistanceTo(r,data.Range)<=altitudeLimit);

    private static double DistanceTo(Rock rock,double range)
    {
        double nearest=double.PositiveInfinity;
        var p=rock.Points;
        for(int i=0;i+2<p.Length;i+=3)
            nearest=Math.Min(nearest,(p[i]*p[i]+p[i+1]*p[i+1])*range*range+p[i+2]*p[i+2]);
        return Math.Sqrt(nearest);
    }

    private sealed record ScanChoice(Rock Rock,int Id,double Distance,Snapshot Frame,DateTimeOffset Captured)
    {
        // Older plugins only supplied an ordered list. New scans carry a body ID.
        internal string Key => Rock.Body ?? (Rock.Partial ? "partial" : $"legacy/{Id}");
    }

    internal Window? Inspect(Window owner)
    {
        if (!CanInspect) return null;
        string? selectedKey=null;
        bool partial=false;
        long missingMs=-1;
        var root=new DockPanel { Margin=new Thickness(14) };
        var window=new Window { Title="Topo Radar · Asteroid inspection",Owner=owner,Width=640,Height=540,
            MinWidth=460,MinHeight=330,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Shell,Foreground=Ink,Content=root };
        var display=owner as MfdDisplayWindow;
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
        var tools=new WrapPanel();
        static string Bearing(Rock rock,double range)
        {
            double x=0,y=0,z=0;
            var p=rock.Points;
            for (int i=0;i+2<p.Length;i+=3) { x+=p[i]*range; y+=p[i+1]*range; z+=p[i+2]; }
            if (Math.Abs(z)>Math.Max(Math.Abs(x),Math.Abs(y))) return z>0 ? "Above" : "Below";
            if (Math.Abs(x)>Math.Abs(y)) return x>0 ? "Right" : "Left";
            return y>0 ? "Ahead" : "Behind";
        }
        var select=new ComboBox { MinWidth=168,Margin=new Thickness(0,0,8,0),
            ToolTip="Select an asteroid by direction and nearest sampled surface. The view stays fixed as you fly." };
        var warning=new TextBlock { Foreground=Paint("#FFD071"),TextWrapping=TextWrapping.Wrap,
            FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed };
        var style=new ComboBox { ItemsSource=new[]{"Solid","Contour","Wireframe"},SelectedIndex=preferences.InspectorStyle is >=0 and <=2 ? preferences.InspectorStyle.Value : AsteroidStyle,MinWidth=105,Margin=new Thickness(0,0,8,0) };
        var detail=new TextBlock { TextWrapping=TextWrapping.Wrap,Foreground=Accent,Margin=new Thickness(0,8,0,8) };
        var hint=new TextBlock { Text="Drag to orbit    ·    Scroll to zoom    ·    Double-click to reset",
            Foreground=Ink,Margin=new Thickness(0,8,0,0),TextWrapping=TextWrapping.Wrap };
        var area=new Image { Stretch=Stretch.Fill,Cursor=Cursors.SizeAll };
        var panel=new Border { Background=Surface,Child=area,ClipToBounds=true };
        var raster=new RockRaster();
        WriteableBitmap? image=null;
        double yaw=0, tilt=0, zoom=1, extent=1;
        System.Windows.Point? last=null;
        float[] vertices=[];
        int[] indices=[];
        var deposits=new List<(double X,double Y,double Z,bool Estimate,string Name,double Distance)>();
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
                selectedKey==null ? "" : deposits.Count==0 ? "No ore signals in this scan" :
                "Amber · Possible ore     Green · Detector contact     Hover for details";
            detail.Text=summary+(showOre ? materials : "");
        }
        void SyncOre()
        {
            if (display==null || display.RadarOreEnabled==showOre) return;
            showOre=display.RadarOreEnabled;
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
            double ratio=Math.Min(1,1000/Math.Max(panel.ActualWidth,panel.ActualHeight));
            int w=(int)(panel.ActualWidth*ratio),h=(int)(panel.ActualHeight*ratio);
            double scale=.46*Math.Min(w,h)/extent*zoom;
            raster.Begin(w,h,w*.5,h*.5,scale,extent,yaw,tilt,style.SelectedIndex);
            raster.Add(vertices,indices,extent,partial);
            labels.Clear();
            if (showOre) foreach (var v in deposits)
            {
                double across=v.X*Math.Cos(yaw)-v.Y*Math.Sin(yaw);
                double ahead=v.X*Math.Sin(yaw)+v.Y*Math.Cos(yaw);
                int px=(int)(w*.5+across*scale),py=(int)(h*.5-(ahead*Math.Sin(tilt)+v.Z*Math.Cos(tilt))*scale);
                if ((uint)px>=w || (uint)py>=h) continue;
                labels.Add((new(px/ratio,py/ratio),$"{(v.Estimate ? "Possible" : "Detected")} {v.Name}  ·  ≈ {v.Distance:N0} m at capture"));
                int color=v.Estimate ? unchecked((int)0xFFFFB84C) : unchecked((int)0xFF76FFAD);
                for (int dy=-8;dy<=8;dy++)
                for (int dx=-8;dx<=8;dx++)
                {
                    int r=dx*dx+dy*dy;
                    if ((uint)(px+dx)>=w || (uint)(py+dy)>=h || r>64 || r is >16 and <25) continue;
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
            deposits.Clear();
            var names=new HashSet<string>();
            // Keep these positions in the captured model's coordinate frame even when hidden.
            foreach(var t in data.Contacts.Where(t=>t.Kind=="Ore"))
            {
                double x=t.X*data.Range,y=t.Y*data.Range,z=t.Elevation;
                bool estimate=t.Relation=="Sample";
                if (estimate ? t.Id!=$"rock/{choice.Id}" :
                    x<loX || x>hiX || y<loY || y>hiY || z<loZ || z>hiZ) continue;
                double distance=Math.Sqrt(x*x+y*y+z*z);
                if (distance>scanRange) continue;
                deposits.Add((x-cx,y-cy,z-cz,estimate,t.Name??"ore",distance));
                names.Add(t.Name??"Ore");
            }
            summary=(rock.Partial ? "Partial surface" : "Snapshot") + $"   ·   {captured:HH:mm:ss}   ·   Approx. span {hiX-loX:N0} × {hiY-loY:N0} × {hiZ-loZ:N0} m";
            materials=names.Count>0 ? "   ·   "+string.Join(", ",names.Take(5)) : "";
            area.ToolTip=null;
            DescribeScan();
            Reset();
        }
        void ClearScan()
        {
            selectedKey=null;
            gps?.Select(null);
            vertices=[];
            indices=[];
            labels.Clear();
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
        void UpdatePicker()
        {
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
                .OrderBy(item=>item.Distance).ToArray();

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
            if (selectedKey==null && available.Length!=0) Choose(available[0]);
            UpdatePicker();
        }
        var monitor=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(250) };
        monitor.Tick+=(_,_)=>{ SyncOre(); RefreshScans(); gps?.Refresh(); };
        window.Loaded+=(_,_)=>monitor.Start();
        window.Closed+=(_,_)=>monitor.Stop();
        style.SelectionChanged+=(_,_)=>
        {
            if (style.SelectedIndex<0) return;
            preferences.InspectorStyle=style.SelectedIndex;
            display?.InspectorChanged?.Invoke();
            Draw();
        };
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
        tools.Children.Add(select);
        tools.Children.Add(style);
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
        RefreshScans();
        return window;
    }
}
