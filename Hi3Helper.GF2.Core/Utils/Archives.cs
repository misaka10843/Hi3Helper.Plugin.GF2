using System.IO.Compression;
using System.Security.Cryptography;

using Hi3Helper.GF2.Core.Api;

namespace Hi3Helper.GF2.Core.Utils;

public static class Archives
{
    public static long GetExpandedSize(string archive)
    {
        using ZipArchive zip = ZipFile.OpenRead(archive);
        long size = 0;
        foreach (ZipArchiveEntry entry in zip.Entries) size = checked(size + entry.Length);
        return size;
    }

    public static async Task<Dictionary<string, string>> ExtractAsync(string archive, string target, CancellationToken token,
        Action<long, long>? progress = null)
    {
        using ZipArchive zip = ZipFile.OpenRead(archive);
        Dictionary<string, string> hashes = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName.TrimEnd('/');
            _ = SafePaths.Resolve(target, name);
            if (!names.Add(name)) throw new InvalidDataException("Duplicate ZIP path.");
            if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw new InvalidDataException("ZIP symlink rejected.");
            if (entry.Length < 0) throw new InvalidDataException("Invalid archive length.");
        }
        long expandedSize = 0;
        foreach (ZipArchiveEntry entry in zip.Entries) expandedSize = checked(expandedSize + entry.Length);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!).AvailableFreeSpace < expandedSize)
            throw new IOException("Insufficient disk space to stage the extracted archive.");
        long extracted = 0;
        progress?.Invoke(0, expandedSize);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = entry.FullName.TrimEnd('/');
            string output = SafePaths.Resolve(target, name);
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(output); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            string partial = SafePaths.Resolve(target, name + ".extracting");
            try
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                uint crc = uint.MaxValue;
                long length = 0;
                await using (Stream input = entry.Open())
                await using (FileStream destination = new(partial, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
                {
                    byte[] buffer = new byte[131072];
                    int read;
                    while ((read = await input.ReadAsync(buffer, token)) != 0)
                    {
                        length += read;
                        if (length > entry.Length) throw new InvalidDataException("ZIP length mismatch.");
                        hash.AppendData(buffer, 0, read);
                        crc = UpdateCrc32(crc, buffer.AsSpan(0, read));
                        await destination.WriteAsync(buffer.AsMemory(0, read), token);
                        extracted += read;
                        progress?.Invoke(extracted, expandedSize);
                    }
                }
                if (length != entry.Length || ~crc != entry.Crc32) throw new InvalidDataException("ZIP CRC32 mismatch.");
                File.Move(partial, output, true);
                hashes.Add(name, Convert.ToHexString(hash.GetHashAndReset()));
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }
        return hashes;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int i = 0; i < 8; i++) c = (c >> 1) ^ ((c & 1) != 0 ? 0xedb88320u : 0);
        return c;
    }).ToArray();

    public static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes) crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 255];
        return crc;
    }

    public static async Task<bool> VerifyExtractedAsync(string root, IReadOnlyDictionary<string, string> hashes, CancellationToken token,
        Action<int, int>? progress = null)
    {
        if (hashes.Count == 0) return false;
        int checkedFiles = 0;
        progress?.Invoke(0, hashes.Count);
        foreach ((string relative, string expected) in hashes)
        {
            string full = SafePaths.Resolve(root, relative);
            if (!File.Exists(full)) return false;
            await using FileStream stream = File.OpenRead(full);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(expected, StringComparison.OrdinalIgnoreCase)) return false;
            progress?.Invoke(++checkedFiles, hashes.Count);
        }
        return true;
    }
}
