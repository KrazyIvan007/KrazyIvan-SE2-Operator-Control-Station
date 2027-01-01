using Keen.VRage.Library.Filesystem;
using Ocs.Toolbars;

namespace SE2DamageMfd.Game;

// Resolve only handles supplied by SE2 for live toolbar items and their variants.
// Workshop location, package name and mod ID do not have to be known to OCS.
internal static class ToolbarArtwork
{
    private sealed record Image(string? Path, FileStream? Temporary, long RetryAfter);
    private static readonly Dictionary<FileHandle,Image> cache = [];
    private static readonly HashSet<FileHandle> visible = [];
    private static long bytes;
    private static int files;

    private static readonly HashSet<FileHandle> library=[];
    internal static void BeginRead() => visible.Clear();
    internal static void RetainLibrary(){library.Clear();library.UnionWith(visible);}
    internal static void ReleaseLibrary()=>library.Clear();

    internal static void EndRead()
    {
        foreach (var key in cache.Keys.Where(k=>!visible.Contains(k) && !library.Contains(k)).ToArray())
        {
            if (cache[key].Temporary is { } stream)
            {
                bytes-=stream.Position;
                files--;
                stream.Dispose();
            }
            cache.Remove(key);
        }
    }

    internal static void Reset()
    {
        ReleaseLibrary();
        BeginRead();
        EndRead();
    }

    internal static string? Resolve(FileHandle file)
    {
        visible.Add(file);
        if (cache.TryGetValue(file,out var entry) && Environment.TickCount64<entry.RetryAfter)
            return entry.Path;
        string? path=null;
        FileStream? temporary=null;
        try
        {
            try { path=file.GetAbsolutePath(); }
            catch (Exception) { /* Some virtual files have no physical path. */ }
            if (path is not {Length: >=3 and <=1024} || path[1]!=':' || !Path.IsPathFullyQualified(path) ||
                Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".dds") ||
                !File.Exists(path))
            {
                path=null;
                const long budget=32L*1024*1024;
                if (files<128 && bytes<budget)
                {
                    using var source=file.OpenRead();
                    temporary=ToolbarFiles.OpenArtwork(source,budget-bytes);
                    if (temporary!=null)
                    {
                        path=temporary.Name;
                        bytes+=temporary.Position;
                        files++;
                    }
                }
            }
        }
        catch (Exception) { path=null; } // A missing texture must never disable the button.
        cache[file]=new(path,temporary,temporary!=null ? long.MaxValue : Environment.TickCount64+15000);
        return path;
    }
}
