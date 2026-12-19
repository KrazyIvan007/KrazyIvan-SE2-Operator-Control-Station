using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VkbHosasControl;

internal static class MfdStreamRate
{
    internal const int MinimumHz = 5, DefaultHz = 20, MaximumHz = 60;
    internal static string RangeLabel => $"{MinimumHz}–{MaximumHz} Hz, default {DefaultHz} Hz.";
    internal static int Clamp(int hz) => Math.Clamp(hz, MinimumHz, MaximumHz);
    internal static int FromPercent(int percent) =>
        MinimumHz + ((MaximumHz - MinimumHz) * Math.Clamp(percent, 0, 100) + 50) / 100;
}

internal sealed record StreamRateEstimate(int Percent, string Hardware, string Reason)
{
    internal int Hertz => MfdStreamRate.FromPercent(Percent);

    // SE2's minimum and recommended desktop components are the 33% and 67% anchors.
    // https://store.steampowered.com/app/1133870/Space_Engineers_2/
    // Intermediate steps and the high end are OCS estimates. Never offset a weak
    // component with a stronger one or use current load, free memory or frame time.
    internal static StreamRateEstimate Estimate(string processor, int cores, int mhz, int ramGB, string[] adapters)
    {
        var gpu = adapters.Select(name => (Name: name, Score: GraphicsScore(name)))
            .OrderByDescending(item => item.Score).FirstOrDefault();
        var hardware = $"{processor} · {cores} cores · {mhz / 1000d:0.0} GHz · {ramGB} GB RAM\n{gpu.Name ?? "GPU unavailable"}";
        if (cores is > 0 and < 4 || mhz is > 0 and < 3000 || ramGB is > 0 and < 16 || gpu.Score == 0)
            return new(0, hardware, "Below the estimated SE2 minimum");
        if (cores <= 0 || mhz <= 0 || ramGB <= 0 || gpu.Score == null)
            return new(0, hardware, "Hardware unrecognized. Conservative minimum");

        int cpu = cores >= 12 || (cores >= 8 && mhz >= 4000) ? 100
            : cores >= 8 && mhz >= 3800 ? 83
            : cores >= 8 && mhz >= 3600 ? 67
            : cores >= 6 ? 50 : 33;
        int memory = ramGB >= 32 ? 100 : ramGB >= 24 ? 83 : 67;
        int score = Math.Min(Math.Min(cpu, memory), gpu.Score.Value);
        return new(score, hardware, score switch
        {
            33 => "SE2 minimum class", 67 => "SE2 recommended class",
            100 => "High-end PC", _ => "Hardware estimate"
        });
    }

    // Windows display names do not include shader throughput. Use broad families
    // relative to Keen's examples. Ignore virtual and USB adapters on multi-GPU PCs.
    private static int? GraphicsScore(string name)
    {
        string model = name.ToUpperInvariant().Replace(" ", "").Replace("(TM)", "");
        bool Is(string pattern) => Regex.IsMatch(model, pattern, RegexOptions.CultureInvariant);
        int? score =
            Is(@"RTX(40[89]0|50[789]0)|RX(7900|9070)") ? 100 :
            Is(@"RTX(3090|4070|5060TI)|RX(69[05]0|7800)") ? 83 :
            Is(@"RTX(2080TI|30[78]0|4060TI|5060)|RX(6800|7700|9060)") ? 67 :
            Is(@"RTX(20[78]0|3060|4060|5050)|RX(5700|6[67]\d0|7600)|ARC.*(A7[57]0|B5[78]0)|GTX1080") ? 50 :
            Is(@"GTX(10[67]0|1660)|RTX(2060|3050)|RX(5[89]0|5600)|ARC.*A580") ? 33 :
            Is(@"GTX(1050|16[35]0)|GT(710|730|1030)|RX(5[56]0|5500|6400|6500)|UHDGRAPHICS") ? 0 : null;
        if (score > 33 && (model.Contains("LAPTOP") || model.Contains("MAX-Q"))) score -= 17;
        return score;
    }

    internal static StreamRateEstimate Detect()
    {
        using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var name = (cpu?.GetValue("ProcessorNameString") as string)?.Trim() ?? "CPU unavailable";
        int nominal = cpu?.GetValue("~MHz") is int mhz ? (mhz + 50) / 100 * 100 : 0;
        return Estimate(name, PhysicalCores(), nominal, InstalledRam(), WindowMonitors.GraphicsAdapters().ToArray());
    }

    private static int PhysicalCores()
    {
        // RelationProcessorCore returns one variable-size record per physical core.
        uint size = 0;
        GetLogicalProcessorInformationEx(0, null, ref size);
        if (size is 0 or > 1048576) return 0;
        var records = new byte[size];
        if (!GetLogicalProcessorInformationEx(0, records, ref size)) return 0;
        int count = 0;
        for (int offset = 0; offset + 8 <= size; count++)
        {
            int length = BitConverter.ToInt32(records, offset + 4);
            if (length < 8 || length > size - offset) return 0;
            offset += length;
        }
        return count;
    }

    private static int InstalledRam()
    {
        if (GetPhysicallyInstalledSystemMemory(out ulong kb) && kb > 0) return (int)(kb >> 20);
        // SMBIOS access can be restricted. Round total usable RAM for firmware reservations.
        var state = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref state) ? (int)Math.Round(state.PhysicalBytes / 1073741824d) : 0;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct MemoryStatus
    {
        internal uint Length, Load;
        internal ulong PhysicalBytes;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, [Out] byte[]? buffer, ref uint size);
    [DllImport("kernel32.dll")]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);
    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus state);
}
