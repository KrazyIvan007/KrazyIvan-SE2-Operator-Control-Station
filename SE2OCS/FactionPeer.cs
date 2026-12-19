using System.Text.Json;
using System.IO;

namespace Ocs.Notes;

// Runs on a single worker. All SE2 objects and network calls stay on the engine thread.
internal sealed class FactionPeer(string room,Guid me,Guid host,string? testRoot=null)
{
    public string Room => room;
    public Guid Me => me;
    public Guid Host => host;
    private readonly string root=testRoot ?? ExchangeFiles.Root;
    private readonly string folder=ExchangeFiles.Local(testRoot ?? ExchangeFiles.Root,room,me);
    private Sheet sheet=new(Guid.Empty,0,[],"");
    private FactionExchange? authority;
    private bool loaded,writable;
    private Guid pending;
    private Guid[] online=[];
    private long lastHost, lastHello, lastView;
    private string status="";
    private readonly Dictionary<Guid,long> reported=[];
    private readonly List<Delivery> outgoing=[];
    private string Cache => Path.Combine(folder,"notebook.json");

    internal Delivery[] Update(long now,Dictionary<Guid,string> users,List<(Guid Sender,byte[] Data)> received)
    {
        var motion=Path.Combine(Path.GetTempPath(),"SE2OperatorControlStation","motion-options.json");
        if (testRoot==null && DateTime.UtcNow-File.GetLastWriteTimeUtc(motion)>TimeSpan.FromSeconds(5)) return [];
        if (!loaded)
        {
            if (File.Exists(Cache)) sheet=JsonSerializer.Deserialize<Sheet>(File.ReadAllBytes(Cache)) ?? throw new InvalidDataException();
            if (me==host) authority=new(room,host,sheet);
            loaded=true;
        }
        outgoing.Clear();
        authority?.Expire(users.Keys,now);
        if (now-lastHello>=1200 || lastHello==0)
        {
            lastHello=now;
            ToHost(new("Hello",room,Revision:sheet.Revision,Body:sheet.Owner==me && sheet.Revision>0 &&
                (lastHost==0 || now-lastHost>4500) ? sheet.Body : null));
        }
        foreach(var (sender,bytes) in received)
        {
            if (!users.ContainsKey(sender) || bytes.Length>65536) continue;
            Packet? packet;
            try { packet=JsonSerializer.Deserialize<Packet>(bytes); }
            catch(JsonException) { continue; }
            if(packet==null || packet.Room!=room) continue;
            if(authority!=null) Handle(sender,packet);
            else if(sender==host) Local(packet);
        }
        string file=Path.Combine(root,"command.json");
        if(File.Exists(file))
        {
            try
            {
                var request=JsonSerializer.Deserialize<Packet>(File.ReadAllBytes(file));
                if(request!=null && request.Room==room && request.Owner==me &&
                    DateTime.UtcNow-File.GetLastWriteTimeUtc(file)<TimeSpan.FromSeconds(5) &&
                    request.Kind is "Nominate" or "Decline" or "Accept" or "Edit" or "Send")
                {
                    status="";
                    ToHost(request);
                }
            }
            finally { File.Delete(file); }
        }
        if(authority!=null)
        {
            var current=authority.Current;
            bool ownerHere=authority.Online(current.Owner,now) && users.ContainsKey(current.Owner);
            var recipients=users.Keys.Where(id=>authority.Online(id,now)).ToArray();
            foreach (var id in recipients)
            {
                bool needsBody=reported.GetValueOrDefault(id,-1)!=current.Revision;
                if (!needsBody && now-lastView<1200 && authority.Candidate==pending && writable==ownerHere) continue;
                Deliver(new(id,new("Sync",room,authority.Candidate,current.Revision,
                    needsBody ? current.Body : null,current.Owner,current.Editor,Online:recipients)));
            }
        }
        if (now-lastHost>4500) { writable=false;online=[];pending=Guid.Empty; }
        if(now-lastView>=1200 || lastView==0)
        {
            lastView=now;
            var inbox=Directory.Exists(folder) ? Directory.EnumerateFiles(folder,"mail-*.json").OrderDescending()
                .Take(80).Select(path=>Path.GetFileName(path)!).ToArray() : [];
            var people=online.Where(users.ContainsKey).Select(id=>new Member(id,users[id])).ToArray();
            ExchangeFiles.Save(Path.Combine(root,"current.json"),new FactionView(Environment.ProcessId,now,room,me,host,
                people,sheet,pending,writable && people.Any(p=>p.Id==sheet.Owner),status,inbox));
        }
        return outgoing.ToArray();

        void ToHost(Packet message)
        {
            if(authority!=null) Handle(me,message);
            else outgoing.Add(new(host,message));
        }
        void Handle(Guid sender,Packet message)
        {
            if(message.Kind=="Hello") reported[sender]=message.Revision;
            foreach (var result in authority!.Receive(sender,message,users,now)) Deliver(result);
        }
        void Deliver(Delivery result)
        {
            if(result.Recipient==me) Local(result.Message);
            else outgoing.Add(result);
        }
        void Local(Packet message)
        {
            switch(message.Kind)
            {
                case "Sync":
                    lastHost=now;
                    online=message.Online ?? [];
                    pending=message.Target;
                    if (message.Revision>sheet.Revision && message.Body!=null)
                        WriteSheet(message);
                    writable=online.Contains(sheet.Owner) && sheet.Revision==message.Revision && message.Owner==sheet.Owner;
                    break;
                case "Store" when message.Owner==me && message.Revision==sheet.Revision+1 &&
                                       (message.Body is {Length:0} || FactionExchange.Formatted(message.Body)):
                    WriteSheet(message);
                    ToHost(new("Stored",room,Nonce:message.Nonce));
                    break;
                case "Mail" when FactionExchange.Formatted(message.Body) && message.Nonce!=Guid.Empty:
                    ExchangeFiles.Save(Path.Combine(folder,$"mail-{DateTime.UtcNow.Ticks}-{message.Nonce:N}.json"),message);
                    status="A new note arrived in your inbox.";
                    break;
                case "Status": status=message.Author ?? ""; break;
            }
        }
        void WriteSheet(Packet message)
        {
            var updated=new Sheet(message.Owner,message.Revision,message.Body!,message.Author ?? "");
            if(sheet.Revision>0 && sheet.Owner==me)
                ExchangeFiles.Save(Path.Combine(folder,$"revision-{sheet.Revision}.json"),sheet);
            ExchangeFiles.Save(Cache,updated);
            sheet=updated;
        }
    }
}
