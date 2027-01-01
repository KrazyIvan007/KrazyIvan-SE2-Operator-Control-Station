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

// Keep the active HUD separate from character toolbar save / restore. A row
// request never includes a tile index, even if the last tile is still lit.
internal sealed record LibraryItem(Guid Id,string Category,BuildingTile Tile);
internal sealed record LibraryCommand(Guid Item,int Page=-1,int Slot=-1,Guid? Variant=null,bool Undo=false)
{
    internal bool Drop => Page>=0;
    internal bool Valid => Undo ? Item==Guid.Empty && Page==-1 && Slot==-1 && Variant==null :
        Item!=Guid.Empty && Variant!=Guid.Empty && (Page==-1 && Slot==-1 || Page is >=0 and <32 && Slot is >=0 and <32);
    internal bool Fits(BuildingTile[][] rows)=>!Drop || Page<rows.Length && Slot>=0 && Slot<rows[Page].Length && Slot!=9;
}
internal sealed record BuildingRequest(Guid Id, Guid Session, DateTimeOffset Created, Guid Revision,
    int Page = -1, int Slot = -1, bool RowOnly = false, bool Grid = false, Guid? Variant = null,
    Guid? LibraryVersion=null, LibraryCommand? Command=null)
{
    internal bool Select => Page >= 0 || Command!=null;
    internal bool Matches(Guid revision, bool grid, BuildingTile[][] rows) =>
        Command==null && Page>=0 && Grid==grid && Revision!=Guid.Empty && Revision==revision && Page<rows.Length &&
        (RowOnly ? Slot==-1 && Variant==null : Slot>=0 && Slot<rows[Page].Length && !rows[Page][Slot].Empty &&
            (Variant==null || (!Grid && rows[Page][Slot].Variants?.Any(v=>v.Id==Variant)==true)));
    internal bool Current(Guid session, DateTimeOffset now) =>
        Id != Guid.Empty && Session != Guid.Empty && Session == session && now >= Created &&
        (now - Created).TotalMilliseconds < 1200 &&
        (Command!=null ? !Grid && Command.Valid && Page==-1 && Slot==-1 && !RowOnly && Variant==null &&
            Revision!=Guid.Empty && LibraryVersion.HasValue && LibraryVersion!=Guid.Empty :
            Page == -1 && Slot == -1 && !RowOnly && Variant==null || Page is >= 0 and < 32 && Revision != Guid.Empty &&
            (RowOnly ? Slot == -1 && Variant==null : Slot is >= 0 and < 32 && (Variant==null || !Grid && Variant!=Guid.Empty)));
}
internal sealed record BuildingVariant(Guid Id, string Label, string? Icon, string Size)
{
    internal string Title => string.IsNullOrWhiteSpace(Size) || Label.EndsWith(Size,StringComparison.OrdinalIgnoreCase)
        ? Label : $"{Label}  ·  {Size}";
}
internal sealed record BuildingTile(string Label, string? Icon, string[] Overlays, bool Empty,
    BuildingVariant[]? Variants=null, Guid? SelectedVariant=null, bool IsGroup=false);
internal sealed record BuildingReply(Guid Id, Guid Session, Guid Revision, int Page, int Slot,
    bool Active, string? Notice, BuildingTile[][]? Rows, bool Grid = false,
    Guid LibraryVersion=default, LibraryItem[]? Library=null, bool CanUndo=false);

internal static class ToolbarFiles
{
    // A mounted mod can supply a stream with no corresponding Windows file.
    // Keep only the artwork in a temporary file, never in a saved toolbar.
    // Closing the game's handle (including on process exit) removes the file.
    internal static FileStream? OpenArtwork(Stream source, long remaining)
    {
        const int limit = 4 * 1024 * 1024;
        if (remaining < 4) return null;
        long cap = Math.Min(limit, remaining);
        if (source.CanSeek && source.Length - source.Position > cap) return null;
        Span<byte> signature = stackalloc byte[4];
        if (source.ReadAtLeast(signature,4,false) != 4) return null;
        string? extension = signature switch
        {
            [0x44,0x44,0x53,0x20] => ".dds",
            [0x89,0x50,0x4e,0x47] => ".png",
            [0xff,0xd8,0xff,_] => ".jpg",
            [0x42,0x4d,_,_] => ".bmp",
            _ => null
        };
        if (extension==null) return null;
        string path = Path.Combine(Path.GetTempPath(), $"ocs-toolbar-{Guid.NewGuid():N}{extension}");
        var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read | FileShare.Delete,
            4096,FileOptions.DeleteOnClose);
        try
        {
            output.Write(signature);
            Span<byte> buffer = stackalloc byte[8192];
            int n;
            while ((n=source.Read(buffer))>0)
            {
                if (output.Position+n>cap) { output.Dispose(); return null; }
                output.Write(buffer[..n]);
            }
            output.Flush();
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    internal static string BuildingInbox(string root,int pid)=>Path.Combine(root,$"building-{pid}.json");
    internal static string BuildingView(string root,int pid)=>Path.Combine(root,$"building-{pid}.reply");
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
