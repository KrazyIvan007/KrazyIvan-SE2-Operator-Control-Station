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
            f.Postfix(type,"OnAddedToScene",typeof(HatOrbit),nameof(Added));
            f.Prefix(type,"OnBeforeRemovedFromScene",typeof(HatOrbit),nameof(Removed));
        });
    }

    private static void Added(ThirdPersonCameraComponent __instance) => camera=__instance;
    private static void Removed(ThirdPersonCameraComponent __instance)
    {
        if (ReferenceEquals(camera,__instance)) camera=null;
    }

    public static Frame? Read(HosasSettings settings,IEnumerable<VkbDevices.Device> devices,bool focused,bool inCockpit,
        IReadOnlySet<string> buttons)
    {
        var now=Environment.TickCount64;
        var seconds=Math.Clamp((now-previousFrame)/1000f,.002f,.04f);
        previousFrame=now;
        if (feature == null || !feature.On || !focused || camera==null
            || definition.GetValue(camera) is not ThirdPersonCameraDefinition config
            || config.FreeLookModifier==null || config.FreeLookDelta==null)
        { active=false; freeLookRequested=false; return null; }
        var delta=Vector2.Zero;
        foreach (var hat in inCockpit ? settings.HatOrbits.Values.AsEnumerable() : [])
        {
            var motion = Vector2.Zero;
            foreach (var item in hat.ResolvedDirections)
                if (settings.FindDevice(item.Input.Device,devices) is { } device && item.Input.Read(device))
                {
                    var radians=(float)(item.Angle*Math.PI/180);
                    motion+=new Vector2(MathF.Sin(radians),-MathF.Cos(radians));
                }
            if (hat.Analog && hat.Horizontal is { } x && hat.Vertical is { } y)
                motion = new Vector2(x.Read(settings.FindDevice(x.Device, devices)?.State),
                    y.Read(settings.FindDevice(y.Device, devices)?.State));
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
        return new Frame(config.FreeLookModifier.Guid,pointer,delta*seconds*660,zoomAction,zoom);
    }
}
