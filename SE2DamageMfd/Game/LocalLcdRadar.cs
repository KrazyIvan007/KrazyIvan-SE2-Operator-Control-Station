using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.DCS.Components;
using Keen.VRage.Render.Contracts;
using Ocs.Lcd;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    private enum Graphic { Radar, Topo, Landing }
    private sealed record SubmittedGraphic(Graphic Kind, LcdRadarView View, string Marker, string? Context, int Slot,
        long At, int Width, int Height, Frame Frame, RadarReport? Radar, LandingReport? Landing, float Phase);

    private sealed class RadarTarget(LcdPanelSurfaceRenderComponent panel)
    {
        internal readonly LcdPanelSurfaceRenderComponent Panel = panel;
        internal bool Drew, Ready;
        internal LcdRadarView? View;
        internal string? Context, Marker;
#if SE2_PLAYTEST
        internal string? PilotToken;
#endif
        internal int Slot;
        internal bool Live;
        internal readonly RadarPainter Painter = new();
        internal SubmittedGraphic? Submitted;
    }

    private static readonly ConcurrentDictionary<LcdPanelSurfaceContext,RadarTarget> radarSurfaces = new();
    private static readonly Dictionary<string,(int Slot,LcdRadarView Settings)> radarViews = [];
    private static CubeBlockComponent? radarSeat;
    private static string? radarContext;
    private static Frame? radarFrame;
    private static LcdPlaybackClock? radarClock;
    private static long radarStarted, radarRetry;
    private static int draws, missed, sweep;
    private static int nativeRefreshes, repaintCount;
    private static long lastDraw;
    private static double longestGap;
    private const int RadarFps = 24;
    internal static bool RadarActive { get; private set; }
    internal static int TopoMeters { get; private set; }
    internal static int DockMeters { get; private set; }
    internal static bool ManualTopo { get; private set; }
    internal static bool StandardRadar { get; private set; }
    internal static LcdLandingView? LandingView { get; private set; }
    internal static bool HasRadarScreens => !radarSurfaces.IsEmpty;
#if SE2_PLAYTEST
    // The local renderer maps a physical surface to a private token. No radar marker,
    // text edit or new content mode is ever sent to the multiplayer world.
    internal static bool PilotRendererReady => rendererHooks?.On == true && activeRenderer != null && contracts != null;

    internal static void BindPilotScreen(CubeBlockComponent seat, int index, string token, int slot, LcdRadarView view)
    {
        if (!PilotRendererReady || !ReferenceEquals(seat, radarSeat) ||
            seat.Entity.TryGet<LcdPanelSurfaceRenderComponent>() is not { } panel ||
            Surfaces(panel) is not { } screens || (uint)index >= screens.Length ||
            !ReferenceEquals(RadarPanel(panel), seat.Entity.TryGet<LcdMultiPanelComponent>())) return;
        var surface = screens[index];
        ShowLocalLabel(panel, index);
        if (surface.CurrentMaterialState != LcdPanelRenderState.CustomRender || !surface.RenderTarget.HasValue) return;
        var target = radarSurfaces.GetOrAdd(surface, static (_, p) => new RadarTarget(p), panel);
        target.PilotToken = token;
        BindRadar(token, slot, view);
    }

    private static string? Token(LcdPanelSurfaceContext surface, RadarTarget target) => target.PilotToken;
    private static void ReleasePilotScreen(LcdPanelSurfaceContext surface, RadarTarget target)
    {
        target.Ready = false;
        target.Submitted = null;
        radarSurfaces.TryRemove(surface, out _);
        if (activeRenderer == null || Identified(target.Panel)) return;
        try
        {
            if (Surfaces(target.Panel) is not { } list || (uint)surface.SurfaceIndex >= list.Length ||
                !ReferenceEquals(surface, list[surface.SurfaceIndex])) { pilotLayers.Remove(surface); return; }
            ReturnPilotLayer(target.Panel,surface);
            ResumeMaterials(target.Panel);
            if (surface.CurrentMaterialState == LcdPanelRenderState.CustomRender && surface.RenderTarget.HasValue)
                Rebuild(target.Panel, surface);
        }
        catch (Exception e) { Log.Write($"Pilot LCD release: {e.Message}"); }
    }
#else
    private static string? Token(LcdPanelSurfaceContext surface, RadarTarget target) =>
        surface.State.Content == LcdPanelContent.TextAndImage && IsRadarText(surface.State.Text) ? surface.State.Text : null;
    private static bool IsRadarText(string? text) => text?.StartsWith("OCS | Radar\nStandby · ",StringComparison.Ordinal) == true;

    private static bool ObserveRadar(LcdPanelSurfaceRenderComponent panel,LcdPanelSurfaceContext surface)
    {
        if (!IsRadarText(surface.State.Text)) return false;
        if (radarSurfaces.TryGetValue(surface,out var current) && current.Drew &&
            current.Ready && current.Marker == surface.State.Text)
            Interlocked.Increment(ref nativeRefreshes);
        radarSurfaces.GetOrAdd(surface,static (_,owner) => new RadarTarget(owner),panel);
        return true;
    }

    // SE2 occasionally rebuilds every panel on a cockpit in the same update.
#endif
    // The stock pass paints the original screen. Append the last graphic to that
    // very batch before disposal so the marker cannot occupy a displayed frame.
    // The game still owns the render target, material state and dirty flags.
    private static void RefreshGraphic(LcdContentRendererSessionComponent __instance, IDrawBatch __0, LcdPanelSurfaceContext __1)
    {
        if (ReferenceEquals(__instance,activeRenderer) && PaintLinkedNote(__0,__1)) return;
        if (!RadarActive || !ReferenceEquals(__instance,activeRenderer) || contracts == null ||
            !radarSurfaces.TryGetValue(__1,out var target) || !target.Drew || !target.Ready ||
            !__1.RenderTarget.HasValue || __1.CurrentMaterialState != LcdPanelRenderState.CustomRender ||
            Identified(target.Panel) ||
            !Monitor.TryEnter(target.Painter)) return;
        try
        {
            if (target.Submitted is not { } last || last.Marker != Token(__1,target) || last.Marker != target.Marker ||
                last.Slot != target.Slot || last.Context != radarContext || last.Context != target.Context ||
                Environment.TickCount64 - last.At is < 0 or > 200) return;
            var size = __1.Definition.Resolution;
            bool swap = (int)__1.State.Orientation is 1 or 3;
            int w = swap ? size.Y : size.X, h = swap ? size.X : size.Y;
            if (w != last.Width || h != last.Height) return;
            var font = contracts.GetUISystem().GetFont(__1.State.Font);
            switch (last.Kind)
            {
                case Graphic.Topo: target.Painter.PaintTopo(__0,font,w,h); break;
                case Graphic.Landing: target.Painter.DrawLanding(__0,font,w,h,last.View.Landing!,last.Landing); break;
                default: target.Painter.Draw(__0,font,w,h,last.View,last.Radar,last.Frame,last.Phase); break;
            }
            Interlocked.Increment(ref repaintCount);
        }
        catch (Exception error) { RadarError(error); }
        finally { Monitor.Exit(target.Painter); }
    }

    internal static void BeginRadarSeat(CubeBlockComponent seat, string context, Frame frame)
    {
        radarSeat = seat;
        radarContext = context;
        radarFrame = frame;
        radarViews.Clear();
    }

    internal static void BindRadar(string marker, int slot, LcdRadarView view) => radarViews[marker] = (slot,view);

    internal static void ClearRadarSeat()
    {
        RadarActive = false;
        EndIdentify();
#if SE2_PLAYTEST
        foreach (var (surface,target) in radarSurfaces) ReleasePilotScreen(surface,target);
#endif
        LandingView = null;
        TopoMeters = DockMeters = 0;
        StandardRadar = ManualTopo = false;
        radarSeat = null;
        radarContext = null;
        radarFrame = null;
        radarViews.Clear();
        RadarActive = false;
        radarClock = null;
    }

    private static void ClearRadarScreens()
    {
        ClearRadarSeat();
        radarSurfaces.Clear();
#if SE2_PLAYTEST
        pilotLayers.Clear();
#endif
        radarRetry = 0;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lcdBlock")]
    private static extern ref LcdMultiPanelComponent RadarPanel(LcdPanelSurfaceRenderComponent panel);

    // This is called on the engine update queue. Do not touch a render target
    // after the game releases it or when the cockpit belongs to another grid.
    internal static bool CheckRadar(CubeBlockComponent? occupied,string? context,LcdRadarView[]? views,bool space=false)
    {
        LandingView = null;
        TopoMeters = DockMeters = 0;
        StandardRadar = ManualTopo = false;
        RadarActive = false;
        if (radarSurfaces.IsEmpty || activeRenderer == null || contracts == null ||
            Environment.TickCount64 < radarRetry) return false;
        try
        {
            foreach (var (surface,target) in radarSurfaces)
            {
                target.Ready = false;
#if SE2_PLAYTEST
                if (occupied == null || !ReferenceEquals(occupied,radarSeat) ||
                    target.PilotToken == null || !radarViews.ContainsKey(target.PilotToken))
                {
                    ReleasePilotScreen(surface,target);
                    continue;
                }
#endif
                if (Surfaces(target.Panel) is not { } current || (uint)surface.SurfaceIndex >= current.Length ||
                    !ReferenceEquals(current[surface.SurfaceIndex],surface) || Token(surface,target) is not { } marker || !surface.RenderTarget.HasValue ||
                    surface.CurrentMaterialState != LcdPanelRenderState.CustomRender)
                {
                    radarSurfaces.TryRemove(surface,out _);
#if SE2_PLAYTEST
                    pilotLayers.Remove(surface);
#endif
                    continue;
                }
                if (occupied != null && ReferenceEquals(occupied,radarSeat) &&
                    radarViews.TryGetValue(marker,out var selected) && !Identified(target.Panel) &&
                    RadarPanel(target.Panel).Entity.TryGet<CubeBlockComponent>() is { } block &&
                    ReferenceEquals(block.Grid,occupied.Grid))
                {
                    // Momentary loss of the desktop heartbeat must not switch to the
                    // original assignment (e.g. 100 m instead of 250 m, or Auto off).
                    bool same = target.Context == radarContext && target.Marker == marker &&
                        target.Slot == selected.Slot && target.View != null;
                    if (!same) target.Submitted = null;
                    var settings = same && (selected.Settings.Topo == null || target.View!.Topo != null) &&
                        (selected.Settings.Landing == null || target.View!.Landing != null) ? target.View! : selected.Settings;
                    target.Live = false;
                    if (radarContext == context && views != null && (uint)(selected.Slot-1) < views.Length &&
                        views[selected.Slot-1] is { Valid:true } live)
                    {
                        // The assignment, never the current desktop page, selects the renderer.
                        if ((selected.Settings.Topo == null || live.Topo != null) &&
                            (selected.Settings.Landing == null || live.Landing != null))
                        {
                            settings = live;
                            target.Live = true;
                        }
                    }
                    target.View = settings;
                    target.Marker = marker;
                    target.Context = radarContext;
                    target.Slot = selected.Slot;
                    if (selected.Settings.Landing != null && settings.Landing is { } landing)
                        LandingView ??= landing;
                    else if (selected.Settings.Topo != null && settings.Topo is { } topo)
                    {
                        TopoMeters = Math.Max(TopoMeters,topo.RangeFor(space));
                        if (topo.Auto || topo.Manual) DockMeters = Math.Max(DockMeters,topo.DockRange);
                        ManualTopo |= topo.Manual;
                    }
                    else StandardRadar = true;
                    RadarActive = target.Ready = true;
                }
                else if (target.Drew && !Identified(target.Panel))
                {
                    target.Drew = false;
                    target.Submitted = null;
                    Rebuild(target.Panel,surface);
                }
            }
            if (!RadarActive) { radarClock = null; return false; }
            long now = Stopwatch.GetTimestamp();
            if (radarClock == null)
            {
                radarClock = new(RadarFps,RadarFps*6);
                radarStarted = now;
                lastDraw = 0;
                longestGap = 0;
                Interlocked.Exchange(ref nativeRefreshes,0);
                Interlocked.Exchange(ref repaintCount,0);
                draws = missed = 0;
            }
            sweep = radarClock.Frame(now,false,out int skipped);
            missed += skipped;
            return sweep >= 0;
        }
        catch (Exception error) { RadarError(error); return false; }
    }

    internal static void DrawRadars(RadarReport? sample,GroundRadarReport? ground,LandingReport? landing)
    {
        if (!RadarActive || radarFrame == null || contracts == null) return;
        try
        {
            int panels = 0, contacts = 0, range = 0, topos = 0, assists = 0;
            bool liveSettings = true;
            bool log = draws == 0 || Stopwatch.GetElapsedTime(radarStarted).TotalSeconds >= 5;
            var ui = contracts.GetUISystem();
            foreach (var (surface,target) in radarSurfaces)
            {
                if (!target.Ready || !surface.RenderTarget.HasValue || Token(surface,target) is not { } marker ||
                    !radarViews.TryGetValue(marker,out var selected) || target.View is not { } settings) continue;
                liveSettings &= target.Live;
                var resolution = surface.Definition.Resolution;
                bool rotated = (int)surface.State.Orientation is 1 or 3;
                int w = rotated ? resolution.Y : resolution.X, h = rotated ? resolution.X : resolution.Y;
                float phase = sweep/(float)(RadarFps*6);
                using var batch = ui.CreateImmediateBatchFor(surface.RenderTarget,0,"");
                var font = ui.GetFont(surface.State.Font);
                lock (target.Painter)
                {
                    Graphic kind;
                    if (selected.Settings.Landing != null && settings.Landing is { } assist)
                    {
                        kind = Graphic.Landing;
                        string state = target.Painter.DrawLanding(batch,font,w,h,assist,landing);
                        if (log) Log.Write($"LCD Landing Assist MFD {selected.Slot}, {state}, range {assist.Range} m, " +
                            $"complete {landing?.Complete}, distance {landing?.Pair(assist.ConnectorId,assist.NamedOnly)?.Distance:F3} m.");
                        assists++;
                    }
                    else if (selected.Settings.Topo != null && settings.Topo is { } view)
                    {
                        kind = Graphic.Topo;
                        target.Painter.DrawTopo(batch,font,w,h,settings,view,ground);
                        if (log) Log.Write($"LCD Topo MFD {selected.Slot}, {target.Painter.TopoMode}, " +
                            $"limit {view.Meters} m, docking {view.DockRange} m, orbit {view.Yaw:F2}/{view.Tilt:F2}, " +
                            $"camera {view.DockYaw:F2}/{view.DockPitch:F2}/{view.Zoom:F2}, " +
                            $"terrain {ground?.Heights.Count(x=>x.HasValue)}, grids {ground?.StaticGrids?.Length}, " +
                            $"ship parts {ground?.Docking?.ShipParts.Length}, target {ground?.Docking?.TargetConnector != null}.");
                        topos++;
                    }
                    else
                    {
                        kind = Graphic.Radar;
                        contacts += target.Painter.Draw(batch,font,w,h,settings,sample,radarFrame,phase);
                        range = settings.Range;
                        panels++;
                    }
                    target.Submitted = new(kind,settings,marker,target.Context,target.Slot,
                        Environment.TickCount64,w,h,radarFrame,sample,landing,phase);
                    target.Drew = true;
                }
            }
            if (panels + topos + assists == 0) return;
            long currentDraw = Stopwatch.GetTimestamp();
            if (lastDraw != 0)
                longestGap = Math.Max(longestGap,Stopwatch.GetElapsedTime(lastDraw,currentDraw).TotalMilliseconds);
            lastDraw = currentDraw;
            double seconds = Stopwatch.GetElapsedTime(radarStarted).TotalSeconds;
            if (log)
            {
                string status = draws == 0 ? "started" : $"{draws/seconds:F2} fps submitted, {missed} missed";
                Log.Write($"LCD Radar {status}, target {RadarFps}, panels {panels}, topo {topos}, landing {assists}, contacts {contacts}, range {range} m, " +
                    $"grid {radarFrame.GridId}, slot source {(liveSettings ? "live" : "held or saved")}, " +
                    $"max gap {longestGap:F1} ms, native refreshes {Interlocked.Exchange(ref nativeRefreshes,0)}, " +
                    $"same-batch redraws {Interlocked.Exchange(ref repaintCount,0)}.");
                longestGap = 0;
                radarStarted = Stopwatch.GetTimestamp();
                draws = missed = 0;
            }
            draws++;
        }
        catch (Exception error) { RadarError(error); }
    }

    private static void RadarError(Exception error)
    {
        RadarActive = false;
        radarClock = null;
        radarRetry = Environment.TickCount64 + 5000;
        Log.Write($"LCD Radar paused: {error}");
    }
}
