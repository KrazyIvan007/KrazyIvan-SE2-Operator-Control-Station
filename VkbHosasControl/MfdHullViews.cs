using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private sealed class HullViews : StackPanel
    {
        internal readonly GridOrbitView Top = new();
        internal readonly GridOrbitView Side = new(true);
        private string? last;
        private OrbitHull? hull;
        private HullPin[] damage = [];

        internal HullViews()
        {
            var pair = new UniformGrid { Rows = 1, Margin = new Thickness(0,2,0,5) };
            Children.Add(pair);
            foreach (var (view,label) in new[] { (Top,"TOP"), (Side,"SIDE") })
            {
                view.Height = 138;
                view.Background = Surface;
                var slot = new StackPanel { Margin = new Thickness(0,0,5,0) };
                var heading = new DockPanel { Margin = new Thickness(0,0,0,3) };
                var fit = Button("Fit", "Restore the " + label.ToLowerInvariant() + " view", (_,_) => view.Fit());
                fit.Padding = new Thickness(7,2,7,2);
                fit.IsEnabled = false;
                view.ViewChanged = () => fit.IsEnabled = view.HasData && view.Changed;
                DockPanel.SetDock(fit,Dock.Right);
                heading.Children.Add(fit);
                var caption = Label(label + " VIEW",Accent,11);
                caption.VerticalAlignment = VerticalAlignment.Center;
                heading.Children.Add(caption);
                slot.Children.Add(heading);
                slot.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = view });
                pair.Children.Add(slot);
            }
            Add(this, "Left drag to orbit · Right drag to pan · Scroll to zoom",Muted,11);
        }

        internal bool Update(JsonElement? data, JsonElement? boost = null)
        {
            if (Member(data,"HullCells") is not { ValueKind: JsonValueKind.Array } cells ||
                cells.GetArrayLength() is 0 or > 280000 || cells.GetArrayLength() % 7 != 0) return false;
            string key = cells.GetRawText();
            if (last != key)
            {
                var boxes = new List<HullBox>(cells.GetArrayLength()/7);
                var pins = new List<HullPin>();
                Span<int> row = stackalloc int[7];
                int i = 0;
                foreach (var value in cells.EnumerateArray())
                {
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out row[i])) return false;
                    if (++i != 7) continue;
                    i = 0;
                    if (row[0]>row[3] || row[1]>row[4] || row[2]>row[5] || row[6] is < 1 or > 3) return false;
                    if (boost != null && row[6] == 3) continue;
                    var b = new HullBox(row[0],row[1],row[2],row[3],row[4],row[5],boost == null ? row[6] : 1);
                    boxes.Add(b);
                    if (b.State > 1) pins.Add(new(b.Center,b.State == 2 ? Amber : Red,3.5,
                        b.State == 2 ? "Damaged" : "Recently missing"));
                }
                last = key;
                hull = new OrbitHull(boxes.ToArray(),Intact,Amber,Red);
                damage = pins.OrderBy(p => p.Brush == Red).ToArray();
            }
            var markers = damage;
            if (boost != null)
            {
                markers = Items(Member(boost,"Thrusters")).OrderBy(t => OptionalNumber(t,"Engaged")).Select(t =>
                {
                    double? value = OptionalNumber(t,"Engaged");
                    char state = value switch { null => Bool(t,"Firing") == true ? 'y' : 'g',
                        <= 0 => 'g', < 1d/3 => 'y', < 2d/3 => 'o', _ => 'r' };
                    return new HullPin(new Point3D(Number(t,"X"),Number(t,"Y"),Number(t,"Z")),
                        BoostCellColor(state)!,4,String(t,"Direction") + (value.HasValue ? $" · {value:P0}" : ""));
                }).ToArray();
            }
            string grid = String(data,"GridId");
            if (grid.Length == 0) grid = String(data,"SeatId");
            Top.SetHull(grid,hull,markers);
            Side.SetHull(grid,hull,markers);
            return true;
        }
    }

    private HullViews? damageViews, boostViews;
    private UIElement? damagePanel;
    private readonly StackPanel damageBody = new();

    private static void KeepViews(StackPanel body, HullViews? views)
    {
        // A telemetry update during a drag must leave the captured view attached.
        for (int i = body.Children.Count - 1; i >= 0; i--)
            if (body.Children[i] != views) body.Children.RemoveAt(i);
    }
}
