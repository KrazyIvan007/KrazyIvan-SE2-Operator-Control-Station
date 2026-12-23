using Microsoft.Win32;

namespace SE2VkbHosas;

internal static class EnvironmentDiagnostics
{
    internal static void Write(Action<string> log)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var os = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            log($"Windows build {Environment.OSVersion.Version.Build}.{os?.GetValue("UBR") ?? "?"} " +
                $"({os?.GetValue("EditionID") ?? "unknown edition"}, {os?.GetValue("DisplayVersion") ?? "unknown release"}).");
            using var adapters = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (adapters == null) return;
            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in adapters.GetSubKeyNames())
            {
                using var adapter = adapters.OpenSubKey(key);
                if (adapter?.GetValue("DriverDesc") is not string name ||
                    adapter.GetValue("DriverVersion") is not string version) continue;
                string entry = $"Registered display driver: {name} | version {version} | {adapter.GetValue("DriverDate") ?? "date unavailable"}.";
                if (reported.Add(entry)) log(entry);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log($"Display driver diagnostics unavailable: {error.Message}");
        }
    }
}
