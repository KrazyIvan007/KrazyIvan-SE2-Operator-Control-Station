using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace VkbHosasControl;

public partial class MainWindow
{
    internal void CheckBindingWorkspace(Action<Window,string> render)
    {
        var original=profile;
        var savedDirty=dirty;
        var oldWidth=Width;
        var oldHeight=Height;
        var oldIndex=Device.SelectedIndex;
        var oldStatus=Status.Text;
        var oldSize=AppTextSize.Percent;
        string file=Path.GetTempFileName();
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Verify(bool ok,string detail)
        {
            if (!ok) throw new InvalidDataException("Keybindings workspace failed: "+detail);
        }
        try
        {
            profile=Profile.Empty();
            var right=Catalog.Slots.Single(s=>s.Id=="right");
            profile.SetHardware(right,"Stick","VKB","Gladiator NXT EVO Standard · Right · Straight","Example right stick");
            var tab=ScgViews.All.Single(v=>v.Device=="EvoRS" && v.Name=="Base") with { Slot="right",Alias="right" };
            var f1=tab.Points.Single(p=>p.Key=="BaseF1");
            var button=new InputId("right","Button","3");
            var axis=new InputId("right","Axis","X");
            profile.Learn(tab,f1,button);
            profile.Learn(tab,tab.Points.Single(p=>p.Key=="BaseX"),axis);
            profile.Assign(button,null,"Lights","Double");
            profile.Assign(button,null,"ToggleSpeedLimit","Long");
            profile.Assign(axis,null,"Roll");
            profile.Tune("Roll",true,.09,1.3);
            profile.Data["FlightPanels"]=JsonNode.Parse("""{"Panels":["Radar","Flight","FPS"],"Selected":"Radar","TabSide":"Right","OnFootPanel":"FPS","AutoOnFoot":true,"AlwaysOnTop":true,"StandardRevision":1}""");
            var panelBefore=profile.Data["FlightPanels"]!.DeepClone();
            var grip=Views.All.Single(v=>v.Device=="left" && v.Name=="Grip") with { Slot="left",Alias="left" };
            foreach(var point in grip.Points.Where(p=>p.Kind=="Axis"))
                profile.Assign(profile.Input(grip,point)!,null,point.Label switch { "Stick X"=>"Strafe","Stick Y"=>"Forward",_=>"Lift" });
            profile.Learn(grip,grip.Points.Single(p=>p.Label=="Pinky button"),new InputId("left","Button","4"));
            profile.SetHatMode(grip,grip.Points.Single(p=>p.Label=="Lower hat"),false,true);
            SyncDeviceSlots("left");
            LoadBindingDevice();
            Verify(view?.Name=="Grip","VKB grip unavailable");
            render(this,"station-grip");
            void CheckLabels()
            {
                UpdateLayout();
                var labels=Diagram.Children.OfType<StackPanel>().ToArray();
                Verify(labels.Length>0,"missing photo controls");
                foreach(var column in labels.GroupBy(Canvas.GetLeft))
                {
                    double bottom=0;
                    foreach(var item in column.OrderBy(Canvas.GetTop))
                    {
                        var top=Canvas.GetTop(item);
                        Verify(top>=bottom && top+item.ActualHeight<=Diagram.Height &&
                            column.Key>=0 && column.Key+item.ActualWidth<=Diagram.Width,"overlapping photo controls");
                        var title=(Button)item.Children[0];
                        var transform=title.TransformToAncestor(DiagramScroll);
                        var scale=transform.Transform(new System.Windows.Point(1,0))-transform.Transform(new System.Windows.Point(0,0));
                        Verify(title.FontSize*scale.Length>=14.9,"device label scaled down");
                        bottom=top+item.ActualHeight;
                    }
                }
            }
            CheckLabels();
            Click(ExpandDiagram);
            CheckLabels();
            Click(ExpandDiagram);
            SyncDeviceSlots("right");
            LoadBindingDevice();
            EditHardware(this,profile,preview:w=>render(w,"station-hardware"));
            var tabs=DeviceViews.Children.OfType<Button>().ToArray();
            Verify(tabs.Any(t=>Equals(t.Content,"Windows inputs")) && tabs.Any(t=>Equals(t.Content,"Grip face")),"device views");
            Click(tabs.Single(t=>Equals(t.Content,"Base")));
            Verify(view?.Name=="Base" && view.Device=="EvoRS","wrong base");
            ActionQuery.Text="dampen";
            ActionChoices.SelectedItem=actionRows.Single(r=>r.Label=="Dampeners");
            var label=Diagram.Children.OfType<StackPanel>().SelectMany(s=>s.Children.OfType<Button>())
                .Single(b=>b.Content is TextBlock name && name.Text==f1.Label);
            Click(label);
            Verify(selectedInput==button && AssignChoice.IsEnabled,"action-first selection");
            GestureChoice.SelectedIndex=1;
            Verify(AssignmentHint.Text.Contains("Lights") && AssignChoice.IsEnabled,"double press conflict");
            GestureChoice.SelectedIndex=0;
            Verify(!AssignmentHint.Text.Contains("Lights"),"press warning crossed gestures");
            ActionQuery.Clear();
            render(this,"station-base");
            CheckLabels();
            if (DiagramScroll.ActualHeight>=565)
                Verify(DiagramScroll.ScrollableHeight<1,"base controls require scrolling at default height");
            Click(AssignChoice);
            Verify(profile.Assignments(button).SequenceEqual(["Dampeners"]) && profile.Assignments(button,"Double").SequenceEqual(["Lights"]) &&
                profile.Assignments(button,"Long").SequenceEqual(["ToggleSpeedLimit"]),"assignment affected other gestures");
            Click(StartControl);
            var x=tab.Points.Single(p=>p.Key=="BaseX");
            Select(x,axis);
            Verify(!actionRows.Any(a=>a.Label=="Dampeners") && actionRows.Any(a=>a.Label=="Roll"),"axis filtering");
            ActionChoices.SelectedItem=actionRows.Single(a=>a.Label=="Roll");
            Verify(!AssignChoice.IsEnabled,"duplicate axis");
            Click(ExpandDiagram);
            Verify(ActionBrowser.Visibility==Visibility.Collapsed,"diagram expansion");
            Click(ExpandDiagram);
            Click(StartAction);
            Width=MinWidth;
            Height=MinHeight;
            UpdateLayout();
            Verify(DiagramScroll.ViewportHeight>70 && ReviewScroll.ViewportHeight>70 && ActionChoices.ActualHeight>60,"minimum window");
            render(this,"station-small");
            CheckLabels();
            Click(BindingMenu);
            UpdateLayout();
            Verify(StationRail.IsVisible && BindingMenu.IsVisible && KeybindingsPage.ScrollableWidth>0,"compact menu");
            Click(BindingMenu);
            ApplyTextSize(200);
            Width=MinWidth;Height=MinHeight;
            UpdateLayout();
            Verify(BindingColumns.ActualWidth>=899 && DiagramScroll.ViewportHeight>70 &&
                ActionChoices.ActualHeight>60 && KeybindingsPage.ScrollableWidth>0 &&
                KeybindingsPage.ScrollableHeight>0,"enlarged workspace");
            profile.Save(file);
            var copy=Profile.Open(file);
            Verify(copy.Input(tab,f1)==button && copy.Assignments(button).Single()=="Dampeners" &&
                copy.Assignments(button,"Double").Single()=="Lights" && copy.Assignments(button,"Long").Single()=="ToggleSpeedLimit" &&
                copy.Tuning("Roll")== (true,.09,1.3) && copy.Input(tab,x)==axis &&
                JsonNode.DeepEquals(copy.Data["FlightPanels"],panelBefore),"reloading saved controls");
        }
        finally
        {
            File.Delete(file);
            StationRail.Visibility=Visibility.Collapsed;
            ApplyTextSize(oldSize);
            Width=oldWidth;Height=oldHeight;
            profile=original;dirty=savedDirty;
            ActionQuery.Clear();ActionChoices.SelectedIndex=-1;
            controlFirst=expandedDiagram=false;
            SyncDeviceSlots();
            updating=true;
            Device.SelectedIndex=oldIndex;
            updating=false;
            LoadBindingDevice();
            ArrangeBindingColumns();
            SetStatus(oldStatus);
        }
    }
}
