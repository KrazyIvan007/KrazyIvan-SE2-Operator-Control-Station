using System.IO;
using System.Runtime.InteropServices;

namespace VkbHosasControl;

internal sealed class DesktopShortcut
{
    private const string Name = "KrazyIvan's SE2 Controls";
    internal enum State { Missing, Registered, NameInUse }

    internal static DesktopShortcut ForCurrentUser()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktop))
            throw new InvalidOperationException("Windows could not locate your desktop folder.");
        return new DesktopShortcut(desktop, Environment.ProcessPath
            ?? throw new InvalidOperationException("Windows could not locate the SE2 Controls executable."));
    }

    private readonly string path;
    private readonly string target;

    internal DesktopShortcut(string directory,string target)
    {
        path = Path.Combine(directory,Name + ".lnk");
        this.target = target;
    }

    internal State Status()
    {
        if (!File.Exists(path)) return State.Missing;
        return WithLink<State>(path, link =>
            string.Equals((string)link.TargetPath,target,StringComparison.OrdinalIgnoreCase)
                ? State.Registered : State.NameInUse);
    }

    internal void Add()
    {
        var state = Status();
        if (state == State.Registered) return;
        if (state == State.NameInUse)
            throw new InvalidOperationException("A different shortcut already uses this name on your desktop.");

        var temporary = Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid() + ".lnk");
        try
        {
            WithLink(temporary,link =>
            {
                link.TargetPath = target;
                link.WorkingDirectory = Path.GetDirectoryName(target);
                link.Description = Name;
                link.IconLocation = target + ",0";
                link.Save();
                return true;
            });
            File.Move(temporary,path);
        }
        finally { File.Delete(temporary); }
    }

    internal void Remove()
    {
        if (Status() == State.Registered) File.Delete(path);
    }

    private static T WithLink<T>(string linkPath,Func<dynamic,T> action)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows shortcut support is unavailable.");
        var shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Windows shortcut support could not be opened.");
        object? link = null;
        try
        {
            link = ((dynamic)shell).CreateShortcut(linkPath);
            return action(link);
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
