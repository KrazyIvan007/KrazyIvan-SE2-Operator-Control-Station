using System.Reflection;
using System.Reflection.Emit;
using Keen.Game2.Client.GameSystems.CameraSystems.Modes;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Input;
using Keen.VRage.Input.Extensions;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class CameraZoomRate
{
    private const float PreviousInputMagnitude = .5f;
    private const float ZoomRate = .5f;
    private delegate ref float ZoomIncrement(ref DEntityContext context);
    private static ZoomIncrement? getIncrement;
    private static float ocsInput;

    public static void Declare()
    {
        var cameraType = typeof(ThirdPersonCameraComponent);
        Feature.Define("OCS third-person zoom rate", feature =>
        {
            var data = cameraType.GetNestedType("IncrementData", BindingFlags.NonPublic);
            feature.Need("third-person camera increment data", () => data != null);
            if (data == null) return;
            var increment = feature.NeedField(data, "IncrementDistanceByPercent");
            var accessor = feature.NeedMethod(typeof(DEntityContext), nameof(DEntityContext.GetWritePtr), [],
                method => method is MethodInfo { IsGenericMethodDefinition: true } info && info.GetGenericArguments().Length == 1)
                as MethodInfo;
            if (increment == null || accessor == null) return;
            getIncrement = CreateAccessor(accessor.MakeGenericMethod(data), increment);
            feature.Postfix(cameraType, "<PrepareInputContext>g__ChangeThirdPersonZoom|100_1",
                typeof(CameraZoomRate), nameof(ScaleZoom), [typeof(float), typeof(ControlActivation)]);
        });
    }

    internal static float SetInput(int direction) => ocsInput = direction * PreviousInputMagnitude;

    private static void ScaleZoom(ThirdPersonCameraComponent __instance, float __0, ControlActivation __1)
    {
        // OCS supplies fractional values. Keep the game's normal wheel ticks at native speed.
        if (__0 == 0 || __0 != ocsInput || getIncrement == null || __1.IsEnd()) return;
        var context = __instance.Data;
        ref float increment = ref getIncrement(ref context);
        increment *= ZoomRate;
    }

    private static ZoomIncrement CreateAccessor(MethodInfo accessor, FieldInfo field)
    {
        var method = new DynamicMethod("GetCameraZoomIncrement", typeof(float).MakeByRefType(),
            [typeof(DEntityContext).MakeByRefType()], typeof(CameraZoomRate).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.EmitCall(OpCodes.Call, accessor, null);
        il.Emit(OpCodes.Ldflda, field);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<ZoomIncrement>();
    }
}
