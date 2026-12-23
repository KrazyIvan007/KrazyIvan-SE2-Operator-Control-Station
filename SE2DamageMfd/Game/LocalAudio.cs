using System.Reflection;
using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.GridId;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Sound;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Ocs.Audio;
using SE2Core;

namespace SE2DamageMfd.Game;

// One default and optional one-shot alerts per physical sound block. Never insert filenames or synthetic
// event IDs into SE2's replicated playlist, and never stream audio over the network.
internal static class LocalAudio
{
    internal static string? Profile { get; private set; }
    private static Guid world;
    private static string? root;
    private static AudioLibrary library = new();
    private static long nextRead;
    private static DateTime stamp;
    private static Task<(string Root, DateTime Stamp, AudioLibrary? Library)>? pending;
    private static readonly Dictionary<string, Voice> active = new();
    private static readonly Dictionary<string,string> errors = new();

    internal static void Declare()
    {
#if !SE2_PLAYTEST
        Feature.Define("Local sound block playback", feature =>
        {
            feature.Prefix(typeof(SoundBlockServerComponent), "RequestPlay", typeof(LocalAudio), nameof(Play), Type.EmptyTypes);
            feature.Prefix(typeof(SoundBlockServerComponent), "RequestStop", typeof(LocalAudio), nameof(Stop), Type.EmptyTypes);
        });
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.AudioPlaying.1",
            (Func<CubeBlockComponent,bool>)Playing);
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.Audio.1",
            (Func<CubeBlockComponent,bool,bool>)((block,play) =>
            {
                if (!Assigned(block)) return false;
                if (play && !Playing(block)) Set(block,true);
                return true;
            }));
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.CrewCue.1",
            (Func<CubeBlockComponent,string,Func<bool>?,bool>)((block,file,stillNeeded) =>
            {
                if (root == null || Key(block) is not { } key ||
                    AudioLibrary.ManagedPath(root,file) is not { } path || !File.Exists(path)) return false;
                // The flight controller waits for both native and local audio.
                if (active.ContainsKey(key) || stillNeeded?.Invoke() == false) return false;
                Set(block,true,file);
                return Playing(block);
            }));
#endif
    }

    internal static void Session(Guid id, string? profile)
    {
#if SE2_PLAYTEST
        // Custom clips are local to Single Player. Never open an audio library in a playtest world.
        id = Guid.Empty;
        profile = null;
#else
        if (Sessions.Server == null || id == Guid.Empty || !Guid.TryParseExact(profile,"N",out _))
        { id = Guid.Empty; profile = null; }
#endif
        if (id == world && profile == Profile) return;
        foreach (var voice in active.Values) voice.Dispose();
        active.Clear();
        errors.Clear();
        world = id;
        Profile = profile;
        root = profile == null ? null : AudioLibrary.DirectoryFor(profile);
        library = new();
        stamp = default;
        nextRead = 0;
    }

    internal static string? Key(CubeBlockComponent block)
    {
        if (root == null || block.Entity.Scene != Sessions.Server?.Scene ||
            block.Entity.TryGet<SoundBlockServerComponent>() == null) return null;
        int grid = GridHelper.GetGridId(block.Grid.Data);
        var cell = block.AABB.Min;
        return grid < 0 ? null : $"{world:N}/{grid}/{cell.X},{cell.Y},{cell.Z}";
    }

    internal static string? FileFor(string? key) => key != null && library.Assignments.TryGetValue(key, out var clip)
        ? clip.File : null;
    internal static string? ErrorFor(string? key) => key == null ? null : errors.GetValueOrDefault(key);
    internal static bool Assigned(CubeBlockComponent block) => FileFor(Key(block)) != null;
    internal static bool Playing(CubeBlockComponent block) => Key(block) is { } key && active.ContainsKey(key);

    private static AudioPlaylist Capture(SoundBlockServerComponent speaker) =>
        new(speaker.Sounds.Select(sound => sound.ToString()).ToArray(),speaker.Looping);

    internal static AudioBlockState? State(CubeBlockComponent block)
    {
        if (block.Entity.TryGet<SoundBlockServerComponent>() is not { } speaker) return null;
        var native = Capture(speaker);
        return new(JsonSerializer.Serialize(native),native.Events.Length != 0 || speaker.IsPlaying);
    }

    internal static string? Assign(CubeBlockComponent block, string? expected, string value)
    {
        // Confirm against the live block, not just the name shown before the dialog.
        if (root is not { } folder || Key(block) is not { } key ||
            block.Entity.TryGet<SoundBlockServerComponent>() is not { } speaker ||
            JsonSerializer.Deserialize<AudioChange>(value) is not { } change ||
            change.Profile != Profile || change.Key != key || FileFor(key) != change.Previous)
            return "Sound block or profile changed. Select it again.";
        var original = Capture(speaker);
        if (!change.Accepts(expected,original,speaker.IsPlaying))
            return "The SE2 sound changed. Review it and try again.";
        if (change.Clip is { } clip && !File.Exists(AudioLibrary.ManagedPath(folder,clip.File)))
            return "Clip unavailable. Import it again.";
        var updated = AudioLibrary.Load(folder);
        if (updated.Assignments.GetValueOrDefault(key)?.File != change.Previous ||
            change.Previous == null && change.Clip == null)
            return "The OCS assignment changed. Try again.";
        var restore = updated.Change(change,original);
        var definition = ControlPanelSettings.SoundDefinitionField?.GetValue(speaker) as SoundBlockDefinition;
        var catalog = definition?.AvailableEvents.DistinctBy(entry => entry.AudioEvent)
            .ToDictionary(entry => entry.AudioEvent.ToString(),entry => entry.AudioEvent);
        bool Known(AudioPlaylist list) => list.Events.All(id => catalog?.ContainsKey(id) == true);
        if (!Known(original) || (restore != null && !Known(restore)))
            return "SE2 cannot verify the original sound list. The assignment was left unchanged.";

        void Replace(AudioPlaylist list)
        {
            speaker.Looping = false;
            if (speaker.IsPlaying) speaker.RequestStop();
            foreach (var sound in speaker.Sounds.ToArray())
            {
                speaker.StopIfPlaying(sound);
                speaker.Sounds.Remove(sound);
            }
            foreach (var id in list.Events) speaker.Sounds.Add(catalog![id]);
            speaker.Looping = list.Looping;
        }
        var replacement = change.Clip == null ? restore : new AudioPlaylist([],false);
        try
        {
            if (replacement != null) Replace(replacement);
            updated.Save(folder);
        }
        catch
        {
            if (replacement != null) Replace(original);
            throw;
        }
        Set(block,false);
        // Discard any older asynchronous library read already in flight.
        pending = null;
        stamp = default;
        library = updated;
        nextRead = 0;
        return null;
    }

    private static bool Play(SoundBlockServerComponent __instance) => Native(__instance,true);
    private static bool Stop(SoundBlockServerComponent __instance) => Native(__instance,false);
    private static bool Native(SoundBlockServerComponent speaker, bool play)
    {
        try
        {
            if (speaker.IsPlaying || speaker.Entity.TryGet<CubeBlockComponent>() is not { } block || !(Assigned(block) || (!play && Playing(block)))) return true;
            Set(block, play);
            return false;
        }
        catch (Exception e) { Log.Write("Local clip unavailable " + e.Message); return true; }
    }

    internal static void Set(CubeBlockComponent block, bool play, string? alertFile = null)
    {
        if (Key(block) is not { } key || root == null) return;
        if (active.Remove(key, out var old)) old.Dispose();
        errors.Remove(key);
        if (!play || (alertFile ?? FileFor(key)) is not { } file) return;
        try
        {
            if (block is not FunctionalBlockComponent { Working: true } ||
                block.Entity.TryGet<SoundBlockServerComponent>() is not { } speaker || speaker.IsPlaying)
                throw new InvalidOperationException("Check block power and stop native playback first.");
            if (speaker.Looping) throw new InvalidOperationException("Switch Looping off for local clips.");
            if (active.Count >= 16) throw new InvalidOperationException("Too many clips are playing.");
            var path = AudioLibrary.ManagedPath(root, file);
            if (path == null || !File.Exists(path)) throw new IOException("Import this clip again.");
            active[key] = Voice.Start(block, speaker, file, path, alertFile != null);
        }
        catch (Exception e)
        {
            errors[key] = e.Message;
            Log.Write($"Local clip skipped on {key} ({e.Message})");
        }
    }

    internal static void Tick(long now)
    {
        if (root is not { } folder) return;
        try
        {
            if (pending is { IsCompleted:true } read)
            {
                pending = null;
                var result = read.GetAwaiter().GetResult();
                if (result.Root == root && result.Library is { } loaded)
                {
                    stamp = result.Stamp;
                    library = loaded;
                    errors.Clear();
                }
            }
            if (pending == null && now >= nextRead)
            {
                nextRead = now + 500;
                var previous = stamp;
                pending = Task.Run(() =>
                {
                    var modified = File.GetLastWriteTimeUtc(AudioLibrary.Index(folder));
                    return (folder, modified, modified == previous ? null : AudioLibrary.Load(folder));
                });
            }
            if (active.Count == 0) return;
            foreach (var (key,voice) in active.ToArray())
            {
                if ((voice.IsAlert || FileFor(key) == voice.File) && voice.Update(key)) continue;
                active.Remove(key);
                voice.Dispose();
            }
        }
        catch (Exception e)
        {
            foreach (var voice in active.Values) voice.Dispose();
            active.Clear();
            nextRead = now + 5000;
            Log.Write("Local sound update skipped " + e.Message);
        }
    }

    private sealed class Voice(CubeBlockComponent block, SoundBlockServerComponent speaker, string file, object manager)
    {
        internal string File => file;
        internal bool IsAlert { get; private init; }
        private FMOD.Sound sound;
        private FMOD.Channel channel;
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private static readonly Type ManagerType = typeof(FMOD.System).Assembly.GetType("Keen.VRage.Audio.AudioManager", true)!;
        private static readonly PropertyInfo? Listener = ManagerType.GetProperty("ListenerTransform",Flags);
        private static readonly MethodInfo? Master = ManagerType.GetMethod("GetMasterVolume",Flags);
        private static void Check(FMOD.RESULT result)
        {
            if (result != FMOD.RESULT.OK) throw new InvalidOperationException($"Audio playback failed ({result}).");
        }
        internal static Voice Start(CubeBlockComponent block, SoundBlockServerComponent speaker, string file, string path, bool isAlert)
        {
            var host = typeof(DisposableSingleton<>).MakeGenericType(ManagerType)
                .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            if (host == null || ManagerType.GetField("_coreSystem",Flags)?.GetValue(host) is not FMOD.System core ||
                !core.hasHandle() || Listener == null || Master == null)
                throw new InvalidOperationException("SE2 audio is unavailable.");
            var voice = new Voice(block, speaker, file, host) { IsAlert = isAlert };
            try
            {
                Check(core.createSound(path, FMOD.MODE.CREATESTREAM | FMOD.MODE._2D | FMOD.MODE.LOOP_OFF, out voice.sound));
                Check(core.playSound(voice.sound, default, true, out voice.channel));
                voice.Mix();
                Check(voice.channel.setPaused(false));
                return voice;
            }
            catch { voice.Dispose(); throw; }
        }
        private void Mix()
        {
            var listener = (WorldTransform)Listener!.GetValue(manager)!;
            var offset = block.Entity.Data.GetWorldTransform().Position - listener.Position;
            double d = offset.Length();
            if (!double.IsFinite(d)) throw new InvalidOperationException("Listener position is unavailable.");
            var right = Vector3D.Transform(Vector3D.UnitX, listener.Orientation);
            double pan = Vector3D.Dot(offset,right) / Math.Max(5,d);
            double gain = Math.Clamp((100-d)/95,0,1);
            double volume = (float)Master!.Invoke(manager,null)! * speaker.Volume * gain * gain;
            Check(channel.setVolume((float)Math.Clamp(volume,0,1)));
            Check(channel.setPan((float)Math.Clamp(pan,-1,1)));
        }
        internal bool Update(string key)
        {
            if (block.Entity.Scene?.IsEntityAlive(block.Entity.DEntity) != true || Key(block) != key ||
                block is not FunctionalBlockComponent { Working:true } ||
                channel.isPlaying(out bool playing) != FMOD.RESULT.OK || !playing) return false;
            Mix();
            return true;
        }
        internal void Dispose()
        {
            if (channel.hasHandle()) channel.stop();
            if (sound.hasHandle()) sound.release();
        }
    }
}
