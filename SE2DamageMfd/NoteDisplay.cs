using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
using System.Threading;

namespace Ocs.Lcd;

// A source is a personal notebook ID or a save/faction room. No RTF, file
// paths, drafts or private messages belong in the game's telemetry or logs.
internal sealed record NoteSource(bool Faction, string Book)
{
    internal string Title => Faction ? "Faction Notes" : "Personal Notes";
    internal bool Valid(string world) => Guid.TryParseExact(world,"N",out var save) && save!=Guid.Empty &&
        (Faction ? Book != null && Book.StartsWith(world+"-",StringComparison.Ordinal) &&
            long.TryParse(Book.AsSpan(33),out _) : Guid.TryParseExact(Book,"N",out var id) && id!=Guid.Empty);
}

internal sealed record NoteBoard(string Grid, string Screen, string Label, NoteSource Source, string Status,
    int Width = 0, int Height = 0);

// A local, bounded snapshot of one formatted page. Each run holds x,y,w,h
// (little-endian unsigned 16-bit) and RGB. No RTF or font files enter SE2.
internal readonly record struct NoteSize(int Width,int Height)
{
    internal static NoteSize Fit(int width,int height)
    {
        if (width<=0 || height<=0) return default;
        double scale=Math.Min(448d/width,384d/height);
        return new(Math.Max(144,(int)Math.Round(width*scale)),Math.Max(96,(int)Math.Round(height*scale)));
    }
}
internal sealed record NotePage(NoteSize Size, int Columns, int Rows, byte[] Ink)
{
    internal const int Stride=11, MaxRuns=8192, MaxSizes=4;
    internal const int Paper=0xfafcfe;
    internal bool Valid()
    {
        if (Size.Width is <144 or >448 || Size.Height is <96 or >384 || Columns<1 || Columns>Size.Width ||
            Rows<1 || Rows>Size.Height || Ink is not { Length: <= Stride*MaxRuns } || Ink.Length%Stride!=0) return false;
        for (int i=0;i<Ink.Length;i+=Stride)
        {
            int w=Word(i+4), h=Word(i+6);
            if (w<1 || h<1 || Word(i)+w>Columns || Word(i+2)+h>Rows) return false;
        }
        return true;
    }
    internal int Word(int i)=>Ink[i] | (Ink[i+1]<<8);
}
internal sealed record NoteText(NoteSource Source, string Text, NotePage[]? Pages = null);
internal sealed record NotePacket(string World, string Player, string Profile, NoteText[] Notes)
{
    internal const int Limit = 32768;
    internal string? Read(string world,string actor,string profile,NoteSource source) =>
        world==World && actor==Player && profile==Profile && source.Valid(world) && Notes is {Length: <= 2}
            ? Notes.FirstOrDefault(n=>n?.Source==source && n.Text is { Length: <= Limit })?.Text : null;
    internal NotePage? ReadPage(string world,string actor,string profile,NoteSource source,NoteSize size)
    {
        if (Read(world,actor,profile,source)==null ||
            Notes.First(n=>n?.Source==source).Pages is not {Length: <=NotePage.MaxSizes} pages) return null;
        var page=pages.FirstOrDefault(p=>p!=null && p.Size==size);
        return page?.Valid()==true ? page : null;
    }
}

// Transient local IPC. Only the desktop holds the mapping open, so a closed
// OCS cannot leave an active feed behind. The simulation never waits for a lock.
internal sealed class NoteChannel(int pid) : IDisposable
{
    private const int Capacity = NotePacket.Limit * 2 * 6 + 16384 + 2*NotePage.MaxSizes*NotePage.MaxRuns*NotePage.Stride*4/3;
    private static string Name(int pid) => @"Local\SE2OCS.Notes.1."+pid;
    private MemoryMappedFile? mapping;
    private readonly Mutex gate = new(false,Name(pid)+".lock");
    private static bool Enter(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal void Send(NotePacket packet)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(packet);
        if (bytes.Length>Capacity-16) throw new InvalidDataException("Notes exceed the LCD feed limit.");
        if (!Enter(gate)) return;
        try
        {
            mapping ??= MemoryMappedFile.CreateNew(Name(pid),Capacity);
            using var view=mapping.CreateViewAccessor();
            view.Write(0,0);
            view.Write(8,Environment.TickCount64);
            view.WriteArray(16,bytes,0,bytes.Length);
            view.Write(0,bytes.Length);
        }
        finally { gate.ReleaseMutex(); }
    }

    internal static NotePacket? Receive(int pid)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var mutex=Mutex.OpenExisting(Name(pid)+".lock");
            if (!Enter(mutex)) return null;
            try
            {
                using var file=MemoryMappedFile.OpenExisting(Name(pid),MemoryMappedFileRights.Read);
                using var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
                int length=view.ReadInt32(0);
                if (length is <1 or > Capacity-16 || length>view.Capacity-16 ||
                    Environment.TickCount64-view.ReadInt64(8) is <0 or >5000) return null;
                var bytes=new byte[length];
                view.ReadArray(16,bytes,0,length);
                return JsonSerializer.Deserialize<NotePacket>(bytes);
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or IOException or JsonException or UnauthorizedAccessException)
        { return null; }
    }

    public void Dispose() { mapping?.Dispose(); gate.Dispose(); }
}
