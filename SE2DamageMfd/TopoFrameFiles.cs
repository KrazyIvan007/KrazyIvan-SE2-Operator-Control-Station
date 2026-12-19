using System.IO;

namespace Ocs.Telemetry;

// The desktop and the game share this naming and handoff protocol. Each slot
// contains a complete frame. Older readers still see the normal primary file.
internal static class TopoFrameFiles
{
    internal static string Alternate(string primary) => Path.ChangeExtension(primary, "alternate.json");

    private static bool Contended(Exception error) => error is UnauthorizedAccessException ||
        error is IOException && (error.HResult & 0xffff) is 5 or 32 or 33;

    // Called only by the single background Topo writer. A reader may briefly
    // pin either the previous frame or its temporary name on Windows.
    internal static void Publish(string primary, byte[] frame)
    {
        var id = Environment.ProcessId;
        string path = primary;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                string temp = path + "." + id + ".tmp";
                File.WriteAllBytes(temp, frame);
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < 3 && Contended(e))
            {
                path = path == primary ? Alternate(primary) : primary;
                if (attempt == 1) Thread.Sleep(2);
            }
        }
    }
}
