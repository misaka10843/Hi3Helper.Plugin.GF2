using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management.PresetConfig;
using Hi3Helper.Plugin.Core.Utility;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Management;

if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] != "--live")) throw new ArgumentException("Pass the Native AOT GF2.dll path, optionally followed by --live.");
nint library = NativeLibrary.Load(Path.GetFullPath(args[0]));
unsafe
{
    var resolve = (delegate* unmanaged[Cdecl]<char*, void**, int>)NativeLibrary.GetExport(library, "TryGetApiExport");
    foreach (string name in new[] { "GetPlugin", "GetPluginVersion", "GetPluginStandardVersion", "SetLoggerCallback", "LaunchGameFromGameManagerAsync", "IsGameRunning", "WaitRunningGameAsync" })
    {
        fixed (char* key = name)
        {
            void* function = null;
            if (resolve(key, &function) != 0 || function == null) throw new Exception("Missing ABI: " + name);
            Console.WriteLine("PASS: Native AOT export " + name);
        }
    }
    fixed (char* key = "GetPluginUpdateCdnList")
    {
        void* function = null;
        if (resolve(key, &function) != 0 || function == null) throw new Exception("Missing update CDN export.");
        int count = 0;
        ushort** urls = null;
        ((delegate* unmanaged<int*, ushort***, void>)function)(&count, &urls);
        try
        {
            if (count != 2 || urls == null) throw new Exception("Expected two configured GF2 update CDN roots.");
            if (new string((char*)urls[0]) != "https://cl-plugins.sakurakoi.top/GF2/" ||
                new string((char*)urls[1]) != "https://github.com/misaka10843/CollapsePlugin-ReleaseRepo/raw/main/GF2/")
                throw new Exception("Unexpected plugin update roots.");
            Console.WriteLine("PASS: Native AOT updater exports two GF2 CDN roots");
        }
        finally
        {
            if (urls != null)
            {
                for (int i = 0; i < count; i++) Utf16StringMarshaller.Free(urls[i]);
                NativeMemory.Free(urls);
            }
        }
    }
    fixed (char* key = "UnknownExport")
    {
        void* function = null;
        if (resolve(key, &function) != int.MinValue || function != null) throw new Exception("Unknown export was accepted.");
    }
    fixed (char* key = "GetPlugin")
    {
        void* function = null;
        if (resolve(key, &function) != 0 || function == null) throw new Exception("Missing plugin getter.");
        void* pointer = ((delegate* unmanaged<void*>)function)();
        IPlugin plugin = ComInterfaceMarshaller<IPlugin>.ConvertToManaged(pointer) ?? throw new Exception("Null plugin interface.");
        plugin.GetPresetConfigCount(out int presetCount);
        if (presetCount != 1) throw new Exception("Unexpected preset count.");
        plugin.GetPresetConfig(0, out var preset);
        preset.comGet_GameRegistryKeyName(out string registryName);
        preset.comGet_GameVendorName(out string vendor);
        preset.comGet_ProfileName(out string profile);
        preset.comGet_GameName(out string gameName);
        preset.comGet_GameExecutableName(out string executable);
        preset.comGet_LauncherGameDirectoryName(out string directoryName);
        preset.comGet_GameMainLanguage(out string language);
        if (new[] { registryName, vendor, profile, gameName, executable, directoryName, language }.Any(string.IsNullOrWhiteSpace))
            throw new Exception("Collapse requires non-empty registry identity, vendor, profile, game, executable, directory and language metadata.");
        if (registryName != "Hi3Helper.Plugin.GF2.CN") throw new Exception("Host settings must use the isolated GF2 plugin identity.");
        Console.WriteLine("PASS: Native AOT preset supplies required host metadata and isolated registry settings identity");
        preset.comGet_LauncherApiMedia(out var media);
        preset.comGet_LauncherApiNews(out var news);
        preset.comGet_GameManager(out var manager);
        preset.comGet_GameInstaller(out var installer);
        if (media == null || news == null || manager == null || installer == null)
            throw new Exception("Collapse requires non-null media, news, manager and installer interfaces.");
        Console.WriteLine("PASS: Native AOT preset exposes all four required Collapse interfaces");
        news.GetSocialMediaEntries(out nint socialHandle, out int socialCount, out bool disposable, out bool allocated);
        if (socialCount != 7 || socialHandle == 0 || !disposable || !allocated) throw new Exception("Native CN social sidebar is incomplete.");
        PluginDisposableMemory<LauncherSocialMediaEntry> social = new((LauncherSocialMediaEntry*)socialHandle, socialCount);
        try
        {
            foreach (ref LauncherSocialMediaEntry entry in social.AsSpan())
            {
                var expected = LauncherSocialMediaEntryFlag.IconIsPath | LauncherSocialMediaEntryFlag.IconHoverIsPath;
                if (entry.QrPath != null) expected |= LauncherSocialMediaEntryFlag.QrImageIsPath;
                if (entry.Flags != expected || string.IsNullOrEmpty(entry.IconPath) || (entry.ClickUrl == null && entry.QrPath == null))
                    throw new Exception("Native social ABI flags or strings are invalid.");
            }
        }
        finally { foreach (ref LauncherSocialMediaEntry entry in social.AsSpan()) entry.Dispose(); social.Dispose(); }
        Console.WriteLine("PASS: Native AOT social sidebar exposes seven valid icon/link/QR entries");
        if (args.Contains("--live")) CheckLiveAsync(preset).GetAwaiter().GetResult();
    }
}
// A Native AOT module has process-lifetime runtime state; do not unload it here.

static async Task CheckLiveAsync(IPluginPresetConfig preset)
{
    Guid cancellation = Guid.NewGuid();
    preset.comGet_LauncherApiMedia(out var media);
    preset.comGet_LauncherApiNews(out var news);
    preset.comGet_GameManager(out var manager);
    media!.InitAsync(in cancellation, out nint mediaInitialization);
    if (await mediaInitialization.AsTask<int>() != 0) throw new Exception("Native media initialization failed.");
    media.GetBackgroundFlag(out var mediaFlags);
    Console.WriteLine($"PASS: Native AOT background initialization returns {mediaFlags}");
    news!.InitAsync(in cancellation, out nint newsInitialization);
    if (await newsInitialization.AsTask<int>() != 0) throw new Exception("Native news initialization failed.");
    manager!.InitAsync(in cancellation, out nint managerInitialization);
    if (await managerInitialization.AsTask<int>() != 0) throw new Exception("Native game API initialization failed.");
    manager.GetApiGameVersion(out var version);
    Console.WriteLine($"PASS: Native AOT media, news and game API requests initialize through COM; game version {version}");
    preset.comGet_GameInstaller(out var installer);
    string root = Path.Combine(Path.GetTempPath(), "gf2-native-preflight-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    manager.SetGamePath(root);
    var timer = System.Diagnostics.Stopwatch.StartNew();
    installer!.GetGameSizeAsync(GameInstallerKind.Install, in cancellation, out nint sizeQuery);
    long size = await sizeQuery.AsTask<long>();
    installer.GetGameDownloadedSizeAsync(GameInstallerKind.Install, in cancellation, out nint cachedQuery);
    long cached = await cachedQuery.AsTask<long>();
    if (size <= 0 || cached != 0) throw new Exception("Native preflight returned invalid sizes for an empty installation.");
    string[] logs = Directory.GetFiles(Path.Combine(root, "_Hi3_GF2", "logs"), "*.log");
    if (logs.Length != 1 || !File.ReadAllText(logs[0]).Contains("Cached-size query complete"))
        throw new Exception("Native preflight diagnostics were not immediately flushed.");
    Console.WriteLine($"PASS: Native AOT size queries complete in {timer.Elapsed.TotalSeconds:F2}s and flush diagnostic logs: {logs[0]}");
}
