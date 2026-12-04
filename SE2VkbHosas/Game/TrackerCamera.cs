using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.WorldObjects.Character;
using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class TrackerCamera
{
    internal const string Toggle="TobiiToggle";
    internal const string Recenter="TobiiRecenter";
    private static Feature feature=null!;
    private static readonly HeadPoseReceiver receiver=new();
    private static readonly TobiiDirectSession direct=new();
    private static (double Yaw,double Pitch)? lastDirect;
    private static long lastDirectAt;
    private static string? directStatus;
    private static CharacterMovementInputHandlerComponent? onFoot;
    private static TrackerSettings? previous;
    private static bool enabled;
    private static bool needCenter=true;
    private static (double Yaw,double Pitch) center;
    private sealed record Offset(float Yaw,float Pitch);
    private static Offset? offset;

    public static void Declare()
    {
        feature=Feature.Define("Tobii render-camera freelook", f =>
        {
            f.Prefix(typeof(CameraComponent),"UpdateRenderSettingsInternal",typeof(TrackerCamera),nameof(ApplyOffset));
            f.Postfix(typeof(CharacterMovementInputHandlerComponent),"OnAddedToScene",typeof(TrackerCamera),nameof(OnFootAdded));
            f.Prefix(typeof(CharacterMovementInputHandlerComponent),"OnBeforeRemovedFromScene",typeof(TrackerCamera),nameof(OnFootRemoved));
        });
    }

    private static void OnFootAdded(CharacterMovementInputHandlerComponent __instance) => onFoot=__instance;
    private static void OnFootRemoved(CharacterMovementInputHandlerComponent __instance)
    {
        if (ReferenceEquals(onFoot,__instance)) onFoot=null;
    }

    public static void Tick(TrackerSettings configuration,nint window,bool focused,bool seated,bool rover,IReadOnlySet<string> newActions)
    {
        if (feature == null || !feature.On) return;
        if (previous?.Enabled!=configuration.Enabled || previous?.Port!=configuration.Port || previous?.Source!=configuration.Source)
        {
            enabled=configuration.Enabled;
            needCenter=true;
            Close();
        }
        previous=configuration;
        if (focused && newActions.Contains(Toggle)) { enabled=!enabled; needCenter=true; Log.Write($"Tobii tracking {(enabled?"on":"off")}."); }
        if (focused && newActions.Contains(Recenter)) { needCenter=true; Log.Write("Tobii center requested."); }
        if (!enabled)
        {
            Close();
            return;
        }
        var now=Environment.TickCount64;
        (double Yaw,double Pitch)? pose;
        if (configuration.Source=="Direct")
        {
            if (direct.Read(window,now) is { } sample) { lastDirect=(sample.Yaw,sample.Pitch); lastDirectAt=now; }
            if (directStatus!=direct.Status) { directStatus=direct.Status; Log.Write("Tobii Direct: "+directStatus); }
            pose=now-lastDirectAt<=500?lastDirect:null;
        }
        else pose=receiver.Read(configuration.Port,now,Log.Write);
        var allowed=seated ? (rover?configuration.Vehicle:configuration.Ship) : configuration.OnFoot && onFoot != null;
        if (!focused || !allowed || pose is not { } current)
        {
            Volatile.Write(ref offset,null);
            return;
        }
        if (needCenter) { center=current; needCenter=false; }
        var rawYaw=Math.IEEERemainder(current.Yaw-center.Yaw,360);
        var rawPitch=Math.IEEERemainder(current.Pitch-center.Pitch,360);
        var (yaw,pitch)=(configuration.DeadZone ?? new HeadDeadZone()).Apply(rawYaw,rawPitch);
        Volatile.Write(ref offset,yaw==0 && pitch==0 ? null : new Offset(yaw,pitch));
    }

    private static void ApplyOffset(ref WorldTransform __0)
    {
        if (Volatile.Read(ref offset) is not { } view) return;
        // Modify the render transform only. The cockpit input and simulation still see the original orientation.
        __0.Orientation *= Quaternion.CreateFromYawPitchRoll(-MathHelper.ToRadians(view.Yaw),MathHelper.ToRadians(view.Pitch),0);
    }

    public static void Close()
    {
        receiver.Dispose();
        direct.Dispose();
        lastDirect=null; lastDirectAt=0; directStatus=null;
        Volatile.Write(ref offset,null);
    }
}





