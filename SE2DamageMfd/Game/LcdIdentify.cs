using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    // This is a local material override on the occupied seat only. No SetSurfaceState,
    // temporary text, image-list changes or persistence through a world save.
    private static LcdPanelSurfaceRenderComponent? identifiedPanel;
    private static long nextIdentify;
    internal static bool Identifying => identifiedPanel != null;
    private static bool Identified(LcdPanelSurfaceRenderComponent panel) => ReferenceEquals(identifiedPanel,panel);

#if SE2_PLAYTEST
    // Play Test renders graphics into a separate text layer. Borrow only
    // for the seat's local override and give back exactly that target.
    private static readonly Dictionary<LcdPanelSurfaceContext,OffscreenRenderTarget> pilotLayers = new();
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="TransitionToCustomRender")]
    private static extern void CustomMaterial(LcdPanelSurfaceRenderComponent panel,LcdPanelSurfaceContext surface,
        in LcdPanelSurfaceState state);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="AttachTextLayer")]
    private static extern void AttachLayer(LcdPanelSurfaceRenderComponent panel,LcdPanelSurfaceContext surface);
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="DetachTextLayer")]
    private static extern void DetachLayer(LcdPanelSurfaceRenderComponent panel,LcdPanelSurfaceContext surface);

    private static void ShowLocalLabel(LcdPanelSurfaceRenderComponent panel,int index)
    {
        var s = Surfaces(panel)![index];
        if (s.CurrentMaterialState == LcdPanelRenderState.DefaultScreen)
            CustomMaterial(panel,s,in RadarPanel(panel).GetSurfaceState(index));
        if (s.CurrentMaterialState == LcdPanelRenderState.CustomRender && !s.RenderTarget.HasValue)
        {
            AttachLayer(panel,s);
            if (s.RenderTarget is { } layer) pilotLayers[s] = layer;
        }
    }

    private static void ReturnPilotLayer(LcdPanelSurfaceRenderComponent panel,LcdPanelSurfaceContext surface)
    {
        if (pilotLayers.Remove(surface,out var layer) && surface.RenderTarget is { } current && layer.Equals(current))
            DetachLayer(panel,surface);
    }
#else
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="TransitionToCustomRender")]
    private static extern void ShowLocalLabel(LcdPanelSurfaceRenderComponent panel,int index);
#endif
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="ApplyDesiredState")]
    private static extern void ResumeMaterials(LcdPanelSurfaceRenderComponent panel);

    internal static string IdentifyCockpit(CubeBlockComponent seat,bool show)
    {
        if (!show)
        {
            EndIdentify();
            return "Screen identification off.";
        }
        if (activeRenderer == null || contracts == null ||
            seat.Entity.TryGet<LcdPanelSurfaceRenderComponent>() is not { } panel ||
            Surfaces(panel) is not { Length: > 0 })
            return "This seat has no available local LCDs.";
        if (Identifying && !Identified(panel)) EndIdentify();
        identifiedPanel = panel;
        int count = DrawIdentify();
        if (count == 0)
        {
            EndIdentify();
            return "No powered cockpit screens are available.";
        }
        return $"Identifying {count} cockpit screens. Select Stop Identifying to resume.";
    }

    private static int DrawIdentify()
    {
        try
        {
            if (identifiedPanel is not { } panel || contracts == null || Surfaces(panel) is not { } screens) return 0;
            var lcd = RadarPanel(panel);
            var ui = contracts.GetUISystem();
            int drawn = 0;
            for (int i=0;i<Math.Min(lcd.SurfaceCount,screens.Length);i++)
            {
                var s = screens[i];
#if SE2_PLAYTEST
                ShowLocalLabel(panel,i);
#else
                if (s.CurrentMaterialState == LcdPanelRenderState.DefaultScreen)
                    ShowLocalLabel(panel,i);
#endif
                if (s.CurrentMaterialState != LcdPanelRenderState.CustomRender || !s.RenderTarget.HasValue ||
                    ui.GetFont(s.State.Font) is not { EmSizePx: > 0 } font) continue;
                var size = s.Definition.Resolution;
                bool swap = (int)s.State.Orientation is 1 or 3;
                using var batch = ui.CreateImmediateBatchFor(s.RenderTarget,0,"");
                RadarPainter.Identify(batch,font,swap ? size.Y : size.X,swap ? size.X : size.Y,
                    i+1,lcd.GetSurfaceEffectiveDisplayName(i).ToString() ?? "");
                drawn++;
            }
            nextIdentify = Environment.TickCount64 + 500;
            return drawn;
        }
        catch (Exception e)
        {
            Log.Write($"LCD Identify paused: {e.Message}");
            EndIdentify();
            return 0;
        }
    }

    private static void EndIdentify()
    {
        var panel = identifiedPanel;
        identifiedPanel = null;
        if (panel == null || activeRenderer == null) return;
        try
        {
            if (Surfaces(panel) is not { Length: > 0 } screens) return;
#if SE2_PLAYTEST
            foreach (var s in screens) ReturnPilotLayer(panel,s);
#endif
            ResumeMaterials(panel);
            foreach (var s in screens)
                if (s.CurrentMaterialState == LcdPanelRenderState.CustomRender && s.RenderTarget.HasValue)
                    Rebuild(panel,s);
            Log.Write("LCD Identify ended. Resumed native cockpit materials.");
        }
        catch (Exception e) { Log.Write($"LCD Identify release: {e.Message}"); }
    }
}

internal sealed partial class RadarPainter
{
    internal static void Identify(IDrawBatch b, Font font,int w,int h,int number,string name)
    {
        Box(b,0,0,w,h,Plane);
        float t=Math.Max(2,Math.Min(w,h)*.017f);
        Box(b,0,0,w,t,Accent);
        Box(b,0,h-t,w,t,Accent);
        void Center(string value,float mid,float size,ColorSRGB tint)
        {
            var em=font.MeasureString(value.AsSpan());
            var ratio=Math.Min(size/font.EmSizePx,.89f*w/Math.Max(1,em.X));
            Text(b,font,new((w-em.X*ratio)*.5f,mid-em.Y*ratio*.5f),tint,value,ratio*font.EmSizePx);
        }
        Center(number.ToString(),h*.37f,h*.45f,Ink);
        Center(name,h*.77f,h*.145f,Accent);
    }
}
