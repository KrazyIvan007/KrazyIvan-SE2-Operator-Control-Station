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
        using var process = Process.Start(PowerShell(discovery, redirect: true))
            ?? throw new InvalidOperationException("Could not run Steam discovery.");
        var result = process.StandardOutput.ReadToEnd().Trim().Split('|');
        process.WaitForExit();
        return result is ["Steam", var folder, _] ? folder : throw new InvalidOperationException("Space Engineers 2 was not found in Steam.");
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

    public static async Task Launch()
    {
        var folder = PluginFolder();
        var packaged = File.Exists(Path.Combine(folder, "launch.ps1"));
        var info = PowerShell(Path.Combine(folder, packaged ? "launch.ps1" : "run-game.ps1"), redirect: true);
        info.WorkingDirectory = folder;
        if (!packaged && File.Exists(Path.Combine(folder, "bin", "Debug", "SE2VkbHosas.dll"))) info.ArgumentList.Add("-NoBuild");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start the SE2 launcher.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException((await error + "\n" + await output).Trim());
    }
}
