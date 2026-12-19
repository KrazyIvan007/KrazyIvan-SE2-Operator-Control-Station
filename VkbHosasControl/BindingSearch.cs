using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed class BindingSearch
{
    private static readonly ConditionalWeakTable<ComboBox,BindingSearch> Searches = new();
    private readonly ComboBox combo;
    private IEnumerable? items;
    private ICollectionView? view;
    private string? previous;
    private bool updating;
    private DispatcherOperation? pending;

    public BindingSearch(ComboBox combo)
    {
        this.combo = combo;
        Searches.Add(combo,this);
        combo.IsEditable = true;
        combo.IsTextSearchEnabled = false;
        combo.StaysOpenOnEdit = true;
        combo.ToolTip = "Type part of an action name to filter its bindings.";
        combo.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        VirtualizingPanel.SetIsVirtualizing(combo,true);
        VirtualizingPanel.SetVirtualizationMode(combo,VirtualizationMode.Recycling);
        combo.PreviewTextInput += (_,e) =>
        {
            if (!string.IsNullOrEmpty(e.Text) && e.OriginalSource is TextBox field) StartTyping(field);
        };
        DataObject.AddPastingHandler(combo,(_,e) =>
        {
            if (e.OriginalSource is TextBox field && field.IsKeyboardFocused) StartTyping(field);
        });
        combo.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(TextChanged));
        combo.DropDownClosed += (_,_) => EndSearch();
        combo.IsKeyboardFocusWithinChanged += (_,_) =>
        {
            if (!combo.IsKeyboardFocusWithin && !combo.IsDropDownOpen) EndSearch();
        };
    }

    public static bool IsRestoring(ComboBox combo) => Searches.TryGetValue(combo,out var search) && search.updating;

    internal static void Restore(ComboBox combo, string label)
    {
        var search = Searches.GetValue(combo, _ => throw new InvalidOperationException("Missing binding search."));
        search.EndSearch();
        search.updating = true;
        try
        {
            combo.IsDropDownOpen = false;
            combo.SelectedItem = label;
            combo.Text = label;
        }
        finally { search.updating = false; }
    }

    private void StartTyping(TextBox field)
    {
        if (items != null && !ReferenceEquals(items,combo.ItemsSource)) EndSearch();
        if (items != null || combo.ItemsSource == null) return;
        items = combo.ItemsSource;
        previous = combo.SelectedItem as string;
        view = CollectionViewSource.GetDefaultView(items);
        if (previous != null) field.SelectAll();
    }

    private void TextChanged(object sender,TextChangedEventArgs e)
    {
        if (updating || items == null || !ReferenceEquals(items,combo.ItemsSource)
            || view is not { CanFilter:true } || e.OriginalSource is not TextBox { IsKeyboardFocused:true } field) return;
        if (pending is { Status:DispatcherOperationStatus.Pending }) return;
        pending = combo.Dispatcher.InvokeAsync(() =>
        {
            pending = null;
            if (field.IsKeyboardFocused) Filter(field);
        },DispatcherPriority.Background);
    }

    private void Filter(TextBox field)
    {
        if (view == null || !ReferenceEquals(items,combo.ItemsSource)) return;
        var query = field.Text;
        var caret = field.CaretIndex;
        var words = query.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        updating = true;
        try
        {
            if (combo.SelectedItem != null) combo.SelectedItem = null;
            view.Filter = item => item is string name && words.All(word => name.Contains(word,StringComparison.OrdinalIgnoreCase));
            combo.IsDropDownOpen = true;
            // Refreshing the view or opening the popup can synchronize the editable field with selection.
            combo.Text = query;
            if (field.Text != query) field.Text = query;
            field.CaretIndex = Math.Min(caret,field.Text.Length);
        }
        finally { updating = false; }
    }

    private void EndSearch()
    {
        if (items == null || updating) return;
        pending?.Abort();
        pending = null;
        var sameSource = ReferenceEquals(items,combo.ItemsSource);
        var selection = sameSource ? combo.SelectedItem as string ?? previous : null;
        updating = true;
        try
        {
            if (view is { CanFilter:true }) view.Filter = null;
            if (sameSource)
            {
                combo.SelectedItem = selection;
                combo.Text = selection ?? "";
            }
        }
        finally
        {
            items = null;
            view = null;
            previous = null;
            updating = false;
        }
    }

    internal static void Check()
    {
        var combo = new ComboBox { ItemsSource = new[]{"Lights","Lift Down","Pitch Down"}, SelectedIndex = 0 };
        var search = new BindingSearch(combo);
        var host = new Window { Content=combo,Width=300,Height=140,ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-3000 };
        host.Show();
        try
        {
            host.UpdateLayout();
            var field = (TextBox)combo.Template.FindName("PART_EditableTextBox",combo);
            var dropdownItem = new ComboBoxItem { Style = combo.ItemContainerStyle };
            if (field.Foreground is not SolidColorBrush fieldText || fieldText.Color != Colors.White ||
                dropdownItem.Foreground is not SolidColorBrush listText || listText.Color != Colors.White ||
                combo.Background != combo.FindResource("ChoiceFill"))
                throw new InvalidOperationException("The binding search and dropdown must use the blue theme and white text.");
            search.StartTyping(field);
            if (field.SelectedText != "Lights") throw new InvalidOperationException("Typing did not select the old binding label.");
            field.SelectedText = "Lif";
            field.CaretIndex = 3;
            search.Filter(field);
            if (field.Text != "Lif" || field.CaretIndex != 3 || combo.Items.Cast<string>().Single() != "Lift Down")
                throw new InvalidOperationException("Filtering lost the first characters, caret, or result.");
            search.EndSearch();
            if (combo.SelectedItem as string != "Lights" || field.Text != "Lights")
                throw new InvalidOperationException("Cancelling search did not restore the previous binding.");
            search.StartTyping(field);
            field.SelectedText = "Pitch";
            search.Filter(field);
            combo.SelectedItem = "Pitch Down";
            Restore(combo, "Lights");
            if (combo.SelectedItem as string != "Lights" || field.Text != "Lights" || combo.Items.Count != 3)
                throw new InvalidOperationException("Rejected binding did not restore the previous selection and full list.");
        }
        finally { host.Close(); }
    }
}
