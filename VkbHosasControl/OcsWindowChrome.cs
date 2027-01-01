using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace VkbHosasControl;

internal static class OcsWindowChrome
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint hwnd);
    internal static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(Apply));
    }

    internal static void Apply(object sender, RoutedEventArgs args)
    {
        if (sender is not Window window || !ReferenceEquals(window, args.OriginalSource) ||
            WindowChrome.GetWindowChrome(window) != null || window.AllowsTransparency ||
            window.WindowStyle != WindowStyle.SingleBorderWindow || string.IsNullOrWhiteSpace(window.Title) ||
            window.TryFindResource("OcsWindowTemplate") is not ControlTemplate template)
            return;

        window.WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 30,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => SystemCommands.MaximizeWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(window)));
        if (ScreenHelp.Include(window))
            window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Help, (_, e) =>
            {
                e.Handled = true;
                ScreenHelp.Create(window).ShowDialog();
            }));
        window.Template = template;
        // ShowDialog disables the owner HWND before entering the nested message loop.
        // Inspect it once, so opening a child never lights up the parent window.
        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(() =>
        {
            if (!window.IsVisible || window == Application.Current.MainWindow) return;
            var owner = window.Owner != null ? new WindowInteropHelper(window.Owner).Handle : new WindowInteropHelper(window).Owner;
            if (owner != 0 ? IsWindowEnabled(owner) : !ComponentDispatcher.IsThreadModal) return;
            window.ApplyTemplate();
            if (template.FindName("ModalOutline", window) is Border outline)
                outline.Visibility = Visibility.Visible;
        }));
    }
}
