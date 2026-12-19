using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace SE2VkbHosas;

internal sealed class HeadPoseReceiver : IDisposable
{
    private UdpClient? receiver;
    private int port;
    private long retryAt;
    private (double Yaw,double Pitch)? latest;
    private long lastReceive;

    public (double Yaw,double Pitch)? Read(int requestedPort,long now,Action<string> log)
    {
        if (requestedPort is < 1 or > 65535) return null;
        if (port != requestedPort) { Dispose(); port=requestedPort; retryAt=0; }
        if (receiver == null && now >= retryAt)
        {
            try
            {
                receiver=new UdpClient(new IPEndPoint(IPAddress.Loopback,port));
                log($"Tobii/OpenTrack listening on 127.0.0.1:{port}");
            }
            catch (SocketException ex) { retryAt=now+4000; log($"Tobii/OpenTrack cannot bind UDP {port}: {ex.SocketErrorCode}"); }
        }
        if (receiver == null) return null;
        try
        {
            var source=new IPEndPoint(IPAddress.Any,0);
            for (var i=0;i<64 && receiver.Available>0;i++)
            {
                var packet=receiver.Receive(ref source);
                if (packet.Length!=48) continue;
                var yaw=BinaryPrimitives.ReadDoubleLittleEndian(packet.AsSpan(24,8));
                var pitch=BinaryPrimitives.ReadDoubleLittleEndian(packet.AsSpan(32,8));
                if (!double.IsFinite(yaw) || !double.IsFinite(pitch) || Math.Abs(yaw)>360 || Math.Abs(pitch)>360) continue;
                if (latest==null || now-lastReceive>500) log("Tobii/OpenTrack pose received.");
                latest=(yaw,pitch);
                lastReceive=now;
            }
        }
        catch (SocketException) { Dispose(); retryAt=now+2000; }
        return now-lastReceive<=500 ? latest : null;
    }

    public void Dispose()
    {
        receiver?.Dispose();
        receiver=null;
        latest=null;
        lastReceive=0;
    }
}
