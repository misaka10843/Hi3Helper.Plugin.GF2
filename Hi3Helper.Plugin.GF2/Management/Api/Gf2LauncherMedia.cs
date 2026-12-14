using System.Runtime.InteropServices.Marshalling;
using System.Security.Cryptography;
using System.Text;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Utility;
using Microsoft.Extensions.Logging;

namespace Hi3Helper.Plugin.GF2.Management.Api;

[GeneratedComClass]
public partial class Gf2LauncherMedia : LauncherApiMediaBase
{
    protected override HttpClient ApiResponseHttpClient { get; set; }
    private readonly string cacheRoot;
    private string[] backgrounds = [];

    public Gf2LauncherMedia() : this(new PluginHttpClientBuilder().AllowRedirections().SetTimeout(TimeSpan.FromSeconds(60)).Create()) { }

    public Gf2LauncherMedia(HttpClient client, string? cacheDirectory = null)
    {
        ApiResponseHttpClient = client;
        cacheRoot = cacheDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hi3Helper", "GF2", "Media");
    }

    protected override async Task<int> InitAsync(CancellationToken token)
    {
        LauncherConfig config = await new Gf2Api(ApiResponseHttpClient).GetConfigAsync(token);
        Task<string?> video = CacheOptionalAsync(Gf2Presentation.HomeVideo, token);
        Task<string?> image = CacheOptionalAsync(config.HeadPicture?.ImageUrl, token);
        await Task.WhenAll(video, image);
        backgrounds = new[] { await video, await image }.OfType<string>().ToArray();
        return 0;
    }

    private async Task<string?> CacheOptionalAsync(string? source, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        try { return await CacheAsync(source, token); }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        {
            SharedStatic.InstanceLogger.LogWarning("[GF2 Media] Optional background unavailable: {Url}: {Error}", source, ex.Message);
            return null;
        }
    }

    private async Task<string> CacheAsync(string source, CancellationToken token)
    {
        string url = Gf2Api.Https(source).AbsoluteUri;
        string extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".mp4"))
            throw new InvalidDataException("Unsupported launcher artwork format.");
        string filename = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + extension;
        string path = SafePaths.Resolve(cacheRoot, filename);
        Directory.CreateDirectory(cacheRoot);
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            string temporary = SafePaths.Resolve(cacheRoot, filename + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using HttpResponseMessage response = await ApiResponseHttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                long maximumSize = (extension == ".mp4" ? 128L : 20L) * 1024 * 1024;
                if (response.Content.Headers.ContentLength > maximumSize) throw new InvalidDataException("Launcher artwork exceeds the cache limit.");
                await using (Stream input = await response.Content.ReadAsStreamAsync(token))
                await using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                {
                    byte[] buffer = new byte[65536];
                    int read;
                    while ((read = await input.ReadAsync(buffer, token)) != 0)
                    {
                        if (output.Length + read > maximumSize) throw new InvalidDataException("Launcher artwork exceeds the cache limit.");
                        await output.WriteAsync(buffer.AsMemory(0, read), token);
                    }
                    if (output.Length == 0) throw new InvalidDataException("Empty launcher artwork.");
                    if (response.Content.Headers.ContentLength is long expected && output.Length != expected)
                        throw new IOException("Incomplete launcher artwork download.");
                }
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        return path;
    }

    public override void GetBackgroundFlag(out LauncherBackgroundFlag result)
        => result = backgrounds.Aggregate(LauncherBackgroundFlag.None, (flags, path) => flags | LauncherBackgroundFlag.IsSourceFile
            | (Path.GetExtension(path) == ".mp4" ? LauncherBackgroundFlag.TypeIsVideo : LauncherBackgroundFlag.TypeIsImage));
    public override void GetLogoFlag(out LauncherBackgroundFlag result) => result = LauncherBackgroundFlag.None;

    public override void GetBackgroundEntries(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    {
        if (backgrounds.Length == 0) { Empty(out handle, out count, out isDisposable, out isAllocated); return; }
        PluginDisposableMemory<LauncherPathEntry> memory = PluginDisposableMemory<LauncherPathEntry>.Alloc(backgrounds.Length);
        for (int i = 0; i < backgrounds.Length; i++) memory[i].Write(backgrounds[i], Span<byte>.Empty);
        handle = memory.AsSafePointer(); count = backgrounds.Length; isDisposable = isAllocated = true;
    }

    public override void GetLogoOverlayEntries(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
        => Empty(out handle, out count, out isDisposable, out isAllocated);

    private static void Empty(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    { handle = 0; count = 0; isDisposable = isAllocated = false; }
}
