using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace VkbHosasControl;

internal static class SteamShortcuts
{
    private const string AppName = "KrazyIvan's SE2 Controls";
    internal sealed record Account(string Label,string ConfigFile);

    public static Account[] Accounts()
    {
        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
        string? registered = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            registered = key?.GetValue("SteamPath") as string;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException) { }
        var root = new[]{registered,standard}.FirstOrDefault(path => path != null && Directory.Exists(Path.Combine(path,"userdata")));
        if (root == null) return [];
        return Directory.EnumerateDirectories(Path.Combine(root,"userdata"))
            .Where(path => uint.TryParse(Path.GetFileName(path),out var id) && id != 0 && Directory.Exists(Path.Combine(path,"config")))
            .Select(path => new Account($"Steam account {Path.GetFileName(path)}",Path.Combine(path,"config","shortcuts.vdf")))
            .OrderBy(account => account.Label).ToArray();
    }

    public static string Change(Account account,bool add)
    {
        EnsureSteamClosed();
        var path = account.ConfigFile;
        var original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Could not find the app executable.");
        if (!Path.GetFileName(executable).Equals("KrazyIvan.SE2Controls.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Open KrazyIvan.SE2Controls.exe directly to manage its Steam shortcut.");
        var updated = Edit(original ?? Empty(),executable,add);
        if (updated == null) return add ? "This app already has a Steam shortcut in that account." : "No shortcut for this app was found in that account.";

        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp,updated);
            EnsureSteamClosed();
            if (original == null) File.Move(temp,path);
            else
            {
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
                    throw new IOException("Steam shortcuts changed while editing. Try again after closing Steam.");
                File.Replace(temp,path,path + ".se2controls.bak");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return add ? "Shortcut added. Reopen Steam to see it." : "Shortcut removed. Reopen Steam to see the change.";
    }

    private static void EnsureSteamClosed()
    {
        var processes = Process.GetProcessesByName("steam");
        foreach (var process in processes) process.Dispose();
        if (processes.Length != 0) throw new InvalidOperationException("Steam is running. Choose Steam → Exit, then try again.");
    }

    internal static byte[] Empty() => [0,..Encoding.UTF8.GetBytes("shortcuts"),0,8,8];

    internal static byte[]? Edit(byte[] source,string executable,bool add)
    {
        using var input = new BinaryReader(new MemoryStream(source));
        if (input.ReadByte() != 0 || ReadString(input) != "shortcuts")
            throw new InvalidDataException("Steam's shortcuts file has an unknown header.");
        var entries = new List<(long Start,long End,string Key,bool Matches)>();
        long end;
        while (true)
        {
            var start = input.BaseStream.Position;
            var type = input.ReadByte();
            if (type == 8) { end = start; break; }
            if (type != 0) throw new InvalidDataException("Steam's shortcuts file has an unknown entry.");
            var index = ReadString(input);
            var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            ReadObject(input,fields,0);
            var matches = fields.GetValueOrDefault("AppName") == AppName
                && string.Equals(fields.GetValueOrDefault("Exe")?.Trim('"'),executable,StringComparison.OrdinalIgnoreCase);
            entries.Add((start,input.BaseStream.Position,index,matches));
        }
        if ((input.BaseStream.Position < source.Length && input.ReadByte() != 8) || input.BaseStream.Position != source.Length)
            throw new InvalidDataException("Steam's shortcuts file has an unknown ending.");
        if (entries.Any(item => item.Matches) == add) return null;
        using var output = new MemoryStream();
        var bodyStart = entries.Count == 0 ? end : entries[0].Start;
        output.Write(source.AsSpan(0,(int)bodyStart));
        foreach (var entry in entries.Where(item => !item.Matches))
            output.Write(source.AsSpan((int)entry.Start,(int)(entry.End - entry.Start)));
        if (add)
        {
            using var writer = new BinaryWriter(output,Encoding.UTF8,true);
            var usedKeys = entries.Select(entry => entry.Key).ToHashSet();
            var index = 0;
            while (usedKeys.Contains(index.ToString(System.Globalization.CultureInfo.InvariantCulture))) index++;
            WriteShortcut(writer,index,executable);
        }
        output.Write(source.AsSpan((int)end));
        return output.ToArray();
    }

    private static void ReadObject(BinaryReader reader,Dictionary<string,string>? fields,int depth)
    {
        if (depth > 12) throw new InvalidDataException("Steam's shortcuts file is nested too deeply.");
        while (true)
        {
            var type = reader.ReadByte();
            if (type == 8) return;
            var key = ReadString(reader);
            switch (type)
            {
                case 0: ReadObject(reader,null,depth+1); break;
                case 1:
                    var value = ReadString(reader);
                    if (fields != null) fields[key] = value;
                    break;
                case 2 or 3 or 4 or 6: reader.ReadUInt32(); break;
                case 7 or 10: reader.ReadUInt64(); break;
                default: throw new InvalidDataException($"Steam's shortcuts file uses an unsupported field type ({type}).");
            }
        }
    }

    private static string ReadString(BinaryReader reader)
    {
        using var text = new MemoryStream();
        byte next;
        while ((next = reader.ReadByte()) != 0) text.WriteByte(next);
        return Encoding.UTF8.GetString(text.ToArray());
    }

    private static void WriteShortcut(BinaryWriter writer,int index,string executable)
    {
        void Text(string text) { writer.Write(Encoding.UTF8.GetBytes(text)); writer.Write((byte)0); }
        void Key(byte type,string name) { writer.Write(type); Text(name); }
        void String(string name,string value) { Key(1,name); Text(value); }
        void Number(string name,uint value) { Key(2,name); writer.Write(value); }
        var quoted = '"' + executable + '"';
        Key(0,index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Number("appid",ShortcutId(quoted + AppName));
        String("AppName",AppName);
        String("Exe",quoted);
        String("StartDir",'"' + Path.GetDirectoryName(executable) + '"');
        String("icon",executable);
        String("ShortcutPath","");
        String("LaunchOptions","");
        Number("IsHidden",0);
        Number("AllowDesktopConfig",1);
        Number("AllowOverlay",1);
        Number("OpenVR",0);
        Number("Devkit",0);
        String("DevkitGameID","");
        Number("DevkitOverrideAppID",0);
        Number("LastPlayTime",0);
        String("FlatpakAppID","");
        Key(0,"tags");
        writer.Write((byte)8);
        writer.Write((byte)8);
    }

    private static uint ShortcutId(string identity)
    {
        uint crc = uint.MaxValue;
        foreach (var value in Encoding.UTF8.GetBytes(identity))
        {
            crc ^= value;
            for (var bit=0; bit<8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320u;
        }
        return ~crc | 0x80000000u;
    }
}
