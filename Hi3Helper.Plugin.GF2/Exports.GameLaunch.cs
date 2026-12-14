using System.Diagnostics;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core.Utility;

namespace Hi3Helper.Plugin.GF2;

public partial class Exports
{
    protected override (bool IsSupported, Task<bool> Task) LaunchGameFromGameManagerCoreAsync(
        GameManagerExtension.RunGameFromGameManagerContext context, string? startArgument,
        bool isRunBoosted, ProcessPriorityClass processPriority, CancellationToken token)
        => (true, LaunchAsync(context, startArgument, token));

    private static async Task<bool> LaunchAsync(GameManagerExtension.RunGameFromGameManagerContext context, string? arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        context.GameManager.GetGamePath(out string? root);
        if (string.IsNullOrEmpty(root)) return false;
        string executable = SafePaths.Resolve(root, "GF2_Exilium.exe");
        if (!File.Exists(executable)) return false;
        using Process? process = Process.Start(new ProcessStartInfo(executable)
        {
            WorkingDirectory = root, UseShellExecute = true, Verb = "runas", Arguments = arguments ?? string.Empty
        });
        if (process == null) return false;
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) { /* Cancelling the host's wait does not terminate the game. */ }
        return true;
    }

    private static Process? FindGame(GameManagerExtension.RunGameFromGameManagerContext context)
    {
        context.GameManager.GetGamePath(out string? root);
        if (string.IsNullOrEmpty(root)) return null;
        string expected = SafePaths.Resolve(root, "GF2_Exilium.exe");
        foreach (Process process in Process.GetProcessesByName("GF2_Exilium"))
        {
            try { if (string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase)) return process; }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
            process.Dispose();
        }
        return null;
    }

    protected override bool IsGameRunningCore(GameManagerExtension.RunGameFromGameManagerContext context, out bool isGameRunning, out DateTime gameStartTime)
    {
        using Process? process = FindGame(context);
        isGameRunning = process != null;
        gameStartTime = process?.StartTime ?? default;
        return true;
    }

    protected override (bool IsSupported, Task<bool> Task) WaitRunningGameCoreAsync(GameManagerExtension.RunGameFromGameManagerContext context, CancellationToken token)
        => (true, WaitAsync(context, token));

    private static async Task<bool> WaitAsync(GameManagerExtension.RunGameFromGameManagerContext context, CancellationToken token)
    {
        using Process? process = FindGame(context);
        if (process != null)
        {
            try { await process.WaitForExitAsync(token); }
            catch (OperationCanceledException) { }
        }
        return true;
    }
}
