using System.Windows;
using System.Windows.Media;

namespace VkbHosasControl;

internal enum MfdBezelStyle { FlightDeck, Industrial, Avionics, Explorer, RetroTerminal }

internal sealed class MfdBezel : FrameworkElement
{
    internal static readonly (MfdBezelStyle Style, string Name)[] Styles =
    [
        (MfdBezelStyle.FlightDeck, "Flight Deck"),
        (MfdBezelStyle.Industrial, "Industrial"),
        (MfdBezelStyle.Avionics, "Avionics"),
        (MfdBezelStyle.Explorer, "Explorer"),
        (MfdBezelStyle.RetroTerminal, "Retro Terminal")
    ];
    internal const double Depth = 19;
    internal const double RetroDepth = Depth * 2;
    private sealed record Finish(Brush Frame, Pen Lip, Brush Accent);

    private static readonly IReadOnlyDictionary<MfdBezelStyle, Finish> Finishes =
        new Dictionary<MfdBezelStyle, Finish>
        {
            [MfdBezelStyle.FlightDeck] = MakeFinish("#425260", "#191F26", "#728999", "#70D9EA"),
            [MfdBezelStyle.Industrial] = MakeFinish("#555447", "#292820", "#89816A", "#F2AC57"),
            [MfdBezelStyle.Avionics] = MakeFinish("#393C40", "#17181A", "#666D73", "#A4D998"),
            [MfdBezelStyle.Explorer] = MakeFinish("#31546A", "#121F32", "#507D99", "#9DDFFF")
        };
    private static readonly Pen Recess = MakePen("#05080C", 3);
    private static readonly Pen Edge = MakePen("#11161C", 1);
    private static readonly Brush Fastener = MfdDisplayWindow.ColorBrush("#14191E");
    private static readonly Brush TopShadow = Ramp("#3A000000", "#FF05080C", 90);
    private static readonly Brush BottomLight = Ramp("#476F8792", "#75000000", 90);
    private static readonly Brush LeftShadow = Ramp("#30000000", "#D0000000", 0);
    private static readonly Brush RightLight = Ramp("#182D4759", "#60000000", 0);
    private static readonly Brush RetroHousing = Ramp("#9F9877", "#423D30", 58);
    private static readonly Brush RetroShoulder = Ramp("#151812", "#625E4B", 84);
    private static readonly Brush RetroWell = Ramp("#0A0D09", "#3E4637", 90);
    private static readonly Brush RetroGlass = Ramp("#100D1D10", "#163E6D36", 80);
    private static readonly Brush RetroPower = MfdDisplayWindow.ColorBrush("#9CDE7A");
    private static readonly Pen RetroEdge = MakePen("#201E17", 2);
    private static readonly Pen RetroRim = MakePen("#B4A88B", 1);
    private static readonly Pen RetroGasket = MakePen("#76806A", 1);

    private MfdBezelStyle style;

    internal MfdBezel()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }

    internal void Apply(bool enabled, MfdBezelStyle selected)
    {
        style = selected == MfdBezelStyle.RetroTerminal || Finishes.ContainsKey(selected) ? selected : MfdBezelStyle.FlightDeck;
        Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Visibility != Visibility.Visible || ActualWidth < 20 || ActualHeight < 20) return;
        double width = ActualWidth, height = ActualHeight;
        if (style == MfdBezelStyle.RetroTerminal)
        {
            if (width > RetroDepth * 2 && height > RetroDepth * 2)
                DrawRetroTerminal(drawing, width, height);
            return;
        }
        var finish = Finishes[style];
        const double shoulder = 11;
        var opening = new Rect(Depth, Depth, width - Depth * 2, height - Depth * 2);
        var frame = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(RenderSize), 5, 5), new RectangleGeometry(opening));
        drawing.DrawGeometry(finish.Frame, null, frame);
        drawing.DrawRoundedRectangle(null, finish.Lip, new Rect(2, 2, width - 4, height - 4), 4, 4);
        drawing.DrawRoundedRectangle(null, Edge, new Rect(.5, .5, width - 1, height - 1), 5, 5);
        var outer = new Rect(shoulder, shoulder, width - 2 * shoulder, height - 2 * shoulder);
        drawing.DrawRectangle(null, finish.Lip, outer);
        DrawSlope(drawing, TopShadow, outer.TopLeft, outer.TopRight, opening.TopRight, opening.TopLeft);
        DrawSlope(drawing, BottomLight, outer.BottomLeft, outer.BottomRight, opening.BottomRight, opening.BottomLeft);
        DrawSlope(drawing, LeftShadow, outer.TopLeft, outer.BottomLeft, opening.BottomLeft, opening.TopLeft);
        DrawSlope(drawing, RightLight, outer.TopRight, outer.BottomRight, opening.BottomRight, opening.TopRight);
        opening.Inflate(1.5, 1.5);
        drawing.DrawRectangle(null, Recess, opening);

        switch (style)
        {
            case MfdBezelStyle.FlightDeck:
                foreach (double x in new[] { width * .18, width * .82 })
                {
                    DrawKey(drawing, Fastener, x - 19, 4, 38, 5);
                    DrawKey(drawing, finish.Accent, x - 15, 5, 30, 2);
                }
                break;
            case MfdBezelStyle.Industrial:
                foreach (double edge in new[] { 19, width - 58 })
                    for (int mark = 0; mark < 5; mark++)
                        DrawKey(drawing, finish.Accent, edge + mark * 8, height - 8, 5, 4);
                break;
            case MfdBezelStyle.Avionics:
                for (int key = 1; key <= 7; key++)
                {
                    double x = width * key / 8 - 8;
                    DrawKey(drawing, Fastener, x, 3, 16, 7);
                    DrawKey(drawing, finish.Accent, x + 4, 4, 8, 2);
                    DrawKey(drawing, Fastener, x, height - 10, 16, 7);
                    drawing.DrawRoundedRectangle(null, finish.Lip, new Rect(x + 1, height - 9, 14, 5), 1, 1);
                }
                break;
            case MfdBezelStyle.Explorer:
                foreach (double x in new[] { 7.0, width - 7 })
                    foreach (double y in new[] { 13.0, height - 13 })
                    {
                        drawing.DrawEllipse(Fastener, finish.Lip, new System.Windows.Point(x, y), 3.5, 3.5);
                        DrawKey(drawing, finish.Accent, x - 2, y - .5, 4, 1);
                    }
                DrawKey(drawing, Fastener, width / 2 - 24, height - 9, 48, 6);
                DrawKey(drawing, finish.Accent, width / 2 - 18, height - 7, 36, 2);
                break;
        }
    }

    private static void DrawRetroTerminal(DrawingContext drawing, double width, double height)
    {
        Rect Inset(double inset) => new(inset, inset, width - inset * 2, height - inset * 2);
        var opening = new RectangleGeometry(Inset(RetroDepth), 15, 15);
        void ShellLayer(double inset, double radius, Brush brush)
        {
            var housing = new RectangleGeometry(Inset(inset), radius, radius);
            drawing.DrawGeometry(brush, null, new CombinedGeometry(GeometryCombineMode.Exclude, housing, opening));
        }

        ShellLayer(1, 26, RetroHousing);
        drawing.DrawRoundedRectangle(null, RetroEdge, Inset(1), 26, 26);
        drawing.DrawRoundedRectangle(null, RetroRim, Inset(4), 23, 23);
        ShellLayer(13, 24, RetroShoulder);
        ShellLayer(20, 22, RetroWell);
        drawing.DrawRoundedRectangle(null, RetroEdge, Inset(20), 22, 22);
        drawing.DrawRoundedRectangle(null, RetroGasket, Inset(34), 18, 18);
        drawing.DrawGeometry(RetroGlass, null, opening);

        // Keep fasteners and the power lamp molded into the housing, outside the screen.
        foreach (double x in new[] { 15.0, width - 15 })
            foreach (double y in new[] { 31.0, height - 31 })
            {
                var center = new System.Windows.Point(x, y);
                drawing.DrawEllipse(Fastener, RetroRim, center, 5, 5);
                drawing.DrawLine(RetroGasket, new System.Windows.Point(x - 2, y + 1),
                    new System.Windows.Point(x + 2, y - 1));
            }
        DrawKey(drawing, Fastener, width / 2 - 31, height - 15, 62, 9);
        DrawKey(drawing, RetroPower, width / 2 - 18, height - 12, 36, 3);
        for (int vent = -2; vent <= 2; vent++)
            DrawKey(drawing, Fastener, width / 2 + 9 * vent - 3, 6, 6, 4);
    }

    private static void DrawSlope(DrawingContext drawing, Brush fill, System.Windows.Point start,
        System.Windows.Point second, System.Windows.Point third, System.Windows.Point last)
    {
        var face = new StreamGeometry();
        using (var path = face.Open())
        {
            path.BeginFigure(start, true, true);
            path.PolyLineTo([second, third, last], true, false);
        }
        drawing.DrawGeometry(fill, null, face);
    }

    private static void DrawKey(DrawingContext drawing, Brush brush, double x, double y, double width, double height) =>
        drawing.DrawRoundedRectangle(brush, null, new Rect(x, y, width, height), 1, 1);

    private static Finish MakeFinish(string light, string dark, string lip, string accent)
    {
        return new Finish(Ramp(light, dark, 90), MakePen(lip, 1), MfdDisplayWindow.ColorBrush(accent));
    }

    private static Brush Ramp(string light, string dark, double angle)
    {
        var frame = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(light),
            (Color)ColorConverter.ConvertFromString(dark), angle);
        frame.Freeze();
        return frame;
    }

    private static Pen MakePen(string color, double width)
    {
        var pen = new Pen(MfdDisplayWindow.ColorBrush(color), width);
        pen.Freeze();
        return pen;
    }
}
