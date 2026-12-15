using System.Net;
using System.Text;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Utility;
using Hi3Helper.Plugin.GF2;
using Hi3Helper.Plugin.GF2.Management;
using Hi3Helper.Plugin.GF2.Management.Api;
using Hi3Helper.Plugin.GF2.Management.PresetConfig;
using Hi3Helper.Plugin.GF2.Utils;
using Microsoft.Extensions.Logging;

int checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS: " + name); }
string root = Path.Combine(Path.GetTempPath(), "gf2-presentation-" + Guid.NewGuid().ToString("N"));
using (Gf2Diagnostics.Begin(root)) SharedStatic.InstanceLogger.LogInformation("GF2 local diagnostic flush probe");
string[] logFiles = Directory.GetFiles(Path.Combine(root, "_Hi3_GF2/logs"), "plugin-*.log");
Check(logFiles.Length == 1 && File.ReadAllText(logFiles[0]).Contains("GF2 local diagnostic flush probe"), "plugin diagnostics flush operation logs without requiring a host logger");
foreach (bool failVideo in new[] { false, true })
{
    using HttpClient client = new(new MediaHandler(failVideo));
    Gf2LauncherMedia media = new(client, Path.Combine(root, failVideo ? "fallback" : "both"));
    try
    {
        Guid token = Guid.NewGuid();
        media.InitAsync(in token, out nint initialization);
        Check(await initialization.AsTask<int>() == 0, "optional video failure does not fail media initialization");
        media.GetBackgroundFlag(out LauncherBackgroundFlag flags);
        media.GetBackgroundEntries(out nint handle, out int count, out bool disposable, out bool allocated);
        Check(count == (failVideo ? 1 : 2) && disposable && allocated, "video and static fallback are exposed as allocated ABI entries");
        CheckBackgrounds(handle, count, !failVideo);
        Check(flags.HasFlag(LauncherBackgroundFlag.IsSourceFile) && flags.HasFlag(LauncherBackgroundFlag.TypeIsImage)
            && flags.HasFlag(LauncherBackgroundFlag.TypeIsVideo) == !failVideo, "background flags match the available image/video formats");
    }
    finally { media.Dispose(); }
}
Gf2LauncherNews news = new();
news.GetSocialMediaEntries(out nint social, out int socialCount, out bool socialDisposable, out bool socialAllocated);
Check(socialCount == 7 && socialDisposable && socialAllocated, "CN sidebar contains seven official destinations");
CheckSocial(social, socialCount);
news.Dispose();
IReadOnlyList<Gf2Carousel> carousel = Gf2Api.ParseCarousel("""
{"code":0,"data":{"list":[{"LauncherUrl":"https://example.test/launcher.png","PicUrl":"https://example.test/website.png","JumpUrl":"https://example.test/news?id=1\\u0026typeId=4"}]}}
""");
Check(carousel[0].Image.EndsWith("launcher.png") && carousel[0].Url.EndsWith("id=1&typeId=4"), "carousel uses launcher artwork and decodes the official escaped query separator");

ManualClock clock = new();
List<InstallProgressState> stateChanges = [];
List<InstallProgress> snapshots = [];
void Record(in InstallProgress snapshot) => snapshots.Add(snapshot);
Gf2ProgressReporter reporter = new(Record, stateChanges.Add, clock);
reporter.Report(new("Download", 40, 100, 1, 3));
clock.Advance(100); reporter.Report(new("Download", 50, 100, 1, 3));
clock.Advance(200); reporter.Report(new("Download", 70, 100, 1, 3));
clock.Advance(300); reporter.Report(new("Download", 95, 100, 2, 3));
reporter.Report(new("Download", 100, 100, 3, 3));
Check(stateChanges.SequenceEqual(new[] { InstallProgressState.Download }), "download state is emitted once instead of resetting the host speed baseline");
Check(snapshots.Select(x => x.DownloadedBytes).SequenceEqual(new long[] { 40, 70, 95, 100 }), "progress is throttled to 300 ms while retaining the initial and final samples");
reporter.Report(new("VerifyInstalled", 0, 100, 0, 4));
Check(stateChanges[^1] == InstallProgressState.Verify, "post-install integrity verification is presented as verification rather than network download");
clock.Advance(300); reporter.Report(new("VerifyInstalled", 25, 100, 0, 4));
clock.Advance(300); reporter.Report(new("VerifyInstalled", 75, 100, 1, 4));
Check(snapshots[^2].DownloadedBytes == 25 && snapshots[^1].DownloadedBytes == 75
    && stateChanges.Count(x => x == InstallProgressState.Verify) == 1,
    "verification forwards byte deltas without resetting the host speed baseline");
string versionRoot = Path.Combine(Path.GetTempPath(), "gf2-version-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(versionRoot, GameMetadata.CacheRelative));
File.WriteAllText(Path.Combine(versionRoot, "GF2_Exilium.exe"), "test fixture");
Gf2GameManager versionManager = new();
typeof(Gf2GameManager).GetProperty("Released", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
    .SetValue(versionManager, new LauncherConfig { ClientVersion = "4.0.5136", ResourceVersion = "4.0.5136.15428.29758", ClientBase = "https://example.test/", ResourceBase = "https://example.test/" });
foreach (var entry in new[] { ("999999", 29758, false), ("0", 29758, false), ("0", 30501, false), ("0", 29757, true) })
{
    File.WriteAllText(Path.Combine(versionRoot, GameMetadata.CacheRelative, "GameConfig.cfg"), $"ClientVersion:4.0.5136\nCacheResVersion:4.0.5136.{entry.Item1}.{entry.Item2}\n");
    versionManager.SetGamePath(versionRoot);
    versionManager.IsGameHasUpdate(out bool update);
    Check(update == entry.Item3, $"version reload handles code {entry.Item1} and resource {entry.Item2}");
}
Check(new Gf2PresetConfig().ZoneName == "Mainland China", "region uses the Hypergryph host localization key");
Console.WriteLine($"Passed {checks} presentation/progress checks; no external services or installed plugin files were used.");

static unsafe void CheckBackgrounds(nint handle, int count, bool video)
{
    PluginDisposableMemory<LauncherPathEntry> entries = new((LauncherPathEntry*)handle, count);
    try
    {
        for (int i = 0; i < count; i++) if (!File.Exists(entries[i].Path)) throw new Exception("Missing cached media.");
        if (Path.GetExtension(entries[0].Path) != (video ? ".mp4" : ".png")) throw new Exception("Video is not preferred over static artwork.");
    }
    finally { foreach (ref LauncherPathEntry entry in entries.AsSpan()) entry.Dispose(); entries.Dispose(); }
}

static unsafe void CheckSocial(nint handle, int count)
{
    PluginDisposableMemory<LauncherSocialMediaEntry> entries = new((LauncherSocialMediaEntry*)handle, count);
    try
    {
        bool qr = false;
        foreach (ref LauncherSocialMediaEntry entry in entries.AsSpan())
        {
            var expected = LauncherSocialMediaEntryFlag.IconIsPath | LauncherSocialMediaEntryFlag.IconHoverIsPath;
            if (entry.QrPath != null) { expected |= LauncherSocialMediaEntryFlag.QrImageIsPath; qr = true; }
            else if (string.IsNullOrWhiteSpace(entry.ClickUrl)) throw new Exception("Social link has no destination.");
            if (entry.Flags != expected || !entry.IconPath!.StartsWith("https://gf2-cn.cdn.sunborngame.com/")) throw new Exception("Invalid social flags or icon origin.");
        }
        if (!qr) throw new Exception("WeChat QR popup is missing.");
    }
    finally { foreach (ref LauncherSocialMediaEntry entry in entries.AsSpan()) entry.Dispose(); entries.Dispose(); }
}

sealed class ManualClock : TimeProvider
{
    private long timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => timestamp;
    public void Advance(int milliseconds) => timestamp += TimeSpan.FromMilliseconds(milliseconds).Ticks;
}

sealed class MediaHandler(bool failVideo) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri!.AbsoluteUri;
        if (url.StartsWith(Gf2Api.ConfigEndpoint))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
{"code":0,"data":{"flexible_config":{"nexon_plug":{"game_client_version":"4.0.5136","ab_resource_version":"4.0.5136.15428.29758","game_download_addr":"https://example.test/client/","ab_resource_addr":"https://example.test/resources/","head_pic":{"pic_url":"https://example.test/artwork.png"}}}}}
""", Encoding.UTF8, "application/json") });
        if (url == Gf2Presentation.HomeVideo && failVideo) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (url != Gf2Presentation.HomeVideo && url != "https://example.test/artwork.png") throw new Exception("Unexpected external request in media test.");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("synthetic media; not displayed"u8.ToArray()) });
    }
}
