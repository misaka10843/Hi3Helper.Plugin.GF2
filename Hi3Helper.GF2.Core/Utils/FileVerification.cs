using System.Buffers;
using System.Security.Cryptography;

namespace Hi3Helper.GF2.Core.Utils;

public sealed record VerificationFile(string Path, string Hash, long? Size, bool Md5);

public static class FileVerification
{
    public static async Task<IReadOnlyList<int>> VerifyAsync(IReadOnlyList<VerificationFile> files, CancellationToken token,
        Action<long, long, int, int>? progress = null)
    {
        long[] lengths = files.Select(x => x.Size ?? (File.Exists(x.Path) ? new FileInfo(x.Path).Length : 0)).ToArray();
        long total = lengths.Sum();
        long current = 0;
        int completed = 0;
        object gate = new();
        List<int> broken = [];
        progress?.Invoke(0, total, 0, files.Count);
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (index, cancellation) =>
            {
                VerificationFile file = files[index];
                long credited = 0;
                bool valid = false;
                void Report(long delta, bool finished = false)
                {
                    lock (gate)
                    {
                        long next = finished ? lengths[index] : Math.Min(lengths[index], credited + delta);
                        current += next - credited;
                        credited = next;
                        if (finished) completed++;
                        progress?.Invoke(current, total, completed, files.Count);
                    }
                }
                cancellation.ThrowIfCancellationRequested();
                if (File.Exists(file.Path))
                {
                    await using FileStream stream = new(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    if (file.Size == null || stream.Length == file.Size)
                    {
                        using IncrementalHash hash = IncrementalHash.CreateHash(file.Md5 ? HashAlgorithmName.MD5 : HashAlgorithmName.SHA256);
                        byte[] buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
                        try
                        {
                            int read;
                            while ((read = await stream.ReadAsync(buffer.AsMemory(0, 128 * 1024), cancellation)) != 0)
                            {
                                hash.AppendData(buffer, 0, read);
                                Report(read);
                            }
                        }
                        finally { ArrayPool<byte>.Shared.Return(buffer); }
                        valid = Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Hash, StringComparison.OrdinalIgnoreCase);
                    }
                }
                if (!valid) lock (gate) broken.Add(index);
                Report(0, true);
            });
        broken.Sort();
        return broken;
    }
}
