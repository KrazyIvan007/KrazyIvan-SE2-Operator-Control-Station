using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed class PatchNotesWindow : Window
{
    private readonly StackPanel body = new() { Margin = new Thickness(24,18,26,24) };
    private TextBlock? heading;
    public static string NotesPath => Path.Combine(AppContext.BaseDirectory, "PATCH NOTES.md");

    internal Size DefaultSize { get; }

    public PatchNotesWindow()
    {
        Title = "Patch Notes | KrazyIvan's SE2 Controls";
        Width = 680;
        Height = 570;
        MinWidth = 450;
        MinHeight = 325;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("Shell");
        Foreground = (Brush)Application.Current.FindResource("Text");
        FontFamily = new FontFamily("Segoe UI");

        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var lines = File.Exists(NotesPath) ? File.ReadLines(NotesPath) : ["# Patch Notes", "PATCH NOTES.md is missing from the app folder."];
        var gold = new SolidColorBrush(Color.FromRgb(255, 214, 128));
        gold.Freeze();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 3, 0, 3) };
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                text.Text = line[4..];
                text.FontSize = 21;
                text.FontWeight = FontWeights.Bold;
                text.Foreground = gold;
                text.Margin = new Thickness(0);
                body.Children.Add(new Border
                {
                    Background = (Brush)Application.Current.FindResource("Panel"),
                    BorderBrush = gold, BorderThickness = new Thickness(3, 0, 0, 0),
                    Margin = new Thickness(0, 18, 0, 7), Padding = new Thickness(11, 6, 9, 7), Child = text
                });
                continue;
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                text.Text = line[3..];
                text.FontSize = 24;
                text.FontWeight = FontWeights.SemiBold;
                text.Foreground = (Brush)Application.Current.FindResource("Accent");
                text.Margin = new Thickness(0, 19, 0, 6);
            }
            else if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                heading = text;
                text.Text = line[2..];
                text.FontFamily = new FontFamily("Bahnschrift SemiCondensed, Segoe UI");
                text.FontSize = 34;
                text.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                var bullet = line.StartsWith("- ", StringComparison.Ordinal);
                if (bullet) text.Margin = new Thickness(0, 5, 0, 5);
                var content = bullet ? line[2..] : line;
                var end = content.StartsWith("**", StringComparison.Ordinal)
                    ? content.IndexOf("**", 2, StringComparison.Ordinal) : -1;
                if (end > 2)
                {
                    if (bullet) text.Inlines.Add("•  ");
                    text.Inlines.Add(new Run(content[2..end])
                    {
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)Application.Current.FindResource("Accent")
                    });
                    text.Inlines.Add(content[(end + 2)..]);
                }
                else text.Text = bullet ? "•  " + content : content;
            }
            body.Children.Add(text);
        }
        ApplyTextSize();
        DefaultSize = new Size(Width, Height);
    }

    internal void ApplyTextSize()
    {
        AppTextSize.Scale(body);
        if (heading != null) heading.FontSize = 34 / AppTextSize.Factor;
        AppTextSize.Grow(this, 680 + 290 * (AppTextSize.Factor - 1), 570 + 200 * (AppTextSize.Factor - 1));
    }
}
