using System.IO;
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

        private readonly bool embedded;

        internal HullViews(FrameworkElement? instrument=null)
        {
            embedded=instrument!=null;
            var pair = new UniformGrid { Rows = 1, Margin = new Thickness(0,2,0,5) };
            if (instrument!=null)
            {
                // Use the existing two MFD cameras even when a single view fills the tile.
                var controls=new DockPanel();
                Children.Add(controls);
                var choices=new UniformGrid { Rows=1 };
                var top=Frame(Top);
                var side=Frame(Side);
                pair.Children.Add(top);
                pair.Children.Add(side);
                var modes=new List<Button>();
                void Select(string mode)
                {
                    bool both=mode=="Top + Side";
                    top.Visibility=mode=="Side" ? Visibility.Collapsed : Visibility.Visible;
                    side.Visibility=both || mode=="Side" ? Visibility.Visible : Visibility.Collapsed;
                    pair.Columns=both ? 2 : 1;
                    Top.Preset(mode=="3D",false);
                    Side.Fit();
                    foreach(var b in modes)
                    {
                        bool selected=Equals(b.Content,mode);
                        b.Foreground=selected ? DisplayCyan : TabInk;
                        b.Background=selected ? DisplayActiveTab : DisplayRail;
                        b.BorderBrush=selected ? DisplayCyan : Line;
                        System.Windows.Automation.AutomationProperties.SetItemStatus(b,selected ? "Selected" : "");
                    }
                }
                foreach(string mode in new[]{"Top + Side","3D","Top","Side"})
                {
                    var b=Button(mode,"Show "+mode+" damage view",(_,_)=>Select(mode));
                    b.Padding=new Thickness(6,3,6,3);
                    modes.Add(b);
                    if(modes.Count==1) controls.Children.Add(b);
                    else choices.Children.Add(b);
                }
                var fit=Button("Fit","Reset the visible damage cameras",(_,_)=>{Top.Fit();Side.Fit();});
                choices.Children.Add(fit);
                controls.Children.Add(choices);
                Select("Top + Side");
                void Resize() => pair.Height=Math.Clamp(instrument.ActualHeight-172,120,540);
                instrument.SizeChanged+=(_,_)=>Resize();
                Resize();
            }
            else
            {
                foreach (var (view,label) in new[] { (Top,"TOP"), (Side,"SIDE") })
                {
                    view.Height = 138;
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
                    slot.Children.Add(Frame(view));
                    pair.Children.Add(slot);
                }
            }
            Children.Add(pair);
            Add(this, "Left drag to orbit · Right drag to pan · Scroll to zoom",Muted,11);
        }

        private static Border Frame(GridOrbitView view)
        {
            view.Background=Surface;
            return new Border { BorderBrush=Line, BorderThickness=new Thickness(1), Child=view };
        }

        internal bool Update(JsonElement? data, JsonElement? boost = null)
        {
            if (Member(data,"HullCells") is not { ValueKind: JsonValueKind.Array } cells ||
                cells.GetArrayLength() is 0 or > 280000 || cells.GetArrayLength() % 7 != 0) return false;
            var panes = Member(data,"HullPanes");
            string key = cells.GetRawText()+panes?.GetRawText();
            if (last != key)
            {
                var shapes=OrbitHull.ReadPanes(panes);
                int index=0;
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
                    var pane=shapes?.GetValueOrDefault(index++);
                    if (boost != null && row[6] == 3) continue;
                    var b = new HullBox(row[0],row[1],row[2],row[3],row[4],row[5],boost == null ? row[6] : 1) { Pane=pane };
                    boxes.Add(b);
                    if (b.State > 1) pins.Add(new(b.Center,b.State == 2 ? Amber : Red,3.5,
                        b.State == 2 ? "Damaged" : "Recently missing"));
                }
                last = key;
                hull = new OrbitHull(boxes.ToArray(),embedded ? PanelHull : Intact,Amber,Red,panel:embedded);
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

    internal static void CheckSlopedDamage()
    {
        foreach (bool panel in new[]{false,true})
        {
            var views=new HullViews(panel ? new Grid() : null);
            int[] cells=[0,0,0,4,4,9,3];
            int[] triangle=[0,0,0,1000,0,0,1000,1000,1000];
            void Verify(int[]? points,int vertices)
            {
                var snapshot=JsonSerializer.SerializeToElement(new { HullCells=cells,
                    HullPanes=points==null ? null : new Dictionary<int,int[]> { [0]=points } });
                if (!views.Update(snapshot)) throw new InvalidDataException("Damage pane update failed.");
                foreach (var camera in new[]{views.Top,views.Side})
                {
                    var viewport=(Viewport3D)camera.Children[0];
                    var model=(Model3DGroup)((ModelVisual3D)viewport.Children[1]).Content;
                    var mesh=(MeshGeometry3D)((GeometryModel3D)model.Children[0]).Geometry;
                    if (mesh.Positions.Count!=vertices || camera.Markers.Length!=1 || camera.Markers[0].Brush!=Red ||
                        (panel && mesh.TextureCoordinates.Count!=vertices) ||
                        (vertices==3 && mesh.Positions.Any(p=>Math.Abs((p.Z+.5)-2*(p.Y+.5))>.001)))
                        throw new InvalidDataException("Wrong sloped glass mesh or missing marker in Damage.");
                }
            }
            Verify(null,24);
            Verify(triangle,3);
            Verify([1,2],24);
            Verify(triangle,3);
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
