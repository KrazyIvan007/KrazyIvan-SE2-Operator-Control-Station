using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SE2Core;

namespace SE2OCS;

internal static class DesktopSetup
{
    private const string Repository = "KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station";
    private const long MaximumInstallerSize = 512 * 1024 * 1024;
    internal static readonly Version RequiredVersion =
        Version.Parse(typeof(DesktopSetup).Assembly.GetName().Version!.ToString(3));

    internal sealed record Installer(Uri Url, byte[] Digest, long Size);

    internal static Version ReadDesktopVersion(string executable)
    {
        var file = FileVersionInfo.GetVersionInfo(executable);
        return new Version(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart);
    }

    internal static bool NeedsUpdate(Version installedVersion) => installedVersion < RequiredVersion;

    // Called on the background startup thread while the cross-process startup mutex is held.
    internal static bool Offer(Version? installedVersion)
    {
        if (!Environment.Is64BitOperatingSystem) return false;
        var prompt = installedVersion == null
            ? $"Install OCS {RequiredVersion} or newer for controller setup, MFDs, and Grid Management?"
            : $"OCS {installedVersion} is installed. This plugin requires OCS {RequiredVersion} or newer. " +
              "Update OCS now? Save and close the desktop app before continuing through Setup.";
        if (MessageBoxW(0, prompt + "\n\nSetup will download from the official OCS GitHub release.",
            "SE2OCS setup", 0x00000004 | 0x00000020 | 0x00000100) != 6) return false;

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SE2OCS-DesktopSetup/1");
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var metadata = client.GetStreamAsync(
                $"https://api.github.com/repos/{Repository}/releases/latest", deadline.Token).GetAwaiter().GetResult();
            using var release = JsonDocument.Parse(metadata);
            var installer = ReadInstaller(release.RootElement);
            if (installer == null)
                throw new InvalidOperationException("A compatible installer with a published checksum is not available yet.");

            var staging = Directory.CreateTempSubdirectory("SE2OCS-Setup-");
            var localFile = Path.Combine(staging.FullName, "SE2OCS-Setup.exe");
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, installer.Url);
                using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                response.EnsureSuccessStatusCode();
                var final = response.RequestMessage?.RequestUri;
                if (final?.Scheme != Uri.UriSchemeHttps || final.Host is not ("github.com" or "release-assets.githubusercontent.com"))
                    throw new InvalidDataException("The installer download was redirected outside GitHub.");
                using var stream = response.Content.ReadAsStream(deadline.Token);
                using (var file = new FileStream(localFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    CopyVerified(stream, file, installer, deadline.Token);

                using var setup = Process.Start(new ProcessStartInfo(localFile) { UseShellExecute = false })
                    ?? throw new InvalidOperationException("Windows could not start OCS Setup.");
                setup.WaitForExit();
                return setup.ExitCode == 0;
            }
            finally
            {
                try { File.Delete(localFile); staging.Delete(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception error)
        {
            Log.Write($"OCS setup did not complete: {error.Message}");
            MessageBoxW(0, $"{error.Message}\n\nYou can download OCS from the project’s GitHub Releases page.",
                "SE2OCS setup did not complete", 0x00000030);
            return false;
        }
    }

    internal static Installer? ReadInstaller(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString();
        if (tag == null || !Version.TryParse(tag.TrimStart('v'), out var version) || version < RequiredVersion)
            return null;

        string name = $"KrazyIvan-SE2-Controls-{version}-Windows-x64-Setup.exe";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name ||
                asset.GetProperty("state").GetString() != "uploaded") continue;
            if (!asset.TryGetProperty("digest", out var digestField)) return null;
            var digest = digestField.GetString();
            var url = asset.GetProperty("browser_download_url").GetString();
            long size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || size > MaximumInstallerSize || digest is not { Length: 71 } ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                url != $"https://github.com/{Repository}/releases/download/{tag}/{name}")
                return null;
            try { return new(new Uri(url), Convert.FromHexString(digest.AsSpan(7)), size); }
            catch (FormatException) { return null; }
        }
        return null;
    }

    internal static void CopyVerified(Stream source, Stream destination, Installer installer, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            int count = source.ReadAsync(buffer, cancellation).AsTask().GetAwaiter().GetResult();
            if (count == 0) break;
            total += count;
            if (total > installer.Size) throw new InvalidDataException("The download exceeds the published installer size.");
            hash.AppendData(buffer, 0, count);
            destination.Write(buffer, 0, count);
        }
        if (total != installer.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), installer.Digest))
            throw new InvalidDataException("The installer download did not match the published checksum.");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string title, uint type);
}
