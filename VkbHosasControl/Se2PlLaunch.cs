using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VkbHosasControl;

internal static partial class Se2PlLaunch
{
    internal const string GameId = "1133870";

    private static readonly string[] LaunchOptionsPath =
        ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", GameId, "LaunchOptions"];

    [GeneratedRegex("""//[^\r\n]*|"(?:\\.|[^"\\])*"|[{}]""")]
    private static partial Regex VdfTokens();

    [GeneratedRegex("""^\s*(?:"(?<loader>[^"]+)"|(?<loader>[^\s"]+))\s+--steam\s+%command%(?:\s|$)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WrapperCommand();

    internal static string? ReadLaunchOptions(string vdf, string appId = GameId)
    {
        var objects = new List<string>();
        string? key = null;
        foreach (Match match in VdfTokens().Matches(vdf))
        {
            string token = match.Value;
            switch (token[0])
            {
                case '/': continue;
                case '{': objects.Add(key ?? ""); key = null; continue;
                case '}':
                    if (objects.Count == 0) return null;
                    objects.RemoveAt(objects.Count - 1);
                    key = null;
                    continue;
            }
            string value = token[1..^1];
            if (key == null)
            {
                key = value;
                continue;
            }
            if (objects.Count == LaunchOptionsPath.Length - 1 &&
                key.Equals(LaunchOptionsPath[^1], StringComparison.OrdinalIgnoreCase) &&
                objects.Take(objects.Count - 1).SequenceEqual(LaunchOptionsPath.Take(objects.Count - 1), StringComparer.OrdinalIgnoreCase) &&
                objects[^1].Equals(appId, StringComparison.OrdinalIgnoreCase))
                return value.Replace("\\\"", "\"").Replace("\\\\", "\\");
            key = null;
        }
        return null;
    }

    internal static string? WrapperPath(string? options)
    {
        if (string.IsNullOrEmpty(options)) return null;
        var match = WrapperCommand().Match(options);
        if (!match.Success) return null;
        string path = Environment.ExpandEnvironmentVariables(match.Groups["loader"].Value);
        return Path.IsPathFullyQualified(path) &&
            Path.GetFileName(path).Equals("SE2PluginLoader.exe", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    private static object? ReadSteamValue(string keyPath, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(name);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static string? GetSteamExecutable()
    {
        string? registered = ReadSteamValue("Software\\Valve\\Steam", "SteamExe") as string;
        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Steam", "steam.exe");
        return new[] { registered, standard }.FirstOrDefault(File.Exists);
    }

    private static string? GetAccountLaunchOptions(string steamExe, string appId = GameId)
    {
        string userData = Path.Combine(Path.GetDirectoryName(steamExe)!, "userdata");
        if (!Directory.Exists(userData)) return null;
        string? file;
        if (ReadSteamValue("Software\\Valve\\Steam\\ActiveProcess", "ActiveUser") is int id && id != 0)
            file = Path.Combine(userData, unchecked((uint)id).ToString(CultureInfo.InvariantCulture), "config", "localconfig.vdf");
        else
        {
            var configurations = Directory.EnumerateDirectories(userData)
                .Where(path => uint.TryParse(Path.GetFileName(path), out uint account) && account != 0)
                .Select(path => Path.Combine(path, "config", "localconfig.vdf")).Where(File.Exists).Take(2).ToArray();
            file = configurations is [var only] ? only : null;
        }

        if (file == null || !File.Exists(file)) return null;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return ReadLaunchOptions(reader.ReadToEnd(), appId);
    }

    internal static bool HasSteamWrapper(string appId)
    {
        try { return GetSteamExecutable() is { } steam && WrapperPath(GetAccountLaunchOptions(steam, appId)) != null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return false; }
    }

    internal static ProcessStartInfo Prepare()
    {
        string? configured = null;
        try
        {
            if (GetSteamExecutable() is { } steam) configured = WrapperPath(GetAccountLaunchOptions(steam));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "yellow51", "SE2PL", "SE2PluginLoader.exe");
        string? loader = new[] { configured, standard }.FirstOrDefault(File.Exists);
        if (loader != null)
            return new ProcessStartInfo(loader)
            {
                UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(loader)!
            };
        throw new InvalidOperationException("Open SE2 Plugin Loader from Start if installed elsewhere, or install it from se2pl.dev/download.");
    }
}

