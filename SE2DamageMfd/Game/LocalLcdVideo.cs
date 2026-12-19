#if !SE2_PLAYTEST
using System.Diagnostics;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Ocs.Lcd;
using SE2Core;
using Texture = Keen.VRage.Library.Utils.ResourceHandle<Keen.VRage.Core.Render.TextureAsset>;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    private const long VideoBudget = 128L * 1024 * 1024;
    private static readonly Dictionary<Texture, LcdVideoLoop> movies = [];
    private static readonly Dictionary<Texture, VideoBuffer> buffers = [];
    private static readonly Dictionary<Texture, int> frameReferences = [];
    private static readonly Dictionary<LcdPanelSurfaceContext, Playback> playbacks = [];
    private static readonly List<LcdPanelSurfaceContext> expired = [];
    private static long reservedBytes;

    internal static bool PlayingVideo => playbacks.Count != 0 && rendererHooks?.On == true;

    // The engine owns every renderer and texture operation. Only file header
    // validation runs in the background. No decoder or file enumeration per draw.
    private sealed class VideoBuffer(Texture poster, LcdVideoLoop loop, (int Width,int Height) size)
    {
        internal readonly Texture Poster = poster;
        internal readonly LcdVideoLoop Loop = loop;
        internal readonly Texture[] Images = new Texture[loop.Frames.Length];
        internal readonly long Bytes = (long)size.Width * size.Height * 4 * loop.Frames.Length;
        internal readonly (int Width,int Height) Size = size;
        internal int Users, Loaded;
        internal long ReadyAt;
        internal bool Failed;
        internal readonly Task<bool> Checked = Task.Run(() =>
        {
            try
            {
                string directory = Path.Combine(ImageDirectory, "Clips", "Frames");
                foreach (var id in loop.Frames.Distinct())
                    if (ReadSize(Path.Combine(directory, id + ".dds")) != size) return false;
                return true;
            }
            catch { return false; }
        });

        internal void Prime(ref int allowance)
        {
            if (ReadyAt != 0 || Failed || !Checked.IsCompleted || allowance == 0) return;
            if (!Checked.Result) throw new InvalidDataException("A prepared video frame is missing or damaged.");
            while (allowance > 0 && Loaded < Images.Length)
            {
                allowance--;
                var id = Guid.ParseExact(Loop.Frames[Loaded],"N");
                var frame = Register(id, videoFrame:true) ?? throw new IOException("Could not register an LCD frame.");
                if (!frameReferences.TryGetValue(frame, out int references))
                {
                    localImages[frame] = Size;
                    if (!PrepareForDisplay(frame, videoFrame:true))
                    {
                        localImages.TryRemove(frame, out _);
                        throw new IOException("Could not load an LCD frame.");
                    }
                }
                frameReferences[frame] = references + 1;
                Images[Loaded++] = frame;
            }
            if (Loaded == Images.Length)
            {
                // Let the last texture uploads reach the render queue before starting.
                ReadyAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 8;
                Log.Write($"OCS video primed {Loaded} frames for {Poster}, {Bytes / 1048576d:F1} MiB reserved.");
            }
        }

        internal void Release()
        {
            for (int i = 0; i < Loaded; i++)
            {
                Texture image = Images[i];
                if (--frameReferences[image] != 0) continue;
                frameReferences.Remove(image);
                localImages.TryRemove(image, out _);
                if (pins.Remove(image, out var pin) && pin.IsValid) pin.Dispose();
            }
            Loaded = 0;
        }
    }

    private sealed class Playback(LcdPanelSurfaceRenderComponent panel, VideoBuffer buffer)
    {
        internal readonly LcdPanelSurfaceRenderComponent Panel = panel;
        internal readonly VideoBuffer Buffer = buffer;
        internal readonly LcdPlaybackClock Clock = new(buffer.Loop.Rate,buffer.Images.Length);
        internal bool Dirty = true;
        internal long ReportAt, LastDraw;
        internal int Submitted, Missed;
        internal double LongestGap;

        internal bool Active(LcdPanelSurfaceContext surface) =>
            Surfaces(Panel) is { } current && (uint)surface.SurfaceIndex < current.Length &&
            ReferenceEquals(current[surface.SurfaceIndex],surface) && surface.RenderTarget.HasValue &&
            surface.CurrentMaterialState == LcdPanelRenderState.CustomRender &&
            !IsRadarText(surface.State.Text) &&
            surface.State.Content == LcdPanelContent.TextAndImage &&
            surface.State.Images is { Length:1 } images && images[0].Equals(Buffer.Poster);

        internal void Draw(LcdPanelSurfaceContext surface, long now)
        {
            if (Buffer.ReadyAt == 0 || now < Buffer.ReadyAt) return;
            int index = Clock.Frame(now, Dirty, out int skipped);
            if (index < 0) return;
            Dirty = false;
            // Mirror the engine's offscreen batch. The temporary state belongs to
            // this render context, never the simulation or the persisted LCD.
            var saved = surface.State;
            try
            {
                surface.State.Images = Buffer.Images;
                surface.State.CurrentImageIndex = index;
                using var batch = contracts!.GetUISystem().CreateImmediateBatchFor(surface.RenderTarget, 0, "");
                activeRenderer!.Render(batch,surface);
            }
            finally { surface.State = saved; }

            if (LastDraw != 0)
                LongestGap = Math.Max(LongestGap,Stopwatch.GetElapsedTime(LastDraw,now).TotalMilliseconds);
            LastDraw = now;
            if (ReportAt == 0) { ReportAt = now; return; }
            Submitted++;
            Missed += skipped;
            double seconds = Stopwatch.GetElapsedTime(ReportAt,now).TotalSeconds;
            if (seconds < 4) return;
            Log.Write($"OCS video {Buffer.Poster} surface {surface.SurfaceIndex + 1}: {Submitted} draws in {seconds:F3}s, " +
                $"{Submitted/seconds:F2} fps submitted, target {Buffer.Loop.Rate}, skipped {Missed}, max gap {LongestGap:F1} ms.");
            ReportAt = now;
            Submitted = Missed = 0;
            LongestGap = 0;
        }
    }

    private static void StartPlayback(LcdPanelSurfaceRenderComponent panel, LcdPanelSurfaceContext surface,
        Texture poster, LcdVideoLoop loop)
    {
        if (playbacks.TryGetValue(surface, out var old))
        {
            if (old.Buffer.Poster.Equals(poster)) { old.Dirty = true; return; }
            StopPlayback(surface);
        }
        if (!buffers.TryGetValue(poster,out var buffer))
        {
            var size = localImages[poster];
            if (reservedBytes + (long)size.Width * size.Height * 4 * loop.Frames.Length > VideoBudget)
            {
                Log.Write("OCS video memory budget reached. Showing the still frame.");
                pendingDraws.Add(new(panel,surface,poster,Environment.TickCount64 + 250,false));
                return;
            }
            buffer = new VideoBuffer(poster,loop,size);
            buffers.Add(poster,buffer);
            reservedBytes += buffer.Bytes;
        }
        buffer.Users++;
        playbacks.Add(surface,new Playback(panel,buffer));
    }

    private static void StopPlayback(LcdPanelSurfaceContext surface)
    {
        if (!playbacks.Remove(surface, out var playback)) return;
        var buffer = playback.Buffer;
        if (--buffer.Users != 0) return;
        buffers.Remove(buffer.Poster);
        reservedBytes -= buffer.Bytes;
        buffer.Release();
        Log.Write($"OCS video stopped {buffer.Poster}. Released playback buffer.");
    }

    private static void ClearPlaybacks()
    {
        foreach (var buffer in buffers.Values) buffer.Release();
        playbacks.Clear();
        buffers.Clear();
        expired.Clear();
        reservedBytes = 0;
    }

    private static void RefreshVideos()
    {
        if (activeRenderer == null || contracts == null) return;
        expired.Clear();
        int uploads = 2;
        long now = Stopwatch.GetTimestamp();
        foreach (var (surface,playback) in playbacks)
        {
            var buffer = playback.Buffer;
            try
            {
                if (!playback.Active(surface) || buffer.Failed) { expired.Add(surface); continue; }
                buffer.Prime(ref uploads);
                if (!Identified(playback.Panel)) playback.Draw(surface,now);
            }
            catch (Exception error)
            {
                buffer.Failed = true;
                expired.Add(surface);
                Log.Write($"OCS video stopped on error: {error}");
                pendingDraws.Add(new(playback.Panel,surface,buffer.Poster,Environment.TickCount64 + 250,false));
            }
        }
        foreach (var surface in expired) StopPlayback(surface);
        expired.Clear();
    }
}
#endif
