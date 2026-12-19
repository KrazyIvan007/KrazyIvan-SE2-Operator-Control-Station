using System.Text.Json;
using System.IO;
using System.Buffers.Binary;

namespace Ocs.Notes;

internal sealed record Member(Guid Id, string Name);
internal sealed record Sheet(Guid Owner, long Revision, byte[] Body, string Editor);
internal sealed record Packet(string Kind, string Room, Guid Target=default, long Revision=0,
    byte[]? Body=null, Guid Owner=default, string? Author=null, Guid Nonce=default, Guid[]? Online=null);
internal sealed record Delivery(Guid Recipient,Packet Message);
internal sealed record FactionView(int Pid,long Tick,string Room,Guid Me,Guid Host,Member[] Members,Sheet Sheet,
    Guid Pending,bool Writable,string Message,string[] Mail);

// Ordered, reliable channel. A peer may hold at most one unfinished document.
internal sealed class NoteFrames
{
    private const int Header=16;
    private readonly Dictionary<Guid,(byte[] Bytes,int Filled,long Started)> pending=[];
    internal static IEnumerable<byte[]> Split(byte[] data,int limit)
    {
        if(limit<256 || data.Length is <=0 or >65536) yield break;
        for(int offset=0;offset<data.Length;offset+=limit-Header)
        {
            var part=new byte[Header+Math.Min(limit-Header,data.Length-offset)];
            "OCSnote1"u8.CopyTo(part);
            BinaryPrimitives.WriteInt32LittleEndian(part.AsSpan(8),data.Length);
            BinaryPrimitives.WriteInt32LittleEndian(part.AsSpan(12),offset);
            Array.Copy(data,offset,part,Header,part.Length-Header);
            yield return part;
        }
    }

    internal byte[]? Add(Guid from,ReadOnlySpan<byte> part,long now)
    {
        if (part.Length<=Header || !part.StartsWith("OCSnote1"u8)) return null;
        int size=BinaryPrimitives.ReadInt32LittleEndian(part[8..]),start=BinaryPrimitives.ReadInt32LittleEndian(part[12..]);
        if (size is <=0 or >65536 || start<0 || start>size-(part.Length-Header)) return null;
        if (start==0) pending[from]=(new byte[size],0,now);
        if (!pending.Remove(from,out var state) || state.Bytes.Length!=size || state.Filled!=start || now-state.Started>7000)
            return null;
        part[Header..].CopyTo(state.Bytes.AsSpan(start));
        state.Filled+=part.Length-Header;
        if (state.Filled==size) return state.Bytes;
        pending[from]=state;
        return null;
    }
}

// Host check and revision handshake. The host never publishes an edit until the
// designated owner has atomically written the proposed revision and acknowledged it.
internal sealed class FactionExchange(string room, Guid host, Sheet previous)
{
    internal const int MaxBytes = 32*1024;
    internal Sheet Current { get; private set; } = previous;
    internal Guid Candidate { get; private set; }
    private Packet? waiting;
    private long deadline;
    private readonly Dictionary<Guid,long> seen = [];
    internal static bool Formatted(byte[]? body) => body is {Length: > 6 and <= MaxBytes} &&
        body.AsSpan().StartsWith("{\\rtf1"u8);

    internal bool Online(Guid id,long now) => seen.TryGetValue(id,out var last) && now-last < 4500;
    internal void Expire(IEnumerable<Guid> valid,long now)
    {
        foreach (var id in seen.Keys.Except(valid).ToArray()) seen.Remove(id);
        if (waiting!=null && (now>deadline || !Online(waiting.Owner,now))) waiting=null;
        if (Candidate!=Guid.Empty && !Online(Candidate,now)) Candidate=Guid.Empty;
    }

    internal IEnumerable<Delivery> Receive(Guid sender, Packet request, Dictionary<Guid,string> members, long now)
    {
        if (request.Room!=room || !members.TryGetValue(sender,out var name) || sender==Guid.Empty) yield break;
        var to=request.Target;
        if (request.Kind=="Hello")
        {
            seen[sender]=now;
            // Recover an acknowledged owner's last save if a connection dropped before its receipt.
            if (sender==Current.Owner && request.Revision==Current.Revision+1 && Formatted(request.Body))
                Current=new(sender,request.Revision,request.Body!,name);
            yield break;
        }
        if (!Online(sender,now)) yield break;
        Delivery Error(string text)=>new(sender,new("Status",room,Author:text));
        if (request.Kind=="Send")
        {
            if (to==sender || !members.ContainsKey(to) || !Online(to,now) || !Formatted(request.Body))
                yield return Error("Recipient unavailable or note too large.");
            else
            {
                yield return new(to,new("Mail",room,Body:request.Body,Author:name,Nonce:Guid.NewGuid()));
                yield return Error("Copy sent.");
            }
            yield break;
        }
        if (request.Kind=="Stored")
        {
            if (waiting is not { } next || sender!=next.Owner || request.Nonce!=next.Nonce || now>deadline) yield break;
            Current=new(sender,next.Revision,next.Body!,next.Author!);
            waiting=null;
            Candidate=Guid.Empty;
            yield break;
        }
        if (request.Revision!=Current.Revision || waiting!=null)
        {
            yield return Error("The notebook changed or an edit is pending. Check the latest revision.");
            yield break;
        }
        bool initial=Current.Owner==Guid.Empty;
        if (request.Kind=="Nominate" && sender==(initial ? host : Current.Owner) &&
            members.ContainsKey(to) && Online(to,now) && to!=Current.Owner)
        {
            Candidate=to;
            if (sender!=to) yield break;
        }
        else if (request.Kind=="Decline" && sender==Candidate)
        {
            Candidate=Guid.Empty;
            yield break;
        }
        else if (request.Kind=="Accept" && sender==Candidate &&
                 Online(initial ? host : Current.Owner,now)) { }
        else if (request.Kind=="Edit" && !initial && members.ContainsKey(Current.Owner) &&
                 Online(Current.Owner,now) && Formatted(request.Body))
        {
            waiting=new("Store",room,Revision:Current.Revision+1,Body:request.Body,
                Owner:Current.Owner,Author:name,Nonce:Guid.NewGuid());
            deadline=now+4500;
            yield return new(Current.Owner,waiting);
            yield break;
        }
        else
        {
            yield return Error("This action is unavailable. Check the owner and connection.");
            yield break;
        }
        waiting=new("Store",room,Revision:Current.Revision+1,Body:Current.Body,Owner:sender,
            Author:name,Nonce:Guid.NewGuid());
        deadline=now+4500;
        yield return new(sender,waiting);
    }
}

internal static class ExchangeFiles
{
    internal static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2","VkbHosas","FactionNotes");
    internal static string View => Path.Combine(Root,"current.json");
    internal static string Request => Path.Combine(Root,"command.json");
    internal static string Local(string root,string room,Guid me) => Path.Combine(root,room,me.ToString("N"));
    internal static void Save<T>(string file,T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(value)); File.Move(tmp,file,true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
