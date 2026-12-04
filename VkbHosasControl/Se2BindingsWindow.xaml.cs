using System.IO;
using System.Text.Json;
using System.Windows;

namespace VkbHosasControl;

public partial class Se2BindingsWindow : Window
{
    private Se2Bindings? data;

    public Se2BindingsWindow()
    {
        InitializeComponent();
        Reload();
        ApplyTextSize();
    }

    internal void ApplyTextSize()
    {
        foreach (var element in new FrameworkElement[]{Toolbar,Footer,Bindings}) AppTextSize.Scale(element);
        var factor = AppTextSize.Factor;
        Heading.FontSize = 25 / factor;
        AppTextSize.Grow(this,1180 + 440 * (factor - 1),650 + 240 * (factor - 1));
    }

    private void RefreshClick(object sender,RoutedEventArgs e) => Reload();

    private void Reload()
    {
        try
        {
            var selection = Sections.SelectedItem as string;
            data = Se2Bindings.Read();
            Sections.ItemsSource = new[]{"All sections"}.Concat(data.Sections);
            Sections.SelectedItem = data.Sections.Contains(selection) ? selection : "All sections";
            Filter();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException or ArgumentException)
        {
            data = null;
            Bindings.ItemsSource = null;
            Source.Text = "Could not read SE2 controls. " + error.Message;
        }
    }

    private void FilterChanged(object sender,RoutedEventArgs e) => Filter();

    private void Filter()
    {
        if (data == null || Search == null || Bindings == null || Source == null) return;
        var section = Sections.SelectedItem as string;
        var query = Search.Text.Trim();
        var rows = data.Rows.Where(row => section is null or "All sections" || row.Section == section)
            .Where(row => query.Length == 0 || new[]{row.Action,row.Primary,row.Secondary,row.Assignment}
                .Any(value => value.Contains(query,StringComparison.CurrentCultureIgnoreCase)))
            .ToArray();
        Bindings.ItemsSource = rows;
        Source.Text = data.CustomCount == 0
            ? $"SE2 {GameActions.Build} · Installed defaults · {rows.Length} controls"
            : $"SE2 {GameActions.Build} · {data.CustomCount} saved overrides · {rows.Length} controls";
    }

    private void BindingSelected(object sender,RoutedEventArgs e)
    {
        if (Copy != null) Copy.IsEnabled = Bindings.SelectedItem is Se2Binding;
    }

    private void CopyClick(object sender,RoutedEventArgs e)
    {
        if (Bindings.SelectedItem is not Se2Binding row) return;
        try { Clipboard.SetText(row.Assignment); }
        catch (System.Runtime.InteropServices.ExternalException) { Source.Text = "The clipboard is busy. Try copying again."; }
    }
}
