using System.Reflection;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.GameSystems.CameraSystems.Modes;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Accessors;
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
    private static Feature nativeRecenter = null!;
    private static Action<FirstPersonCameraWithInputComponent, Vector3>? queueFirstPersonRotation;
    private static Func<ThirdPersonCameraComponent, Vector3>? defaultThirdPersonAngle;
    private static FieldInfo? firstCameraParent, thirdCameraParent;
    private static readonly HeadPoseReceiver receiver=new();
    private static readonly TobiiDirectSession direct=new();
    private static (double Yaw,double Pitch)? lastDirect;
    private static long lastDirectAt;
    private static string? directStatus;
    private static string? nativeRecenterError;
    private static CharacterMovementInputHandlerComponent? onFoot;
    private static TrackerSettings? previous;
    private static string? trackingProfile;
    private static bool enabled;
    private static bool needCenter=true;
    private static (double Yaw,double Pitch) center;
    private sealed record Offset(float Yaw,float Pitch);
    private static Offset? offset;
    private static bool backgroundView;
    private static int backgroundSamples, backgroundRotations;

    public static void Declare()
    {
        nativeRecenter = Feature.Define("Reset native camera freelook", f =>
        {
            var first = typeof(FirstPersonCameraWithInputComponent);
            var third = typeof(ThirdPersonCameraComponent);
            queueFirstPersonRotation = (f.NeedMethod(first, "UpdateRotationData", [typeof(Vector3)]) as MethodInfo)
                ?.CreateDelegate<Action<FirstPersonCameraWithInputComponent, Vector3>>();
            defaultThirdPersonAngle = (f.NeedMethod(third, "GetDefaultCameraAngle", []) as MethodInfo)
                ?.CreateDelegate<Func<ThirdPersonCameraComponent, Vector3>>();
            firstCameraParent = f.NeedField(first, "_topLevelParent");
            thirdCameraParent = f.NeedField(third, "_topLevelParent");
        });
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

    internal static bool Allowed(TrackerSettings configuration,bool seated,bool rover) =>
        seated ? (rover ? configuration.Vehicle : configuration.Ship) : configuration.OnFoot && onFoot != null;

    public static void Tick(HosasSettings settings,nint window,bool focused,bool background,bool seated,bool rover,IReadOnlySet<string> newActions)
    {
        var configuration = settings.TobiiSetup;
        bool recenter = focused && newActions.Contains(Recenter);
        if (recenter)
        {
            try
            {
                RecenterNativeCamera();
                nativeRecenterError = null;
            }
            catch (Exception error)
            {
                if (nativeRecenterError != error.Message)
                    Log.Write($"Native camera recenter unavailable: {error.Message}");
                nativeRecenterError = error.Message;
            }
        }
        if (feature == null || !feature.On) return;
        bool profileChanged = previous == null || trackingProfile != settings.MfdRadarProfileId;
        if (profileChanged || previous?.Enabled!=configuration.Enabled || previous?.Port!=configuration.Port || previous?.Source!=configuration.Source)
        {
            trackingProfile = settings.MfdRadarProfileId;
            if (profileChanged)
                enabled = TrackingShortcut.Read(trackingProfile,configuration.Enabled) ??
                    settings.TrackingShortcutEnabled ?? configuration.Enabled;
            else if (previous?.Enabled != configuration.Enabled)
                enabled = configuration.Enabled;
            needCenter=true;
            Close();
        }
        previous=configuration;
        if ((focused || background) && newActions.Contains(Toggle))
        {
            enabled=!enabled;
            needCenter=true;
            try
            {
                bool saved = TrackingShortcut.Write(trackingProfile,configuration.Enabled,enabled);
                Log.Write($"Tobii tracking {(enabled?"on":"off")}. Profile shortcut saved: {saved}.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { Log.Write($"Tracking shortcut changed for this session only: {error.Message}"); }
        }
        if (recenter)
        {
            needCenter = true;
            Volatile.Write(ref offset, null);
            Log.Write("Eye tracker center requested.");
        }
        if (!enabled)
        {
            Close();
            return;
        }
        SetBackground(background);
        var now=Environment.TickCount64;
        (double Yaw,double Pitch)? pose;
        if (configuration.Source=="Direct")
        {
            if (direct.Read(window,now) is { } sample) { lastDirect=(sample.Yaw,sample.Pitch); lastDirectAt=now; }
            if (directStatus!=direct.Status) { directStatus=direct.Status; Log.Write("Tobii Direct: "+directStatus); }
            pose=now-lastDirectAt<=500?lastDirect:null;
        }
        else pose=receiver.Read(configuration.Port,now,Log.Write);
        if ((!focused && !background) || !Allowed(configuration,seated,rover) || pose is not { } current)
        {
            Volatile.Write(ref offset,null);
            return;
        }
        if (needCenter) { center=current; needCenter=false; }
        var rawYaw=Math.IEEERemainder(current.Yaw-center.Yaw,360);
        var rawPitch=Math.IEEERemainder(current.Pitch-center.Pitch,360);
        var (yaw,pitch)=(configuration.DeadZone ?? new HeadDeadZone()).Apply(rawYaw,rawPitch);
        if (background) backgroundSamples++;
        Volatile.Write(ref offset,yaw==0 && pitch==0 ? null : new Offset(yaw,pitch));
    }

    private static void SetBackground(bool active)
    {
        if (active == backgroundView) return;
        if (active)
        {
            backgroundSamples = 0;
            Interlocked.Exchange(ref backgroundRotations,0);
            Log.Write("Background tracking started. Only the tracking toggle remains active.");
        }
        else Log.Write($"Background tracking ended. Valid pose updates {backgroundSamples}, rotated renders {Volatile.Read(ref backgroundRotations)}.");
        Volatile.Write(ref backgroundView,active);
    }

    private static void RecenterNativeCamera()
    {
        if (nativeRecenter == null || !nativeRecenter.On) return;
        var camera = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>()?
            .LocalPlayerController.CameraSystem.ActiveCameraController;
        if (camera == null) return;

        // The game uses this tag to identify the camera whose state it saves for the player.
        var controller = camera.GetComposition().TagIndex.TryGetValue("CAMERA_STATE_HOLDER", out int index)
            ? camera.Components[index] : null;
        if (controller is FirstPersonCameraWithInputComponent first)
        {
            ClearLookOffset(firstCameraParent?.GetValue(first) as Entity);
            if (first.ReadCameraState().Rotation is { } rotation)
                queueFirstPersonRotation?.Invoke(first, -rotation);
        }
        else if (controller is ThirdPersonCameraComponent third &&
                 defaultThirdPersonAngle is { } defaultAngle)
        {
            ClearLookOffset(thirdCameraParent?.GetValue(third) as Entity);
            // ForceRotation updates camera angles without touching the current or target distance.
            third.ForceRotation(defaultAngle(third), instant: true);
        }
    }

    private static void ClearLookOffset(Entity? subject)
    {
        if (subject == null) return;
        ref var look = ref subject.Data.TryGetWritePtr<LookOffsetData>();
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref look)) return;
        look.YawOffset = 0;
        look.PitchOffset = 0;
    }

    private static void ApplyOffset(ref WorldTransform __0)
    {
        if (Volatile.Read(ref offset) is not { } view) return;
        if (Volatile.Read(ref backgroundView)) Interlocked.Increment(ref backgroundRotations);
        // Modify the render transform only. The cockpit input and simulation still see the original orientation.
        __0.Orientation *= Quaternion.CreateFromYawPitchRoll(-MathHelper.ToRadians(view.Yaw),MathHelper.ToRadians(view.Pitch),0);
    }

    public static void Close()
    {
        SetBackground(false);
        receiver.Dispose();
        direct.Dispose();
        lastDirect=null; lastDirectAt=0; directStatus=null;
        Volatile.Write(ref offset,null);
    }
}





