using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace VkbHosasControl;

internal sealed class LcdImageLibrary
{
    internal const string Key = "LcdImageLibrary";
    internal const string Filter = "PNG and JPEG images|*.png;*.jpg;*.jpeg";
    internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    // Folder is also the active folder in profiles written before the library page.
    public string? Folder { get; set; }
    public List<string> Folders { get; set; } = [];
    public List<string> History { get; set; } = [];
    public Dictionary<string, LcdImageFraming> Framing { get; set; } = new(Paths);

    internal static LcdImageLibrary Read(JsonNode? node)
    {
        var data = node?.Deserialize<LcdImageLibrary>() ?? new();
        data.Folders = (data.Folders ?? []).Prepend(data.Folder).OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s) && Path.IsPathFullyQualified(s))
            .Select(Path.TrimEndingDirectorySeparator).Distinct(Paths).ToList();
        data.Folder = data.Folders.FirstOrDefault();
        data.History = (data.History ?? []).Where(p => !string.IsNullOrEmpty(p) && IsImage(p) &&
            !data.InLibrary(p)).Distinct(Paths).Take(100).ToList();
        var framing = data.Framing;
        data.Framing = new(Paths);
        foreach (var (key, value) in framing ?? []) data.Framing[key] = value;
        return data;
    }

    internal void Save(Profile profile, string activePath, string? namedPath)
    {
        var node = JsonSerializer.SerializeToNode(this)!;
        profile.Data[Key] = node;
        // Never commit unrelated, pending bindings when a player changes folders.
        Profile.SaveField(activePath, namedPath, Key, node);
    }

    internal void SelectFolder(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Folders.Contains(full, Paths)) Folders.Add(full);
        Folder = Folders.First(f => Paths.Equals(f, full));
        History.RemoveAll(InLibrary);
    }

    internal void ForgetFolder()
    {
        Folders.RemoveAll(p => Paths.Equals(p, Folder));
        Folder = Folders.FirstOrDefault();
    }

    internal bool InLibrary(string path) => Folders.Contains(Path.GetDirectoryName(path), Paths);
    internal void Remember(string path)
    {
        History.RemoveAll(p => Paths.Equals(p, path));
        if (!InLibrary(path)) History.Insert(0, path);
        if (History.Count > 100) History.RemoveRange(100, History.Count - 100);
    }

    internal static bool IsImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    internal static string[] Catalog(string? folder) => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder).Where(IsImage).Order(Paths).ToArray() : [];

    internal static bool ImageError(Exception e) => e is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException or
        FormatException or OverflowException or System.Runtime.InteropServices.COMException;

    // Decode at most the requested long edge. OnLoad releases the source file
    // immediately and avoids WPF's URI cache when a file is replaced on disk.
    internal static BitmapSource Decode(string path, int limit, out int width, out int height)
    {
        if (!IsImage(path)) throw new InvalidDataException("Choose a PNG or JPEG image.");
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder))
            throw new InvalidDataException("The file must contain a PNG or JPEG image.");
        width = decoder.Frames[0].PixelWidth;
        height = decoder.Frames[0].PixelHeight;
        stream.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = stream;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (Math.Max(width, height) > limit)
        {
            if (width >= height) bitmap.DecodePixelWidth = limit;
            else bitmap.DecodePixelHeight = limit;
        }
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    internal static bool AlreadyStored(string path, string folder)
    {
        var source = new FileInfo(path);
        var match = new FileInfo(Path.Combine(folder, source.Name));
        return source.Exists && match.Exists && source.Length == match.Length;
    }

    internal static (string Path, bool Copied) CopyToFolder(string path, string folder)
    {
        var file = new FileInfo(path);
        string name = file.Name;
        for (int suffix = 2; ; suffix++)
        {
            var target = new FileInfo(Path.Combine(folder, name));
            if (!target.Exists)
            {
                file.CopyTo(target.FullName, overwrite: false);
                return (target.FullName, true);
            }
            if (target.Length == file.Length) return (target.FullName, false);
            name = $"{Path.GetFileNameWithoutExtension(file.Name)} ({suffix}){file.Extension}";
        }
    }
}

internal sealed record LcdImageFraming(bool Fill, double Zoom, double X, double Y);
