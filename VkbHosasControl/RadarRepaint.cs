using System.Windows;
using System.Windows.Threading;

namespace VkbHosasControl;

// Input, telemetry and every OCS window share one dispatcher. WPF rendering
// runs ahead of input. Queue at most one automatic repaint below input so a
// busy view cannot continuously reschedule itself from a Rendering callback.
// Camera, zoom and other direct interactions still invalidate immediately.
internal sealed class RadarRepaint
{
    private bool queued;
    internal void Request(FrameworkElement view)
    {
        if (queued) return;
        if (!view.IsVisible) { view.InvalidateVisual(); return; }
        queued=true;
        view.Dispatcher.InvokeAsync(() =>
        {
            queued=false;
            if (view.IsVisible) view.InvalidateVisual();
        }, DispatcherPriority.Background);
    }
}
