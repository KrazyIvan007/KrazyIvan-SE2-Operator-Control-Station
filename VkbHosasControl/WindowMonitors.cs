using System.Runtime.InteropServices;
using System.Windows;

namespace VkbHosasControl;

public sealed record WindowDisplayLocation(string Device, double OffsetX, double OffsetY);

internal static class WindowMonitors
{
    private sealed record Display(string Device, Rect Work);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Full, Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string Device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Key;
    }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? adapter, uint index, ref DisplayDevice device, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    internal static IEnumerable<string> GraphicsAdapters()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (uint index = 0; ; index++)
        {
            var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, index, ref adapter, 0)) yield break;
            if (!string.IsNullOrWhiteSpace(adapter.Description) && seen.Add(adapter.Description))
                yield return adapter.Description;
        }
    }

    private static List<Display> Displays()
    {
        double scale = Math.Max(96, GetDpiForSystem()) / 96d;
        var displays = new List<Display>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.Work;
                var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                const uint interfaceName = 1;
                string id = EnumDisplayDevices(info.Device, 0, ref device, interfaceName) && !string.IsNullOrEmpty(device.Id)
                    ? device.Id : info.Device;
                displays.Add(new(id, new Rect(work.Left / scale, work.Top / scale,
                    (work.Right - work.Left) / scale, (work.Bottom - work.Top) / scale)));
            }
            return true;
        }, IntPtr.Zero);
        if (displays.Count == 0) displays.Add(new("", SystemParameters.WorkArea));
        return displays;
    }

    internal static WindowDisplayLocation? Locate(Rect bounds)
    {
        var display = Displays().FirstOrDefault(candidate => Fits(candidate.Work, bounds));
        return display == null ? null : new(display.Device, bounds.Left - display.Work.Left, bounds.Top - display.Work.Top);
    }

    internal static Rect? Restore(Rect bounds, WindowDisplayLocation? saved)
        => Restore(bounds, saved, Displays());

    private static Rect? Restore(Rect bounds, WindowDisplayLocation? saved, List<Display> displays)
    {
        if (saved is { } anchor)
        {
            var display = displays.FirstOrDefault(candidate => candidate.Device == anchor.Device);
            if (display == null || !double.IsFinite(anchor.OffsetX) || !double.IsFinite(anchor.OffsetY)) return null;
            bounds.Location = new(display.Work.Left + anchor.OffsetX, display.Work.Top + anchor.OffsetY);
            return Fits(display.Work, bounds) ? bounds : null;
        }
        return displays.Any(display => Fits(display.Work, bounds)) ? bounds : null;
    }

    private static bool Fits(Rect work, Rect bounds)
    {
        // One DIP of rounding is possible at fractional Windows scaling.
        work.Inflate(1, 1);
        return work.Contains(bounds);
    }

    internal static void CheckRestore()
    {
        var primary = new Display("Primary", new Rect(0, 0, 1920, 1040));
        var secondary = new Display("Second", new Rect(-1280, 0, 1280, 980));
        var oldBounds = new Rect(2020, 100, 500, 400);
        var saved = new WindowDisplayLocation("Second", 100, 100);
        if (Restore(oldBounds, saved, [primary, secondary]) != new Rect(-1180, 100, 500, 400) ||
            Restore(oldBounds, saved, [primary]) != null ||
            Restore(oldBounds, saved, [primary, secondary with { Work = new Rect(-550, 0, 550, 980) }]) != null)
            throw new InvalidOperationException("Saved window placement must follow its monitor and fit its current work area.");
    }
}
