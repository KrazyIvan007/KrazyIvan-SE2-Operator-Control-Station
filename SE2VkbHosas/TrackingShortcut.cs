using System.IO;

namespace SE2VkbHosas;

// The plugin and desktop must never race to rewrite bindings.json. Commit the
// keypress immediately in the profile's existing local namespace. The desktop
// also includes it in the portable profile on the next save.
internal static class TrackingShortcut
{
    private static string? FileFor(string? profile, string? root)
    {
        if (!Guid.TryParseExact(profile,"N",out var id)) return null;
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SpaceEngineers2","SE2OCS","Tracking");
        return Path.Combine(root,id.ToString("N")+".state");
    }

    internal static bool? Read(string? profile, bool configured, string? root = null)
    {
        if (FileFor(profile,root) is not { } file) return null;
        try
        {
            if (!File.Exists(file)) return null;
            string state = File.ReadAllText(file);
            if (state.Length != 2 || state[0] != (configured ? '1':'0')) return null;
            return state[1] switch { '1' => true, '0' => false, _ => null };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static bool Write(string? profile, bool configured, bool enabled, string? root = null)
    {
        if (FileFor(profile,root) is not { } file) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file+"."+Environment.ProcessId+".tmp";
        File.WriteAllText(temp,(configured ? "1":"0")+(enabled ? "1":"0"));
        File.Move(temp,file,true);
        return true;
    }
}
