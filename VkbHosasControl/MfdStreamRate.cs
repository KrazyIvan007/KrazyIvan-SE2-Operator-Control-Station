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

internal readonly record struct StreamRateFactor(int? Percent, string? Basis)
{
    internal string Describe(string name) => Percent.HasValue
        ? $"{name}  {Percent}%  ·  {Basis}" : $"{name}  unknown  ·  {Basis ?? "No adapter detected"}";
}

internal sealed record StreamRateEstimate(string Hardware, StreamRateFactor Cpu, StreamRateFactor Ram, StreamRateFactor Gpu)
{
    private const int MinimumSpec = 33, RecommendedSpec = 67;
    internal int Percent => Math.Min(Cpu.Percent ?? 0, Math.Min(Ram.Percent ?? 0, Gpu.Percent ?? 0));
    internal int Hertz => MfdStreamRate.FromPercent(Percent);
    internal static string Scale => $"{MfdStreamRate.MinimumHz}–{MfdStreamRate.MaximumHz} Hz";
    private static string Reference(int percent) => $"{percent}%  ·  {MfdStreamRate.FromPercent(percent)} Hz";
    internal static string MinimumReference => Reference(MinimumSpec);
    internal static string RecommendedReference => Reference(RecommendedSpec);

    internal string Summary => $"Suggested rate  ·  {Hertz} Hz  ·  {Percent}% of the {Scale} range" +
        (Percent != 0 ? "" : Cpu.Percent == 0 || Ram.Percent == 0 || Gpu.Percent == 0
            ? "\nOne or more components fall below the minimum estimate."
            : "\nOCS couldn’t identify all three components, so it suggests the lowest rate.");

    internal string Breakdown => string.Join("\n", Cpu.Describe("CPU"), Ram.Describe("RAM"), Gpu.Describe("GPU"));

    internal string Comparison
    {
        get
        {
            if (Cpu.Percent == null || Ram.Percent == null || Gpu.Percent == null)
                return $"Missing information limits the suggestion to {Hertz} Hz. A full comparison is unavailable.";
            var factors = new List<string>();
            if (Cpu.Percent == Percent) factors.Add("CPU");
            if (Ram.Percent == Percent) factors.Add("RAM");
            if (Gpu.Percent == Percent) factors.Add("GPU");
            string source = factors.Count switch
            {
                3 => "All three estimates agree",
                2 => $"{factors[0]} and {factors[1]} set the rate",
                _ => $"{factors[0]} sets the rate"
            };
            int difference = Percent - MinimumSpec;
            if (difference == 0) return $"{source} at {Hertz} Hz, matching the minimum reference.";
            string direction = difference < 0 ? "below" : "above";
            return $"{source} at {Hertz} Hz. On the OCS scale, {Percent}% is {Math.Abs(difference)} percentage points {direction} the {MinimumSpec}% minimum reference.";
        }
    }

    // SE2's minimum and recommended desktop components are the 33% and 67% anchors.
    // https://store.steampowered.com/app/1133870/Space_Engineers_2/
    // Intermediate steps and the high end are OCS estimates. Never offset a weak
    // component with a stronger one or use current load, free memory or frame time.
    internal static StreamRateEstimate Estimate(string processor, int cores, int mhz, int ramGB, string[] adapters)
    {
        var gpu = adapters.Select(name => (Name: name, Score: GraphicsScore(name)))
            .OrderByDescending(item => item.Score.Percent).FirstOrDefault();
        var hardware = $"{processor} · {cores} cores · {mhz / 1000d:0.0} GHz · {ramGB} GB RAM\n{gpu.Name ?? "GPU unavailable"}";
        // Keep each rule and its explanation together so the panel shows the exact match.
        StreamRateFactor cpu = (cores, mhz) switch
        {
            (> 0 and < 4, _) => new(0, "Fewer than 4 cores"),
            (_, > 0 and < 3000) => new(0, "Clock speed below 3 GHz"),
            (<= 0, _) or (_, <= 0) => new(null, "Core count or clock speed unavailable"),
            (>= 12, _) => new(100, "12 or more cores at 3 GHz or higher"),
            (>= 8, >= 4000) => new(100, "8 or more cores at 4 GHz or higher"),
            (>= 8, >= 3800) => new(83, "8 or more cores at 3.8 GHz or higher"),
            (>= 8, >= 3600) => new(RecommendedSpec, "8 or more cores at 3.6 GHz or higher"),
            (>= 6, _) => new(50, "6 or more cores at 3 GHz or higher"),
            _ => new(MinimumSpec, "4 or more cores at 3 GHz or higher")
        };
        StreamRateFactor memory = ramGB switch
        {
            <= 0 => new(null, "Capacity unavailable"),
            < 16 => new(0, "Less than 16 GB"),
            < 24 => new(RecommendedSpec, "16–23 GB"),
            < 32 => new(83, "24–31 GB"),
            _ => new(100, "32 GB or more")
        };
        return new(hardware, cpu, memory, gpu.Score);
    }

    // Windows display names do not include shader throughput. Use broad families
    // relative to Keen's examples. Ignore virtual and USB adapters on multi-GPU PCs.
    private static StreamRateFactor GraphicsScore(string name)
    {
        string model = name.ToUpperInvariant().Replace(" ", "").Replace("(TM)", "");
        string family = "";
        bool Is(string pattern)
        {
            var match = Regex.Match(model, pattern, RegexOptions.CultureInvariant);
            if (match.Success) family = match.Value;
            return match.Success;
        }
        int? score =
            Is(@"RTX(40[89]0|50[789]0)|RX(7900|9070)") ? 100 :
            Is(@"RTX(3090|4070|5060TI)|RX(69[05]0|7800)") ? 83 :
            Is(@"RTX(2080TI|30[78]0|4060TI|5060)|RX(6800|7700|9060)") ? RecommendedSpec :
            Is(@"RTX(20[78]0|3060|4060|5050)|RX(5700|6[67]\d0|7600)|ARC.*(A7[57]0|B5[78]0)|GTX1080") ? 50 :
            Is(@"GTX(10[67]0|1660)|RTX(2060|3050)|RX(5[89]0|5600)|ARC.*A580") ? MinimumSpec :
            Is(@"GTX(1050|16[35]0)|GT(710|730|1030)|RX(5[56]0|5500|6400|6500)|UHDGRAPHICS") ? 0 : null;
        if (!score.HasValue) return new(null, "Unrecognized model");
        family = Regex.Replace(family, @"^(RTX|GTX|RX|GT|ARC|UHD)", "$1 ");
        if (score > MinimumSpec && (model.Contains("LAPTOP") || model.Contains("MAX-Q")))
            return new(score - 17, $"{family} family at {score}% minus 17 points for mobile graphics");
        return new(score, $"{family} family");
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
