using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.GF2.Core.Api;
using Hi3Helper.GF2.Core.Management;
using Hi3Helper.GF2.Core.Utils;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.Core.Utility;

using Hi3Helper.Plugin.GF2.Utils;

namespace Hi3Helper.Plugin.GF2.Management;

[GeneratedComClass]
public partial class Gf2GameManager : GameManagerBase
{
    public Gf2GameManager() => ApiResponseHttpClient = new PluginHttpClientBuilder().AllowRedirections().SetTimeout(TimeSpan.FromMinutes(10)).Create();
    protected override HttpClient ApiResponseHttpClient { get; set; }
    internal HttpClient Http => ApiResponseHttpClient;
    internal string? Root => CurrentGameInstallPath;
    internal LauncherConfig? Released { get; private set; }
    protected override bool HasPreload => false;
    protected override bool IsInstalled => Root != null && CurrentGameVersion != GameVersion.Empty && File.Exists(SafePaths.Resolve(Root, "GF2_Exilium.exe"));
    protected override bool HasUpdate
    {
        get
        {
            if (!IsInstalled || Released == null) return false;
            Dictionary<string, string> local = GameMetadata.Read(Root!);
            if (!Version.TryParse(local.GetValueOrDefault("ClientVersion"), out var client)
                || client < Version.Parse(Released.ClientVersion)) return true;
            try
            {
                Gf2Version cached = Gf2Version.Parse(local.GetValueOrDefault("CacheResVersion") ?? "");
                Gf2Version released = Gf2Version.Parse(Released.ResourceVersion);
                return (cached.Major, cached.Minor, cached.Client, cached.Resource)
                    .CompareTo((released.Major, released.Minor, released.Client, released.Resource)) < 0;
            }
            catch (InvalidDataException) { return true; }
        }
    }
    protected override void SetCurrentGameVersionInner(in GameVersion gameVersion)
        => CurrentGameVersion = gameVersion;
    protected override void SetGamePathInner(string gamePath) => LoadConfig();
    public override void LoadConfig()
    {
        CurrentGameVersion = GameVersion.Empty;
        if (Root == null) return;
        string? version = GameMetadata.Read(Root).GetValueOrDefault("CacheResVersion");
        if (version != null)
        {
            try { Gf2Version v = Gf2Version.Parse(version); CurrentGameVersion = new(v.Major, v.Minor, v.Client, v.Resource); }
            catch (InvalidDataException) { }
        }
    }
    public override void SaveConfig() { }
    protected override async Task<int> InitAsync(CancellationToken token)
    {
        Released = await new Gf2Api(Http).GetConfigAsync(token);
        Gf2Version v = Gf2Version.Parse(Released.ResourceVersion);
        ApiGameVersion = new(v.Major, v.Minor, v.Client, v.Resource);
        LoadConfig();
        return 0;
    }
    protected override Task<string?> FindExistingInstallPathAsyncInner(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(IsInstalled ? Root : null);
    }
}
