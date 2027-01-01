using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private static readonly Brush DisplayBase=ColorBrush("#040C14"), DisplayRail=ColorBrush("#0B1722"),
        DisplayCard=ColorBrush("#0E1C29"), DisplayActiveTab=ColorBrush("#133347"),
        DisplayCyan=ColorBrush("#65E4FC"), DisplayGreen=ColorBrush("#52EDC1"), TabInk=ColorBrush("#B3CCDE");
    private string? markedPage;
    private TextBlock? statusSpeed, statusGravity;
    private Border? displayFooter;
    private FrameworkElement? displayLogo;

    private FrameworkElement DisplayMark()
    {
        var mark=new System.Windows.Shapes.Path { Data=Geometry.Parse("M9,1 L1,6 1,15 6,18 M12,18 L17,15 17,6 9,1 M5,14 L9,5 13,14 9,12 Z"),
            Stroke=DisplayCyan, StrokeThickness=1.35, Width=20, Height=20, Margin=new Thickness(0,0,7,0),
            VerticalAlignment=VerticalAlignment.Center };
        return displayLogo=mark;
    }

    private void MarkCurrentPage()
    {
        markedPage=settings.Page;
        foreach (var (name,button) in pageButtons)
        {
            bool current=name==markedPage;
            button.Background=current ? DisplayActiveTab : DisplayRail;
            button.Foreground=current ? DisplayCyan : TabInk;
            button.BorderBrush=current ? DisplayCyan : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,current ? "Selected" : "");
        }
    }

    private void FitDisplay()
    {
        var h=pageLayout.ActualHeight;
        bool wide=pageLayout.ActualWidth>=720;
        if (displayLogo!=null) displayLogo.Visibility=pageLayout.ActualWidth>=430 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in pageButtons.Values)
        {
            var parent=button.Parent;
            if (parent==null) continue;
            bool side=parent!=horizontalButtons;
            double count=settings.PageButtonPosition==MfdPageButtonPosition.BothSides ? Math.Ceiling(Pages.Length*.5) : Pages.Length;
            button.MinHeight=side ? Math.Clamp(Math.Floor(h/count),30,58) : h>=440 ? 46 : 32;
        }
        if (displayFooter!=null) UpdateDisplayStatus();
        if (wide && h>=430) RevealCurrentTab();
    }

    private Border BuildDisplayStatus()
    {
        var footer=new DockPanel();
        var stream=BuildCockpitStreamControls();
        DockPanel.SetDock(stream,Dock.Right);
        footer.Children.Add(stream);
        statusSpeed=Label("",Ink,13);
        statusGravity=Label("",Ink,13);
        foreach(var field in new[]{statusSpeed,statusGravity})
        {
            field.VerticalAlignment=VerticalAlignment.Center;
            field.FontWeight=FontWeights.SemiBold;
            field.Margin=new Thickness(8,0,8,0);
            field.TextWrapping=TextWrapping.NoWrap;
            field.TextTrimming=TextTrimming.CharacterEllipsis;
            footer.Children.Add(field);
        }
        return displayFooter=new Border { Child=footer, Background=DisplayCard,BorderBrush=Line,
            BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(4), Margin=new Thickness(0,4,0,0),
            Padding=new Thickness(2,2,2,2), MinHeight=30 };
    }

    private void UpdateDisplayStatus()
    {
        if (displayFooter==null) return;
        bool streaming=streamControls?.Visibility==Visibility.Visible;
        double w=pageLayout.ActualWidth-(leftTabs.Visibility==Visibility.Visible ? leftTabs.ActualWidth+9 : 0)
            -(rightTabs.Visibility==Visibility.Visible ? rightTabs.ActualWidth+9 : 0);
        bool room=pageLayout.ActualHeight>=325 && settings.Page is not ("Radar" or "Ground Radar") &&
            frame!=null && String(frame,"Status").Length==0;
        var speed=OptionalNumber(frame,"FlightSpeed") ?? OptionalNumber(Member(frame,"Radar"),"SpeedMetersPerSecond");
        var gravity=OptionalNumber(Member(Member(frame,"Details"),"Flight"),"GravityG");
        double free=w-(streaming ? (streamFeedback?.Text.Length>0 ? 440 : 165) : 0);
        bool showSpeed=room && free>=165 && speed is >=0, showGravity=room && free>=310 && gravity is >=0;
        statusSpeed!.Visibility=showSpeed ? Visibility.Visible : Visibility.Collapsed;
        statusGravity!.Visibility=showGravity ? Visibility.Visible : Visibility.Collapsed;
        if (showSpeed) statusSpeed.Text=$"Ship speed    {speed:0.0} m/s";
        if (showGravity) statusGravity.Text=$"Gravity    {gravity:0.00} g";
        displayFooter.Visibility=streaming || showSpeed || showGravity ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border DisplayTile(UIElement child) => new() { Child=child, CornerRadius=new CornerRadius(5),
        Background=DisplayRail, BorderBrush=Line, BorderThickness=new Thickness(1), Padding=new Thickness(9,6,9,6),
        Margin=new Thickness(2,2,3,4) };

    internal static void CheckModernDisplays(string path)
    {
        if(!MfdCoordinator.IsSelfCheck) throw new InvalidOperationException();
        var sample=FlightPanelSample.Frame(0,"Flight");
        var prefs=new MfdDisplaySettings { RadarZoom=2000, TopoDockingView=false };
        var display=new MfdDisplayWindow(1,prefs,()=>{}) { Left=-3400,Top=0,Width=880,Height=568 };
        try
        {
            display.Show();
            foreach(var (page,edge) in new[]{ ("Radar",MfdPageButtonPosition.Top),("Ground Radar",MfdPageButtonPosition.Left),
                     ("Systems",MfdPageButtonPosition.Right), ("Autopilot",MfdPageButtonPosition.Bottom),
                     ("Damage",MfdPageButtonPosition.BothSides) })
            {
                prefs.Page=page;
                prefs.PageButtonPosition=edge;
                display.RefreshPageButtons();
                display.Refresh(sample,"Connected");
                if(page=="Autopilot")
                {
                    display.flightStatus!.Text="Route estimate · Loaded space only";
                    display.flightEta!.Text="ETA  00:02:09";
                    display.forecast!.Text="Planned 31.85 km\nGravity  0.68 g\nLift margin  +42%\nStopping distance  1.83 km";
                }
                if(page=="Ground Radar") display.ShowPanelSample(FlightPanelSample.Terrain);
                if(page=="Damage" && (display.damageViews?.Top is not {HasData:true,Markers.Length:1} ||
                    display.damageViews.Side is not {HasData:true,Markers.Length:1}))
                    throw new InvalidOperationException("Standalone Damage MFD lost its paired hull views.");
                display.UpdateLayout();
                display.pageButtons[page].BringIntoView();
                if(!display.HasPageButtonsAt(edge) || display.pageButtons[page].BorderBrush!=DisplayCyan)
                    throw new InvalidOperationException("Missing active page indicator.");
                foreach(var preset in MfdBezel.Styles)
                {
                    prefs.ShowBezel=preset.Style!=MfdBezelStyle.Borderless;
                    prefs.BezelStyle=preset.Style;
                    display.RefreshBezel();
                    display.UpdateLayout();
                    if(display.screen.Margin.Left!=MfdBezel.Index(true,preset.Style)*6 || display.pageContent.ActualHeight<200)
                        throw new InvalidOperationException("Incorrect instrument aperture.");
                    if(page=="Radar" || preset.Style==MfdBezelStyle.Edge)
                        display.CapturePreview(path+".instrument-"+page.Replace(" ","")+"-"+preset.Name+".png");
                }
            }
        }
        finally {display.Close();}
    }

    private static TextBlock DisplayHeading(string text) => new() { Text=text, Foreground=Ink,
        FontWeight=FontWeights.SemiBold, FontSize=14, Margin=new Thickness(3,4,2,8), TextWrapping=TextWrapping.Wrap };

    private static UIElement DamageSummary(JsonElement snapshot,bool compact)
    {
        var row=new UniformGrid { Rows=1 };
        void Count(string title,string field,Brush color)
        {
            var value=Number(snapshot,field);
            var card=new StackPanel();
            card.Children.Add(Label(title,Muted,11));
            var count=Label(value.ToString("N0"),value>0 ? color : Ink,20);
            count.FontWeight=FontWeights.SemiBold;
            count.Margin=new Thickness(0);
            card.Children.Add(count);
            row.Children.Add(DisplayTile(card));
        }
        Count("DAMAGED","Damaged",Amber);
        Count(compact ? "MISSING" : "RECENTLY MISSING","Missing",Red);
        Count("PRESENT","Blocks",DisplayCyan);
        return row;
    }

    private sealed class LevelStrip(double level, Brush ink) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            int bars=Math.Clamp((int)(ActualWidth/10),6,35);
            double step=ActualWidth/bars;
            for(int i=0;i<bars;i++)
                dc.DrawRectangle(i<Math.Round(bars*level/100) ? ink : Line,null,
                    new Rect(i*step,0,Math.Max(0,step-2),ActualHeight));
        }
    }

    private static void ResourceTile(Panel target,string name,string detail,double? level,string? estimate=null)
    {
        var card=new StackPanel();
        var heading=new DockPanel();
        var ink=name switch { "Battery"=>DisplayGreen,"Oxygen"=>ColorBrush("#91C5FF"),
            "Cargo"=>ColorBrush("#BCB9FF"),_=>DisplayCyan };
        if(level is double n && double.IsFinite(n))
        {
            var amount=Label($"{n:0.#}%",ink,19);
            amount.FontWeight=FontWeights.SemiBold;
            DockPanel.SetDock(amount,Dock.Right);
            heading.Children.Add(amount);
        }
        var title=Label(name,Ink,14);
        title.FontWeight=FontWeights.SemiBold;
        title.VerticalAlignment=VerticalAlignment.Center;
        heading.Children.Add(title);
        card.Children.Add(heading);
        if(level is double v && double.IsFinite(v))
            card.Children.Add(new LevelStrip(Math.Clamp(v,0,100),ink) { Height=10,Margin=new Thickness(0,2,0,6) });
        if(detail.Length>0) card.Children.Add(Label(detail,Muted,12));
        if(estimate!=null) card.Children.Add(Label(estimate,Muted,11));
        target.Children.Add(DisplayTile(card));
    }
}
