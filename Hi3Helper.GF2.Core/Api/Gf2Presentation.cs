namespace Hi3Helper.GF2.Core.Api;

public sealed record Gf2SocialLink(string Name, string Icon, string? Url = null, string? QrImage = null);
public sealed record Gf2Carousel(string Image, string Url);

public static class Gf2Presentation
{
    public const string HomeVideo = "https://gf2-cn.cdn.sunborngame.com/website/official_zf/pc/videos/home-video-pc_d886712172.mp4";
    private const string Images = "https://gf2-cn.cdn.sunborngame.com/website/official_zf/pc/image2/";
    public static IReadOnlyList<Gf2SocialLink> SocialLinks { get; } = Array.AsReadOnly<Gf2SocialLink>(
    [
        new("官方社区", Images + "icon-10_4e8778ad78.png", "https://gf2-bbs.exiliumgf.com/"),
        new("微博", Images + "icon-2_a5c633d246.png", "https://weibo.com/u/7367502517"),
        new("微信公众号", Images + "icon-4_cdf6fc2ac7.png", QrImage: Images + "QRCODE_44ff38539f.png"),
        new("哔哩哔哩", Images + "icon-7_03913fb88d.png", "https://space.bilibili.com/697654195"),
        new("TapTap", Images + "icon-5_e97e33621b.png", "https://www.taptap.cn/app/190930"),
        new("百度贴吧", Images + "icon-6_837783c1da.png", "https://tieba.baidu.com/f?ie=utf-8&kw=%E5%B0%91%E5%89%8D2"),
        new("好游快爆", Images + "icon-8_dcf82c4025.png", "https://www.3839.com/a/122852.htm")
    ]);
}
