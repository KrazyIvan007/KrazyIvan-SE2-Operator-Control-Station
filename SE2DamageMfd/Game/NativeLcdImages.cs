using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Render;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Utils;
using SE2Core;
using Ocs.Lcd;

namespace SE2DamageMfd.Game;

internal static partial class NativeLcdImages
{
    private const string Folder = "OcsLcdImages";
    private static readonly string ImageDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SpaceEngineers2", "AppData", Folder);
#if SE2_PLAYTEST
    internal const bool SupportsLocalImages = false;
#else
    internal static bool SupportsLocalImages => rendererHooks?.On == true && activeRenderer != null;
    private static bool scanned;
#endif

    internal static void RegisterSavedImages()
    {
#if !SE2_PLAYTEST
        if (scanned) return;
        scanned = true;
        if (!Directory.Exists(ImageDirectory)) return;
        try
        {
            foreach (string path in Directory.EnumerateFiles(ImageDirectory, "*.dds"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
                {
                    try
                    {
                        // Never pass an arbitrary file from the local cache to the renderer.
                        if (ReadSize(path) is { } size && Register(id) is { } texture)
                            localImages[texture] = size;
                    }
                    catch (Exception error) { Log.Write($"OCS LCD image {id:N}: {error.Message}"); }
                }
            string clips = Path.Combine(ImageDirectory, "Clips");
            if (Directory.Exists(clips))
                foreach (string path in Directory.EnumerateFiles(clips, "*.dds"))
                {
                    try
                    {
                        if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id) &&
                            ReadSize(path) is { Width: <= 512, Height: <= 512 } size && Register(id,true) is { } handle)
                        {
                            localImages[handle] = size;
                            clipImages.Add(handle);
                            if (LcdVideoLoop.Load(clips,id) is { } movie) movies[handle] = movie;
                        }
                    }
                    catch (Exception error) { Log.Write($"LCD clip registration: {error.Message}"); }
                }
        }
        catch (Exception error) { Log.Write($"OCS LCD image registration: {error.Message}"); }
#endif
    }

    internal static string? Apply(FunctionalBlockComponent[] blocks, string? surfaceText, string? assetText, bool snapshot = false)
    {
#if SE2_PLAYTEST
        return "The local LCD image experiment is available in Single Player only.";
#else
        if (blocks.Length != 1 || blocks[0].Entity.TryGet<LcdMultiPanelComponent>() is not { } lcd ||
            !int.TryParse(surfaceText, out int surface) || surface < 0 || surface >= lcd.SurfaceCount ||
            !Guid.TryParseExact(assetText, "N", out var asset))
            return "The selected LCD screen is no longer available.";
        var resolution = lcd.Definition.Surfaces[surface].Resolution;
        bool swap = snapshot && (int)lcd.GetSurfaceState(surface).Orientation is 1 or 3;
        var path = Path.Combine(ImageDirectory, asset.ToString("N") + ".dds");
        if (!File.Exists(path)) return "The prepared image file is missing.";
        if (!SupportsLocalImages) return "The Single Player LCD renderer is not ready.";
        if (ReadSize(path) is not { } size)
            return "The prepared image is not an OCS LCD texture.";
        if (size.Width != (swap ? resolution.Y : resolution.X) || size.Height != (swap ? resolution.X : resolution.Y))
            return "The prepared image no longer matches the selected LCD resolution.";
        var texture = Register(asset);
        if (texture == null) return "SE2 could not register the prepared texture.";
        localImages[texture.Value] = size;
        if (!PrepareForDisplay(texture.Value)) return "SE2 could not load the LCD texture. The previous rotation was kept.";
        AddToCatalogue([texture.Value]);
        var state = lcd.GetSurfaceState(surface);
        if (snapshot) state.Text = "";
        state.Images = [texture.Value];
        state.CurrentImageIndex = 0;
        state.PreserveAspectRatio = false;
        state.Content = LcdPanelContent.TextAndImage;
        lcd.SetSurfaceState(surface, state);
        Log.Write($"LCD assigned {asset:N} to surface {surface + 1} ({size.Width}x{size.Height}).");
        return null;
#endif
    }

#if !SE2_PLAYTEST
    private static readonly HashSet<ResourceHandle<TextureAsset>> clipImages = [];

    internal static string? ApplyClip(LcdMultiPanelComponent lcd,int surface,string[] frames,int rate)
    {
        var loop = new LcdVideoLoop(rate,frames);
        if (!loop.Valid) return "Invalid clip length or frame rate.";
        var state = lcd.GetSurfaceState(surface);
        var resolution = lcd.Definition.Surfaces[surface].Resolution;
        bool rotate = (int)state.Orientation is 1 or 3;
        double scale = Math.Min(1d,512d / Math.Max(resolution.X,resolution.Y));
        int width = Math.Max(1,(int)Math.Round((rotate ? resolution.Y : resolution.X)*scale));
        int height = Math.Max(1,(int)Math.Round((rotate ? resolution.X : resolution.Y)*scale));
        string directory = Path.Combine(ImageDirectory,"Clips");
        var id = loop.Id;
        if (LcdVideoLoop.Load(directory,id) == null ||
            ReadSize(Path.Combine(directory,$"{id:N}.dds")) != (width,height) ||
            Register(id,true) is not { } poster) return "Could not verify the prepared loop. The LCD was unchanged.";
        localImages[poster] = (width,height);
        clipImages.Add(poster);
        if (!PrepareForDisplay(poster)) return "SE2 could not preload the video.";
        movies[poster] = loop;
        // Store a stable poster, never a 96-image native slideshow or a series of simulation edits.
        state.Images = [poster];
        state.Text = "";
        state.Content = LcdPanelContent.TextAndImage;
        state.PreserveAspectRatio = false;
        state.CurrentImageIndex = 0;
        lcd.SetSurfaceState(surface,state);
        Log.Write($"OCS video assigned {id:N} with {frames.Length} frames at {rate} fps ({width}x{height}).");
        return null;
    }

#endif

    private static (int Width, int Height)? ReadSize(string path)
    {
        using var stream = File.OpenRead(path);
        using var header = new BinaryReader(stream);
        if (stream.Length < 148 || header.ReadUInt32() != 0x20534444 || header.ReadUInt32() != 124 ||
            header.ReadUInt32() != 0x100F) return null;
        int height = header.ReadInt32(), width = header.ReadInt32();
        if (width is < 1 or > 4096 || height is < 1 or > 4096 || stream.Length != 148 + 4L * width * height ||
            header.ReadInt32() != width * 4 || header.ReadInt32() != 0 || header.ReadInt32() != 1) return null;
        stream.Position = 76;
        if (header.ReadUInt32() != 32 || header.ReadUInt32() != 4 || header.ReadUInt32() != 0x30315844u) return null;
        stream.Position = 128;
        if (header.ReadUInt32() != 91 || header.ReadUInt32() != 3 || header.ReadUInt32() != 0 ||
            header.ReadUInt32() != 1 || header.ReadUInt32() != 3) return null;
        return (width, height);
    }

    private static ResourceHandle<TextureAsset>? Register(Guid id, bool clip = false, bool videoFrame = false)
    {
        var relative = videoFrame ? $"{Folder}/Clips/Frames/{id:N}.dds" :
            clip ? $"{Folder}/Clips/{id:N}.dds" : $"{Folder}/{id:N}.dds";
        var file = CreateFileHandle(RootPath.AppData, relative);
        if (!file.Exists()) return null;
        var texture = new ResourceHandle<TextureAsset>(id);
        var cache = Singleton<FileSystem>.Instance.ContentCache;
        if (cache.TryTranslateResourceHandle(texture, out var mapped))
            return mapped.Equals(file) ? texture : null;
        if (cache.TryTranslateFileHandle(file, out var existing))
            return existing.Equals((ResourceHandle)texture) ? texture : null;
        cache.SetMapping(texture, file);
        return cache.TryTranslateResourceHandle(texture, out var registered) && registered.Equals(file) ? texture : null;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern FileHandle CreateFileHandle(RootPath root, string path);
}
