using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed class PatchNotesWindow : Window
{
    private readonly StackPanel body = new() { Margin = new Thickness(24,18,26,24) };
    private TextBlock? heading;
    public static string NotesPath => Path.Combine(AppContext.BaseDirectory, "PATCH NOTES.md");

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
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 3, 0, 3) };
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                text.Text = line[4..];
                text.FontSize = 16;
                text.FontWeight = FontWeights.SemiBold;
                text.Margin = new Thickness(0, 12, 0, 4);
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                text.Text = line[3..];
                text.FontSize = 19;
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
                text.Text = line.StartsWith("- ", StringComparison.Ordinal) ? "•  " + line[2..] : line;
            }
            body.Children.Add(text);
        }
        ApplyTextSize();
    }

    internal void ApplyTextSize()
    {
        AppTextSize.Scale(body);
        if (heading != null) heading.FontSize = 34 / AppTextSize.Factor;
        AppTextSize.Grow(this,680 + 290 * (AppTextSize.Factor - 1),570 + 200 * (AppTextSize.Factor - 1));
    }
}
