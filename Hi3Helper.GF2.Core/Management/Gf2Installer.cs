using System.Text;
using System.Text.Json;
using System.Diagnostics;

using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Utils;

namespace Hi3Helper.GF2.Core.Management;

public sealed record OperationProgress(string State, long Current, long Total, int Files, int TotalFiles);
public sealed record InstallPlan(LauncherConfig Config, IReadOnlyList<ResourceFile> Files, long ClientSize, bool NeedsClient)
{
    public long TotalBytes => checked((NeedsClient ? ClientSize : 0) + Files.Sum(x => x.Size));
}
public sealed record IntegrityIssue(string Path, string Owner);

public sealed class Gf2Installer(HttpClient http, Func<int, CancellationToken, ValueTask>? throttle = null, Action<string>? diagnostic = null)
{
    private readonly Gf2Api api = new(http);
    private readonly Transfers transfers = new(http, throttle);

    public async Task<InstallPlan> PlanAsync(string root, CancellationToken token = default)
    {
        using CancellationTokenSource discovery = CancellationTokenSource.CreateLinkedTokenSource(token);
        discovery.CancelAfter(TimeSpan.FromSeconds(30));
        diagnostic?.Invoke("Requesting launcher configuration");
        LauncherConfig config = await api.GetConfigAsync(discovery.Token);
        diagnostic?.Invoke("Requesting resource manifest");
        IReadOnlyList<ResourceFile> files = await api.GetManifestAsync(config, discovery.Token);
        Dictionary<string, string> local = GameMetadata.Read(root);
        string channel = SafePaths.Resolve(root, GameMetadata.CacheRelative + "/cl.bin");
        if (File.Exists(channel) && !(await File.ReadAllBytesAsync(channel, token)).AsSpan().SequenceEqual("gwpc"u8))
            throw new InvalidDataException("Existing installation uses another channel; select the corresponding plugin preset.");
        Dictionary<string, string>? receipt = await ReadReceiptAsync(SafePaths.Resolve(root, "_Hi3_GF2/receipts/client-" + config.ClientVersion + ".json"), token);
        string? installedClient = local.GetValueOrDefault("ClientVersion");
        bool needsClient = !File.Exists(SafePaths.Resolve(root, "GF2_Exilium.exe")) || (!string.IsNullOrEmpty(installedClient) && installedClient != config.ClientVersion)
            || receipt == null || receipt.Count == 0;
        diagnostic?.Invoke("Requesting client package length (HEAD)");
        using HttpRequestMessage head = new(HttpMethod.Head, config.ClientUri);
        using HttpResponseMessage response = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, discovery.Token);
        response.EnsureSuccessStatusCode();
        long size = response.Content.Headers.ContentLength ?? throw new InvalidDataException("Client package size is missing.");
        if (size <= 0) throw new InvalidDataException("Invalid client package size.");
        return new(config, files, size, needsClient);
    }

    public async Task<long> GetCachedBytesAsync(string root, InstallPlan plan, CancellationToken token = default)
    {
        return await Task.Run(() =>
        {
            long bytes = 0;
            string resourceRoot = SafePaths.Resolve(root, GameMetadata.CacheRelative + "/AssetBundles_Windows");
            Dictionary<string, long> lengths = new(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(resourceRoot))
            {
                EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
                foreach (FileInfo entry in new DirectoryInfo(resourceRoot).EnumerateFiles("*", options))
                {
                    token.ThrowIfCancellationRequested();
                    lengths.Add(entry.FullName, entry.Length);
                }
            }
            foreach (ResourceFile file in plan.Files)
            {
                token.ThrowIfCancellationRequested();
                SafePaths.ValidateRelative(file.RelativePath);
                string path = file.IsArchive ? CachePath(root, file) : Path.GetFullPath(Path.Combine(resourceRoot, file.RelativePath));
                if (file.IsArchive)
                {
                    if (File.Exists(path) && new FileInfo(path).Length == file.Size) bytes += file.Size;
                    else if (File.Exists(path + ".part")) bytes += Transfers.GetResumeOffset(file.Url, path, file.Size, file.Md5);
                }
                else if (lengths.TryGetValue(path, out long length) && length == file.Size) bytes += file.Size;
                else if (lengths.ContainsKey(path + ".part")) bytes += Transfers.GetResumeOffset(file.Url, path, file.Size, file.Md5);
            }
            if (plan.NeedsClient)
            {
                string client = SafePaths.Resolve(root, "_Hi3_GF2/downloads/" + plan.Config.ClientVersion + "/GF2_Exilium_Origin.zip");
                bytes += File.Exists(client) && new FileInfo(client).Length == plan.ClientSize ? plan.ClientSize
                    : Transfers.GetResumeOffset(plan.Config.ClientUri, client, plan.ClientSize, null);
            }
            return bytes;
        }, token);
    }

    public async Task InstallAsync(string root, Action<OperationProgress>? progress = null, CancellationToken token = default, InstallPlan? preparedPlan = null)
    {
        string working = SafePaths.Resolve(root, "_Hi3_GF2");
        Directory.CreateDirectory(working);
        await using FileStream operationLock = new(SafePaths.Resolve(working, "operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        foreach (string processName in new[] { "GF2_Exilium", "PCLauncher", "PCUpdater" })
        {
            Process[] processes = Process.GetProcessesByName(processName);
            bool running = processes.Length != 0;
            foreach (Process process in processes) process.Dispose();
            if (running) throw new IOException("Close the game and official launcher before installing or repairing GF2.");
        }
        progress?.Invoke(new("Preparing", 0, 0, 0, 0));
        InstallPlan plan = preparedPlan ?? await PlanAsync(root, token);
        string resources = SafePaths.Resolve(root, GameMetadata.CacheRelative + "/AssetBundles_Windows");
        string stage = SafePaths.Resolve(working, "stage");
        object progressGate = new();
        void Report(OperationProgress value) { lock (progressGate) progress?.Invoke(value); }
        List<(ResourceFile File, string Target)> missing = [];
        long current = 0;
        int count = 0;
        string clientReceipt = SafePaths.Resolve(working, "receipts/client-" + plan.Config.ClientVersion + ".json");
        string clientPackage = SafePaths.Resolve(working, "downloads/" + plan.Config.ClientVersion + "/GF2_Exilium_Origin.zip");
        Report(new("Verify", 0, plan.TotalBytes, 0, plan.Files.Count));
        diagnostic?.Invoke("Verifying cached client and resources with up to 4 workers");
        List<VerificationFile> checks = [];
        if (!plan.NeedsClient)
        {
            Dictionary<string, string>? hashes = await ReadReceiptAsync(clientReceipt, token);
            if (hashes == null || hashes.Count == 0)
                plan = plan with { NeedsClient = true };
            else checks.AddRange(hashes.Select(x => new VerificationFile(SafePaths.Resolve(root, x.Key), x.Value, null, false)));
        }
        int clientFiles = checks.Count;
        List<string> targets = [];
        foreach (ResourceFile file in plan.Files)
        {
            token.ThrowIfCancellationRequested();
            string target = file.IsArchive ? CachePath(root, file) : SafePaths.Resolve(resources, file.RelativePath);
            targets.Add(target);
            checks.Add(new(target, file.Md5, file.Size, true));
        }
        IReadOnlyList<int> broken = await FileVerification.VerifyAsync(checks, token,
            (bytes, total, completed, all) => Report(new("Verify", bytes, total, completed, all)));
        if (broken.Any(x => x < clientFiles)) plan = plan with { NeedsClient = true };
        HashSet<int> brokenResources = broken.Where(x => x >= clientFiles).Select(x => x - clientFiles).ToHashSet();
        for (int i = 0; i < plan.Files.Count; i++)
            if (brokenResources.Contains(i)) missing.Add((plan.Files[i], targets[i]));
            else current += plan.Files[i].Size;
        int totalFiles = plan.Files.Count + (plan.NeedsClient ? 1 : 0);
        count = plan.Files.Count - missing.Count;
        List<(Uri Url, string Target, long Size, string? Md5)> downloads = missing
            .Select(x => (x.File.Url, x.Target, x.File.Size, (string?)x.File.Md5)).ToList();
        if (plan.NeedsClient) downloads.Add((plan.Config.ClientUri, clientPackage, plan.ClientSize, null));
        long[] positions = new long[downloads.Count];
        for (int i = 0; i < downloads.Count; i++)
        {
            var item = downloads[i];
            positions[i] = Transfers.GetResumeOffset(item.Url, item.Target, item.Size, item.Md5);
            current += positions[i];
        }
        if (downloads.Count > 0)
        {
            Report(new("Download", current, plan.TotalBytes, count, totalFiles));
            await Parallel.ForEachAsync(Enumerable.Range(0, downloads.Count),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (i, cancellation) =>
                {
                    var item = downloads[i];
                    void Update(long position)
                    {
                        lock (progressGate)
                        {
                            long bounded = Math.Clamp(position, 0, item.Size);
                            long delta = Math.Max(0, bounded - positions[i]);
                            positions[i] += delta;
                            current += delta;
                            Report(new("Download", current, plan.TotalBytes, count, totalFiles));
                        }
                    }
                    await transfers.DownloadAsync(item.Url, item.Target, item.Size, item.Md5, Update, cancellation);
                    Update(item.Size);
                    lock (progressGate) Report(new("Download", current, plan.TotalBytes, ++count, totalFiles));
                });
            Report(new("Download", plan.TotalBytes, plan.TotalBytes, totalFiles, totalFiles));
        }

        Report(new("Install", 0, 0, 0, plan.Files.Count + 1));
        long clientExpanded = plan.NeedsClient ? Archives.GetExpandedSize(clientPackage) : 0;
        long installTotal = checked(clientExpanded + plan.Files.Where(x => x.IsArchive).Sum(x => Archives.GetExpandedSize(CachePath(root, x))));
        long installedBytes = 0;
        Report(new("Install", 0, installTotal, 0, plan.Files.Count + 1));
        if (plan.NeedsClient)
        {
            await InstallClientAsync(root, plan, clientPackage, clientReceipt, stage, token,
                (bytes, _) => Report(new("Install", bytes, installTotal, 0, plan.Files.Count + 1)));
            installedBytes += clientExpanded;
        }
        int installed = 1;
        Dictionary<string, byte[]> bundleIndex = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> voiceIndex = new(StringComparer.Ordinal);
        Dictionary<string, byte[]> unzipIndex = new(StringComparer.Ordinal);
        foreach (ResourceFile file in plan.Files)
        {
            token.ThrowIfCancellationRequested();
            if (file.IsArchive)
            {
                long expanded = Archives.GetExpandedSize(CachePath(root, file));
                string receipt = SafePaths.Resolve(working, "receipts/" + file.Md5 + ".json");
                Dictionary<string, string>? hashes = await ReadReceiptAsync(receipt, token);
                if (hashes == null || !await Archives.VerifyExtractedAsync(resources, hashes, token))
                {
                    hashes = await Archives.ExtractAsync(CachePath(root, file), stage, token,
                        (bytes, _) => Report(new("Install", installedBytes + bytes, installTotal, installed, plan.Files.Count + 1)));
                    Promote(stage, resources, hashes.Keys, token);
                    WriteReceipt(receipt, hashes);
                }
                voiceIndex.Add(file.IndexKey, Encoding.ASCII.GetBytes(file.Md5));
                unzipIndex.Add(file.IndexKey, Encoding.UTF8.GetBytes(string.Join('\n', hashes.Keys)));
                installedBytes += expanded;
            }
            else bundleIndex.Add(file.IndexKey, Encoding.ASCII.GetBytes(file.Md5));
            Report(new("Install", installedBytes, installTotal, ++installed, plan.Files.Count + 1));
        }
        IReadOnlyList<IntegrityIssue> issues = await VerifyInstallationAsync(root, plan, Report, token);
        if (issues.Count != 0)
        {
            HashSet<string> owners = issues.Select(x => x.Owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (owners.Contains("client"))
            {
                Report(new("Download", 0, plan.ClientSize, 0, 1));
                await transfers.DownloadAsync(plan.Config.ClientUri, clientPackage, plan.ClientSize, null,
                    n => Report(new("Download", n, plan.ClientSize, 0, 1)), token);
                Report(new("Install", 0, 0, 0, 1));
                await InstallClientAsync(root, plan, clientPackage, clientReceipt, stage, token);
            }
            foreach (ResourceFile file in plan.Files.Where(x => owners.Contains(x.RelativePath)))
            {
                string target = file.IsArchive ? CachePath(root, file) : SafePaths.Resolve(resources, file.RelativePath);
                Report(new("Download", 0, file.Size, 0, 1));
                await transfers.DownloadAsync(file.Url, target, file.Size, file.Md5,
                    n => Report(new("Download", n, file.Size, 0, 1)), token);
                if (file.IsArchive)
                {
                    Report(new("Install", 0, 0, 0, 1));
                    Dictionary<string, string> hashes = await Archives.ExtractAsync(target, stage, token);
                    Promote(stage, resources, hashes.Keys, token);
                    WriteReceipt(SafePaths.Resolve(working, "receipts/" + file.Md5 + ".json"), hashes);
                    unzipIndex[file.IndexKey] = Encoding.UTF8.GetBytes(string.Join('\n', hashes.Keys));
                }
            }
            issues = await VerifyInstallationAsync(root, plan, Report, token);
            if (issues.Count != 0) throw new InvalidDataException("Post-install integrity verification failed: " + string.Join(", ", issues.Take(8).Select(x => x.Path)));
        }
        token.ThrowIfCancellationRequested();
        GameMetadata.WriteIndex(SafePaths.Resolve(resources, GameMetadata.IndexName("AssetBundleVersion")), bundleIndex);
        GameMetadata.WriteIndex(SafePaths.Resolve(resources, GameMetadata.IndexName("CriWareResourceVersion")), voiceIndex);
        GameMetadata.WriteIndex(SafePaths.Resolve(resources, GameMetadata.IndexName("CriWareResourceUnzipVersion")), unzipIndex);
        GameMetadata.Complete(root, plan.Config);
        Report(new("Completed", plan.TotalBytes, plan.TotalBytes, totalFiles, totalFiles));
    }

    private static async Task InstallClientAsync(string root, InstallPlan plan, string package, string receipt, string stage, CancellationToken token,
        Action<long, long>? progress = null)
    {
        Dictionary<string, string> hashes;
        try { hashes = await Archives.ExtractAsync(package, stage, token, progress); }
        catch (InvalidDataException) { File.Delete(package); throw; }
        if (!hashes.ContainsKey("GF2_Exilium.exe")) throw new InvalidDataException("Client archive has no game executable.");
        Promote(stage, root, hashes.Keys, token);
        WriteReceipt(receipt, hashes);
    }

    public static async Task<IReadOnlyList<IntegrityIssue>> VerifyInstallationAsync(string root, InstallPlan plan,
        Action<OperationProgress>? progress = null, CancellationToken token = default)
    {
        progress?.Invoke(new("VerifyInstalled", 0, 0, 0, plan.Files.Count));
        List<(string Path, string Hash, long? Size, bool Md5, string Owner)> expected = [];
        List<IntegrityIssue> issues = [];
        string resources = SafePaths.Resolve(root, GameMetadata.CacheRelative + "/AssetBundles_Windows");
        async Task AddReceipt(string receipt, string folder, string owner)
        {
            Dictionary<string, string>? hashes = await ReadReceiptAsync(receipt, token);
            if (hashes == null || hashes.Count == 0) { issues.Add(new(receipt, owner)); return; }
            foreach ((string name, string hash) in hashes) expected.Add((SafePaths.Resolve(folder, name), hash, null, false, owner));
        }
        await AddReceipt(SafePaths.Resolve(root, "_Hi3_GF2/receipts/client-" + plan.Config.ClientVersion + ".json"), root, "client");
        foreach (ResourceFile file in plan.Files)
        {
            if (file.IsArchive) await AddReceipt(SafePaths.Resolve(root, "_Hi3_GF2/receipts/" + file.Md5 + ".json"), resources, file.RelativePath);
            else expected.Add((SafePaths.Resolve(resources, file.RelativePath), file.Md5, file.Size, true, file.RelativePath));
        }
        VerificationFile[] checks = expected.Select(x => new VerificationFile(x.Path, x.Hash, x.Size, x.Md5)).ToArray();
        IReadOnlyList<int> broken = await FileVerification.VerifyAsync(checks, token,
            (bytes, total, completed, all) => progress?.Invoke(new("VerifyInstalled", bytes, total, completed, all)));
        foreach (int index in broken)
            issues.Add(new(Path.GetRelativePath(root, expected[index].Path), expected[index].Owner));
        return issues;
    }

    public static Task PreloadAsync(CancellationToken token = default)
        => Task.FromException(new NotSupportedException("No distinct preload manifest or activation rule has been verified for this official launcher. Preload is not advertised."));

    private static string CachePath(string root, ResourceFile file)
        => SafePaths.Resolve(root, "_Hi3_GF2/downloads/resources/" + file.Md5 + "/" + file.RelativePath);

    private static async Task<Dictionary<string, string>?> ReadReceiptAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize(await File.ReadAllTextAsync(path, token), Gf2JsonContext.Default.DictionaryStringString); }
        catch (JsonException) { return null; }
    }

    private static void WriteReceipt(string path, Dictionary<string, string> hashes)
        => GameMetadata.AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(hashes, Gf2JsonContext.Default.DictionaryStringString));

    private static void Promote(string stage, string target, IEnumerable<string> names, CancellationToken token)
    {
        foreach (string name in names)
            if (name.Split('/')[0].Equals("_Hi3_GF2", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Archive cannot replace plugin-owned state.");
        foreach (string name in names)
        {
            token.ThrowIfCancellationRequested();
            string destination = SafePaths.Resolve(target, name);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(SafePaths.Resolve(stage, name), destination, true);
        }
    }
}
