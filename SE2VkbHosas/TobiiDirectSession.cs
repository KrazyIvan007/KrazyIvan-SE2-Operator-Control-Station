using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace SE2VkbHosas;

internal sealed class TobiiDirectSession : IDisposable
{
    private sealed class InstalledRuntime(string directory) : AssemblyLoadContext
    {
        protected override nint LoadUnmanagedDll(string name)
        {
            if (name is not ("tobii_gameintegration_x64.dll" or "tobii_gameintegration_x64")) return 0;
            return LoadUnmanagedDllFromPath(Path.Combine(directory,"tobii_gameintegration_x64.dll"));
        }
    }

    private static readonly Lazy<Type> api = new(FindApi);
    private MethodInfo? update,track,stop,shutdown,latest;
    private FieldInfo? rotation,yaw,pitch,roll,timestamp;
    private object?[]? poseArgs;
    private bool started;
    private long attempted;
    private long lastTimestamp;
    public string Status { get; private set; } = "Direct Tobii idle.";
    public readonly record struct Pose(double Yaw,double Pitch,double Roll,long Timestamp);

    private static Type FindApi()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TobiiGameHub","current");
        var wrapper = Path.Combine(root,"Tobii.GameIntegration.Net.dll");
        if (!File.Exists(wrapper) || !File.Exists(Path.Combine(root,"tobii_gameintegration_x64.dll")))
            throw new FileNotFoundException("Install or update Tobii Game Hub to supply its local Game Integration runtime.");
        return new InstalledRuntime(root).LoadFromAssemblyPath(wrapper)
            .GetType("Tobii.GameIntegration.Net.TobiiGameIntegrationApi",true)!;
    }

    public Pose? Read(nint window,long now)
    {
        if (window==0) return null;
        if (!started && attempted!=0 && now-attempted<2500) return null;
        try
        {
            var type=api.Value;
            if (poseArgs==null)
            {
                update=type.GetMethod("Update")!;
                track=type.GetMethod("TrackWindow")!;
                stop=type.GetMethod("StopTracking")!;
                shutdown=type.GetMethod("Shutdown")!;
                latest=type.GetMethod("TryGetLatestHeadPose")!;
                var pose=latest.GetParameters()[0].ParameterType.GetElementType()!;
                rotation=pose.GetField("Rotation")!;
                timestamp=pose.GetField("TimeStampMicroSeconds")!;
                yaw=rotation.FieldType.GetField("YawDegrees")!;
                pitch=rotation.FieldType.GetField("PitchDegrees")!;
                roll=rotation.FieldType.GetField("RollDegrees")!;
                poseArgs=[Activator.CreateInstance(pose)];
            }
            if (!started)
            {
                attempted=now;
                type.GetMethod("SetApplicationName")?.Invoke(null,["KrazyIvan's SE2 Controls"]);
                update!.Invoke(null,null);
                started=track!.Invoke(null,[window]) is true;
                if (!started)
                {
                    type.GetMethod("UpdateTrackerInfos")?.Invoke(null,null);
                    if (type.GetMethod("GetTrackerInfos")?.Invoke(null,null) is System.Collections.IEnumerable trackers)
                        foreach (var candidate in trackers)
                        {
                            var info=candidate!.GetType();
                            if (info.GetProperty("IsAttached")?.GetValue(candidate) is not true
                                || info.GetProperty("Url")?.GetValue(candidate) is not string url) continue;
                            if (type.GetMethod("TrackTracker")?.Invoke(null,[url]) is true) { started=true; break; }
                        }
                }
                if(!started){ Status="Tobii runtime found. Waiting for the tracker to attach to this window."; return null; }
                Status="Tobii attached. Waiting for head pose.";
            }
            update!.Invoke(null,null);
            if (latest!.Invoke(null,poseArgs) is not true) return null;
            var data=poseArgs[0]!;
            var stamp=(long)timestamp!.GetValue(data)!;
            if(stamp==0 || stamp==lastTimestamp) return null;
            var angles=rotation!.GetValue(data)!;
            var poseValue=new Pose((float)yaw!.GetValue(angles)!,(float)pitch!.GetValue(angles)!,(float)roll!.GetValue(angles)!,stamp);
            if(!double.IsFinite(poseValue.Yaw) || !double.IsFinite(poseValue.Pitch) || !double.IsFinite(poseValue.Roll)) return null;
            lastTimestamp=stamp;
            Status="Receiving direct Tobii pose.";
            return poseValue;
        }
        catch (Exception ex)
        {
            attempted=now;
            started=false;
            Status=ex.GetBaseException().Message;
            return null;
        }
    }

    public void Dispose()
    {
        if (attempted!=0 && update!=null)
        {
            try { stop?.Invoke(null,null); } catch (TargetInvocationException) { }
            try { shutdown?.Invoke(null,null); } catch (TargetInvocationException) { }
        }
        started=false;
        lastTimestamp=0;
        attempted=0;
    }
}


