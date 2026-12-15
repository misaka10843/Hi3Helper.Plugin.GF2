using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.Core.Utility;
using Hi3Helper.Plugin.Core;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

using Hi3Helper.Plugin.GF2.Utils;

namespace Hi3Helper.Plugin.GF2.Management;

[GeneratedComClass]
public partial class Gf2GameInstaller(Gf2GameManager manager) : GameInstallerBase(manager)
{
    private Gf2Installer Engine => new(manager.Http, diagnostic: LogStage);
    private readonly SemaphoreSlim planGate = new(1, 1);
    private InstallPlan? cachedPlan;
    private string? cachedRoot;
    private DateTimeOffset plannedAt;
    private static void LogStage(string stage) => SharedStatic.InstanceLogger.LogInformation("[GF2 Installer] {Stage}", stage);
    protected override Task<int> InitAsync(CancellationToken token) => Task.FromResult(0);
    protected override async Task<long> GetGameSizeAsyncInner(GameInstallerKind kind, CancellationToken token)
    {
        if (kind is GameInstallerKind.None or GameInstallerKind.Preload) return 0;
        string root = EnsureAndGetGamePath();
        using var log = Gf2Diagnostics.Begin(root);
        LogStage("Starting size query (metadata only; no file hashing)");
        long size = (await GetPlanAsync(root, token)).TotalBytes;
        SharedStatic.InstanceLogger.LogInformation("[GF2 Installer] Size query complete: {Bytes} bytes", size);
        return size;
    }
    protected override async Task<long> GetGameDownloadedSizeAsyncInner(GameInstallerKind kind, CancellationToken token)
    {
        if (kind is GameInstallerKind.None or GameInstallerKind.Preload) return 0;
        string root = EnsureAndGetGamePath();
        using var log = Gf2Diagnostics.Begin(root);
        LogStage("Starting cached-size query (file lengths and resumable partials only)");
        Stopwatch timer = Stopwatch.StartNew();
        long size = await Engine.GetCachedBytesAsync(root, await GetPlanAsync(root, token), token);
        SharedStatic.InstanceLogger.LogInformation("[GF2 Installer] Cached-size query complete: {Bytes} bytes in {Seconds:F2}s", size, timer.Elapsed.TotalSeconds);
        return size;
    }

    private async Task<InstallPlan> GetPlanAsync(string root, CancellationToken token)
    {
        await planGate.WaitAsync(token);
        try
        {
            if (cachedPlan != null && string.Equals(cachedRoot, root, StringComparison.OrdinalIgnoreCase)
                && DateTimeOffset.UtcNow - plannedAt < TimeSpan.FromMinutes(2)) return cachedPlan;
            cachedPlan = await Engine.PlanAsync(root, token);
            cachedRoot = root;
            plannedAt = DateTimeOffset.UtcNow;
            return cachedPlan;
        }
        finally { planGate.Release(); }
    }
    protected override Task StartInstallAsyncInner(InstallProgressDelegate? progress, InstallProgressStateDelegate? state, CancellationToken token)
        => RunAsync(progress, state, token);
    protected override Task StartUpdateAsyncInner(InstallProgressDelegate? progress, InstallProgressStateDelegate? state, CancellationToken token)
        => RunAsync(progress, state, token);
    protected override Task StartPreloadAsyncInner(InstallProgressDelegate? progress, InstallProgressStateDelegate? state, CancellationToken token)
        => Gf2Installer.PreloadAsync(token);
    protected override Task UninstallAsyncInner(CancellationToken token)
        => Task.FromException(new NotSupportedException("Automatic uninstall is disabled until managed file ownership is established."));
    private async Task RunAsync(InstallProgressDelegate? progress, InstallProgressStateDelegate? state, CancellationToken token)
    {
        string root = EnsureAndGetGamePath();
        using var log = Gf2Diagnostics.Begin(root);
        LogStage("Starting install/update entrypoint");
        nint limiter = SpeedLimiterService.CreateServiceContext();
        Stopwatch timer = Stopwatch.StartNew();
        string outcome = "failed";
        Dictionary<string, TimeSpan> timings = new();
        string phase = "Preparing";
        TimeSpan phaseStarted = TimeSpan.Zero;
        void BeginPhase(string next)
        {
            TimeSpan elapsed = timer.Elapsed;
            timings[phase] = timings.GetValueOrDefault(phase) + elapsed - phaseStarted;
            phaseStarted = elapsed;
            phase = next;
        }
        try
        {
            Gf2Installer engine = new(manager.Http, (bytes, cancellation) => SpeedLimiterService.AddBytesOrWaitAsync(limiter, bytes, cancellation), LogStage);
            Gf2ProgressReporter reporter = new(progress, state);
            reporter.Report(new("Preparing", 0, 0, 0, 0));
            InstallPlan plan = await GetPlanAsync(root, token);
            string? lastPhase = null;
            await engine.InstallAsync(root, p =>
            {
                if (lastPhase != p.State)
                {
                    BeginPhase(p.State);
                    lastPhase = p.State;
                    SharedStatic.InstanceLogger.LogInformation("[GF2 Installer] Entering {Phase}", p.State);
                }
                reporter.Report(p);
            }, token, plan);
            manager.LoadConfig();
            outcome = "completed";
        }
        catch (OperationCanceledException) { outcome = "cancelled"; throw; }
        catch (Exception ex)
        {
            SharedStatic.InstanceLogger.LogError(ex, "[GF2 Installer] Install/update failed");
            throw;
        }
        finally
        {
            BeginPhase("End");
            await planGate.WaitAsync(CancellationToken.None);
            try { cachedPlan = null; cachedRoot = null; }
            finally { planGate.Release(); }
            SpeedLimiterService.FreeServiceContext(limiter);
            SharedStatic.InstanceLogger.LogInformation("[GF2 Installer] Operation {Outcome} after {Seconds:F2}s ({Phases})", outcome,
                timer.Elapsed.TotalSeconds, string.Join(", ", timings.Select(x => $"{x.Key}={x.Value.TotalSeconds:F2}s")));
        }
    }
    public override void Dispose() { }
}
