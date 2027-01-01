using System.Windows;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

// Values 0–4 are persisted in older MFD seat layouts and FPS profiles.
internal enum MfdBezelStyle { FlightDeck, Industrial, Avionics, Explorer, RetroTerminal, Borderless, Edge, Bridge, Vector }

internal sealed class MfdBezel : FrameworkElement
{
    internal static readonly (MfdBezelStyle Style,string Name)[] Styles =
    [
        (MfdBezelStyle.Borderless,"Borderless"), (MfdBezelStyle.Edge,"Edge"),
        (MfdBezelStyle.Bridge,"Bridge"), (MfdBezelStyle.Vector,"Vector")
    ];

    internal static MfdBezelStyle Resolve(bool enabled,MfdBezelStyle style) => !enabled
        ? MfdBezelStyle.Borderless : style switch
        {
            MfdBezelStyle.FlightDeck or MfdBezelStyle.Explorer => MfdBezelStyle.Bridge,
            MfdBezelStyle.Industrial or MfdBezelStyle.RetroTerminal => MfdBezelStyle.Vector,
            MfdBezelStyle.Avionics => MfdBezelStyle.Edge,
            MfdBezelStyle.Edge or MfdBezelStyle.Bridge or MfdBezelStyle.Vector => style,
            _ => MfdBezelStyle.Borderless
        };

    internal static int Index(bool enabled,MfdBezelStyle style) =>
        Array.FindIndex(Styles, item=>item.Style==Resolve(enabled,style));

    private MfdBezelStyle style;
    private int depth;
    internal MfdBezel() { IsHitTestVisible=false; Visibility=Visibility.Collapsed; }
    internal Thickness Apply(bool enabled,MfdBezelStyle selected)
    {
        style=Resolve(enabled,selected);
        depth=style switch { MfdBezelStyle.Vector=>18, MfdBezelStyle.Bridge=>12, MfdBezelStyle.Edge=>6, _=>0 };
        Visibility=depth==0 ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
        return new Thickness(depth);
    }

    private static Brush Ramp(string first,string last)
    {
        var ramp=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(first),
            (Color)ColorConverter.ConvertFromString(last),70);
        ramp.Freeze();
        return ramp;
    }
    private static readonly Brush Rim=Ramp("#76B2C9","#284B63"), Metal=Ramp("#31495C","#122637"),
        Night=Ramp("#192E40","#091421"), Glow=ColorBrush("#6AE6FF"), Tick=ColorBrush("#51738A"),
        Recess=ColorBrush("#040B11");

    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if(depth==0 || w<80 || h<80) return;
        var cut=style==MfdBezelStyle.Vector;
        // Fill only the frame so the display remains readable at reduced window opacity.
        Geometry Edge(double inset)
        {
            if(!cut || inset>=depth-2)
            {
                var corner=Math.Max(0,(cut ? 22 : depth+4)-inset);
                return new RectangleGeometry(new Rect(inset,inset,w-2*inset,h-2*inset),corner,corner);
            }
            double d=24+inset*.42;
            var shape=new StreamGeometry();
            using var pen=shape.Open();
            pen.BeginFigure(new(inset,d),true,true);
            pen.PolyLineTo([new(d,inset),new(w-d,inset),new(w-inset,d),new(w-inset,h-d),
                new(w-d,h-inset),new(d,h-inset),new(inset,h-d)],true,false);
            return shape;
        }
        void Ring(double outside,double inside,Brush ink)
        {
            var band=new GeometryGroup {FillRule=FillRule.EvenOdd};
            band.Children.Add(Edge(outside));
            band.Children.Add(Edge(inside));
            dc.DrawGeometry(ink,null,band);
        }
        Ring(0,1,Rim);
        Ring(1,depth-2,style==MfdBezelStyle.Bridge ? Metal : Night);
        Ring(depth-2,depth,Recess);
        void LinePair(double x,double y,double length,double size,Brush ink)
        {
            dc.DrawRoundedRectangle(ink,null,new Rect(x,y,length,size),size*.4,size*.4);
            dc.DrawRoundedRectangle(ink,null,new Rect(x,h-y-size,length,size),size*.4,size*.4);
        }
        if(style==MfdBezelStyle.Edge) LinePair(w*.44,1,w*.12,2,Glow);
        else if(!cut)
        {
            foreach(double x in new[]{4d,w-7}) dc.DrawRoundedRectangle(Glow,null,new Rect(x,h*.42,3,h*.16),1,1);
            for(int i=-3;i<=3;i++) LinePair(w*.5+i*10-3,4,6,2,Tick);
        }
        else
        {
            foreach(double x in new[]{7d,w-10})
                for(double y=h*.3;y<h*.7;y+=9) dc.DrawRectangle(Tick,null,new Rect(x,y,3,2));
            double pad=Math.Max(30,w*.05),length=w*.055;
            foreach(bool right in new[]{false,true})
            {
                if(right) dc.PushTransform(new MatrixTransform(-1,0,0,1,w,0));
                LinePair(pad,7,length,4,Glow);
                LinePair(pad+length+6,7,7,4,Glow);
                LinePair(pad+length+18,7,7,4,Tick);
                if(right) dc.Pop();
            }
        }
    }
}
