using System.Text;
using System.Text.Json;
using Keen.VRage.Core;
using Keen.VRage.Core.EngineComponents;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Serialization;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2DamageMfd.Game;

internal static class NativeControlUpdates
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2");
    private static readonly string Queue = Path.Combine(Root, "VkbHosas", "native-keybinds-pending.json");
    private static readonly string Receipt = Path.Combine(Root, "VkbHosas", "native-keybinds-applied.txt");
    private static readonly string Controls = Path.Combine(Root, "AppData", "EngineOptions", "CustomizedControlsOptionsPart");
    private sealed record Request(string? Original, string Updated, string? Id);
    private static string? lastAttempt;
    private static string? pendingVerification;
    private static CustomizedControlsOptionsPart.ActionControlEntry[]? expected;
    private static long expires;

    internal static void Tick(long now)
    {
        try
        {
            if (!File.Exists(Queue)) { pendingVerification = null; expected = null; return; }
            var request = JsonSerializer.Deserialize<Request>(File.ReadAllText(Queue));
            if (!Guid.TryParse(request?.Id, out _) || request == null) return;
            if (request.Id == pendingVerification)
            {
                if (File.Exists(Controls) && expected != null && SameEntries(Read(File.ReadAllText(Controls)), expected))
                {
                    string temporary = Receipt + "." + Environment.ProcessId + ".tmp";
                    File.WriteAllText(temporary, request.Id);
                    File.Move(temporary, Receipt, overwrite: true);
                    pendingVerification = null;
                    expected = null;
                    Log.Write("Native keybinds updated in game and verified on disk.");
                }
                else if (now >= expires)
                {
                    pendingVerification = null;
                    expected = null;
                    Log.Write("Native keybinds changed in memory, but SE2 did not confirm the file write.");
                }
                return;
            }
            if (request.Id == lastAttempt) return;
            var engine = Singleton<VRageCore>.Instance.Engine;
            var part = engine.TryGet<EngineOptionsStorageEngineComponent>()?.TryGetPart<CustomizedControlsOptionsPart>();
            if (part == null) return;
            lastAttempt = request.Id;
            var incoming = Read(request.Updated);
            var current = part.CustomizedControls;
            if (!SameEntries(current, incoming))
            {
                var original = request.Original == null ? [] : Read(request.Original);
                if (!SameEntries(current, original))
                {
                    Log.Write("Native keybinds changed since OCS opened the editor. The queued changes were left intact.");
                    return;
                }
                // This is the same observable collection the native options editor updates.
                // Its change notifications rebuild SE2's active mappings and schedule persistence.
                for (int index = current.Count - 1; index >= 0; index--)
                {
                    var match = Array.FindIndex(incoming, entry => entry.Action == current[index].Action);
                    if (match < 0) current.RemoveAt(index);
                    else if (!SameControl(current[index].PrimaryControl, incoming[match].PrimaryControl) ||
                             !SameControl(current[index].SecondaryControl, incoming[match].SecondaryControl))
                        current[index] = incoming[match];
                }
                foreach (var entry in incoming)
                    if (!current.Any(value => value.Action == entry.Action)) current.Add(entry);
            }
            expected = incoming;
            pendingVerification = request.Id;
            expires = now + 15000;
            Log.Write("Native keybinds applied through SE2's active controls collection.");
        }
        catch (IOException) when (pendingVerification != null && now < expires)
        {
            // The game's asynchronous save may briefly hold the options file open.
        }
        catch (Exception error)
        {
            Log.Write($"Native keybinds: {error.GetType().Name}: {error.Message}");
            pendingVerification = null;
            expected = null;
        }
    }

    private static CustomizedControlsOptionsPart.ActionControlEntry[] Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        using var context = new SerializationContext(stream, "CustomizedControlsOptionsPart");
        return SerializationHelper.DeserializeAbstract<IOptionsPart>(context, SerializerFormat.Json)
            is CustomizedControlsOptionsPart part
            ? part.CustomizedControls.ToArray()
            : throw new InvalidDataException("The native controls file has an unexpected type.");
    }

    private static bool SameEntries(IEnumerable<CustomizedControlsOptionsPart.ActionControlEntry> left,
        CustomizedControlsOptionsPart.ActionControlEntry[] right)
    {
        var entries = left.ToArray();
        return entries.Length == right.Length && entries.All(entry => right.Any(other =>
            entry.Action == other.Action && SameControl(entry.PrimaryControl, other.PrimaryControl) &&
            SameControl(entry.SecondaryControl, other.SecondaryControl)));
    }

    private static bool SameControl(InputControl? left, InputControl? right) =>
        left == null ? right == null : right != null && left.IsEquivalentTo(right);
}
