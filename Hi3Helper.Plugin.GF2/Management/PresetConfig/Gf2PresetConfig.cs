using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.Core.Management.Api;
using Hi3Helper.Plugin.Core.Management.PresetConfig;

using Hi3Helper.Plugin.GF2.Management.Api;

namespace Hi3Helper.Plugin.GF2.Management.PresetConfig;

[GeneratedComClass]
public partial class Gf2PresetConfig : PluginPresetConfigBase
{
    public override string GameName => "Girls' Frontline 2: Exilium";
    public override string GameExecutableName => "GF2_Exilium.exe";
    public override string GameAppDataPath => (GameManager as Gf2GameManager)?.Root ?? string.Empty;
    public override string GameLogFileName => "Player.log";
    public override string GameVendorName => "Sunborn";
    public override string GameRegistryKeyName => "Hi3Helper.Plugin.GF2.CN";
    public override string ProfileName => "GF2Cn";
    public override string ZoneDescription => "少女前线2：追放（中国大陆官方服）";
    public override string ZoneName => "Mainland China";
    public override string ZoneFullName => "少女前线2：追放";
    public override string ZoneLogoUrl => string.Empty;
    public override string ZonePosterUrl => string.Empty;
    public override string ZoneHomePageUrl => "https://gf2.sunborngame.com/";
    public override GameReleaseChannel ReleaseChannel => GameReleaseChannel.Public;
    public override string GameMainLanguage => "zh-CN";
    public override string LauncherGameDirectoryName => "GF2 Game";
    public override List<string> SupportedLanguages => ["Chinese"];
    public override ILauncherApiMedia? LauncherApiMedia { get => field ??= new Gf2LauncherMedia(); set; }
    public override ILauncherApiNews? LauncherApiNews { get => field ??= new Gf2LauncherNews(); set; }
    public override IGameManager? GameManager { get => field ??= new Gf2GameManager(); set; }
    public override IGameInstaller? GameInstaller { get => field ??= new Gf2GameInstaller((Gf2GameManager)GameManager!); set; }
    protected override Task<int> InitAsync(CancellationToken token) => Task.FromResult(0);
}
