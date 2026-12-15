using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
void Reject(Action action, string name) { try { action(); } catch (InvalidDataException) { Check(true, name); return; } throw new Exception("Accepted invalid input: " + name); }
string root = Path.Combine(Path.GetTempPath(), "gf2-protocol-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
LauncherConfig config = new() { ClientVersion = "4.0.5136", ResourceVersion = "4.0.5136.15428.29758", ClientBase = "https://example.test/client/", ResourceBase = "https://example.test/resources/" };
Check(config.ManifestUri.AbsoluteUri.EndsWith("/AssetBundles_Windows/29758/Version.txt"), "resource version segment");
Check(config.CacheVersion == "4.0.5136.999999.29758", "official cache version normalization");
foreach (string path in new[] { "../escape", "/absolute", "C:/drive", "foo\\bar", "a/../b", "NUL.bin", "a/CON", "a./b", "a/%2e%2e/x" }) Reject(() => SafePaths.Resolve(root, path), "reject " + path);
string zeros = new('0', 32);
IReadOnlyList<ResourceFile> historical = ResourceManifest.Parse("{0}/file.bundle#" + zeros + "#12#29158", config);
Check(historical[0].Url.AbsoluteUri.Contains("/29158/file.bundle"), "per-file historical CDN version");
Reject(() => ResourceManifest.Parse("{0}/../x.bundle#" + zeros + "#12", config), "manifest traversal");
Reject(() => ResourceManifest.Parse("{0}/x.bundle#" + zeros + "#-1", config), "negative manifest length");
Reject(() => ResourceManifest.Parse("{0}/x.bundle#" + zeros + "#1\n{0}/X.bundle#" + zeros + "#2", config), "case-insensitive duplicate manifest");
Check(~Archives.UpdateCrc32(uint.MaxValue, "123456789"u8) == 0xcbf43926, "ZIP CRC32 reference vector");

static byte[] Zip(params (string Name, byte[] Data)[] entries)
{
    using MemoryStream output = new();
    using (ZipArchive zip = new(output, ZipArchiveMode.Create, true))
        foreach (var e in entries) { using Stream stream = zip.CreateEntry(e.Name, CompressionLevel.NoCompression).Open(); stream.Write(e.Data); }
    return output.ToArray();
}
static string Md5(byte[] bytes) => Convert.ToHexString(MD5.HashData(bytes));
byte[] client = Zip(("GF2_Exilium.exe", "synthetic executable; never run"u8.ToArray()), ("GameAssembly.dll", "synthetic assembly"u8.ToArray()));
byte[] voice = Zip(("Assets/Audio/sample.acb", "sample voice"u8.ToArray()));
byte[] bundle = "sample bundle"u8.ToArray();
string manifest = $"{{0}}/sample.bundle#{Md5(bundle)}#{bundle.Length}#29158\n{{0}}/sample.gf#{Md5(voice)}#{voice.Length}#29758";
string inner = JsonSerializer.Serialize(config, Gf2JsonContext.Default.LauncherConfig);
string apiJson = JsonSerializer.Serialize(new { code = 0, data = new { flexible_config = new { nexon_plug = inner.Replace("\"", "\\\"") } } });
Check(Gf2Api.ParseConfig(apiJson).ResourceVersion == config.ResourceVersion, "escaped nested configuration response");
IReadOnlyList<Gf2News> parsedNews = Gf2Api.ParseNews("{\"code\":0,\"data\":{\"list\":[{\"Id\":12,\"Type\":3,\"Title\":\"Update\",\"Date\":\"2026-12-14 20:00:00\"}]}}");
Check(parsedNews.Count == 1 && parsedNews[0].Url.EndsWith("NewsInfo?typeId=3&id=12"), "official news fields and detail URL");
Reject(() => Gf2Api.ParseNews("{\"code\":1}"), "news API error is not an empty successful response");
FakeHandler handler = new(new Dictionary<string, byte[]>
{
    [Gf2Api.ConfigEndpoint + "?version=1.0.8"] = Encoding.UTF8.GetBytes(apiJson),
    [config.ManifestUri.AbsoluteUri] = Encoding.UTF8.GetBytes(manifest),
    [config.ClientUri.AbsoluteUri] = client,
    ["https://example.test/resources/AssetBundles_Windows/29158/sample.bundle"] = bundle,
    ["https://example.test/resources/AssetBundles_Windows/29758/sample.gf"] = voice
});
using HttpClient http = new(handler);
Gf2Installer installer = new(http);
string game = Path.Combine(root, "game");
string cfg = Path.Combine(game, GameMetadata.CacheRelative, "GameConfig.cfg");
Directory.CreateDirectory(Path.GetDirectoryName(cfg)!);
await File.WriteAllTextAsync(cfg, "UnknownUserSetting:preserve:colon\n");
List<OperationProgress> installFrames = [];
await installer.InstallAsync(game, installFrames.Add);
string[] phases = installFrames.Where((x, i) => i == 0 || x.State != installFrames[i - 1].State).Select(x => x.State).ToArray();
Check(phases.SequenceEqual(new[] { "Preparing", "Verify", "Download", "Install", "VerifyInstalled", "Completed" }), "download, install and full verification are distinct contiguous phases");
OperationProgress[] downloadFrames = installFrames.Where(x => x.State == "Download").ToArray();
Check(downloadFrames.Zip(downloadFrames.Skip(1)).All(x => x.First.Current <= x.Second.Current)
    && downloadFrames.All(x => x.Current <= x.Total) && downloadFrames[^1].Current == downloadFrames[^1].Total, "parallel download progress remains monotonic and bounded");
Check(GameMetadata.Read(game)["CacheResVersion"] == config.CacheVersion, "install commits official version metadata");
Check(GameMetadata.Read(game)["UnknownUserSetting"] == "preserve:colon", "preserve unknown game configuration keys");
Check(await File.ReadAllTextAsync(Path.Combine(game, GameMetadata.CacheRelative, "cl.bin")) == "gwpc", "official gwpc channel marker under LocalCache/Data");
string resourceRoot = Path.Combine(game, GameMetadata.CacheRelative, "AssetBundles_Windows");
Check(await File.ReadAllTextAsync(Path.Combine(resourceRoot, "Assets/Audio/sample.acb")) == "sample voice", "GF archive unpacked into official cache");
Check(await File.ReadAllTextAsync(Path.Combine(resourceRoot, "sample.bundle")) == "sample bundle", "bundle installed");
int before = handler.Gets;
await File.WriteAllTextAsync(Path.Combine(resourceRoot, "Assets/Audio/sample.acb"), "corrupt");
await File.WriteAllTextAsync(Path.Combine(game, "GF2_Exilium.exe"), "corrupt");
await installer.InstallAsync(game);
Check((await File.ReadAllTextAsync(Path.Combine(game, "GF2_Exilium.exe"))).StartsWith("synthetic"), "client corruption repaired from validated ZIP");
Check(await File.ReadAllTextAsync(Path.Combine(resourceRoot, "Assets/Audio/sample.acb")) == "sample voice", "extracted voice corruption repaired");
Check(handler.Gets - before == 3, "repair reuses retained voice archive and fetches only client plus API and manifest");
InstallPlan verifiedPlan = await installer.PlanAsync(game);
Check((await Gf2Installer.VerifyInstallationAsync(game, verifiedPlan)).Count == 0, "complete installed client, bundles and unpacked voice verify cleanly");
using (FileStream bundleLock = new(Path.Combine(resourceRoot, "sample.bundle"), FileMode.Open, FileAccess.Read, FileShare.None))
using (FileStream clientLock = new(Path.Combine(game, "GF2_Exilium.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
{
    InstallPlan lightweight = await installer.PlanAsync(game);
    long cached = await installer.GetCachedBytesAsync(game, lightweight);
    Check(!lightweight.NeedsClient && cached == lightweight.Files.Sum(x => x.Size), "pre-install size queries inspect metadata without opening client or resource content for hashing");
}
List<OperationProgress> cachedFrames = [];
await installer.InstallAsync(game, cachedFrames.Add);
Check(cachedFrames.All(x => x.State != "Download"), "fully cached verification does not pretend to be a network download");
InstallPlan clientNeeded = verifiedPlan with { NeedsClient = true };
Check(await installer.GetCachedBytesAsync(game, clientNeeded) == clientNeeded.TotalBytes,
    "cached-size query includes a complete retained client package without hashing it");
foreach (string phase in new[] { "Verify", "VerifyInstalled" })
{
    OperationProgress[] frames = cachedFrames.Where(x => x.State == phase && x.Total > 0).ToArray();
    Check(frames.Any(x => x.Current > 0) && frames.Zip(frames.Skip(1)).All(x => x.First.Current <= x.Second.Current)
        && frames.All(x => x.Current <= x.Total) && frames[^1].Current == frames[^1].Total,
        phase + " reports monotonic verified bytes for the host speed calculator");
}
string largeFile = Path.Combine(root, "verify-stream.bin");
byte[] largeData = new byte[4 * 1024 * 1024];
new Random(42).NextBytes(largeData);
await File.WriteAllBytesAsync(largeFile, largeData);
VerificationFile largeCheck = new(largeFile, Convert.ToHexString(SHA256.HashData(largeData)), largeData.Length, false);
List<(long Bytes, int Completed)> verifyFrames = [];
Check((await FileVerification.VerifyAsync([largeCheck], default, (bytes, _, completed, _) => verifyFrames.Add((bytes, completed)))).Count == 0
    && verifyFrames.Any(x => x.Bytes > 0 && x.Bytes < largeData.Length && x.Completed == 0),
    "large-file verification reports throughput before the file completes");
using (CancellationTokenSource verifyCancel = new())
{
    try
    {
        await FileVerification.VerifyAsync([largeCheck], verifyCancel.Token, (bytes, _, _, _) => { if (bytes > 0) verifyCancel.Cancel(); });
        throw new Exception("Chunk verification cancellation ignored.");
    }
    catch (OperationCanceledException) { Check(true, "parallel verification cancels during an individual file read"); }
}

string lateCorruptionGame = Path.Combine(root, "late-corruption");
bool corruptedOnce = false;
await installer.InstallAsync(lateCorruptionGame, p =>
{
    if (p.State != "VerifyInstalled" || p.Files != 0 || corruptedOnce) return;
    corruptedOnce = true;
    File.WriteAllText(Path.Combine(lateCorruptionGame, "GF2_Exilium.exe"), "late client corruption");
    File.WriteAllText(Path.Combine(lateCorruptionGame, GameMetadata.CacheRelative, "AssetBundles_Windows/sample.bundle"), "late bundle corruption");
    File.WriteAllText(Path.Combine(lateCorruptionGame, GameMetadata.CacheRelative, "AssetBundles_Windows/Assets/Audio/sample.acb"), "late voice corruption");
});
Check(corruptedOnce && (await Gf2Installer.VerifyInstallationAsync(lateCorruptionGame, await installer.PlanAsync(lateCorruptionGame))).Count == 0,
    "post-install verification detects and repairs client, bundle and voice corruption before success");
string repeatedCorruptionGame = Path.Combine(root, "repeated-corruption");
bool wronglyCompleted = false;
try
{
    await installer.InstallAsync(repeatedCorruptionGame, p =>
    {
        if (p.State == "VerifyInstalled" && p.Files == 0)
            File.WriteAllText(Path.Combine(repeatedCorruptionGame, GameMetadata.CacheRelative, "AssetBundles_Windows/sample.bundle"), "persistent corruption");
        if (p.State == "Completed") wronglyCompleted = true;
    });
    throw new Exception("Persistent corruption was accepted.");
}
catch (InvalidDataException) { Check(!wronglyCompleted && !GameMetadata.Read(repeatedCorruptionGame).ContainsKey("CacheResVersion"), "unrepairable final verification neither reports success nor commits versions"); }
string verifyCancelledGame = Path.Combine(root, "verify-cancelled");
using (CancellationTokenSource cts = new())
{
    try
    {
        await installer.InstallAsync(verifyCancelledGame, p => { if (p.State == "VerifyInstalled") cts.Cancel(); }, cts.Token);
        throw new Exception("Verification cancellation ignored.");
    }
    catch (OperationCanceledException) { Check(!GameMetadata.Read(verifyCancelledGame).ContainsKey("CacheResVersion"), "cancellation during whole-install verification does not commit versions"); }
}

string cancelledGame = Path.Combine(root, "cancelled");
using (CancellationTokenSource cts = new())
{
    cts.Cancel();
    try { await installer.InstallAsync(cancelledGame, token: cts.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { Check(!GameMetadata.Read(cancelledGame).ContainsKey("CacheResVersion"), "cancellation does not commit versions"); }
}
string interruptedGame = Path.Combine(root, "interrupted");
using (CancellationTokenSource cts = new())
{
    try
    {
        await installer.InstallAsync(interruptedGame, p => { if (p.State == "Download" && p.Current > 0) cts.Cancel(); }, cts.Token);
        throw new Exception("Mid-transfer cancellation ignored");
    }
    catch (OperationCanceledException) { Check(!GameMetadata.Read(interruptedGame).ContainsKey("ClientVersion"), "mid-transfer cancellation leaves installed markers untouched"); }
}
string failedGame = Path.Combine(root, "failed");
string bundleUrl = "https://example.test/resources/AssetBundles_Windows/29158/sample.bundle";
handler.Files[bundleUrl] = "corrupt bytes"u8.ToArray();
try { await installer.InstallAsync(failedGame); throw new Exception("Manifest MD5 ignored"); }
catch (InvalidDataException) { Check(!GameMetadata.Read(failedGame).ContainsKey("CacheResVersion"), "MD5 failure does not commit installed versions"); }
handler.Files[bundleUrl] = bundle;
string foreignGame = Path.Combine(root, "foreign");
string foreignChannel = Path.Combine(foreignGame, GameMetadata.CacheRelative, "cl.bin");
Directory.CreateDirectory(Path.GetDirectoryName(foreignChannel)!);
await File.WriteAllTextAsync(foreignChannel, "other-channel");
try { await installer.PlanAsync(foreignGame); throw new Exception("Foreign channel accepted"); }
catch (InvalidDataException) { Check(await File.ReadAllTextAsync(foreignChannel) == "other-channel", "reject foreign channel without overwriting it"); }

string resumable = Path.Combine(root, "resume.bin");
string resumeUrl = "https://example.test/resume";
handler.Files[resumeUrl] = bundle;
await File.WriteAllBytesAsync(resumable + ".part", bundle[..4]);
await File.WriteAllTextAsync(resumable + ".part.identity", resumeUrl + "\n" + bundle.Length + "\n" + Md5(bundle));
await new Transfers(http).DownloadAsync(new(resumeUrl), resumable, bundle.Length, Md5(bundle), null, default);
Check(handler.LastRange == 4 && (await File.ReadAllBytesAsync(resumable)).SequenceEqual(bundle), "validated HTTP Range resume");
handler.IgnoreRanges = true;
File.Delete(resumable);
await File.WriteAllBytesAsync(resumable + ".part", bundle[..3]);
await File.WriteAllTextAsync(resumable + ".part.identity", resumeUrl + "\n" + bundle.Length + "\n" + Md5(bundle));
await new Transfers(http).DownloadAsync(new(resumeUrl), resumable, bundle.Length, Md5(bundle), null, default);
Check((await File.ReadAllBytesAsync(resumable)).SequenceEqual(bundle), "server ignoring Range restarts safely");
handler.IgnoreRanges = false;
string limited = Path.Combine(root, "limited.bin");
int limitedBytes = 0;
await new Transfers(http, (bytes, _) => { limitedBytes += bytes; return ValueTask.CompletedTask; })
    .DownloadAsync(new(resumeUrl), limited, bundle.Length, Md5(bundle), null, default);
Check(limitedBytes == bundle.Length, "download byte accounting reaches the host throttle callback");

string badZip = Path.Combine(root, "bad.zip");
await File.WriteAllBytesAsync(badZip, Zip(("../outside", "escape"u8.ToArray())));
try { await Archives.ExtractAsync(badZip, Path.Combine(root, "extract"), default); throw new Exception("Traversal accepted"); }
catch (InvalidDataException) { Check(!File.Exists(Path.Combine(root, "outside")), "ZIP traversal rejected before writing"); }
byte[] corruptZip = Zip(("data", "unique-content"u8.ToArray()));
int index = corruptZip.AsSpan().IndexOf("unique-content"u8);
corruptZip[index] ^= 1;
await File.WriteAllBytesAsync(badZip, corruptZip);
try { await Archives.ExtractAsync(badZip, Path.Combine(root, "crc"), default); throw new Exception("CRC ignored"); }
catch (InvalidDataException) { Check(!File.Exists(Path.Combine(root, "crc/data")), "ZIP CRC corruption rejected before promotion"); }

int oracleArg = Array.IndexOf(args, "--official-reader");
if (oracleArg >= 0)
{
    string dll = Path.GetFullPath(args[oracleArg + 1]);
    Assembly assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
    Type accessType = assembly.GetType("Framework.FileSystem.FileSystemAccess", true)!;
    Type streamType = assembly.GetType("Framework.FileSystem.CommonFileSystemStream", true)!;
    Type fsType = assembly.GetType("Framework.FileSystem.FileSystem", true)!;
    object access = Enum.Parse(accessType, "Read");
    MethodInfo read = fsType.GetMethod("ReadFile", [typeof(string)])!;
    foreach (var item in new[]
    {
        (Name: "AssetBundleVersion", Key: "{0}/sample.bundle", Value: Md5(bundle)),
        (Name: "CriWareResourceVersion", Key: "{0}/sample.gf", Value: Md5(voice)),
        (Name: "CriWareResourceUnzipVersion", Key: "{0}/sample.gf", Value: "Assets/Audio/sample.acb")
    })
    {
        string path = Path.Combine(resourceRoot, GameMetadata.IndexName(item.Name));
        using IDisposable stream = (IDisposable)Activator.CreateInstance(streamType, path, access, false)!;
        object fs = fsType.GetMethod("Load")!.Invoke(null, [path, access, stream]) ?? throw new Exception("Official reader rejected GFF");
        byte[] data = (byte[])read.Invoke(fs, [item.Key])!;
        Check(Encoding.UTF8.GetString(data) == item.Value, "official DLL reads generated " + item.Name + " GFF index");
    }
}

if (args.Contains("--live"))
{
    using HttpClient live = new() { Timeout = TimeSpan.FromSeconds(30) };
    Gf2Api api = new(live);
    LauncherConfig released = await api.GetConfigAsync();
    IReadOnlyList<ResourceFile> files = await api.GetManifestAsync(released);
    Check(files.Count > 1000, "live production configuration and complete manifest");
    IReadOnlyList<Gf2News> liveNews = await api.GetNewsAsync();
    Check(liveNews.Count > 0 && liveNews.All(x => x.Url.StartsWith("https://gf2.sunborngame.com/")), "live official news discovery");
    Check(released.HeadPicture?.ImageUrl?.StartsWith("https://gf2-cn.cdn.sunborngame.com/") == true, "live official launcher artwork discovery");
    Check((await api.GetCarouselAsync()).Count > 0, "live official launcher carousel discovery");
    ResourceFile small = files.Where(x => x.IsArchive).MinBy(x => x.Size)!;
    string sample = Path.Combine(root, "official.gf");
    await new Transfers(live).DownloadAsync(small.Url, sample, small.Size, small.Md5, null, default);
    Dictionary<string, string> hashes = await Archives.ExtractAsync(sample, Path.Combine(root, "official-sample"), default);
    Check(hashes.Count > 0, "live official GF archive MD5 and extracted CRC32");
    Console.WriteLine($"LIVE: client={released.ClientVersion}, resources={released.ResourceVersion}, files={files.Count}, bytes={files.Sum(x => x.Size)}");
}
Console.WriteLine($"Passed {passed} checks. Synthetic artifacts: {root}");

sealed class FakeHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files => files;
    private int gets;
    public int Gets => gets;
    public long? LastRange { get; private set; }
    public bool IgnoreRanges { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!files.TryGetValue(request.RequestUri!.AbsoluteUri, out byte[]? bytes))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (request.Method == HttpMethod.Get) Interlocked.Increment(ref gets);
        long? offset = request.Headers.Range?.Ranges.First().From;
        LastRange = offset;
        bool partial = offset.HasValue && !IgnoreRanges;
        HttpResponseMessage response = new(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        { Content = new ByteArrayContent(partial ? bytes[(int)offset!.Value..] : bytes) };
        if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset!.Value, bytes.Length - 1, bytes.Length);
        return Task.FromResult(response);
    }
}
