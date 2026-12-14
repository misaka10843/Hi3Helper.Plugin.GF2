using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core;

namespace Hi3Helper.Plugin.GF2.Utils;

public static unsafe class Gf2Diagnostics
{
    private static readonly object Gate = new();
    private static readonly AsyncLocal<string?> Root = new();
    private static readonly string Session = $"plugin-{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-{Environment.ProcessId}.log";
    private static bool initialized;
    private static nint host;

    public static void Initialize()
    {
        lock (Gate)
        {
            if (initialized) return;
            void* setter = null;
            fixed (char* name = "SetLoggerCallback")
                if (SharedStatic.TryGetApiExportPointer(name, &setter) != 0 || setter == null)
                    throw new InvalidOperationException("Core logger callback is unavailable.");
            ((delegate* unmanaged[Cdecl]<nint, void>)setter)((nint)(delegate* unmanaged[Cdecl]<int*, void*, char*, int, void>)&Capture);
            initialized = true;
        }
    }

    public static IDisposable Begin(string? gamePath)
    {
        Initialize();
        string? previous = Root.Value;
        Root.Value = string.IsNullOrWhiteSpace(gamePath) ? null : Path.GetFullPath(gamePath);
        return new Scope(previous);
    }

    private sealed class Scope(string? previous) : IDisposable
    { public void Dispose() => Root.Value = previous; }

    public static nint Setter => (nint)(delegate* unmanaged[Cdecl]<nint, void>)&SetHost;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetHost(nint callback) { lock (Gate) host = callback; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Capture(int* level, void* eventId, char* message, int length)
    {
        try
        {
            if (level == null || length < 0 || (message == null && length != 0)) return;
            lock (Gate)
            {
                if (*level is >= 2 and <= 5 && Root.Value is string root)
                {
                    try
                    {
                        string file = SafePaths.Resolve(root, "_Hi3_GF2/logs/" + Session);
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        using FileStream stream = new(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        using StreamWriter writer = new(stream, new System.Text.UTF8Encoding(false));
                        writer.Write($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{(Microsoft.Extensions.Logging.LogLevel)(*level)}] ");
                        writer.WriteLine(new ReadOnlySpan<char>(message, length));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { }
                }
                if (host != 0) ((delegate* unmanaged[Cdecl]<int*, void*, char*, int, void>)host)(level, eventId, message, length);
            }
        }
        catch { /* Never throw through a native logging callback. */ }
    }
}
