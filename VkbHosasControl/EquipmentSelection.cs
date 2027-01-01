using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private static UIElement EquipmentTabs(Panel tabs)
    {
        var bar=new DockPanel();
        var scroll=new ScrollViewer{Content=tabs,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var back=new Button{Content="‹",ToolTip="Previous types"};
        var next=new Button{Content="›",ToolTip="More types"};
        foreach(var button in new[]{back,next})
        {
            TabFace(button);
            button.FontSize=18;
            DockPanel.SetDock(button,button==back ? Dock.Left : Dock.Right);
            bar.Children.Add(button);
        }
        bar.Children.Add(scroll);
        back.Click+=(_,_)=>scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-scroll.ViewportWidth*.75);
        next.Click+=(_,_)=>scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset+scroll.ViewportWidth*.75);
        scroll.ScrollChanged+=(_,_)=>{
            back.IsEnabled=scroll.HorizontalOffset>0;
            next.IsEnabled=scroll.HorizontalOffset<scroll.ScrollableWidth;
        };
        tabs.AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>(e.Source as Button)?.BringIntoView()));
        tabs.Loaded+=(_,_)=>tabs.Children.OfType<Button>().FirstOrDefault(Selector.GetIsSelected)?.BringIntoView();
        return bar;
    }

    internal static void TabFace(Button button,bool active=false)
    {
        button.Padding=new Thickness(8,7,8,6);
        button.Margin=new Thickness(0);
        button.FontSize=13;
        button.BorderThickness=new Thickness(0,0,0,3);
        button.BorderBrush=Brushes.Transparent;
        button.Background=Brushes.Transparent;
        Selector.SetIsSelected(button,active);
    }

    private static WrapPanel Actions(params Button[] buttons)
    {
        var panel=new WrapPanel();
        foreach(var b in buttons) { TabFace(b); panel.Children.Add(b); }
        return panel;
    }

    private static string Common(IEnumerable<string?> values)
    {
        var unique=values.Distinct().Take(2).ToArray();
        return unique.Length>1 ? "Mixed" : unique.FirstOrDefault() ?? "—";
    }

    private sealed class BlockList : ListBox
    {
        internal BlockList()
        {
            SelectionMode=SelectionMode.Extended;
            Background=Brushes.Transparent;
            BorderThickness=new Thickness(0);
            MaxHeight=470;
            ScrollViewer.SetHorizontalScrollBarVisibility(this,ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(this,false);
            ToolTip="Click to select. Ctrl+click toggles a block. Shift+click selects a range.";
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(PaddingProperty,new Thickness(5,3,5,3)));
            var template=new ControlTemplate(typeof(ListBoxItem));
            var frame=new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(BackgroundProperty));
            frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(PaddingProperty));
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            template.VisualTree=frame;
            style.Setters.Add(new Setter(TemplateProperty,template));
            style.Setters.Add(new Setter(BackgroundProperty,Brushes.Transparent));
            foreach(var (prop,color) in new[]{(IsMouseOverProperty,Color.FromRgb(22,51,71)),(ListBoxItem.IsSelectedProperty,Color.FromRgb(17,79,104))})
            {
                var trigger=new Trigger{Property=prop,Value=true};
                trigger.Setters.Add(new Setter(BackgroundProperty,new SolidColorBrush(color)));
                style.Triggers.Add(trigger);
            }
            ItemContainerStyle=style;
        }
        internal HashSet<string> Keys => SelectedItems.Cast<FrameworkElement>().Select(e=>(string)e.Tag).ToHashSet();
        internal void Add(string id,FrameworkElement row) {row.Tag=id; Items.Add(row);}
        internal WrapPanel SelectionBar()
        {
            var all=new Button{Content="Select All"};
            var none=new Button{Content="Unselect All"};
            all.Click+=(_,_)=>SelectAll();
            none.Click+=(_,_)=>UnselectAll();
            return Actions(all,none);
        }
    }
}
