using System.IO;
using System.Text.Json;

namespace Ocs.Toolbars;

// Definition identifiers are portable. Entity handles, inventory references,
// blueprint references and executable actions never cross a world boundary.
internal sealed record ToolbarSlot(string Kind, Guid[] Definitions, Guid? Variant, string Label, bool MissingIcon = false)
{
    internal bool Matches(ToolbarSlot other) =>
        Kind == other.Kind && Variant == other.Variant && Definitions.SequenceEqual(other.Definitions);

    internal bool Valid => Definitions is { Length: <= 256 } && Array.TrueForAll(Definitions, d => d != Guid.Empty)
        && Label is { Length: <= 256 } && Variant != Guid.Empty && (Kind switch
        {
            "Empty" or "Keep" => Definitions.Length == 0 && Variant == null,
            "Blocks" => Definitions.Length > 0,
            "Kind" or "Group" => Definitions.Length == 1,
            "Tool" or "MultiTool" or "Consumable" => Definitions.Length == 1 && Variant == null,
            _ => false
        });
}

internal sealed record ToolbarLayout(ToolbarSlot[][] Pages)
{
    internal bool Valid => Pages is { Length: > 0 and <= 32 } &&
        Pages.All(row => row is { Length: > 0 and <= 32 } && row.All(slot => slot is { Valid: true }));

    internal bool SameSize(ToolbarLayout other) =>
        Pages.Select(p => p.Length).SequenceEqual(other.Pages.Select(p => p.Length));

    internal bool Matches(ToolbarLayout other) => SameSize(other) &&
        Pages.SelectMany(p => p).Zip(other.Pages.SelectMany(p => p)).All(pair => pair.First.Matches(pair.Second));

    internal IEnumerable<(int Page, int Index, ToolbarSlot Before, ToolbarSlot After)> Changes(ToolbarLayout desired)
    {
        if (!Valid || !desired.Valid || !SameSize(desired))
            throw new InvalidDataException("Toolbar page or slot counts differ. Nothing was changed.");
        for (int p = 0; p < Pages.Length; p++)
            for (int i = 0; i < Pages[p].Length; i++)
            {
                var before = Pages[p][i];
                var after = desired.Pages[p][i];
                if (!before.Matches(after) || before.MissingIcon && before.Kind is not ("Empty" or "Keep")) yield return (p, i, before, after);
            }
    }
}

internal sealed record ToolbarRequest(Guid Id, Guid Session, DateTimeOffset Created, string Operation,
    ToolbarLayout? Expected = null, ToolbarLayout? Desired = null)
{
    internal bool Current(Guid session, DateTimeOffset now) =>
        Id != Guid.Empty && session != Guid.Empty && Session == session && Created <= now &&
        now - Created < TimeSpan.FromSeconds(10) && (Operation switch
        {
            "Read" => Expected == null && Desired == null,
            "Apply" => Expected is { Valid: true } && Desired is { Valid: true } && Expected.SameSize(Desired),
            _ => false
        });
}

internal sealed record ToolbarReply(Guid Id, Guid Session, string? Error, ToolbarLayout? Snapshot = null,
    int Verified = 0, int Skipped = 0);

internal static class ToolbarFiles
{
    internal static string Inbox(string root, int pid) => Path.Combine(root, $"player-toolbar-{pid}.json");
    internal static string Reply(string root, Guid id) => Path.Combine(root, $"player-toolbar-{id:N}.reply");

    internal static T Read<T>(string path, int limit = 2_000_000) where T : class
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > limit) throw new InvalidDataException("Toolbar file exceeds the size limit.");
        return JsonSerializer.Deserialize<T>(file) ?? throw new InvalidDataException("Empty toolbar file.");
    }

    internal static void Write<T>(string path, T data, int limit = 2_000_000)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
            if (bytes.Length > limit) throw new InvalidDataException("Toolbar file exceeds the size limit.");
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
