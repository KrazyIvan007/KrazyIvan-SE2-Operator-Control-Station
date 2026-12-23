using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

namespace VkbHosasControl;

internal sealed partial class FpsRadarWindow
{
    private sealed record RadarPlayer(long Id, string Name, RadarPoint Position);

    private sealed partial class RadarCanvas
    {
        private static readonly Brush CrewInk = Paint(255, 126, 239, 255);
        private static readonly Brush CrewBackground = Paint(235, 6, 27, 41);
        private static readonly Pen CrewRim = new(CrewInk, 1.2);
        private static readonly Typeface CrewFont = new("Segoe UI");
        private readonly Dictionary<long,RadarPoint> playerStarts = [];
        private bool playerMoving, playerMarkersVisible;
        private double playerDuration;

        private void UpdatePlayers(RadarSample? next, long now)
        {
            playerStarts.Clear();
            playerMoving = playerMarkersVisible = false;
            if (next?.Players is not {Length: >0} contacts || Frame is not { Players.Length: >0 } old ||
                old.ProcessId != next.ProcessId || old.Range != next.Range || old.Seated != next.Seated ||
                old.Pose is not { } from || next.Pose is not { } to ||
                from.Rotation.LengthSquared() is not (> .8f and < 1.2f) ||
                to.Rotation.LengthSquared() is not (> .8f and < 1.2f)) return;
            double elapsed = (next.CapturedUtc-old.CapturedUtc).TotalMilliseconds;
            if (elapsed is <=0 or >350) return;
            playerDuration = Math.Clamp(elapsed, 12, 180);
            var inverse = Quaternion.Inverse(to.Rotation);
            // Only the new eligible list may create a marker. Express the old contact
            // in the new local axes so Scene can apply camera interpolation once.
            foreach (var contact in contacts)
            {
                var previous = Array.Find(old.Players, p => p.Id == contact.Id);
                if (previous == null) continue;
                var start = Vector3.Transform(Vector3.Transform(Local(previous.Position),from.Rotation)
                    + Delta(from,to),inverse);
                float shift = Vector3.DistanceSquared(start,Local(contact.Position));
                if (shift < .00001f || shift > next.Range * next.Range * .25) continue;
                playerStarts[contact.Id] = new(start.X,-start.Z,start.Y);
                playerMoving = true;
            }
            static Vector3 Local(RadarPoint p) => new((float)p.X,(float)p.Elevation,(float)-p.Y);
        }

        private static string CrewName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Crew";
            string safe = string.Concat(name.EnumerateRunes().Take(24)
                .Where(r => System.Text.Rune.GetUnicodeCategory(r) is not
                    (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)));
            return string.IsNullOrWhiteSpace(safe) ? "Crew" : safe.Trim();
        }

        private void DrawPlayers(DrawingContext drawing, RadarSample frame,
            Func<RadarPoint,(System.Windows.Point Screen,double Depth)> scene, Rect bounds, System.Windows.Point center, double suitScale, long now)
        {
            playerMarkersVisible = false;
            if (frame.Players is not {Length: >0} contacts) return;
            double age = (DateTimeOffset.UtcNow-frame.CapturedUtc).TotalMilliseconds;
            if (IsMouseCaptured || age < -200 || age > Math.Max(750, 1250d / settings.StreamRate))
            {
                playerMoving = false;
                return;
            }
            double t = playerMoving ? Math.Clamp(Stopwatch.GetElapsedTime(frameStart,now).TotalMilliseconds / playerDuration,0,1) : 1;
            if (t == 1) playerMoving=false;
            var used = new List<Rect> { new(center.X-suitScale*.55,center.Y-2*suitScale,suitScale*1.1,2.3*suitScale) };
            var labels = new List<(System.Windows.Point At,string Text)>();
            foreach (var player in contacts)
            {
                var p = player.Position;
                double distance = Math.Sqrt(p.X*p.X + p.Y*p.Y + p.Elevation*p.Elevation);
                if (!double.IsFinite(distance) || distance > frame.Range + .01) continue;
                if (t<1 && playerStarts.TryGetValue(player.Id,out var start))
                    p = new(start.X+(p.X-start.X)*t,start.Y+(p.Y-start.Y)*t,start.Elevation+(p.Elevation-start.Elevation)*t);
                var (at,depth) = scene(p);
                if (depth <= -.9*frame.Range || !bounds.Contains(at)) continue;
                playerMarkersVisible = true;
                string height = Math.Abs(p.Elevation)<1 ? "" : p.Elevation>0 ? " ↑" : " ↓";
                string label = $"{CrewName(player.Name)} · {distance:0.0} m{height}";
                storageTargets.Add((at,label));
                used.Add(new(at.X-10,at.Y-10,20,20));
                labels.Add((at,label));
                drawing.DrawEllipse(CrewBackground,CrewRim,at,8,8);
                drawing.DrawEllipse(CrewInk,null,new(at.X,at.Y-2.5),2.3,2.3);
                drawing.DrawRoundedRectangle(CrewInk,null,new(at.X-4,at.Y+1,8,3.8),1.8,1.8);
            }
            foreach (var (at,text) in labels)
            {
                var caption = new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,CrewFont,
                    12,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip)
                    { MaxTextWidth=166, MaxLineCount=1, Trimming=TextTrimming.CharacterEllipsis };
                double width = Math.Ceiling(caption.Width)+12;
                for (int i=0;i<6;i++)
                {
                    var box = new Rect(at.X+((i&1)==0 ? 12 : -12-width),at.Y+(i/2-1)*23-10,width,21);
                    if (!bounds.Contains(box) || used.Any(o=>o.IntersectsWith(box))) continue;
                    used.Add(box);
                    drawing.DrawLine(CrewRim,new(at.X+((i&1)==0 ? 8 : -8),at.Y),
                        new((i&1)==0 ? box.Left : box.Right,box.Y+10));
                    drawing.DrawRoundedRectangle(CrewBackground,null,box,4,4);
                    drawing.DrawText(caption,new(box.Left+6,box.Top+2));
                    break;
                }
            }
        }
    }
}
