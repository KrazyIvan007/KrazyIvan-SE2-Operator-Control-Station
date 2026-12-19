using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    // Keep coordinates and save identity with the selected snapshot. Orbiting
    // the model, moving the ship or a range re-sort cannot redirect a GPS add.
    internal sealed class ScanGpsEditor
    {
        private readonly MfdDisplayWindow host;
        private readonly TextBox name = new() { MinWidth=150, Margin=new Thickness(6,2,6,2),
            VerticalContentAlignment=VerticalAlignment.Center, ToolTip="Name of your personal GPS marker" };
        private readonly WrapPanel row = new() { Visibility=Visibility.Collapsed };
        private readonly TextBlock note = new() { Foreground=Accent, TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(0,4,0,0), Visibility=Visibility.Collapsed };
        private readonly Button save;
        private GroundRadarView.ScanPoint? marker;
        private string world="";
        private string? pending;
        private string? sentName;
        private bool done;
        internal Button Add { get; }
        internal StackPanel Content { get; } = new();

        internal ScanGpsEditor(MfdDisplayWindow host)
        {
            this.host=host;
            Add=NavigationButton("Add Asteroid GPS",Edit);
            ToolTipService.SetShowOnDisabled(Add,true);
            save=NavigationButton("Save GPS",Commit);
            row.Children.Add(new Label { Content="GPS name", Target=name, Foreground=Ink });
            row.Children.Add(name);
            row.Children.Add(save);
            row.Children.Add(NavigationButton("Cancel",Cancel));
            Content.Children.Add(row);
            Content.Children.Add(note);
            name.TextChanged+=(_,_)=>
            {
                if (row.Visibility==Visibility.Visible && !CopyOnly) Say(null);
                Refresh();
            };
            name.KeyDown+=(_,e)=>
            {
                if (e.Key==Key.Escape) { Cancel(); e.Handled=true; }
                else if (e.Key==Key.Enter && save.IsEnabled) { Commit(); e.Handled=true; }
            };
        }

        private JsonElement? Gps => Member(host.frame,"Gps");
        private bool CopyOnly => Bool(Gps,"CanEdit")==false;
        private bool Ready => marker is { Valid:true } && host.navigation!=null &&
            host.ActiveTelemetryPage=="Ground Radar" && host.IsNavigationFrameFresh &&
            world.Length>0 && NavigationWorld(host.frame)==world && String(Gps,"WorldId")==world;

        internal void Select(GroundRadarView.ScanPoint? point)
        {
            marker=point;
            world=NavigationWorld(host.frame);
            pending=sentName=null;
            done=false;
            Cancel();
        }

        private void Say(string? text, bool error=false)
        {
            note.Text=text ?? "";
            note.Foreground=error ? System.Windows.Media.Brushes.LightSalmon : Accent;
            note.Visibility=string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Cancel()
        {
            row.Visibility=Visibility.Collapsed;
            Say(null);
            Refresh();
        }

        private HashSet<string> Names() => Items(Member(Gps,"Points"))
            .Select(p=>String(p,"Name").Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        private void Edit()
        {
            if (!Ready || done || pending!=null) return;
            var names=Names();
            int n=1;
            while (names.Contains($"Asteroid {n}")) n++;
            name.Text=$"Asteroid {n}";
            row.Visibility=Visibility.Visible;
            Say(CopyOnly ? "GPS editing is unavailable in this session. Copy the name and coordinates for the in-game GPS panel." : null);
            Refresh();
            name.Focus();
            name.SelectAll();
        }

        private void Commit()
        {
            if (!Ready || marker is not { } p || done || pending!=null || !row.IsVisible) return;
            string title=name.Text.Trim();
            if (title.Length==0) return;
            if (CopyOnly)
            {
                try
                {
                    Clipboard.SetText(FormattableString.Invariant($"{title}  X {p.X:0.00}  Y {p.Y:0.00}  Z {p.Z:0.00}"));
                    Cancel();
                    Say("Name and coordinates copied. Add them in the SE2 GPS panel.");
                }
                catch (System.Runtime.InteropServices.ExternalException) { Say("Clipboard busy. Try again.",true); }
                return;
            }
            if (Names().Contains(title)) { Say("That GPS name is in use. Choose another name.",true); return; }
            if (!host.SendGps(world,"Add",name:title,x:p.X,y:p.Y,z:p.Z,visible:true))
            {
                Say(host.navigation?.Status(Gps).Text ?? "GPS unavailable. Check the connection.",true);
                return;
            }
            pending=host.navigation!.PendingGpsId;
            sentName=title;
            row.Visibility=Visibility.Collapsed;
            Say($"Waiting for SE2 to confirm {title}…");
            Refresh();
        }

        internal void Refresh()
        {
            var gps=Gps;
            bool ready=Ready;
            var status=ready ? host.navigation!.Status(gps) : default;
            if (ready && pending!=null && !status.Busy)
            {
                bool confirmed=String(gps,"LastCommandId")==pending;
                string error=String(gps,"LastCommandError");
                done=confirmed && error.Length==0;
                Say(done ? $"GPS saved in SE2 · {sentName}" : confirmed && error.Length>0 ? error :
                    "SE2 did not confirm. Check Player Management → GPS before retrying.", !done);
                pending=null;
            }
            Add.Content=CopyOnly ? "Copy Asteroid GPS" : "Add Asteroid GPS";
            Add.ToolTip=marker==null ? "No surface position in this scan." : !ready ? "Return to the live Topo Radar in this save." :
                done ? "Saved in Player Management → GPS." : "Mark the nearest sampled surface at capture.";
            bool available=ready && !status.Busy && pending==null && !done;
            Add.IsEnabled=available && row.Visibility!=Visibility.Visible;
            save.Content=CopyOnly ? "Copy" : "Save GPS";
            save.IsEnabled=available && !string.IsNullOrWhiteSpace(name.Text);
        }
    }
}
