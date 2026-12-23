using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace VkbHosasControl;

// Shared by the input poller and the MFDs on the desktop UI thread. Check at
// message delivery, even when telemetry is idle or a shortcut isn't assigned.
internal static class GameFocus
{
    private static uint previousPid;
    private static bool isGame;

    internal static bool IsSE2(out uint pid)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        if (pid == 0) return false;
        if (pid == previousPid) return isGame;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            isGame = process.ProcessName.Equals("SpaceEngineers2", StringComparison.OrdinalIgnoreCase);
            previousPid = pid;
            return isGame;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            previousPid = 0;
            return false;
        }
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
}

internal static class MfdMouseGuard
{
    private const int HitTest = 0x84, MouseActivate = 0x21, SetCursor = 0x20;
    private const int Transparent = -1, NoActivateAndEat = 4;

    // WindowChrome handles non-client hits before normal HwndSource hooks.
    // Subclass only OCS's own MFD handles, on their owning UI thread.
    private delegate nint WindowProc(nint hwnd, int msg, nint w, nint l, nuint id, nuint data);
    private static readonly WindowProc Callback = Dispatch;

    [DllImport("comctl32.dll", ExactSpelling=true)]
    private static extern bool SetWindowSubclass(nint hwnd, WindowProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll", ExactSpelling=true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, WindowProc callback, nuint id);
    [DllImport("comctl32.dll", ExactSpelling=true)]
    private static extern nint DefSubclassProc(nint hwnd, int msg, nint w, nint l);

    internal static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(window);
            if (SetWindowSubclass(source.Handle, Callback, 1, 0)) return;
            // Retain the client-area and activation guards if subclassing is unavailable.
            source.AddHook(Filter);
            window.Closed += (_, _) => { if (!source.IsDisposed) source.RemoveHook(Filter); };
        };
    }

    private static nint Dispatch(nint hwnd, int msg, nint w, nint l, nuint id, nuint data)
    {
        if (msg == 0x82) RemoveWindowSubclass(hwnd, Callback, id); // WM_NCDESTROY
        bool handled = false;
        var result = Filter(hwnd, msg, w, l, ref handled);
        return handled ? result : DefSubclassProc(hwnd, msg, w, l);
    }

    // The activation message precedes a WPF click. Waiting for a PreviewMouseDown
    // would already have transferred focus away from SE2. Also reject inactive
    // wheel delivery and non-client buttons (resize, caption, close).
    private static nint Filter(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (!IsMouseMessage(message) || !GameFocus.IsSE2(out _)) return 0;
        handled = true;
        return BlockedResult(message);
    }

    internal static bool IsMouseMessage(int message) => message is
        HitTest or MouseActivate or SetCursor or >= 0xA0 and <= 0xAD or >= 0x200 and <= 0x20E
        or 0x2A0 or 0x2A1; // Leave, capture loss and keyboard messages must still pass.

    internal static nint BlockedResult(int message) => message switch
    {
        HitTest => Transparent,
        MouseActivate => NoActivateAndEat,
        SetCursor => 1,
        _ => 0
    };
}
