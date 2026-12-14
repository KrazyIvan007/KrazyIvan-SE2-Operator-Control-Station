using System.Diagnostics;
using System.IO;
using System.Xml.Linq;

namespace VkbHosasControl;

internal static class Installation
{
    public static string PluginFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var folder = Path.Combine(directory.FullName, "SE2VkbHosas");
            if (File.Exists(Path.Combine(folder, "run-game.ps1")) || File.Exists(Path.Combine(folder, "launch.ps1"))) return folder;
        }
        throw new DirectoryNotFoundException("The SE2VkbHosas plugin folder must be next to the app or its source folder.");
    }

    public static string GameFolder()
    {
        var plugin = PluginFolder();
        var props = Path.Combine(plugin, "Game2Dir.local.props");
        var path = File.Exists(props) ? XDocument.Load(props).Descendants("Game2Dir").FirstOrDefault()?.Value : null;
        if (path != null && File.Exists(Path.Combine(path, "SpaceEngineers2.exe"))) return path;
        var discovery = Path.Combine(plugin, File.Exists(Path.Combine(plugin, "launch.ps1")) ? "find-game.ps1" : Path.Combine("tools", "find-game.ps1"));
        return Discover(multiplayerPlaytest: false) ?? Discover(multiplayerPlaytest: true)
            ?? throw new InvalidOperationException("Neither Space Engineers 2 nor its Multiplayer Playtest was found in Steam.");

        string? Discover(bool multiplayerPlaytest)
        {
            var info = PowerShell(discovery, redirect: true);
            if (multiplayerPlaytest) info.ArgumentList.Add("-MultiplayerPlaytest");
            using var process = Process.Start(info)
                ?? throw new InvalidOperationException("Could not run Steam discovery.");
            var result = process.StandardOutput.ReadToEnd().Trim().Split('|');
            process.WaitForExit();
            return process.ExitCode == 0 && result is ["Steam", var folder, _] ? folder : null;
        }
    }

    private static ProcessStartInfo PowerShell(string script, bool redirect)
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = redirect, RedirectStandardError = redirect
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            info.ArgumentList.Add(arg);
        return info;
    }

}
