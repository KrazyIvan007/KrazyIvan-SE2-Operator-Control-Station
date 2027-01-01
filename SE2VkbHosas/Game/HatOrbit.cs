using System.Reflection;
using Keen.Game2.Client.GameSystems.CameraSystems.Modes;
using Keen.VRage.Input;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class HatOrbit
{
    private static Feature feature=null!;
    private static FieldInfo definition=null!;
    private static ThirdPersonCameraComponent? camera;
    private static bool modifierRequested;
    private static bool simulatedFreeLook;
    private static bool active;
    private static bool freeLookRequested;
    private static long previousFrame;
    internal sealed record Frame(Guid Modifier,Guid? Pointer,Vector2 Delta,Guid? Zoom,float ZoomAmount);

    public static void Declare()
    {
        var type=typeof(ThirdPersonCameraComponent);
        feature=Feature.Define("Third-person whole-hat orbit",f =>
        {
            definition=f.NeedField(type,"_definition")!;
            f.NeedField(type, "_lastFreeLookTime");
            f.Postfix(type,"OnAddedToScene",typeof(HatOrbit),nameof(Added));
            f.Prefix(type,"OnBeforeRemovedFromScene",typeof(HatOrbit),nameof(Removed));
            var freeLookArgs = new[] { typeof(bool), typeof(ControlActivation) };
            const string freeLookHandler = "<PrepareInputContext>g__FreeLook|100_2";
            f.Prefix(type, freeLookHandler, typeof(HatOrbit), nameof(BeforeFreeLook), freeLookArgs);
            f.Postfix(type, freeLookHandler, typeof(HatOrbit), nameof(AfterFreeLook), freeLookArgs);
        });
    }

    private static void Added(ThirdPersonCameraComponent __instance)
    {
        camera = __instance;
        simulatedFreeLook = false;
        modifierRequested = false;
    }
    private static void Removed(ThirdPersonCameraComponent __instance)
    {
        if (!ReferenceEquals(camera, __instance)) return;
        camera = null;
        simulatedFreeLook = false;
        modifierRequested = false;
    }

    internal static void SetModifierRequested(bool requested) => modifierRequested = requested;

    private static void BeforeFreeLook(ThirdPersonCameraComponent __instance, bool __0,
        bool ____freeLook, ref DateTime ____lastFreeLookTime, out DateTime? __state)
    {
        __state = null;
        if (!ReferenceEquals(camera, __instance) || __0 == ____freeLook) return;
        if (__0)
        {
            simulatedFreeLook = modifierRequested;
            return;
        }
        if (!simulatedFreeLook) return;
        simulatedFreeLook = false;
        // SE2 treats two quick free-look releases as a camera reset, including distance.
        // Let native release clean up the modifier without contributing to the double tap.
        __state = ____lastFreeLookTime;
        ____lastFreeLookTime = DateTime.MinValue;
    }

    private static void AfterFreeLook(ref DateTime ____lastFreeLookTime, DateTime? __state)
    {
        if (__state is { } previous) ____lastFreeLookTime = previous;
    }

    public static Frame? Read(HosasSettings settings,IEnumerable<VkbDevices.Device> devices,bool focused,bool inCockpit,
        IReadOnlySet<string> buttons,string? panel=null)
    {
        CameraZoomRate.SetInput(0);
        var now=Environment.TickCount64;
        var seconds=Math.Clamp((now-previousFrame)/1000f,.002f,.04f);
        previousFrame=now;
        if (feature == null || !feature.On || (!focused && panel is not ("ThirdPersonZoomIn" or "ThirdPersonZoomOut")) || camera==null
            || definition.GetValue(camera) is not ThirdPersonCameraDefinition config
            || config.FreeLookModifier==null || config.FreeLookDelta==null)
        { active=false; freeLookRequested=false; return null; }
        var delta=Vector2.Zero;
        foreach (var hat in inCockpit && focused ? settings.HatOrbits.Values.AsEnumerable() : [])
        {
            var motion = Vector2.Zero;
            if (hat.Analog)
                motion = new Vector2(hat.Horizontal is { } x ? x.Read(settings.FindDevice(x.Device, devices)?.State) : 0,
                    hat.Vertical is { } y ? y.Read(settings.FindDevice(y.Device, devices)?.State) : 0);
            else
            {
                foreach (var item in hat.ResolvedDirections)
                    if (settings.FindDevice(item.Input.Device,devices) is { } device && item.Input.Read(device))
                    {
                        var radians=(float)(item.Angle*Math.PI/180);
                        motion+=new Vector2(MathF.Sin(radians),-MathF.Cos(radians));
                    }
            }
            float magnitude = MathF.Sqrt(motion.LengthSquared());
            float deadzone = hat.Analog ? Math.Clamp(hat.Deadzone, 0, .8f) : 0;
            if (magnitude <= deadzone) continue;
            motion *= ((Math.Min(1, magnitude) - deadzone) / (1 - deadzone)) / magnitude;
            if (hat.ReverseHorizontal) motion.X = -motion.X;
            if (hat.ReverseVertical) motion.Y = -motion.Y;
            delta += motion * Math.Clamp(hat.Speed, .25f, 3f);
        }
        var wantsOrbit = delta.LengthSquared() > .000001f;
        var zoom = (buttons.Contains("ThirdPersonZoomIn") ? 1 : 0) - (buttons.Contains("ThirdPersonZoomOut") ? 1 : 0);
        if (!wantsOrbit && zoom == 0) { active=false; freeLookRequested=false; return null; }
        if (delta.LengthSquared()>9f) delta*=3f/MathF.Sqrt(delta.LengthSquared());
        var pointer = wantsOrbit && active ? config.FreeLookDelta.Guid : (Guid?)null;
        var zoomAction = zoom != 0 && freeLookRequested ? config.ThirdPersonZoomChange?.Guid : null;
        active=wantsOrbit;
        freeLookRequested=true;
        return new Frame(config.FreeLookModifier.Guid,pointer,delta*seconds*660,zoomAction,
            CameraZoomRate.SetInput(zoomAction.HasValue ? zoom : 0));
    }
}
