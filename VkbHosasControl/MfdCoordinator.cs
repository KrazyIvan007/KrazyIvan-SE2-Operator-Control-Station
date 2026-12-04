using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace VkbHosasControl;

internal sealed class MfdCoordinator : IDisposable
{
    private readonly MfdDisplayWindow?[] windows = new MfdDisplayWindow?[4];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly string telemetryPath = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation", "telemetry.json");
    internal MfdDisplaySettings[] Settings { get; private set; } = CreateDefaults();
    internal event Action? Changed;

    internal MfdCoordinator()
    {
        timer.Tick += (_, _) => Refresh();
    }

    private static MfdDisplaySettings[] CreateDefaults() =>
        Enumerable.Range(0, 4).Select(_ => new MfdDisplaySettings()).ToArray();

    internal void Restore(MfdDisplaySettings[]? saved)
    {
        CloseWindows();
        Settings = CreateDefaults();
        if (saved != null)
            for (int i = 0; i < Math.Min(saved.Length, Settings.Length); i++)
                Settings[i] = saved[i] ?? Settings[i];
        for (int i = 0; i < Settings.Length; i++)
            if (Settings[i].Enabled)
                Open(i);
    }

    internal void Show(int index, bool show)
    {
        Settings[index].Enabled = show;
        if (show) Open(index);
        else Close(index);
        Changed?.Invoke();
    }

    internal bool AnyVisible => Settings.Any(display => display.Enabled);

    internal void ToggleAll()
    {
        bool show = !AnyVisible;
        for (int i = 0; i < Settings.Length; i++)
        {
            Settings[i].Enabled = show;
            if (show) Open(i);
            else Close(i);
        }
        Changed?.Invoke();
    }

    internal void Topmost(int index, bool enabled)
    {
        Settings[index].AlwaysOnTop = enabled;
        windows[index]?.SetAlwaysOnTop(enabled);
        Changed?.Invoke();
    }

    internal void Opacity(int index, double opacity)
    {
        Settings[index].Opacity = opacity;
        windows[index]?.SetOpacity(opacity);
        Changed?.Invoke();
    }

    internal void Command(int index, string action)
    {
        if ((uint)index >= windows.Length) return;
        var window = windows[index];
        switch (action)
        {
            case "ShowHide": Show(index, window == null); break;
            case "AlwaysOnTop": Topmost(index, !Settings[index].AlwaysOnTop); break;
            case "NextPage": window?.NextPage(1); break;
            case "PreviousPage": window?.NextPage(-1); break;
            case "ZoomIn": window?.ChangeRadarZoom(-1); break;
            case "ZoomOut": window?.ChangeRadarZoom(1); break;
        }
    }

    private void Open(int index)
    {
        if (windows[index] != null) return;
        var window = new MfdDisplayWindow(index + 1, Settings[index], () =>
        {
            if (windows[index] != null) Changed?.Invoke();
        });
        windows[index] = window;
        window.Closed += (_, _) =>
        {
            if (windows[index] != window) return;
            windows[index] = null;
            Settings[index].Enabled = false;
            if (!windows.Any(candidate => candidate != null)) timer.Stop();
            Changed?.Invoke();
        };
        window.Show();
        timer.Start();
        Refresh();
    }

    private void Close(int index)
    {
        var window = windows[index];
        windows[index] = null;
        window?.Close();
        if (!windows.Any(candidate => candidate != null)) timer.Stop();
    }

    private void CloseWindows()
    {
        for (int i = 0; i < windows.Length; i++) Close(i);
    }

    private void Refresh()
    {
        var (frame, status) = ReadTelemetry();
        foreach (var window in windows)
            window?.Refresh(frame, status);
    }

    private (JsonElement?, string) ReadTelemetry()
    {
        Process[] processes = Process.GetProcessesByName("SpaceEngineers2");
        try
        {
            if (processes.Length == 0) return (null, "Waiting for Space Engineers 2");
            using var stream = File.Open(telemetryPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            int pid = root.GetProperty("ProcessId").GetInt32();
            var age = DateTimeOffset.UtcNow - root.GetProperty("CapturedUtc").GetDateTimeOffset();
            if (age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(5) && processes.Any(p => p.Id == pid))
            {
                var frame = root.GetProperty("Frame").Clone();
                var status = frame.GetProperty("Status").GetString();
                return (frame, string.IsNullOrWhiteSpace(status) ? "Connected" : "Connected · " + status);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or KeyNotFoundException or FormatException) { }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
        return (null, "Space Engineers 2 running · Waiting for telemetry");
    }

    internal void CaptureGeometry()
    {
        foreach (var window in windows) window?.FlushLayout();
    }

    internal static void CheckWindowIsolation()
    {
        using var original = new MfdCoordinator();
        var start = CreateDefaults();
        start[0].Enabled = true;
        original.Restore(start);
        if (original.windows.Count(window => window?.IsVisible == true) != 1)
            throw new InvalidDataException("The initial MFD failed to open.");
        for (int i = 1; i < 4; i++) original.Show(i, true);
        if (original.windows.Count(window => window?.IsVisible == true) != 4)
            throw new InvalidDataException("The four MFDs did not open together.");

        var binding = new MfdBinding(1, "NextPage", [0x11, 0x4D], []);
        var edge = new MfdBindingEdge();
        foreach (var pressed in new[] { false, true, true })
            if (edge.Update(pressed, true)) original.Command(binding.Display, binding.Action);
        if (original.Settings[0].Page != "Damage" || original.Settings[1].Page != "Cargo" ||
            original.Settings[2].Page != "Damage" || original.Settings[3].Page != "Damage")
            throw new InvalidDataException("An MFD shortcut affected the wrong window or fired twice.");

        original.Command(2, "NextPage");
        original.Command(2, "NextPage");
        original.Command(3, "PreviousPage");
        original.Command(3, "ZoomIn");
        original.Command(1, "AlwaysOnTop");
        original.Opacity(1, .75);
        original.Settings[1].RadarContacts &= ~(RadarContactKinds.Ore | RadarContactKinds.Neutral);
        original.windows[1]!.Left = SystemParameters.WorkArea.Left + 72;
        original.windows[1]!.Width = 660;
        original.CaptureGeometry();
        var savedWidth = original.Settings[1].Width;
        var savedLeft = original.Settings[1].Left;
        var saved = JsonSerializer.Serialize(original.Settings);
        original.Dispose();

        using var reopened = new MfdCoordinator();
        reopened.Restore(JsonSerializer.Deserialize<MfdDisplaySettings[]>(saved));
        if (!reopened.Settings.Select(window => window.Page).SequenceEqual(new[] { "Damage", "Cargo", "Systems", "Radar" }) ||
            reopened.windows[1] is not { IsVisible: true, Topmost: true, Opacity: .75 } second ||
            Math.Abs(second.Width - savedWidth) > 1 || Math.Abs(second.Left - savedLeft!.Value) > 1 ||
            reopened.windows.Where((_, index) => index != 1).Any(window => window is not { IsVisible: true, Topmost: false }) ||
            reopened.Settings[1].RadarContacts != (RadarContactKinds.Friendly | RadarContactKinds.Hostile) ||
            reopened.Settings[0].RadarContacts != RadarContactKinds.All || reopened.Settings[3].RadarZoom != 2000 || reopened.Settings[0].RadarZoom != 5000)
            throw new InvalidDataException($"Independent MFD layouts did not restore. {saved} State: {string.Join(", ", reopened.windows.Select(window => $"{window?.IsVisible}/{window?.Topmost}/{window?.Opacity}/{window?.Width}"))}");
        reopened.Command(2, "NextPage");
        if (reopened.Settings[2].Page != "Radar" || reopened.Settings[3].Page != "Radar")
            throw new InvalidDataException("Multiple MFD windows could not share a page.");
        reopened.Show(1, false);
        reopened.Show(1, true);
        if (reopened.windows[1]?.Topmost != true || reopened.windows[0]?.Topmost != false)
            throw new InvalidDataException("Reopening an MFD lost its own Always on top setting.");

        reopened.Show(0, false);
        reopened.ToggleAll();
        if (reopened.AnyVisible || reopened.windows.Any(window => window != null))
            throw new InvalidDataException("Hide All did not close every MFD from a mixed selection.");
        reopened.ToggleAll();
        if (!reopened.windows.All(window => window is { IsVisible: true }) ||
            reopened.Settings[2].Page != "Radar" || reopened.windows[1]?.Topmost != true ||
            reopened.Settings[1].RadarContacts.HasFlag(RadarContactKinds.Ore))
            throw new InvalidDataException("Show All did not restore each MFD with its own layout.");
    }

    public void Dispose()
    {
        timer.Stop();
        CloseWindows();
    }
}
