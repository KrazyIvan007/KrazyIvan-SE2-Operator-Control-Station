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
    private volatile bool disposed;

    public OperatorControlStationPlugin(PluginHost host)
    {
        // The game also constructs plugins in its bootstrap process, before the engine is available.
        Log.Init("SE2OCS");
        Log.Write("Combined controller and telemetry plugin loaded.");
        timer = new Timer(_ => QueueUpdate(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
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
                Run("Install game hooks", () => Feature.InstallAll(new HarmonyLib.Harmony("se2.ocs")));
                _ = Task.Run(() => Run("Start OCS desktop app", StartDesktopApp));
            }

            Run("Refresh game sessions", Sessions.Refresh);
            Run("Controller input", InputHooks.Tick);
            Run("Flight telemetry", TelemetryHooks.Tick);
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
            var instances = Process.GetProcessesByName(processName);
            try
            {
                if (instances.Any(process => process.SessionId == currentProcess.SessionId)) return;
            }
            finally
            {
                foreach (var process in instances) process.Dispose();
            }

            using var installation = Registry.CurrentUser.OpenSubKey(uninstallKey);
            var folder = installation?.GetValue("InstallLocation") as string;
            if (string.IsNullOrWhiteSpace(folder))
                folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "KrazyIvan", "SE2 Controls");
            var executable = Path.Combine(folder, processName + ".exe");
            if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            {
                Log.Write("OCS desktop app was not found. Install it or open your portable copy manually.");
                return;
            }

            using var desktop = Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = folder });
            Log.Write("Started the installed OCS desktop app.");
        }
        finally { launchLock.ReleaseMutex(); }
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
        try { InputHooks.Close(); }
        finally { Log.Close(); }
    }
}
