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

    // Tool windows can straddle monitors. Preserve an accessible title bar when
    // possible, and keep the chosen size if a screen disappears or gets smaller.
    internal static Rect RestoreWorkspace(Rect bounds, WindowDisplayLocation? saved, Size minimum)
        => RestoreWorkspace(bounds, saved, minimum, Displays(), SystemParameters.WorkArea);

    private static Rect RestoreWorkspace(Rect bounds, WindowDisplayLocation? saved, Size minimum,
        List<Display> displays, Rect primary)
    {
        if (Restore(bounds, saved, displays) is { } exact) return exact;
        var display = saved == null ? null : displays.FirstOrDefault(d => d.Device == saved.Device);
        if (saved == null)
        {
            // Windows crossing a screen boundary have no single monitor anchor.
            var intersecting = displays.Where(d => d.Work.IntersectsWith(bounds)).ToArray();
            display = intersecting.MaxBy(d =>
            {
                var visible = Rect.Intersect(bounds, d.Work);
                return visible.Width * visible.Height;
            });
            if (intersecting.Length > 1 && intersecting.Any(d =>
                d.Work.Top <= bounds.Top && d.Work.Bottom >= bounds.Top + 30 &&
                Rect.Intersect(bounds, d.Work).Width >= Math.Min(bounds.Width, 160)))
                return bounds;
        }

        Rect area = display?.Work ?? primary;
        double width = Math.Max(minimum.Width, Math.Min(bounds.Width, area.Width));
        double height = Math.Max(minimum.Height, Math.Min(bounds.Height, area.Height));
        double x = bounds.Left, y = bounds.Top;
        if (display == null)
        {
            x = area.Left + (area.Width - width) / 2;
            y = area.Top + (area.Height - height) / 2;
        }
        else if (saved != null && double.IsFinite(saved.OffsetX) && double.IsFinite(saved.OffsetY))
        {
            x = area.Left + saved.OffsetX;
            y = area.Top + saved.OffsetY;
        }
        return new Rect(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
                        Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)), width, height);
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

        var min = new Size(300, 220);
        var spanning = new Rect(-240, 100, 500, 400);
        if (RestoreWorkspace(oldBounds, saved, min, [primary], primary.Work) != new Rect(710, 320, 500, 400) ||
            RestoreWorkspace(spanning, null, min, [primary, secondary], primary.Work) != spanning ||
            RestoreWorkspace(new Rect(-7, -7, 1050, 720), null, min, [primary], primary.Work) != new Rect(0, 0, 1050, 720) ||
            RestoreWorkspace(new Rect(0, 0, 2300, 1400), saved, min, [primary, secondary], primary.Work) != secondary.Work ||
            RestoreWorkspace(oldBounds, saved, min, [primary, secondary], primary.Work) != new Rect(-1180, 100, 500, 400))
            throw new InvalidOperationException("Workspace placement must keep usable sizes, including after a monitor change.");
    }
}
