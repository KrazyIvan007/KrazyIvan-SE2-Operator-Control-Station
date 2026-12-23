using System.IO;
using System.Security.Cryptography;
using Ocs.Audio;

namespace VkbHosasControl;

internal enum CrewEvent { Started, Arrival, Interrupted, Hostile, Attack, Routing, Rejoined, Docked }

// The voice recordings travel inside the desktop app. Only a requested recording
// needs a managed playback copy. It never becomes a user import or a folder entry.
internal sealed record BuiltInAudio(CrewEvent Event, string Voice, string Description, string Resource, AudioClip Clip)
{
    internal static readonly string[] Voices =
        ["Crew · Female", "Crew · Male", "Computer · Female", "Computer · Male", "Classic · Female"];

    private static readonly Lazy<BuiltInAudio[]> Catalog = new(ReadCatalog);
    internal static IEnumerable<BuiltInAudio> All => Catalog.Value;

    private static Stream Open(string name) =>
        typeof(BuiltInAudio).Assembly.GetManifestResourceStream(name) ??
            throw new IOException("The built-in voice library is incomplete. Repair the OCS installation.");

    private static BuiltInAudio[] ReadCatalog()
    {
        (CrewEvent Event, string Filename, string Caption)[] events = [
            (CrewEvent.Started, "Autopilot Started", "Autopilot started"),
            (CrewEvent.Arrival, "Autopilot Arrived", "Destination reached"),
            (CrewEvent.Interrupted, "Autopilot Interrupted", "Flight interrupted"),
            (CrewEvent.Hostile, "Enemy Detected", "Enemy detected"),
            (CrewEvent.Attack, "Taking Damage", "Taking damage"),
            (CrewEvent.Routing, "Routing Around Obstacle", "Routing around obstacle"),
            (CrewEvent.Rejoined, "Obstacle Avoided", "Obstacle avoided · Continuing to destination"),
            (CrewEvent.Docked, "Docking Complete", "Docking Complete")
        ];
        var library = new List<BuiltInAudio>();
        foreach (var voice in Voices)
        {
            bool classic = voice.StartsWith("Classic",StringComparison.Ordinal);
            var prefix = classic ? "" : voice.Replace(" · ", " - ") + " - ";
            var style = voice.StartsWith("Crew",StringComparison.Ordinal) ? "Voice only" : "Chime + voice";
            foreach (var item in events)
            {
                string resource = "OCS.CrewAlerts." + prefix + item.Filename + ".mp3";
                using var stream = Open(resource);
                var file = Convert.ToHexString(SHA256.HashData(stream)) + ".mp3";
                library.Add(new(item.Event,voice,style,resource,new(item.Caption,file)));
            }
        }
        return library.ToArray();
    }

    internal static void Restore(string root, IEnumerable<string?> selected)
    {
        var missing = selected.OfType<string>().Where(file => !File.Exists(AudioLibrary.ManagedPath(root,file))).ToHashSet();
        if (missing.Count == 0) return;
        foreach (var cue in All.Where(c => missing.Contains(c.Clip.File))) cue.Prepare(root);
    }

    internal AudioClip Prepare(string root)
    {
        var clip = Clip with { Name = Clip.Name + " · " + Voice };
        if (!File.Exists(AudioLibrary.ManagedPath(root,clip.File)))
        {
            using var stream = Open(Resource);
            if (AudioLibrary.Import(root,stream,Clip.Name+".mp3",null).File != clip.File)
                throw new IOException("Could not prepare the built-in alert.");
        }
        return clip;
    }
}
