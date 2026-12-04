using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VkbHosasControl;

internal static class AppTextSize
{
    public static readonly int[] Choices = [50,75,100,125,150,200];
    public static int Percent { get; private set; } = 100;
    public static double Factor => Percent / 100d;

    public static int Normalize(int value) => Choices.Contains(value) ? value : 100;

    public static void Set(int value) => Percent = Normalize(value);

    public static void Scale(FrameworkElement element) =>
        element.LayoutTransform = Factor == 1 ? Transform.Identity : new ScaleTransform(Factor,Factor);

    public static void FitDialog(Window window,FrameworkElement body,double minimumBodyWidth)
    {
        if (Factor == 1) return;
        Scale(body);
        Grow(window,window.Width * Math.Max(1,Factor),window.Height);
        window.MaxHeight = SystemParameters.WorkArea.Height - 32;
        body.MinWidth = minimumBodyWidth;
        window.Content = new ScrollViewer
        {
            Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    public static void Grow(Window window,double neededWidth,double neededHeight)
    {
        if (Factor <= 1 || window.WindowState != WindowState.Normal) return;
        var area = SystemParameters.WorkArea;
        if (double.IsFinite(neededWidth) && neededWidth > window.Width)
            window.Width = Math.Max(window.Width,Math.Min(neededWidth,area.Width - 20));
        if (double.IsFinite(neededHeight) && neededHeight > window.Height)
            window.Height = Math.Max(window.Height,Math.Min(neededHeight,area.Height - 24));
        if (!window.IsVisible || window.Left < area.Left || window.Top < area.Top) return;
        window.Left = Math.Min(window.Left,Math.Max(area.Left,area.Right - window.Width));
        if (double.IsFinite(window.Height))
            window.Top = Math.Min(window.Top,Math.Max(area.Top,area.Bottom - window.Height));
    }

    public static string Label(int value) => value == 100 ? "Default (100%)" : $"{value}%";
}
