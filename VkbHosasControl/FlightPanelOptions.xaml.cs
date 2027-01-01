using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class FlightPanelWindow
{
    private bool TryLibrary(Action action)
    {
        try { action(); return true; }
        catch (InvalidOperationException) { StatusLine("That name is already used. Choose a different name."); }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
        { StatusLine("Could not access the shared layouts. Check flight-panel-layouts.json and your OCS folder."); }
        return false;
    }

    private FlightPanelOptions? optionsWindow;
    private FlightPanelWindow? customizer;
    private FlightPanelTab? savedDesign;
    private void OptionsClick(object sender,RoutedEventArgs args)=>ShowOptions();
    private void CustomizerClick(object sender,RoutedEventArgs args)=>TryLibrary(ShowCustomizer);

    private static void ShowOrActivate(Window window)
    {
        if (window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Normal;
        if (MfdCoordinator.IsSelfCheck)
        {
            if (!window.IsVisible) ShowTest(window);
            return;
        }
        if (window.IsVisible) window.Activate();
        else window.Show();
    }

    private void ShowOptions()
    {
        if (emulate || disposed || draft!=null) return;
        if (optionsWindow!=null)
        {
            ShowOrActivate(optionsWindow);
            return;
        }
        TryLibrary(()=>
        {
            var options=CreateOptions();
            options.Closed+=(_,_)=>optionsWindow=null;
            if (savedDesign!=null) options.SelectDesign(savedDesign);
            ShowOrActivate(options);
            optionsWindow=options;
            savedDesign=null;
        });
    }

    private FlightPanelOptions CreateOptions() =>
        new(this,ProfileName,layout.Copy(),library,ShowCustomizer,plan=>
        {
            if (!Store(plan)) return false;
            manualFootChoice=false;
            Rebuild();
            return true;
        });

    private void ShowCustomizer()
    {
        if (emulate || disposed || draft!=null) return;
        if (customizer!=null)
        {
            ShowOrActivate(customizer);
            return;
        }
        // Both shortcuts share one draft, even when Options is closed or reopened.
        var editor=new FlightPanelWindow(owner,library.Read().Designer(),
            _=>throw new InvalidOperationException("Preview cannot write profile preferences."),libraryRoot,designer:true);
        editor.Owner=this;
        editor.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        editor.Mode.Content=optionsWindow==null ? "Options" : "Back to Options";
        editor.Receive(null,"Offline");
        editor.Closed+=(_,_)=>customizer=null;
        editor.DesignSaved+=design=>
        {
            if (disposed) return;
            if (optionsWindow!=null) optionsWindow.RefreshDesign(design);
            else savedDesign=design.Copy();
            int i=layout.Tabs.FindIndex(t=>t.Id==design.Id);
            if (i<0) return;
            layout.Tabs[i]=design.Copy();
            Rebuild();
        };
        ShowOrActivate(editor);
        customizer=editor;
    }
}

internal partial class FlightPanelOptions : Window
{
    private FlightPanelLayout plan;
    private readonly FlightPanelLibrary library;
    private readonly Action showCustomizer;
    private readonly Func<FlightPanelLayout,bool> apply;
    private FlightCatalog catalog;
    private string? confirm;
    private sealed record Choice(FlightPanelTab Panel,string Label);

    internal FlightPanelOptions(Window owner,string name,FlightPanelLayout plan,FlightPanelLibrary library,
        Action showCustomizer,Func<FlightPanelLayout,bool> apply)
    {
        Owner=owner;
        this.library=library;
        this.showCustomizer=showCustomizer;
        this.apply=apply;
        this.plan=plan;
        catalog=library.Read();
        InitializeComponent();
        MfdMouseGuard.AttachTouchPanel(this);
        Heading.Text=name;
        Heading.ToolTip=name;
        TabSide.ItemsSource=FlightPanelLayout.Sides;
        LayoutName.TextChanged+=(_,_)=>ResetConfirm();
        RefreshChoices();
        Message("Use Command Panel Customizer to design screens with sample data.");
    }

    private void ResetConfirm()
    {
        confirm=null;
        SaveAs.Content="Save layout";
    }

    private void Message(string text,bool warning=false)
    {
        Notice.Text=text;
        Notice.Foreground=warning ? Amber : Muted;
    }

    private void ToggleAuto(object sender,RoutedEventArgs args)
    {
        if (Foot!=null) Foot.IsEnabled=Auto.IsChecked==true;
    }

    private void Capture()
    {
        plan.TabSide=TabSide.SelectedItem as string ?? "Top";
        plan.AlwaysOnTop=KeepOnTop.IsChecked==true;
        plan.AutoOnFoot=Auto.IsChecked==true;
        if (Foot.SelectedItem is FlightPanelTab target) plan.OnFootPanel=target.Id;
    }

    private void RefreshChoices(string? savedName=null)
    {
        ResetConfirm();
        TabSide.SelectedItem=plan.TabSide;
        KeepOnTop.IsChecked=plan.AlwaysOnTop;
        Rows.Children.Clear();
        foreach (var tab in plan.Tabs)
        {
            int index=plan.Tabs.IndexOf(tab);
            var row=new DockPanel {Background=ColorBrush("#152C40"),Margin=new Thickness(0,0,3,5)};
            void Command(object label,string help,bool enabled,Action click)
            {
                var button=new Button {Content=label,ToolTip=help,IsEnabled=enabled,Margin=new Thickness(3,4,3,4),
                    Padding=new Thickness(8,3,8,3),MinWidth=36};
                if (!enabled && label is System.Windows.Shapes.Path path) path.Opacity=.4;
                System.Windows.Automation.AutomationProperties.SetName(button,help);
                button.Click+=(_,_)=>{
                    Capture();
                    click();
                    RefreshChoices();
                    int position=plan.Tabs.IndexOf(tab);
                    if (position<0) return;
                    RowScroll.UpdateLayout();
                    if (position==0) RowScroll.ScrollToTop();
                    else if (position==plan.Tabs.Count-1) RowScroll.ScrollToBottom();
                    else ((FrameworkElement)Rows.Children[position]).BringIntoView();
                };
                DockPanel.SetDock(button,Dock.Right);
                row.Children.Add(button);
            }
            Command("Remove","Remove "+tab.Name+" from this profile",plan.Tabs.Count>1,()=>
            {
                plan.Tabs.Remove(tab);
                if (tab.Id==plan.Selected) plan.Selected=plan.Tabs[0].Id;
                if (tab.Id==plan.OnFootPanel && plan.AutoOnFoot)
                    Message("Automatic switching is off. Select another on-foot panel to enable it.",true);
                plan.CheckTarget();
            });
            static System.Windows.Shapes.Path Arrow(bool up,bool end=false)=>new() {
                Data=Geometry.Parse(up ? end ? "M1 1H15 M3 9L8 4L13 9 M8 4V15" : "M3 7L8 2L13 7 M8 2V15" :
                    end ? "M1 15H15 M3 7L8 12L13 7 M8 12V1" : "M3 9L8 14L13 9 M8 14V1"),
                Stroke=Ink, StrokeThickness=1.5, StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,Width=17,Height=17
            };
            Command(Arrow(false,true),"Move "+tab.Name+" to bottom",index<plan.Tabs.Count-1,()=>plan.Move(tab,plan.Tabs.Count-1-index));
            Command(Arrow(false),"Move "+tab.Name+" down",index<plan.Tabs.Count-1,()=>plan.Move(tab,1));
            Command(Arrow(true),"Move "+tab.Name+" up",index>0,()=>plan.Move(tab,-1));
            Command(Arrow(true,true),"Move "+tab.Name+" to top",index>0,()=>plan.Move(tab,-index));
            var label=new TextBlock {Text=tab.Name,Foreground=Ink,FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(10,0,3,0),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,
                ToolTip=tab.Name+"  ·  "+string.Join(" / ",tab.Tiles.Where(s=>s!="Empty").Select(FlightPanelTab.InstrumentName))};
            row.Children.Add(label);
            Rows.Children.Add(row);
        }
        var available=catalog.Designer().Tabs.Where(t=>plan.Tabs.All(p=>p.Id!=t.Id))
            .Select(t=>new Choice(t,(Guid.TryParseExact(t.Id,"N",out _)?"Custom":"Standard")+"  ·  "+t.Name)).ToList();
        Available.ItemsSource=available;
        Available.SelectedIndex=available.Count>0 ? 0 : -1;
        Add.IsEnabled=Available.IsEnabled=available.Count>0;
        Available.ToolTip=available.Count>0 ? "Choose a standard or shared custom screen." : "All screens are included. Create another in Command Panel Customizer.";
        if (available.Count==0)
        {
            Available.ItemsSource=new[]{new Choice(plan.Current,"All screens added")};
            Available.SelectedIndex=0;
        }
        Foot.ItemsSource=plan.Tabs.ToArray();
        Foot.SelectedItem=plan.FootTarget ?? plan.Current;
        Auto.IsChecked=Foot.IsEnabled=plan.AutoOnFoot;
        Saved.ItemsSource=catalog.Layouts;
        Saved.SelectedItem=catalog.Layouts.Find(t=>t.Name==savedName) ?? catalog.Layouts.FirstOrDefault();
        Saved.IsEnabled=Load.IsEnabled=catalog.Layouts.Count>0;
    }

    private void AddClick(object sender,RoutedEventArgs args)
    {
        if (!Add.IsEnabled || Available.SelectedItem is not Choice choice) return;
        Capture();
        plan.Tabs.Add(choice.Panel.Copy());
        RefreshChoices();
        RowScroll.ScrollToEnd();
        Message("Added "+choice.Panel.Name+". Choose Apply to profile to keep this change.");
    }

    private void WithLibrary(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { Message("Cannot read or save the shared library. Check the OCS folder.",true); }
    }

    private void Customize(object sender,RoutedEventArgs args)=>WithLibrary(showCustomizer);

    internal void RefreshDesign(FlightPanelTab screen)=>WithLibrary(()=>
    {
        Capture();
        catalog=library.Read();
        plan=catalog.Resolve(FlightPanelPreferences.From(plan));
        RefreshChoices();
        SelectDesign(screen);
    });

    internal void SelectDesign(FlightPanelTab screen)
    {
        if (Available.IsEnabled && Available.Items.OfType<Choice>().FirstOrDefault(c=>c.Panel.Id==screen.Id) is { } choice)
        {
            Available.SelectedItem=choice;
            Message("Saved “"+screen.Name+"”. Select Add to include it in this profile.");
        }
        else Message("Updated “"+screen.Name+"” in the shared library.");
    }

    private void LoadClick(object sender,RoutedEventArgs args)
    {
        if (Saved.SelectedItem is not NamedFlightLayout value) return;
        Capture();
        plan=catalog.Resolve(new(value.Panels,value.Selected,plan.AutoOnFoot,plan.OnFootPanel,value.TabSide,
            value.StandardRevision,plan.AlwaysOnTop));
        RefreshChoices(value.Name);
        Message("Review these panels and choose Apply to profile, or Cancel to keep your previous layout.");
    }

    private void SaveClick(object sender,RoutedEventArgs args) => WithLibrary(()=>
    {
        string name=LayoutName.Text.Trim();
        if (name.Length==0) { Message("Enter a name for this layout.",true); LayoutName.Focus(); return; }
        Capture();
        try { library.SaveLayout(name,plan,confirm==name); }
        catch (InvalidOperationException)
        {
            confirm=name;
            SaveAs.Content="Overwrite";
            Message("This name is in use. Overwrite the saved layout or choose another name.",true);
            return;
        }
        Capture();
        catalog=library.Read();
        RefreshChoices(name);
        Message("Saved “"+name+"” for use in all your OCS profiles.");
    });

    private void RestoreClick(object sender,RoutedEventArgs args)
    {
        Capture();
        plan=catalog.Resolve(new(FlightPanelLayout.Factory().Tabs.Select(t=>t.Id).ToList(),"Flight",plan.AutoOnFoot,
            plan.OnFootPanel,plan.TabSide,FlightPanelPreferences.CurrentRevision,plan.AlwaysOnTop));
        RefreshChoices();
        Message("Standard panels restored for review. Your custom screens remain in the library.");
    }

    private void ApplyClick(object sender,RoutedEventArgs args)
    {
        Capture();
        if (apply(plan.Copy())) Close();
        else Message("Could not save this profile. Check the profile folder and try again.",true);
    }

    private void CancelClick(object sender,RoutedEventArgs args)=>Close();
}
