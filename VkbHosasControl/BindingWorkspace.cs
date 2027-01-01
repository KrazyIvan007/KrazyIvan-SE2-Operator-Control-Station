using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VkbHosasControl;

public partial class MainWindow
{
    private sealed record ActionRow(string Label, string Hint, string Details);
    private ActionRow[] actionRows=[];
    private bool controlFirst, expandedDiagram, rebuildingChoices;
    private static readonly string[] PressNames=["Single press","Double press","Long press"];

    private void BindingMenuClick(object sender,RoutedEventArgs e)
    {
        StationRail.Visibility=StationRail.IsVisible?Visibility.Collapsed:Visibility.Visible;
    }

    private void BindingColumnsResized(object sender,SizeChangedEventArgs e)
    {
        if (e.WidthChanged) ArrangeBindingColumns();
    }

    private void ExpandDiagramClick(object sender,RoutedEventArgs e)
    {
        expandedDiagram=!expandedDiagram;
        ArrangeBindingColumns();
    }

    private void BindingOrderClick(object sender,RoutedEventArgs e)
    {
        controlFirst=sender==StartControl;
        expandedDiagram=false;
        ArrangeBindingColumns();
        RefreshBindingChoices();
        if (!controlFirst) ActionQuery.Focus();
    }

    private void ArrangeBindingColumns()
    {
        if (BindingColumns==null) return;
        double width=BindingColumns.ActualWidth;
        bool showActions=!expandedDiagram;
        var listWidth=new GridLength(showActions?Math.Clamp(width*.21,196,310):0);
        var flex=new GridLength(1,GridUnitType.Star);
        FirstBindingColumn.Width=controlFirst ? flex : listWidth;
        SecondBindingColumn.Width=controlFirst ? listWidth : flex;
        InspectorColumn.Width=new GridLength(Math.Clamp(width*.22,244,335));
        Grid.SetColumn(ActionBrowser,controlFirst?1:0);
        Grid.SetColumn(ControlBrowser,controlFirst?0:1);
        ActionBrowser.Visibility=showActions?Visibility.Visible:Visibility.Collapsed;
        ControlBrowser.Margin=new Thickness(controlFirst||!showActions?0:10,0,controlFirst&&showActions?10:0,0);
        ExpandDiagram.Content=showActions?"Expand diagram":"Show actions";
        ActionHeading.Text=(controlFirst?"2":"1")+"   CHOOSE AN ACTION";
        DiagramHeading.Text=(controlFirst||!showActions?"1":"2")+"   CHOOSE A CONTROL";
        Selector.SetIsSelected(StartAction,!controlFirst);
        Selector.SetIsSelected(StartControl,controlFirst);
        UpdateDiagramSize();
    }

    private void BuildViewButtons(View[] options)
    {
        // Angle remains the source of truth for import, device and profile changes.
        DeviceViews.Children.Clear();
        var photos=options.Where(v=>v.Name is not ("Windows inputs" or "Imported inputs")).ToList();
        var pinned=options.Length<=6 ? options.ToList() : photos.OrderBy(v=>v.Name=="Base"?0:1).Take(3).OrderBy(v=>photos.IndexOf(v)).ToList();
        foreach(var item in pinned)
        {
            var tab=new Button { Content=item.Name, Tag=item, Padding=new Thickness(8,5,8,5), MinHeight=32,
                Margin=new Thickness(0,0,5,6),ToolTip="Show "+item.Name };
            tab.Click+=(_,_)=>{
                if (!Equals(Angle.SelectedItem,item)) Angle.SelectedItem=item;
                else if (editingHat!=null) DisplayHardwareView();
            };
            DeviceViews.Children.Add(tab);
        }
        Angle.Visibility=options.Length>pinned.Count?Visibility.Visible:Visibility.Collapsed;
        if (Angle.Visibility==Visibility.Visible) DeviceViews.Children.Add(Angle);
        ActiveModel.Text=Device.SelectedIndex>=0 && Device.SelectedIndex<deviceSlots.Length
            ? ModelFor(deviceSlots[Device.SelectedIndex])?.Name ?? "Choose a model in Hardware Setup"
            : "Keyboard";
        HighlightView();
    }

    private void HighlightView()
    {
        foreach(var tab in DeviceViews.Children.OfType<Button>())
            GridControlPanelWindow.TabFace(tab,Equals(tab.Tag,view));
    }

    private void RefreshBindingChoices()
    {
        if (KeybindingsPage.Visibility!=Visibility.Visible || profile==null) return;
        // Read the same catalog and names as the inspector, including custom and MFD actions.
        static InputId Example(string kind) => new("right",kind,"1");
        IEnumerable<string> Choices(string kind)=>profile.EditorFunctions(Example(kind),kind).Skip(1);
        var items=controlFirst && selectedInput!=null
            ? profile.EditorFunctions(selectedInput,selectedInput.Kind).Skip(1)
            : Choices("Button").Concat(Choices("Axis")).Concat(Choices("Hat")).Concat(Choices("Keyboard"));
        var mapped=BindingReview.Assignments(profile).Select(x=>(key:GameActions.Display(x.Action),value:x.Input))
            .Concat(profile.ReadMfdBindings().Where(b=>b.ValidTarget && b.Buttons!=null && b.Keys!=null && DisplayShortcut.For(b)!=null)
                .Select(b=>(key:DisplayShortcut.For(b)!.Label,value:b.Caption+" · "+b.Press)))
            .ToLookup(p=>p.key,p=>p.value);
        actionRows=items.Distinct().Select(label=>{
            var inputs=mapped[label].Distinct().ToArray();
            var hint=inputs.Length==0?"Unassigned":inputs[0]+(inputs.Length>1?$"   +{inputs.Length-1}":"");
            return new ActionRow(label,hint,inputs.Length==0?label:label+"\n"+string.Join("\n",inputs));
        }).ToArray();
        FilterBindingChoices();
    }

    private void ActionQueryChanged(object sender,TextChangedEventArgs e)
    {
        if(ActionChoices!=null) FilterBindingChoices();
    }

    private void FilterBindingChoices()
    {
        var before=(ActionChoices.SelectedItem as ActionRow)?.Label;
        var words=ActionQuery.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var filtered=words.Length==0?actionRows:actionRows.Where(r=>words.All(w=>
            r.Details.Contains(w,StringComparison.OrdinalIgnoreCase))).ToArray();
        rebuildingChoices=true;
        try
        {
            ActionChoices.ItemsSource=filtered;
            if (before!=null) ActionChoices.SelectedItem=filtered.FirstOrDefault(r=>r.Label==before);
            ActionHint.Text=filtered.Length==0?"No matches. Clear the search to see all actions.":
                controlFirst && selectedInput!=null?$"{filtered.Length} compatible actions":$"{filtered.Length} actions · Search by name or input";
        }
        finally { rebuildingChoices=false; }
        RefreshBindingReview();
    }

    private void ActionChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if (rebuildingChoices) return;
        RefreshBindingReview();
        ReviewScroll.ScrollToTop();
    }

    private void GestureChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!rebuildingChoices) RefreshBindingReview();
    }

    private string SelectedGesture => GestureChoice.SelectedIndex switch { 1=>"Double", 2=>"Long", _=>"Single" };

    private void RefreshBindingReview()
    {
        if (ActionChoices.SelectedItem is not ActionRow action)
        {
            ActionReview.Visibility=Visibility.Collapsed;
            return;
        }
        ActionReview.Visibility=Visibility.Visible;
        ChosenAction.Text=action.Label;
        var input=selectedInput;
        bool axis=input?.Kind=="Axis";
        bool canPress=input?.Kind is "Button" or "Hat" or "Keyboard";
        GestureChoice.Visibility=canPress?Visibility.Visible:Visibility.Collapsed;
        if (GestureChoice.ItemsSource==null || !canPress && GestureChoice.SelectedIndex!=0)
        {
            rebuildingChoices=true;
            GestureChoice.ItemsSource=PressNames;
            GestureChoice.SelectedIndex=0;
            rebuildingChoices=false;
        }
        AssignChoice.IsEnabled=false;
        AssignChoice.Content="Assign";
        AssignmentHint.Foreground=(Brush)FindResource("Muted");
        if(input==null)
        {
            AssignmentHint.Text=selected==null?"Select a label on the device diagram.":"Use Detect input to pair this control.";
            return;
        }
        if(!profile.EditorFunctions(input,input.Kind).Contains(action.Label) || !axis && PressOptions.Visibility!=Visibility.Visible ||
            DisplayShortcut.Find(action.Label) is {} shortcut && shortcut.Create(input,SelectedGesture,false)==null)
        {
            AssignmentHint.Text="Choose a compatible control or press type.";
            return;
        }
        var current=profile.EditorAssignments(input,SelectedGesture);
        if (current.Any(token=>GameActions.Display(token)==action.Label))
        {
            AssignmentHint.Text="Already assigned here.";
            return;
        }
        if (current.Length>1)
        {
            AssignmentHint.Text="Multiple assignments. Use the individual controls below to clear a binding first.";
            return;
        }
        bool move=axis && profile.Data["Axes"]?[GameActions.Token(action.Label)]!=null;
        bool replace=current.Length!=0 || move;
        AssignmentHint.Foreground=replace?PreviewYellow:CurrentGreen;
        AssignmentHint.Text=move?"Moves this action from its current axis. "+action.Hint+"\n":"";
        AssignmentHint.Text+=current.Length>0?"Replaces "+GameActions.Display(current[0])+".":
            (move?"The selected axis is free.":"This input is available.");
        AssignChoice.Content=replace?"Replace assignment":"Assign";
        AssignChoice.IsEnabled=true;
    }

    private void AssignChoiceClick(object sender,RoutedEventArgs e)
    {
        if (selectedInput is not {} input || ActionChoices.SelectedItem is not ActionRow action) return;
        RefreshBindingReview();
        if (!AssignChoice.IsEnabled) return;
        string press=SelectedGesture;
        var box=press=="Long"?LongPress:press=="Double"?DoublePress:input.Kind=="Axis"?CurrentBinding:SinglePress;
        if (!TryAssign(box,input,profile.EditorAssignments(input,press).FirstOrDefault(),action.Label,press)) return;
        RefreshInspector();
        Change("Assigned "+action.Label+".");
        Render();
    }
}
