using System.IO;
using System.Text.Json;

namespace VkbHosasControl;

public partial class MainWindow
{
    internal Profile NotesProfile => profile;
    internal string NotesProfileName => ProfileDisplayName(selectedProfilePath);

    // Only a random library identifier travels with the controller profile.
    internal string NotesDirectory()
    {
        if (!Guid.TryParse(profile.Data["NotesId"]?.ToString(), out var id) || id == Guid.Empty)
        {
            id = Guid.NewGuid();
            Profile.SaveField(Profile.Active, selectedProfilePath, "NotesId", id.ToString("N"));
            profile.Data["NotesId"] = id.ToString("N");
        }
        return NotesLibrary.Folder(id);
    }

    private static void CopyNotesForNewProfile(Profile target)
    {
        if (!Guid.TryParse(target.Data["NotesId"]?.ToString(), out var old)) return;
        var id = Guid.NewGuid();
        var source = NotesLibrary.Folder(old);
        if (Directory.Exists(source))
        {
            var copy = Directory.CreateDirectory(NotesLibrary.Folder(id));
            foreach (var path in Directory.EnumerateFiles(source))
            {
                var name = Path.GetFileName(path);
                if (name == "index.json" || (name.EndsWith(".rtf") && Guid.TryParse(Path.GetFileNameWithoutExtension(name),out _)))
                    File.Copy(path, Path.Combine(copy.FullName, name));
            }
        }
        target.Data["NotesId"] = id.ToString("N");
    }
}

internal sealed class NotesLibrary
{
    internal sealed record Book(Guid Key, string Name, Guid? World, string? Slot);
    internal static string Folder(Guid id) => Path.Combine(Profile.Root, "PersonalNotes", id.ToString("N"));
    internal static string SaveRoot => Path.Combine(App.DataHome,
        "SpaceEngineers2","AppData","SaveGames");
    private readonly string folder;
    private readonly List<Book> books;
    private readonly string index;
    private bool changed;
    internal IEnumerable<Book> Books => books.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase);
    internal string FileFor(Book book) => Path.Combine(folder,book.Key.ToString("N")+".rtf");

    internal NotesLibrary(string directory)
    {
        folder = directory;
        index = Path.Combine(folder,"index.json");
        books = File.Exists(index) ? JsonSerializer.Deserialize<List<Book>>(File.ReadAllBytes(index))
            ?? throw new InvalidDataException("Invalid notebook index.") : [];
        if (books.Any(b => b.Key == Guid.Empty || b.Name == null) || books.Select(b => b.Key).Distinct().Count() != books.Count)
            throw new InvalidDataException("Invalid notebook entries.");
    }

    // Read small, local metadata files only. Never open the world binary or write into SE2 saves.
    internal void Discover(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (string path in Directory.EnumerateDirectories(root))
        {
            try
            {
                var file = new FileInfo(Path.Combine(path,".container-info"));
                if (!file.Exists || file.Length > 256*1024) continue;
                using var doc = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
                var meta = doc.RootElement.GetProperty("$Value").GetProperty("Meta");
                string? name = meta.GetProperty("DisplayName").GetString();
                if (string.IsNullOrWhiteSpace(name)) continue;
                string slot = Path.GetFileName(path) + "/" +
                    (meta.TryGetProperty("SaveGameCreationTimeInTicks",out var ticks) ? ticks.ToString() : "");
                if (books.Any(b => b.Slot == slot)) continue;
                var matches = books.Where(b => b.Name == name && b.Slot == null).ToArray();
                if (matches.Length == 1) Replace(matches[0],matches[0] with { Slot=slot });
                else Add(new(Guid.NewGuid(),name,null,slot));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or KeyNotFoundException) { continue; }
        }
    }

    internal Book? Connect(string world, string? name)
    {
        if (!Guid.TryParse(world, out var id) || id == Guid.Empty) return null;
        var found = books.FirstOrDefault(b => b.World == id);
        if (found != null)
        {
            if (!string.IsNullOrWhiteSpace(name) && found.Name != name)
                return Replace(found,found with { Name=name });
            return found;
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var matches = books.Where(b => b.Name == name && b.World == null).ToArray();
            if (matches.Length == 1) return Replace(matches[0],matches[0] with { World=id });
        }
        return Add(new(Guid.NewGuid(),string.IsNullOrWhiteSpace(name) ? "World " + id.ToString("N")[..8] : name,id,null));
    }

    private Book Add(Book book) { books.Add(book); changed=true; return book; }
    private Book Replace(Book before, Book after) { books[books.IndexOf(before)]=after; changed=true; return after; }
    internal void SaveIndex()
    {
        if (!changed) return;
        Write(index,JsonSerializer.SerializeToUtf8Bytes(books));
        changed=false;
    }

    internal static void Write(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllBytes(temp,data);
            File.Move(temp,path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
