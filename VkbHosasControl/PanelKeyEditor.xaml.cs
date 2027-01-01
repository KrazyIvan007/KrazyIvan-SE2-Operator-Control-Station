using System.Windows;
using System.Windows.Controls;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal partial class PanelKeyEditor : Window
{
    private readonly PanelAction[] actions;
    private readonly List<PanelKey> keys;
    private readonly int index;
    private readonly bool adding;
    internal bool Changed {get;private set;}
    private PanelIcon icon;
    private PanelAction? action;
    private string autoCaption="";
    private bool picked;
    private readonly List<(PanelIcon Icon,Button Button)> buttons=[];

    internal PanelKeyEditor(Window owner,PanelAction[] actions,List<PanelKey> keys,int index)
    {
        InitializeComponent();
        Owner=owner;
        MfdMouseGuard.AttachTouchPanel(this);
        this.actions=actions;
        this.keys=keys;
        this.index=index;
        var key=keys.ElementAtOrDefault(index);
        adding=key==null;
        action=actions.FirstOrDefault(a=>a.Token==key?.Token);
        icon=key==null ? PanelIcon.All[0] : PanelIcon.Find(key.Icon);
        picked=key!=null;
        ActionGroup.ItemsSource=new[]{"All actions"}.Concat(actions.Select(a=>a.Group).Distinct());
        IconGroup.ItemsSource=new[]{"All icons"}.Concat(PanelIcon.All.Select(i=>i.Group).Distinct());
        ActionGroup.SelectedIndex=IconGroup.SelectedIndex=0;
        Position.ItemsSource=Enumerable.Range(1,keys.Count+(key==null?1:0));
        Position.SelectedIndex=index;
        Caption.Text=key?.Label ?? "";
        Hold.IsChecked=key?.Hold==true;
        SaveButton.Content=key==null?"Add button":"Update button";
        Remove.Visibility=key==null ? Visibility.Collapsed : Visibility.Visible;
        IconHeading.Text="Icon library  ·  "+PanelIcon.All.Length;
        foreach(var item in PanelIcon.All)
        {
            var graphic=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            graphic.Children.Add(item.Draw(25,Accent));
            graphic.Children.Add(new TextBlock {Text=item.Name,TextAlignment=TextAlignment.Center,FontSize=11.5,
                Foreground=Ink,Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap,MaxHeight=31});
            var b=new Button { Content=graphic, ToolTip=item.Name,Width=84,Height=74,Margin=new Thickness(3),Padding=new Thickness(2) };
            System.Windows.Automation.AutomationProperties.SetName(b,item.Name);
            b.Click+=(_,_)=>{ icon=item; picked=true; Preview(); };
            buttons.Add((item,b));
            Icons.Children.Add(b);
        }
        ActionGroup.SelectionChanged+=(_,_)=>FilterActions();
        ActionSearch.TextChanged+=(_,_)=>FilterActions();
        IconGroup.SelectionChanged+=(_,_)=>FilterIcons();
        IconSearch.TextChanged+=(_,_)=>FilterIcons();
        Caption.TextChanged+=(_,_)=>Preview();
        Actions.SelectionChanged+=(_,_)=>
        {
            if (Actions.SelectedItem is not PanelAction selected || selected==action) return;
            action=selected;
            if (!picked)
            {
                icon=PanelIcon.All.Where(i=>selected.Label.Contains(i.Name,StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(i=>i.Name.Length).FirstOrDefault() ?? PanelIcon.Find(
                        selected.Group=="OCS displays" ? "Screens" : selected.Group=="OCS tools" ? "Tools" : "Ship");
                buttons.First(b=>b.Icon==icon).Button.BringIntoView();
            }
            if (Caption.Text.Length==0 || Caption.Text==autoCaption)
            {
                string name=selected.Token switch
                {
                    "ShipThrustersToggle"=>"Toggle thrusters",
                    "ShipThrustersOn"=>"Thrusters on",
                    "ShipThrustersOff"=>"Thrusters off",
                    "ToggleLandingGear"=>"Lock / unlock gear",
                    "ToggleGearAutoLock"=>"Gear AutoLock",
                    _=>selected.Label.Split(" · ")[0]
                };
                if (name.StartsWith("MFD ")) name=selected.Label;
                Caption.Text=autoCaption=name[..Math.Min(32,name.Length)];
            }
            Hold.IsChecked=selected.UsuallyHeld;
            Preview();
        };
        FilterActions();
        Preview();
        Loaded+=(_,_)=>{
            if (action!=null) Actions.ScrollIntoView(action);
            buttons.First(b=>b.Icon==icon).Button.BringIntoView();
        };
    }

    private static bool Match(string value,string query)=>
        value.Replace(" ","").Contains(query.Trim().Replace(" ",""),StringComparison.OrdinalIgnoreCase);

    private void FilterActions()
    {
        Actions.ItemsSource=actions.Where(a=>(ActionGroup.SelectedIndex==0 || a.Group==ActionGroup.SelectedItem as string)
            && Match(a.Group+" "+a.Label,ActionSearch.Text)).ToArray();
        if (action!=null && Actions.Items.Contains(action)) Actions.SelectedItem=action;
        Preview();
    }

    private void FilterIcons()
    {
        int count=0;
        foreach(var (item,button) in buttons)
        {
            bool visible=(IconGroup.SelectedIndex==0 || item.Group==IconGroup.SelectedItem as string)
                && Match(item.Group+" "+item.Name,IconSearch.Text);
            button.Visibility=visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible) count++;
        }
        IconHeading.Text="Icon library  ·  "+count+" of "+buttons.Count;
        IconScroll.ScrollToTop();
    }

    private void Preview()
    {
        PreviewIcon.Content=icon.Draw(32,Accent);
        PreviewLabel.Text=Caption.Text.Trim();
        bool visible=Actions.SelectedItem is PanelAction current && current==action;
        Summary.Text=Actions.Items.Count==0 ? "No matching actions. Try another search." :
            !visible ? "Choose an available action" : action!.Group+"  /  "+action.Label;
        Summary.ToolTip=Summary.Text;
        Hold.IsEnabled=action is { Holdable:true,Token:not "Boost" };
        if (!Hold.IsEnabled) Hold.IsChecked=action?.Token=="Boost";
        SaveButton.IsEnabled=visible && PreviewLabel.Text.Length>0 && (!adding || keys.Count<24);
        foreach(var (item,button) in buttons)
        {
            button.Background=item==icon ? ColorBrush("#155978") : Surface;
            button.BorderBrush=item==icon ? Accent : Line;
        }
    }

    internal void Apply()
    {
        if (!SaveButton.IsEnabled || action==null) return;
        if (!adding) keys.RemoveAt(index);
        keys.Insert(Position.SelectedIndex,new(action.Token,Caption.Text.Trim(),icon.Name,Hold.IsChecked==true));
    }
    private void SaveClick(object sender,RoutedEventArgs args)
    {
        if(!SaveButton.IsEnabled || action==null)return;
        string label=Caption.Text.Trim();
        Apply();
        Changed=true;
        if(!adding){DialogResult=true;return;}

        CloseEditor.Content="Done";
        bool full=keys.Count>=24;
        SaveHint.Text=full ? "Panel full · 24 of 24 buttons. Choose Done, then Save design." :
            $"Added {label} · {keys.Count} of 24 buttons. Choose another action or select Done.";
        action=null;
        Actions.SelectedIndex=-1;
        picked=false;
        icon=PanelIcon.All[0];
        Caption.Text=autoCaption="";
        Hold.IsChecked=false;
        Position.ItemsSource=Enumerable.Range(1,full?keys.Count:keys.Count+1);
        Position.SelectedIndex=Position.Items.Count-1;
        IconSearch.Clear();
        IconGroup.SelectedIndex=0;
        Preview();
        if(full)CloseEditor.Focus();
        else { ActionSearch.Focus();ActionSearch.SelectAll(); }
    }
    private void RemoveClick(object sender,RoutedEventArgs args) { keys.RemoveAt(index); DialogResult=true; }
}
