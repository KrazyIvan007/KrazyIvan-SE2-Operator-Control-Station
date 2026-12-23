using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Ocs.Audio;

internal sealed record AudioClip(string Name, string File, string? Folder = null);
internal sealed record AudioPlaylist(string[] Events, bool Looping);
internal sealed record AudioBlockState(string Playlist, bool Occupied);
internal sealed record AudioChange(string Profile, string Key, string? Previous, AudioClip? Clip,
    bool Remember, bool Overwrite)
{
    internal bool Accepts(string? expected, AudioPlaylist native, bool playing) =>
        expected == JsonSerializer.Serialize(native) &&
        (Clip == null || Overwrite || (!playing && native.Events.Length == 0));
}

internal sealed class AudioLibrary
{
    internal const int MaxBytes = 32 * 1024 * 1024;
    internal static readonly string[] Formats = [".mp3", ".wav", ".ogg", ".flac"];
    public List<string> Folders { get; init; } = [];
    public List<AudioClip> Clips { get; init; } = [];
    public Dictionary<string, AudioClip> Assignments { get; init; } = [];
    public Dictionary<string, AudioPlaylist> Replaced { get; init; } = [];

    // Preserve the first SE2 playlist across changes of OCS clip. If SE2 has
    // since received a new playlist, Unassign must leave that newer choice alone.
    internal AudioPlaylist? Change(AudioChange request, AudioPlaylist native)
    {
        var key = request.Key;
        if (request.Clip is { } clip)
        {
            if (request.Remember && Clips.All(c => c.File != clip.File)) Clips.Add(clip);
            if (native.Events.Length > 0 || native.Looping) Replaced[key] = native;
            Assignments[key] = clip;
            return null;
        }
        Assignments.Remove(key);
        return Replaced.Remove(key, out var old) && native.Events.Length == 0 && !native.Looping ? old : null;
    }

    internal static string DirectoryFor(string profile) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KrazyIvan", "SE2OCS", "Audio", Guid.ParseExact(profile, "N").ToString("N"));
    internal static string Index(string root) => Path.Combine(root, "library.json");

    // Only the desktop chooses source paths. SE2 can open managed copies only.
    internal static string? ManagedPath(string root, string? file)
    {
        if (file == null || file.Length < 68 || file[64] != '.' ||
            !Formats.Contains(file[64..]) || !file.Take(64).All(Uri.IsHexDigit)) return null;
        return Path.Combine(root, file);
    }
    internal static AudioLibrary Load(string root)
    {
        var path = Index(root);
        if (!File.Exists(path)) return new();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var library = JsonSerializer.Deserialize<AudioLibrary>(stream);
        return library is { Folders: not null, Clips: not null, Assignments: not null, Replaced: not null } &&
            library.Clips.All(c => c != null && ManagedPath(root, c.File) != null) &&
            library.Assignments.Values.All(c => c != null && ManagedPath(root, c.File) != null)
            ? library : throw new InvalidDataException("Audio library is damaged.");
    }
    internal void Save(string root)
    {
        Directory.CreateDirectory(root);
        string path = Index(root), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static AudioClip Import(string root, string path, string? folder)
    {
        using var source = File.OpenRead(path);
        return Import(root,source,Path.GetFileName(path),folder);
    }

    internal static AudioClip Import(string root, Stream source, string name, string? folder)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (!Formats.Contains(ext)) throw new InvalidDataException("Choose MP3, WAV, OGG or FLAC.");
        if (source.Length is < 12 or > MaxBytes) throw new InvalidDataException("Choose a nonempty clip up to 32 MB.");
        Span<byte> h = stackalloc byte[12];
        source.ReadExactly(h);
        bool valid = ext switch
        {
            ".mp3" => h.StartsWith("ID3"u8) || (h[0] == 255 && (h[1] & 0xe0) == 0xe0),
            ".wav" => h.StartsWith("RIFF"u8) && h[8..].StartsWith("WAVE"u8),
            ".ogg" => h.StartsWith("OggS"u8),
            ".flac" => h.StartsWith("fLaC"u8),
            _ => false
        };
        if (!valid) throw new InvalidDataException("File contents do not match the audio format.");
        source.Position = 0;
        var file = Convert.ToHexString(SHA256.HashData(source)) + ext;
        var dest = ManagedPath(root, file)!;
        if (!File.Exists(dest))
        {
            Directory.CreateDirectory(root);
            var temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                source.Position = 0;
                using (var output = File.Create(temp)) source.CopyTo(output);
                File.Move(temp, dest, false);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        return new(name, file, folder);
    }
}
