using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace SE2VkbHosas;

// A single producer (OCS) and consumer (the local game's input loop). Use
// discrete action tokens, never arbitrary window messages or synthetic keys.
internal sealed class FlightPanelInput : IDisposable
{
    private const int Slots=16, Stride=320, First=32, Hold=First+Slots*Stride, Size=Hold+Stride;
    private const int Stale=350;
    private readonly MemoryMappedFile file;
    private readonly MemoryMappedViewAccessor view;
    private bool release;
    private int ignored;
    private string? held;
    private int heldSerial;
    private readonly byte[] buffer=new byte[Stride-24];
    private FlightPanelInput(MemoryMappedFile map)
    {
        file=map;
        try { view=file.CreateViewAccessor(0,Size); }
        catch { file.Dispose(); throw; }
    }
    internal static FlightPanelInput? Open(int pid,bool receiver,string suffix="")
    {
        if (!OperatingSystem.IsWindows() || pid<=0) return null;
        string name=@"Local\SE2OCS.Panel.1."+pid+suffix;
        try
        {
            var result=new FlightPanelInput(receiver ? MemoryMappedFile.CreateOrOpen(name,Size) :
                MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite));
            if (receiver) result.Reset();
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    public void Dispose() { view.Dispose(); file.Dispose(); }
    internal static bool Allowed(string token)=>token=="Boost" || new CustomStep(token,0).GameAction ||
        (token.StartsWith(CustomAction.Prefix,StringComparison.Ordinal) && token.Length is >7 and <=71);
    private bool Write(int at,string token,bool seated,long now)
    {
        if (!Allowed(token) || Encoding.UTF8.GetByteCount(token)>buffer.Length) return false;
        int count=Encoding.UTF8.GetBytes(token,buffer);
        view.Write(at+8,now);
        view.Write(at+16,seated ? 1:0);
        view.Write(at+20,count);
        view.WriteArray(at+24,buffer,0,count);
        Thread.MemoryBarrier();
        return true;
    }
    internal bool Tap(string token,bool seated,long now)
    {
        int next=view.ReadInt32(0)&(Slots-1);
        if (((next+1)&(Slots-1))==view.ReadInt32(4) || !Write(First+next*Stride,token,seated,now)) return false;
        view.Write(0,(next+1)&(Slots-1));
        return true;
    }
    internal bool Press(string token,bool seated,long now)
    {
        int serial=unchecked(view.ReadInt32(8)+1);
        view.Write(Hold,0);
        Thread.MemoryBarrier();
        if (!Write(Hold,token,seated,now)) return false;
        if (serial==0) serial=1;
        view.Write(8,serial);
        view.Write(Hold,serial);
        return true;
    }
    internal void Renew(long now)=>view.Write(Hold+8,now);
    internal void Release()=>view.Write(Hold,0);
    internal void Reset()
    {
        view.Write(4,view.ReadInt32(0)&(Slots-1));
        ignored=view.ReadInt32(Hold);
        release=false;
        held=null;
    }
    private string? Token(int at,bool seated,long now)
    {
        if (now-view.ReadInt64(at+8) is <0 or >Stale || view.ReadInt32(at+16)!=(seated?1:0)) return null;
        int length=view.ReadInt32(at+20);
        if (length<1 || length>buffer.Length) return null;
        view.ReadArray(at+24,buffer,0,length);
        var value=Encoding.UTF8.GetString(buffer,0,length);
        return Allowed(value) ? value : null;
    }
    internal string? Poll(bool seated,long now)
    {
        int serial=view.ReadInt32(Hold);
        if (serial!=0 && serial!=ignored)
        {
            Thread.MemoryBarrier();
            if (held==null || serial!=heldSerial)
            {
                held=Token(Hold,seated,now);
                heldSerial=serial;
            }
            if (held==null || now-view.ReadInt64(Hold+8) is <0 or >Stale ||
                view.ReadInt32(Hold+16)!=(seated?1:0) || view.ReadInt32(Hold)!=serial)
            {
                ignored=serial;
                held=null;
                return null;
            }
            release=true;
            return held;
        }
        if (serial==0) { ignored=0; held=null; }
        if (release) { release=false; return null; }
        int read=view.ReadInt32(4)&(Slots-1);
        if (read==view.ReadInt32(0)) return null;
        Thread.MemoryBarrier();
        var tap=Token(First+read*Stride,seated,now);
        Thread.MemoryBarrier();
        view.Write(4,(read+1)&(Slots-1));
        release=tap!=null;
        return tap;
    }
}
