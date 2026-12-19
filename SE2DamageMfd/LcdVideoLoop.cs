using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ocs.Lcd;

// A world stores one ordinary LCD image (the first frame). Only OCS resolves
// the content-addressed sidecar. Its contents cannot name arbitrary files.
internal sealed record LcdVideoLoop(int Rate, string[] Frames)
{
    internal static readonly int[] Rates = [2, 4, 6, 12, 24];

    internal bool Valid => Rates.Contains(Rate) && Frames is { Length: >= 2 and <= 96 } &&
        Frames.Length <= Rate * 4 && Frames.All(f => Guid.TryParseExact(f, "N", out var id) && id.ToString("N") == f);

    private byte[] Data => Encoding.ASCII.GetBytes("OCS1\n" + Rate + "\n" + string.Join("\n", Frames));
    internal Guid Id => new(SHA256.HashData(Data).AsSpan(0, 16));

    internal static LcdVideoLoop? Load(string directory, Guid poster)
    {
        string file = Path.Combine(directory, $"{poster:N}.ocsv");
        if (!File.Exists(file)) return null;
        using var input = File.OpenRead(file);
        if (input.Length is < 72 or > 3200) return null;
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        string[] fields = Encoding.ASCII.GetString(bytes).Split('\n');
        if (fields.Length < 4 || fields[0] != "OCS1" || !int.TryParse(fields[1], out int rate)) return null;
        var loop = new LcdVideoLoop(rate, fields[2..]);
        return loop.Valid && loop.Id == poster ? loop : null;
    }

    internal void Save(string directory)
    {
        if (!Valid) throw new InvalidDataException("Invalid LCD loop.");
        string name = Path.Combine(directory, Id.ToString("N"));
        string first = Path.Combine(directory, "Frames", Frames[0] + ".dds");
        WriteOnce(name + ".ocsv", output => output.Write(Data));
        WriteOnce(name + ".dds", output =>
        {
            using var frame = File.OpenRead(first);
            frame.CopyTo(output);
        });
    }

    internal static void WriteOnce(string file, Action<Stream> write)
    {
        if (File.Exists(file)) return;
        string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = File.Open(staging, FileMode.CreateNew, FileAccess.Write)) write(output);
            try { File.Move(staging, file); }
            catch (IOException) when (File.Exists(file)) { }
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
