using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

using Hi3Helper.GF2.Core.Api;

namespace Hi3Helper.GF2.Core.Utils;

public sealed class Transfers(HttpClient http, Func<int, CancellationToken, ValueTask>? throttle = null)
{
    public static long GetResumeOffset(Uri url, string destination, long size, string? md5)
    {
        string part = SafePaths.Resolve(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + ".part");
        string identity = SafePaths.Resolve(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + ".part.identity");
        if (!File.Exists(part) || !File.Exists(identity) || File.ReadAllText(identity) != url.AbsoluteUri + "\n" + size + "\n" + md5) return 0;
        long length = new FileInfo(part).Length;
        return length <= size ? length : 0;
    }

    public static async Task<bool> MatchesAsync(string path, long size, string md5, CancellationToken token)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != size) return false;
        await using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(await MD5.HashDataAsync(stream, token)).Equals(md5, StringComparison.OrdinalIgnoreCase);
    }

    public async Task DownloadAsync(Uri url, string destination, long size, string? md5, Action<long>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (md5 != null && await MatchesAsync(destination, size, md5, token)) return;
        string partial = SafePaths.Resolve(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + ".part");
        string identity = url.AbsoluteUri + "\n" + size + "\n" + md5;
        string identityPath = SafePaths.Resolve(Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + ".part.identity");
        if (!File.Exists(identityPath) || await File.ReadAllTextAsync(identityPath, token) != identity)
        {
            if (File.Exists(partial)) File.Delete(partial);
            await File.WriteAllTextAsync(identityPath, identity, token);
        }
        for (int attempt = 0; attempt < 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            long offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            if (offset > size) { File.Delete(partial); offset = 0; }
            long available = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(destination))!).AvailableFreeSpace;
            if (available < size - offset) throw new IOException("Insufficient disk space for the remaining download.");
            try
            {
                if (size == 0 && !File.Exists(partial)) await File.WriteAllBytesAsync(partial, [], token);
                if (offset < size)
                {
                    using HttpRequestMessage request = new(HttpMethod.Get, url);
                    if (offset > 0) request.Headers.Range = new RangeHeaderValue(offset, null);
                    using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    response.EnsureSuccessStatusCode();
                    if (response.StatusCode == HttpStatusCode.PartialContent)
                    {
                        ContentRangeHeaderValue? range = response.Content.Headers.ContentRange;
                        if (range?.From != offset || range.Length != size || range.To != size - 1)
                            throw new InvalidDataException("Unexpected CDN range response.");
                    }
                    else if (response.StatusCode == HttpStatusCode.OK) offset = 0;
                    else throw new InvalidDataException("Unexpected CDN response status.");
                    if (response.Content.Headers.ContentLength is long length && length != size - offset)
                        throw new InvalidDataException("CDN length differs from manifest.");
                    progress?.Invoke(offset);
                    await using Stream input = await response.Content.ReadAsStreamAsync(token);
                    await using FileStream output = new(partial, offset == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.None, 131072, true);
                    byte[] buffer = new byte[131072];
                    long written = offset;
                    int read;
                    while ((read = await input.ReadAsync(buffer, token)) != 0)
                    {
                        written = checked(written + read);
                        if (written > size) throw new InvalidDataException("CDN sent excess data.");
                        await output.WriteAsync(buffer.AsMemory(0, read), token);
                        if (throttle != null) await throttle(read, token);
                        progress?.Invoke(written);
                    }
                }
                if (new FileInfo(partial).Length != size) throw new IOException("Incomplete download.");
                if (md5 != null && !await MatchesAsync(partial, size, md5, token))
                {
                    File.Delete(partial);
                    throw new InvalidDataException("Resource MD5 mismatch.");
                }
                File.Move(partial, destination, true);
                File.Delete(identityPath);
                return;
            }
            catch (Exception ex) when (attempt < 2 && ex is IOException or HttpRequestException)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), token);
            }
        }
        throw new IOException("Download failed after retries.");
    }
}
