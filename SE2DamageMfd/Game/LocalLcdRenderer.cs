using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Utils;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Memory;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using SE2Core;
using Texture = Keen.VRage.Library.Utils.ResourceHandle<Keen.VRage.Core.Render.TextureAsset>;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    private static Feature? rendererHooks;
    private static LcdContentRendererSessionComponent? activeRenderer;
#if !SE2_PLAYTEST
    private static LcdCoreConfiguration? catalogue;
#endif
    private static RenderContracts? contracts;
    private static readonly ConcurrentDictionary<Texture, (int Width, int Height)> localImages = new();
    private static readonly Dictionary<Texture, ResourcePin> pins = [];
#if !SE2_PLAYTEST
    private static readonly ConcurrentDictionary<LcdPanelSurfaceContext, LcdPanelSurfaceRenderComponent> firstDraws = new();
    [ThreadStatic] private static bool repainting;
    private static readonly HashSet<Texture> additions = [];
    private static readonly List<PendingDraw> pendingDraws = [];
    private sealed record PendingDraw(LcdPanelSurfaceRenderComponent Panel, LcdPanelSurfaceContext Surface,
        Texture Image, long Due, bool Final);

#endif
    internal static void Declare()
    {
        rendererHooks = Feature.Define(
#if SE2_PLAYTEST
            "Pilot-only cockpit LCDs",
#else
            "Single Player LCD images",
#endif
            feature =>
        {
#if SE2_PLAYTEST
            feature.Postfix(typeof(LcdPanelSurfaceRenderComponent), "Init", typeof(NativeLcdImages), nameof(AttachPanel));
            feature.Postfix(typeof(LcdContentRendererSessionComponent), "RenderTextLayer", typeof(NativeLcdImages), nameof(RefreshGraphic));
#else
            feature.Postfix(typeof(LcdContentRendererSessionComponent), "Init", typeof(NativeLcdImages), nameof(Attach));
            feature.Postfix(typeof(LcdContentRendererSessionComponent), "Render", typeof(NativeLcdImages), nameof(RefreshGraphic));
#endif
            feature.Prefix(typeof(LcdContentRendererSessionComponent), "Destroy", typeof(NativeLcdImages), nameof(Detach));
#if !SE2_PLAYTEST
            feature.Postfix(typeof(LcdPanelSurfaceRenderComponent), "RebuildSurfaceContent", typeof(NativeLcdImages), nameof(Drawn));
#endif
        });
    }

#if SE2_PLAYTEST
    private static void AttachPanel(LcdContentRendererSessionComponent ____renderer, RenderContracts ____renderContracts)
    {
        if (____renderer == null || ReferenceEquals(activeRenderer, ____renderer)) return;
        activeRenderer = ____renderer;
        contracts = ____renderContracts;
        Log.Write("Pilot-only cockpit LCD renderer ready.");
    }
#else
    private static void Attach(LcdContentRendererSessionComponent __instance,
        LcdCoreConfiguration ____lcdCoreConfiguration, RenderContracts ____renderContracts)
    {
        activeRenderer = __instance;
        contracts = ____renderContracts;
        RegisterSavedImages();
        catalogue = ____lcdCoreConfiguration;
        // Native rotations are rebuilt by index. Append after the stock preload so
        // unused files do not occupy GPU memory or move existing indices.
        AddToCatalogue(localImages.Keys.Where(t => !clipImages.Contains(t)));
        Log.Write($"LCD renderer ready. {additions.Count} local images in the Single Player catalogue.");
    }

    private static void AddToCatalogue(IEnumerable<Texture> images)
    {
        if (catalogue == null) return;
        var current = catalogue.Images;
        var known = current.ToHashSet();
        var extra = images.Where(known.Add).ToArray();
        if (extra.Length == 0) return;
        SetCatalogue(catalogue, current.AddRange(extra));
        additions.UnionWith(extra);
    }

#endif

    private static void Detach(LcdContentRendererSessionComponent __instance)
    {
        if (!ReferenceEquals(__instance, activeRenderer)) return;
        activeRenderer = null;
        ClearRadarScreens();
        ClearNotePages();
#if !SE2_PLAYTEST
        ClearPlaybacks();
        firstDraws.Clear();
        pendingDraws.Clear();
#endif
        foreach (var pin in pins.Values)
            if (pin.IsValid) pin.Dispose();
        pins.Clear();
        solid = null;
        nextSolidAttempt = 0;
#if !SE2_PLAYTEST
        if (catalogue != null && additions.Count > 0)
            SetCatalogue(catalogue, catalogue.Images.RemoveAll(additions.Contains));
        additions.Clear();
        catalogue = null;
#endif
        contracts = null;
    }

    private static bool PrepareForDisplay(Texture image, bool videoFrame = false)
    {
        if (pins.ContainsKey(image)) return true;
        if (contracts == null || !localImages.TryGetValue(image, out var size)) return false;
        var cache = Singleton<FileSystem>.Instance.ContentCache;
        var data = cache.GetData<ImageMetadata>(image);
        if (!data.IsValid ||
            data.Dimensions.X != size.Width || data.Dimensions.Y != size.Height)
        {
            Log.Write($"LCD image {image} failed SE2 metadata validation.");
            return false;
        }
        // Match the built-in LCD preload but keep our single full-resolution mip.
        var handles = new[] { image }.ToBuffer(Allocator.Pool);
        var pin = contracts.CreateTextureResourcePin(handles, ResourcePinType.IgnoreQuality,
            TextureResourcePinDimension.Texture2D, "OcsLcdImage");
        if (!pin.IsValid) return false;
        pins.Add(image, pin);
        contracts.GetUISystem().PreloadTexture(image);
        if (!videoFrame) Log.Write($"LCD preload {image} {size.Width}x{size.Height}, {data.MipLevels} mip(s).");
        return true;
    }

    internal static void RefreshImages(long now)
    {
#if !SE2_PLAYTEST
        if (pendingDraws.Count > 0 || !firstDraws.IsEmpty) rendererHooks?.Run(() => Redraw(now));
        if (PlayingVideo) rendererHooks?.Run(RefreshVideos);
#endif
        if (Identifying && now >= nextIdentify) rendererHooks?.Run(() => DrawIdentify());
    }

#if !SE2_PLAYTEST
    private static void Drawn(LcdPanelSurfaceRenderComponent __instance, LcdPanelSurfaceContext __0)
    {
        if (repainting || activeRenderer == null) return;
        if (Identified(__instance)) nextIdentify = 0;
        if (ObserveRadar(__instance,__0)) return;
        var state = __0.State;
        if (state.Images is not { Length: > 0 } images || (uint)state.CurrentImageIndex >= images.Length) return;
        var image = images[state.CurrentImageIndex];
        if (localImages.ContainsKey(image)) firstDraws.TryAdd(__0, __instance);
    }

    // A static panel keeps its first offscreen copy even if the texture was still loading.
    // Repaint only the matching, still-active surface. Never rewrite simulation state.
    private static void Redraw(long now)
    {
        if (!firstDraws.IsEmpty)
            foreach (var surface in firstDraws.Keys)
            {
                if (!firstDraws.TryRemove(surface, out var panel)) continue;
                var state = surface.State;
                if (state.Images is not { } images || (uint)state.CurrentImageIndex >= images.Length) continue;
                var image = images[state.CurrentImageIndex];
                if (!PrepareForDisplay(image) || images.Length > 1 ||
                    pendingDraws.Any(d => d.Surface == surface && d.Image.Equals(image))) continue;
                if (movies.TryGetValue(image, out var movie) && state.Content == LcdPanelContent.TextAndImage)
                {
                    StartPlayback(panel, surface, image, movie);
                    continue;
                }
                pendingDraws.Add(new(panel, surface, image, now + 250, false));
            }
        for (int i = pendingDraws.Count - 1; i >= 0; i--)
        {
            var draw = pendingDraws[i];
            if (now < draw.Due) continue;
            var surface = draw.Surface;
            var state = surface.State;
            if (Surfaces(draw.Panel) is { } current && (uint)surface.SurfaceIndex < current.Length &&
                ReferenceEquals(current[surface.SurfaceIndex], surface) && surface.RenderTarget.HasValue &&
                surface.CurrentMaterialState == LcdPanelRenderState.CustomRender &&
                state.Images is { } images && (uint)state.CurrentImageIndex < images.Length &&
                images[state.CurrentImageIndex].Equals(draw.Image))
            {
                try { repainting = true; Rebuild(draw.Panel, surface); }
                finally { repainting = false; }
                if (!draw.Final)
                {
                    pendingDraws[i] = draw with { Final = true, Due = now + 1250 };
                    continue;
                }
                Log.Write($"LCD redrew {draw.Image} on surface {surface.SurfaceIndex + 1}.");
            }
            pendingDraws.RemoveAt(i);
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Images")]
    private static extern void SetCatalogue(LcdCoreConfiguration target, ImmutableArray<Texture> images);

#endif
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_surfaces")]
    private static extern ref LcdPanelSurfaceContext[]? Surfaces(LcdPanelSurfaceRenderComponent target);

#if SE2_PLAYTEST
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RedrawTextLayer")]
#else
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RebuildSurfaceContent")]
#endif
    private static extern void Rebuild(LcdPanelSurfaceRenderComponent target, LcdPanelSurfaceContext surface);
}
