using System.Globalization;
using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Utility;

namespace Hi3Helper.Plugin.GF2.Management.Api;

[GeneratedComClass]
public partial class Gf2LauncherNews : LauncherApiNewsBase
{
    protected override HttpClient ApiResponseHttpClient { get; set; } = new PluginHttpClientBuilder().AllowRedirections().SetTimeout(TimeSpan.FromSeconds(30)).Create();
    private IReadOnlyList<Gf2News> news = [];
    private LauncherPicture? picture;
    private IReadOnlyList<Gf2Carousel> carousel = [];

    protected override async Task<int> InitAsync(CancellationToken token)
    {
        Gf2Api api = new(ApiResponseHttpClient);
        Task<LauncherConfig> config = api.GetConfigAsync(token);
        Task<IReadOnlyList<Gf2News>> entries = api.GetNewsAsync(token);
        Task<IReadOnlyList<Gf2Carousel>> rotations = LoadCarouselAsync(api, token);
        await Task.WhenAll(config, entries, rotations);
        picture = (await config).HeadPicture;
        news = await entries;
        carousel = await rotations;
        return 0;
    }

    public override void GetNewsEntries(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    {
        if (news.Count == 0) { Empty(out handle, out count, out isDisposable, out isAllocated); return; }
        count = news.Count;
        PluginDisposableMemory<LauncherNewsEntry> memory = PluginDisposableMemory<LauncherNewsEntry>.Alloc(count);
        for (int i = 0; i < count; i++)
        {
            Gf2News entry = news[i];
            string date = DateTime.TryParseExact(entry.Date, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime value) ? value.ToString("dd/MM", CultureInfo.InvariantCulture) : entry.Date;
            memory[i].Write(entry.Title, null, entry.Url, date, LauncherNewsEntryType.Info);
        }
        handle = memory.AsSafePointer();
        isDisposable = isAllocated = true;
    }

    public override void GetCarouselEntries(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    {
        IReadOnlyList<Gf2Carousel> items = carousel;
        if (items.Count == 0 && !string.IsNullOrWhiteSpace(picture?.ImageUrl))
            items = [new(Gf2Api.Https(picture.ImageUrl).AbsoluteUri, string.IsNullOrWhiteSpace(picture.ClickUrl)
                ? "https://gf2.sunborngame.com/" : Gf2Api.Https(picture.ClickUrl).AbsoluteUri)];
        if (items.Count == 0) { Empty(out handle, out count, out isDisposable, out isAllocated); return; }
        PluginDisposableMemory<LauncherCarouselEntry> memory = PluginDisposableMemory<LauncherCarouselEntry>.Alloc(items.Count);
        for (int i = 0; i < items.Count; i++) memory[i].Write("少女前线2：追放", items[i].Image, items[i].Url);
        handle = memory.AsSafePointer();
        count = items.Count;
        isDisposable = isAllocated = true;
    }

    public override void GetSocialMediaEntries(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    {
        count = Gf2Presentation.SocialLinks.Count;
        PluginDisposableMemory<LauncherSocialMediaEntry> memory = PluginDisposableMemory<LauncherSocialMediaEntry>.Alloc(count);
        for (int i = 0; i < count; i++)
        {
            Gf2SocialLink item = Gf2Presentation.SocialLinks[i];
            memory[i].WriteIcon(item.Icon);
            memory[i].WriteIconHover(item.Icon);
            memory[i].WriteDescription(item.Name);
            if (item.Url != null) memory[i].WriteClickUrl(item.Url);
            if (item.QrImage != null) { memory[i].WriteQrImage(item.QrImage); memory[i].WriteQrImageDescription(item.Name); }
            memory[i].Flags = LauncherSocialMediaEntryFlag.IconIsPath | LauncherSocialMediaEntryFlag.IconHoverIsPath
                | (item.QrImage != null ? LauncherSocialMediaEntryFlag.QrImageIsPath : LauncherSocialMediaEntryFlag.None);
        }
        handle = memory.AsSafePointer();
        isDisposable = isAllocated = true;
    }

    private static async Task<IReadOnlyList<Gf2Carousel>> LoadCarouselAsync(Gf2Api api, CancellationToken token)
    {
        try { return await api.GetCarouselAsync(token); }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException or TaskCanceledException)
        { return []; } // Artwork remains optional; preserve the head_pic fallback.
    }

    private static void Empty(out nint handle, out int count, out bool isDisposable, out bool isAllocated)
    { handle = 0; count = 0; isDisposable = isAllocated = false; }
}
