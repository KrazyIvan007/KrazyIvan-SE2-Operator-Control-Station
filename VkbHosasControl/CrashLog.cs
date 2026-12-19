using System.IO;
using System.Runtime.InteropServices;

namespace VkbHosasControl;

internal static class CrashLog
{
    private static int written;

    internal static string? Record(Exception error)
    {
        if (Interlocked.CompareExchange(ref written,1,0)!=0) return null;
        try
        {
            var documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolderOption.Create);
            if (string.IsNullOrWhiteSpace(documents)) return null;
            return Write(Path.Combine(documents,"SE2 Controls","Crash Logs"),error);
        }
        catch (Exception)
        {
            // A denied or unavailable Documents folder must never replace the original exception.
            Interlocked.Exchange(ref written,0);
            return null;
        }
    }

    internal static string Write(string folder,Exception error)
    {
        Directory.CreateDirectory(folder);
        var time=DateTimeOffset.Now;
        var path=Path.Combine(folder,$"Crash-{time:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.txt");
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        using var writer=new StreamWriter(file);
        writer.WriteLine($"KrazyIvan's SE2 Controls {typeof(App).Assembly.GetName().Version?.ToString(3)}");
        writer.WriteLine($"Time: {time:O}");
        writer.WriteLine($"Windows: {RuntimeInformation.OSDescription}");
        writer.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
        writer.WriteLine();
        writer.WriteLine(error);
        return path;
    }
}
