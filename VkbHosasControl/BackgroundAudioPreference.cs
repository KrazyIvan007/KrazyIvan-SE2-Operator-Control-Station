using System.IO;
using System.Text.Json.Nodes;

namespace VkbHosasControl;

public partial class MainWindow
{
    private bool BackgroundAudioEnabled => preferences["OcsBackgroundAudio"] is JsonValue value &&
        value.TryGetValue<bool>(out var enabled) && enabled;

    private static bool SetBackgroundAudio(bool enabled)
    {
        string folder = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");
        string marker = Path.Combine(folder, $"ocs-audio-{Environment.ProcessId}.enabled");
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(marker, "");
            }
            else if (File.Exists(marker)) File.Delete(marker);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
