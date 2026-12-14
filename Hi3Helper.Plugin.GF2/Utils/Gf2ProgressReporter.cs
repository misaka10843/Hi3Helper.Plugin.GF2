using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core.Management;

namespace Hi3Helper.Plugin.GF2.Utils;

public sealed class Gf2ProgressReporter(InstallProgressDelegate? progress, InstallProgressStateDelegate? state, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private InstallProgressState? lastState;
    private long lastReport;
    private bool reported;

    public void Report(OperationProgress value)
    {
        InstallProgressState current = value.State switch
        {
            "Preparing" => InstallProgressState.Preparing,
            "Download" => InstallProgressState.Download,
            "Install" => InstallProgressState.Install,
            "Completed" => InstallProgressState.Completed,
            _ => InstallProgressState.Verify
        };
        bool changed = lastState != current;
        if (changed) { state?.Invoke(current); lastState = current; }
        long now = clock.GetTimestamp();
        bool finished = (value.Total > 0 && value.Current >= value.Total) || (value.TotalFiles > 0 && value.Files >= value.TotalFiles);
        if (!changed && reported && !finished && clock.GetElapsedTime(lastReport, now) < TimeSpan.FromMilliseconds(300)) return;
        InstallProgress snapshot = new()
        {
            DownloadedBytes = Math.Clamp(value.Current, 0, Math.Max(0, value.Total)), TotalBytesToDownload = Math.Max(0, value.Total),
            DownloadedCount = value.Files, TotalCountToDownload = value.TotalFiles,
            StateCount = value.Files, TotalStateToComplete = value.TotalFiles
        };
        progress?.Invoke(in snapshot);
        lastReport = now;
        reported = true;
    }
}
