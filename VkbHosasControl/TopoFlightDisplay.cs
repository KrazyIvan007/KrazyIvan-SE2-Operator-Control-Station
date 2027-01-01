using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WpfPoint = System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class GroundRadarView
{
    private static readonly Brush InstrumentBack = Paint("#E9091723");
    private static readonly Pen InstrumentEdge = Line("#537988", 1);
    private static readonly Brush Sky = Paint("#2579AC");
    private static readonly Brush Earth = Paint("#303950");
    private static readonly Pen Horizon = Line("#F4FFFF", 1.5);
    private static readonly Pen Ladder = Line("#C8E6ED", 1);
    private static readonly Pen Wings = Line("#FFDB54", 2.4);
    private static readonly Typeface InstrumentFace = new("Segoe UI");

    private static readonly Pen RangeRim = Line("#6A659FB9",1);
    private static string RangeText(double meters) =>
        meters>=1000 ? $"{meters/1000:0.##} km" : $"{meters:0.##} m";

    private void DrawMapTitle(DrawingContext dc, double spaceRange = 0)
    {
        if (ActualWidth < 150) return;
        string title = spaceRange>0 ? "Topo Radar · Space" : "Topo Radar";
        if (ActualWidth < 285) title = "Topo";
        if (spaceRange>0) title += $"  ·  {RangeText(spaceRange)}";
        var label = InstrumentText($"{title}  ·  {orbit.Zoom:0.##}×", 12, MfdDisplayWindow.Accent);
        dc.DrawRoundedRectangle(InstrumentBack, null, new Rect(6, 6, label.Width + 12, 23), 4, 4);
        dc.DrawText(label, new WpfPoint(12, 9));
    }

    private void DrawLegend(DrawingContext dc, double center, double relief)
    {
        if (ActualHeight < 100) return;
        bool compact = ActualWidth < 306;
        string contours = $"{PlanetaryContourMeters} m contours";
        string text = compact ? contours :
            $"{center - relief / 2:+0;-0;0} to {center + relief / 2:+0;-0;0} m · {contours}";
        double step = compact ? 6 : 11;
        double y = ActualHeight - 18;
        double x = 18 + Palette.Length * step;
        var label = InstrumentText(text, 12, MfdDisplayWindow.Ink);
        dc.DrawRoundedRectangle(InstrumentBack, null, new Rect(6, y - 12, x + label.Width + 2, 24), 4, 4);
        for (int i = 0; i < Palette.Length; i++)
            dc.DrawRectangle(Palette[i], null, new Rect(12 + i * step, y - 4, step, 8));
        dc.DrawText(label, new WpfPoint(x, y - label.Height / 2));
    }

    private FormattedText InstrumentText(string text, double size, Brush color) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, InstrumentFace, size, color,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void DrawFlight(DrawingContext dc, FlightReadout flight)
    {
        var units = MfdUnits.For(null);
        string pitch = $"{flight.PitchDegrees:+0.0;-0.0;0.0}°";
        string bank = flight.BankDegrees is not { } roll ? "—" : Math.Abs(roll) < .05 ? "0.0°" :
            $"{Math.Abs(roll):0.0}° {(roll > 0 ? "R" : "L")}";
        string agl = flight.Altitude is { } height ? units.Distance(height) : "—";
        string speed = flight.Speed is { } velocity ? units.Speed(velocity) : "—";
        double g = flight.GravityG.GetValueOrDefault();
        bool showGravity = double.IsFinite(g) && g > 0;
        const double width = 192;
        double heightPx = showGravity ? 104 : 88;
        double scale = Math.Min(1, Math.Min((ActualWidth - 12) / width, (ActualHeight - 12) / 160));
        if (CompactInstruments) scale = Math.Min(scale, (ActualWidth * .44 - 6) / width);
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform(ActualWidth - width * scale - 6, 6));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawRoundedRectangle(InstrumentBack, InstrumentEdge, new Rect(0, 0, width, heightPx), 7, 7);
        DrawHorizon(dc, flight.PitchDegrees, flight.BankDegrees ?? 0);
        Row(16, "Pitch", pitch);
        Row(34, "Bank", bank);
        dc.DrawLine(InstrumentEdge, new WpfPoint(84, 44), new WpfPoint(width - 8, 44));
        Row(54, "AGL", agl);
        Row(72, "Speed", speed);
        if (showGravity) Row(90, "Gravity", g < .01 ? "<0.01 g" : $"{g:0.00} g");
        dc.Pop();
        dc.Pop();

        void Row(double y, string name, string value)
        {
            var key = InstrumentText(name, 11, MfdDisplayWindow.Accent);
            var text = InstrumentText(value, 12, MfdDisplayWindow.Ink);
            if (text.Width > 69) text = InstrumentText(value, 10, MfdDisplayWindow.Ink);
            dc.DrawText(key, new WpfPoint(84, y - key.Height / 2));
            dc.DrawText(text, new WpfPoint(width - 8 - text.Width, y - text.Height / 2));
        }
    }

    private static void DrawHorizon(DrawingContext dc, double pitch, double bank)
    {
        var origin = new WpfPoint(0, 0);
        dc.PushTransform(new TranslateTransform(42, 44));
        dc.DrawEllipse(Sky, null, origin, 34, 34);
        dc.PushClip(new EllipseGeometry(origin, 34, 34));
        // The aircraft symbol stays level on the panel. The world tilts opposite the bank.
        dc.PushTransform(new RotateTransform(-bank));
        dc.PushTransform(new TranslateTransform(0, pitch * 1.1));
        dc.DrawRectangle(Earth, null, new Rect(-36, 0, 72, 140));
        dc.DrawLine(Horizon, new WpfPoint(-36, 0), new WpfPoint(36, 0));
        for (int angle = -80; angle <= 80; angle += 10)
        {
            if (angle == 0 || Math.Abs(angle - pitch) > 31) continue;
            int half = angle % 20 == 0 ? 12 : 7;
            dc.DrawLine(Ladder, new WpfPoint(-half, -angle * 1.1), new WpfPoint(half, -angle * 1.1));
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.DrawEllipse(null, InstrumentEdge, origin, 34, 34);
        for (int mark = -60; mark <= 60; mark += 15)
        {
            double angle = mark * Math.PI / 180;
            var ray = new Vector(Math.Sin(angle), -Math.Cos(angle));
            dc.DrawLine(Ladder, origin + ray * (mark % 30 == 0 ? 30 : 32), origin + ray * 35);
        }
        foreach (var pen in new[] { ShipOutline, Wings })
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                dc.DrawLine(pen, new WpfPoint(sign * 24, 0), new WpfPoint(sign * 9, 0));
                dc.DrawLine(pen, new WpfPoint(sign * 9, 0), new WpfPoint(sign * 9, 5));
            }
        }
        dc.DrawEllipse(Brushes.Gold, ShipOutline, origin, 3, 3);
        dc.Pop();
    }
}
