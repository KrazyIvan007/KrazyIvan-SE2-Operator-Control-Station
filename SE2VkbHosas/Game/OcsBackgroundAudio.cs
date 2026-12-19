using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using Keen.VRage.Core.Platform;
using SE2Core;

namespace SE2VkbHosas.Game;

[FeatureDeclarations]
internal static class OcsBackgroundAudio
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "SE2OperatorControlStation");
    private static uint cachedProcess;
    private static bool cachedEnabled;
    private static long nextCheck;

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    public static void Declare() => Feature.Define("OCS-only background audio", feature =>
        feature.Transpiler("Keen.VRage.Audio.EngineComponents.AudioEngineComponent", "AudioManagerTick",
            typeof(OcsBackgroundAudio), nameof(PatchAudioFocus)));

    private static IEnumerable<CodeInstruction> PatchAudioFocus(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo original = typeof(IPlatformWindow).GetProperty(nameof(IPlatformWindow.IsActive))!.GetMethod!;
        MethodInfo replacement = typeof(OcsBackgroundAudio).GetMethod(nameof(AudioFocus),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var body = instructions.ToList();
        var reads = body.Where(instruction => instruction.Calls(original)).ToArray();
        if (reads.Length != 2)
        {
            Log.Write("OCS background audio skipped because the native focus checks changed.");
            return body;
        }
        foreach (var read in reads)
        {
            read.opcode = OpCodes.Call;
            read.operand = replacement;
        }
        return body;
    }

    private static bool AudioFocus(IPlatformWindow window)
    {
        if (window.IsActive) return true;
        nint foreground = GetForegroundWindow();
        if (foreground == 0 || GetWindowThreadProcessId(foreground, out uint processId) == 0 ||
            processId == 0 || processId == Environment.ProcessId) return false;
        long now = Environment.TickCount64;
        if (processId == cachedProcess && now < nextCheck) return cachedEnabled;
        cachedProcess = processId;
        nextCheck = now + 400;
        cachedEnabled = false;
        if (!File.Exists(Path.Combine(Folder, $"ocs-audio-{processId}.enabled"))) return false;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return cachedEnabled = process.ProcessName.Equals("KrazyIvan.SE2Controls", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
