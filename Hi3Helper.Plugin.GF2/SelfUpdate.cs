using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.Plugin.Core.Update;
using Hi3Helper.Plugin.Core.Utility;

namespace Hi3Helper.Plugin.GF2;

[GeneratedComClass]
internal partial class SelfUpdate : PluginSelfUpdateBase
{
    private static readonly string[] CdnUrls =
    [
        "https://cl-plugins.sakurakoi.top/GF2/",
        "https://github.com/misaka10843/CollapsePlugin-ReleaseRepo/raw/main/GF2/"
    ];

    protected override ReadOnlySpan<string> BaseCdnUrlSpan => CdnUrls;
    protected override HttpClient UpdateHttpClient { get; } = new PluginHttpClientBuilder().AllowRedirections().Create();
}
