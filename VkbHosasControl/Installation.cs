using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using System.Text.Json;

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

    private static string StandaloneFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KrazyIvan", "SE2OCS", "Standalone");
    private static string StandaloneScript => Path.Combine(StandaloneFolder, "launch-standalone.ps1");
    internal static bool HasStandaloneLauncher => File.Exists(StandaloneScript);

    public static async Task LaunchStandalone(bool multiplayerPlaytest = false, IEnumerable<string>? selectedPlugins = null)
    {
        if (Se2PlLaunch.HasSteamWrapper(multiplayerPlaytest ? "5568860" : Se2PlLaunch.GameId))
            throw new InvalidOperationException("Remove the SE2PL wrapper from this edition’s Steam Launch Options before launching SE2 directly.");
        if (!HasStandaloneLauncher) throw new FileNotFoundException("Run SE2OCS Setup again to restore the direct-launch files.", StandaloneScript);
        var info = PowerShell(StandaloneScript, redirect: true);
        info.WorkingDirectory = StandaloneFolder;
        if (multiplayerPlaytest) info.ArgumentList.Add("-MultiplayerPlaytest");
        var plugins = selectedPlugins?.ToArray() ?? [];
        if (plugins.Length > 0)
        {
            info.ArgumentList.Add("-UsePluginSelections");
            info.Environment["SE2OCS_PLUGIN_SELECTIONS"] = JsonSerializer.Serialize(plugins);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start the SE2 launcher.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            var message = (await output).Trim();
            const string gameNotFound = "GAME NOT FOUND: ";
            if (message.StartsWith(gameNotFound, StringComparison.Ordinal))
                throw new InvalidOperationException(message[gameNotFound.Length..]);
            throw new InvalidOperationException((await error + "\n" + message).Trim());
        }
    }
}
