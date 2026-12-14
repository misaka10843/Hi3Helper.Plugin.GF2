using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Utility;
using Hi3Helper.Plugin.GF2;
using Hi3Helper.Plugin.GF2.Management;
using Hi3Helper.Plugin.GF2.Management.Api;
using Hi3Helper.Plugin.GF2.Management.PresetConfig;

Gf2LauncherNews news = new();
Guid cancellation = Guid.NewGuid();
news.InitAsync(in cancellation, out nint initialization);
if (await initialization.AsTask<int>() != 0) throw new Exception("News initialization failed.");
news.GetNewsEntries(out nint entries, out int count, out bool disposable, out bool allocated);
if (entries == 0 || count == 0 || !disposable || !allocated) throw new Exception("News ABI returned no allocated items.");
CheckNews(entries, count);
news.GetCarouselEntries(out nint carousel, out int carouselCount, out disposable, out allocated);
if (carousel == 0 || carouselCount < 1 || !disposable || !allocated) throw new Exception("Carousel ABI returned no allocated item.");
CheckCarousel(carousel, carouselCount);
news.GetSocialMediaEntries(out nint social, out int socialCount, out disposable, out allocated);
if (social == 0 || socialCount != 7 || !disposable || !allocated) throw new Exception("CN social sidebar is incomplete.");
CheckSocial(social, socialCount);
news.Dispose();
if (args.Contains("--media"))
{
    Gf2PresetConfig preset = new();
    preset.comGet_LauncherApiMedia(out ILauncherApiMedia media);
    if (media == null) throw new Exception("Collapse requires a non-null media API.");
    media.InitAsync(in cancellation, out nint mediaInitialization);
    if (await mediaInitialization.AsTask<int>() != 0) throw new Exception("Media initialization failed.");
    media.GetBackgroundEntries(out nint backgrounds, out int backgroundCount, out disposable, out allocated);
    if (backgroundCount < 1 || backgrounds == 0 || !disposable || !allocated) throw new Exception("Official background was not cached.");
    CheckBackground(backgrounds, backgroundCount);
    preset.Dispose();
}

static unsafe void CheckNews(nint handle, int count)
{
    PluginDisposableMemory<LauncherNewsEntry> memory = new((LauncherNewsEntry*)handle, count);
    try
    {
        foreach (ref LauncherNewsEntry entry in memory.AsSpan())
            if (string.IsNullOrWhiteSpace(entry.Title) || !entry.Url!.StartsWith("https://gf2.sunborngame.com/")) throw new Exception("Invalid native news strings.");
        Console.WriteLine($"PASS: initialized news ABI exposes {count} valid entries");
    }
    finally { foreach (ref LauncherNewsEntry entry in memory.AsSpan()) entry.Dispose(); memory.Dispose(); }
}

static unsafe void CheckCarousel(nint handle, int count)
{
    PluginDisposableMemory<LauncherCarouselEntry> memory = new((LauncherCarouselEntry*)handle, count);
    try
    {
        if (!memory[0].ImageUrl!.StartsWith("https://gf2-cn.cdn.sunborngame.com/")) throw new Exception("Unexpected artwork source.");
        Console.WriteLine("PASS: initialized carousel ABI exposes official artwork");
    }
    finally { foreach (ref LauncherCarouselEntry entry in memory.AsSpan()) entry.Dispose(); memory.Dispose(); }
}

static unsafe void CheckBackground(nint handle, int count)
{
    PluginDisposableMemory<LauncherPathEntry> memory = new((LauncherPathEntry*)handle, count);
    try
    {
        if (!File.Exists(memory[0].Path) || new FileInfo(memory[0].Path!).Length == 0) throw new Exception("Background path does not point to a cached image.");
        Console.WriteLine("PASS: required preset media API initializes and returns cached official artwork");
    }
    finally { foreach (ref LauncherPathEntry entry in memory.AsSpan()) entry.Dispose(); memory.Dispose(); }
}

static unsafe void CheckSocial(nint handle, int count)
{
    PluginDisposableMemory<LauncherSocialMediaEntry> memory = new((LauncherSocialMediaEntry*)handle, count);
    try
    {
        foreach (ref LauncherSocialMediaEntry entry in memory.AsSpan())
            if (entry.IconPath == null || (entry.ClickUrl == null && entry.QrPath == null)) throw new Exception("Incomplete social media entry.");
        Console.WriteLine("PASS: CN social sidebar exposes valid native icon, link and QR strings");
    }
    finally { foreach (ref LauncherSocialMediaEntry entry in memory.AsSpan()) entry.Dispose(); memory.Dispose(); }
}
