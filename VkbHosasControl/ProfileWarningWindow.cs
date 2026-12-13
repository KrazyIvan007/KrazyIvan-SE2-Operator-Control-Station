using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal static class ProfileWarningWindow
{
    internal static void Show(ProfileLoadException failure, Window? owner) =>
        Show("SE2OCS could not load the saved profile. The profile file was preserved.",
            failure.ProfilePath, failure.Message, owner);

    internal static void Show(string message, string path, string details, Window? owner)
    {
        var content = new StackPanel { Margin = new Thickness(18) };
        var dialog = new Window
        {
            Title = "Saved profile warning",
            Width = 510,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Content = content,
            ShowInTaskbar = owner == null,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.FindResource("Shell"),
            Foreground = (Brush)Application.Current.FindResource("Text")
        };
        if (owner != null) dialog.Owner = owner;
        content.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold
        });
        content.Children.Add(new Expander
        {
            Header = "Show compatibility details",
            Margin = new Thickness(0, 12, 0, 12),
            Content = new TextBox
            {
                Text = $"{path}{Environment.NewLine}{Environment.NewLine}{details}",
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        });
        var close = new Button
        {
            Content = owner == null ? "Close SE2OCS" : "Close warning",
            IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right
        };
        close.Click += (_, _) => dialog.Close();
        content.Children.Add(close);
        dialog.ShowDialog();
    }
}

