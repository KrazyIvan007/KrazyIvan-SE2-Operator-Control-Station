using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ocs.Lcd;

namespace VkbHosasControl;

internal partial class LcdLogicPage
{
    private const string FutureGame = "Req Future SE2 Support";
    private const string Planned = "Planned for OCS";
    private sealed record GuideEntry(string Command, string Status, string[] Keys, string Notes, string Variants)
    {
        internal string Search => Command + " " + Variants;
        internal bool Enabled => Status is "Available" or "Partial";
        internal string Names => string.Join(", ", Keys.Select(LcdScope.Title));
        internal Brush Color => Status switch
        {
            FutureGame => Brushes.Gold, Planned => Brushes.LightSteelBlue,
            "Partial" => Brushes.PaleTurquoise, _ => Brushes.Aquamarine
        };
    }

    // Keep the command map in one place. Only LcdLayout.Functions can ever become saved instructions.
    private static readonly GuideEntry[] Guide = ReadGuide();
    private static GuideEntry[] ReadGuide()
    {
        using var input = typeof(LcdLogicPage).Assembly.GetManifestResourceStream("OCS.LcdCommandGuide");
        if (input == null) return [];
        using var reader = new StreamReader(input);
        var entries = new List<GuideEntry>();
        while (reader.ReadLine() is string row)
        {
            if (!row.StartsWith("| ", StringComparison.Ordinal)) continue;
            var cells = row.Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length != 7 || cells[2] is not ("Available" or "Partial" or FutureGame or Planned)) continue;
            entries.Add(new(cells[1], cells[2], cells[3].Split(',', StringSplitOptions.TrimEntries), cells[4], cells[5]));
        }
        return entries.ToArray();
    }

    private void InitializeFunctions()
    {
        foreach (var key in LcdLayout.Functions)
        {
            var links = Guide.Where(g => g.Enabled && g.Keys.Contains(key)).ToArray();
            string title = LcdScope.Title(key);
            string hint = string.Join("\n", links.Select(g => g.Command + "  ·  " + g.Notes));
            Palette.Items.Add(new ListBoxItem
            {
                Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
                Tag = title + " " + string.Join(" ", links.Select(g => g.Search)),
                ToolTip = hint.Length == 0 ? title : new TextBlock { Text = hint, MaxWidth = 350, TextWrapping = TextWrapping.Wrap }
            });
        }
        foreach (var g in Guide.Where(g => !g.Enabled).OrderByDescending(g => g.Status == FutureGame))
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = g.Names, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(new TextBlock { Text = "(" + g.Status + ")", Foreground = g.Color, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            var item = new ListBoxItem
            {
                IsEnabled = false, Content = stack, Tag = g.Names + " " + g.Search + " " + g.Status,
                ToolTip = new TextBlock { Text = g.Notes, MaxWidth = 325, TextWrapping = TextWrapping.Wrap }
            };
            ToolTipService.SetShowOnDisabled(item, true);
            Palette.Items.Add(item);
        }
        FunctionSearch.TextChanged += (_,_) => FilterFunctions();
        FunctionFilter.SelectionChanged += (_,_) => FilterFunctions();
        FilterFunctions();
    }

    private bool CanAdd(int index) => index >= 0 && index < LcdLayout.Functions.Length &&
        Palette.Items[index] is ListBoxItem { IsEnabled:true, Visibility:Visibility.Visible };

    private void SelectFunction(object sender, SelectionChangedEventArgs e) => AddFunction.IsEnabled = CanAdd(Palette.SelectedIndex);

    private void FilterFunctions()
    {
        string query = FunctionSearch.Text.Trim();
        bool Matches(string text, bool enabled) => (FunctionFilter.SelectedIndex switch
        {
            1 => enabled, 2 => !enabled, _ => true
        }) && text.Contains(query, StringComparison.OrdinalIgnoreCase);

        int first = -1;
        for (int i = 0; i < Palette.Items.Count; i++)
        {
            var row = (ListBoxItem)Palette.Items[i];
            row.Visibility = Matches((string)row.Tag, row.IsEnabled) ? Visibility.Visible : Visibility.Collapsed;
            if (first < 0 && CanAdd(i)) first = i;
        }
        Palette.SelectedIndex = first;
        AddFunction.IsEnabled = CanAdd(first);
        if (Palette.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Visibility == Visibility.Visible) is { } top)
            Palette.ScrollIntoView(top);
        if (GuideCard.Visibility != Visibility.Visible) return;
        GuideEntries.Children.Clear();
        foreach (var entry in Guide.Where(g => Matches(g.Search + " " + g.Names + " " + g.Status, g.Enabled)))
        {
            var detail = new StackPanel { Margin = new Thickness(9,7,12,9) };
            var header = new DockPanel();
            var status = new TextBlock { Text = entry.Enabled ? entry.Status : "(" + entry.Status + ")",
                Foreground = entry.Color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8,0,0,0) };
            DockPanel.SetDock(status, Dock.Right);
            header.Children.Add(status);
            header.Children.Add(new TextBlock { Text = entry.Command + "   →   " + entry.Names,
                TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            detail.Children.Add(header);
            detail.Children.Add(new TextBlock { Text = entry.Notes, Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,0) });
            if (query.Length > 0 && entry.Variants.Split(", ").Contains(query, StringComparer.OrdinalIgnoreCase))
                detail.Children.Add(new TextBlock { Text = query + " matches this family. Use the OCS options listed above.",
                    Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(0,4,0,0), TextWrapping = TextWrapping.Wrap });
            GuideEntries.Children.Add(new Border { Child = detail, BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(0,0,0,1) });
        }
        GuideCount.Text = GuideEntries.Children.Count + " entries";
        if (GuideEntries.Children.Count == 0)
            GuideEntries.Children.Add(new TextBlock { Text = "No command matches. Clear the search or change the filter." });
        GuideScroll.ScrollToTop();
    }

    private void ToggleGuide(object sender, RoutedEventArgs e) => ShowGuide(GuideCard.Visibility != Visibility.Visible);
    private void ShowGuide(bool show)
    {
        LineCard.Visibility = PreviewCard.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        GuideCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        GuideToggle.Content = show ? "Back to layout" : "Command guide";
        if (show) FilterFunctions();
    }
}
