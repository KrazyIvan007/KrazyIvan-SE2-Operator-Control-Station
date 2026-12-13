using System.Diagnostics;
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using Microsoft.Win32;
using SE2Core;
using InputHooks = SE2VkbHosas.Game.Hooks;
using TelemetryHooks = SE2DamageMfd.Game.Hooks;

namespace SE2OCS;

/// <summary>One game entry point for the input and telemetry modules.</summary>
public sealed class OperatorControlStationPlugin : IPlugin, IDisposable
{
    private readonly Timer timer;
    private int queued;
    private bool installed;
    private bool ownsInput;
    private bool ownsTelemetry;
    private long nextInputPump;
    private volatile bool disposed;

    public OperatorControlStationPlugin(PluginHost host)
    {
        // The game also constructs plugins in its bootstrap process, before the engine is available.
        Log.Init("SE2OCS");
        SE2VkbHosas.EnvironmentDiagnostics.Write(Log.Write);
        Log.Write("Combined controller and telemetry plugin loaded.");
        timer = new Timer(_ => QueueUpdate(), null, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50));
    }

    private void QueueUpdate()
    {
        try
        {
            if (disposed || !VRageCore.HasValue || Interlocked.CompareExchange(ref queued, 1, 0) != 0)
                return;

            try { Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(Update); }
            catch
            {
                Interlocked.Exchange(ref queued, 0);
                throw;
            }
        }
        catch (Exception error) { Log.Write($"Plugin pump failed: {error.Message}"); }
        finally { Log.Flush(); }
    }

    private void Update()
    {
        try
        {
            if (disposed) return;
            if (!installed)
            {
                installed = true;
                ownsInput = PluginModuleGate.TryClaim(PluginModuleGate.Input, "combined OCS");
                ownsTelemetry = PluginModuleGate.TryClaim(PluginModuleGate.Telemetry, "combined OCS");
                if (ownsInput || ownsTelemetry)
                    Run("Install game hooks", () => Feature.InstallAll(new HarmonyLib.Harmony("se2.ocs"),
                        type => (ownsInput && type.Namespace == typeof(InputHooks).Namespace) ||
                                (ownsTelemetry && type.Namespace == typeof(TelemetryHooks).Namespace)));
                _ = Task.Run(() => Run("Start OCS desktop app", StartDesktopApp));
            }

            if (!ownsInput && !ownsTelemetry) return;
            long now = Environment.TickCount64;
            if (now >= nextInputPump)
            {
                nextInputPump = now + 1000;
                Run("Refresh game sessions", Sessions.Refresh);
                if (ownsInput) Run("Controller input", InputHooks.Tick);
            }
            if (ownsTelemetry) Run("Flight telemetry", TelemetryHooks.Tick);
        }
        finally { Interlocked.Exchange(ref queued, 0); }
    }

    private static void StartDesktopApp()
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive) return;
        const string processName = "KrazyIvan.SE2Controls";
        const string uninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{D4596136-E9E8-4AF1-95A8-0B4CB7EA2016}_is1";
        using var currentProcess = Process.GetCurrentProcess();
        using var launchLock = new Mutex(false, @"Local\SE2OCS.DesktopAutoStart");
        try
        {
            if (!launchLock.WaitOne(0)) return;
        }
        catch (AbandonedMutexException) { }

        try
        {
            var executable = FindDesktop();
#if SE2PL_DESKTOP_SETUP
            Version? installedVersion = executable == null ? null : DesktopSetup.ReadDesktopVersion(executable);
            if (executable == null)
            {
                if (IsRunning() || !DesktopSetup.Offer(null)) return;
                executable = FindDesktop();
            }
            else if (installedVersion is { } desktopVersion && DesktopSetup.NeedsUpdate(desktopVersion))
            {
                if (!DesktopSetup.Offer(installedVersion)) return;
                executable = FindDesktop();
            }
            if (executable != null && DesktopSetup.NeedsUpdate(DesktopSetup.ReadDesktopVersion(executable))) return;
#endif
            if (executable == null || IsRunning()) return;

            using var desktop = Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! });
            Log.Write("Started the installed OCS desktop app.");
        }
        finally { launchLock.ReleaseMutex(); }

        static string? FindDesktop()
        {
            using var installation = Registry.CurrentUser.OpenSubKey(uninstallKey);
            var registered = installation?.GetValue("InstallLocation") as string;
            var defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "KrazyIvan", "SE2 Controls");
            foreach (var folder in new[] { registered, defaultFolder })
            {
                if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) continue;
                var candidate = Path.Combine(folder, processName + ".exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        bool IsRunning()
        {
            var instances = Process.GetProcessesByName(processName);
            try { return instances.Any(process => process.SessionId == currentProcess.SessionId); }
            finally { foreach (var process in instances) process.Dispose(); }
        }
    }

    private static void Run(string operation, Action action)
    {
        try { action(); }
        catch (Exception error) { Log.Write($"{operation} failed: {error}"); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Dispose();
        try { if (ownsInput) InputHooks.Close(); }
        finally { Log.Close(); }
    }
}
