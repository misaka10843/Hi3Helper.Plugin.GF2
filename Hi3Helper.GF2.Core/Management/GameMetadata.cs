using System.Security.Cryptography;
using System.Text;

using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Utils;

namespace Hi3Helper.GF2.Core.Management;

public static class GameMetadata
{
    public const string CacheRelative = "GF2_Exilium_Data/LocalCache/Data";
    public static Dictionary<string, string> Read(string root)
    {
        string path = SafePaths.Resolve(root, CacheRelative + "/GameConfig.cfg");
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (File.Exists(path))
            foreach (string line in File.ReadLines(path))
            {
                int colon = line.IndexOf(':');
                if (colon > 0) values[line[..colon]] = line[(colon + 1)..];
            }
        return values;
    }

    public static void Complete(string root, LauncherConfig config)
    {
        string channel = SafePaths.Resolve(root, CacheRelative + "/cl.bin");
        if (File.Exists(channel) && !File.ReadAllBytes(channel).AsSpan().SequenceEqual("gwpc"u8))
            throw new InvalidDataException("This preset supports the official gwpc channel only.");
        AtomicWrite(channel, "gwpc"u8.ToArray());
        Dictionary<string, string> values = Read(root);
        values["ClientVersion"] = config.ClientVersion;
        values["CacheResVersion"] = config.CacheVersion;
        values["DownloadedVoicePackKey"] = "7";
        string path = SafePaths.Resolve(root, CacheRelative + "/GameConfig.cfg");
        AtomicWrite(path, Encoding.UTF8.GetBytes(string.Join('\n', values.Select(x => x.Key + ":" + x.Value)) + "\n"));
    }

    public static void AtomicWrite(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = SafePaths.Resolve(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".new");
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, true);
    }

    public static string IndexName(string name)
        => Convert.ToBase64String(MD5.HashData(Encoding.UTF8.GetBytes(name))).Split('/').Last() + ".d";

    // GFF v0 filesystem: 20-byte header, 12-byte blocks, 256-byte UTF-8/XOR names,
    // and 4096-byte aligned payload clusters. A zero XOR key is valid.
    public static void WriteIndex(string path, IReadOnlyDictionary<string, byte[]> files)
    {
        const int capacity = 30720;
        if (files.Count is 0 or > capacity) throw new InvalidDataException("Invalid GFF entry count.");
        const int stringsOffset = 20 + 12 * capacity;
        const int dataOffset = (stringsOffset + 256 * capacity + 4095) / 4096 * 4096;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = SafePaths.Resolve(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".new");
        using (FileStream stream = new(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (BinaryWriter writer = new(stream, Encoding.UTF8, true))
        {
            writer.Write(new byte[] { 71, 70, 70, 0, 0, 0, 0, 0 });
            writer.Write(capacity); writer.Write(capacity); writer.Write(files.Count);
            long cursor = dataOffset;
            int i = 0;
            foreach ((string name, byte[] data) in files)
            {
                byte[] encoded = Encoding.UTF8.GetBytes(name);
                if (encoded.Length is 0 or > 255 || data.Length == 0) throw new InvalidDataException("Invalid GFF entry.");
                stream.Position = 20 + i * 12;
                writer.Write(i); writer.Write(checked((int)(cursor / 4096))); writer.Write(data.Length);
                stream.Position = stringsOffset + i * 256;
                writer.Write((byte)encoded.Length); writer.Write(encoded);
                stream.Position = cursor; writer.Write(data);
                cursor += (data.Length + 4095L) / 4096 * 4096;
                i++;
            }
            stream.SetLength(cursor);
            stream.Flush(true);
        }
        File.Move(temp, path, true);
    }
}
