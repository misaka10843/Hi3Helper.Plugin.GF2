using System.Runtime.InteropServices.Marshalling;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management.PresetConfig;
using Hi3Helper.Plugin.Core.Update;
using Hi3Helper.Plugin.GF2.Management.PresetConfig;

namespace Hi3Helper.Plugin.GF2;

[GeneratedComClass]
public partial class Gf2Plugin : PluginBase
{
    private static DateTime creation = new(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
    private readonly Gf2PresetConfig preset = new();
    public override void GetPluginName(out string result) => result = "Girls' Frontline 2: Exilium Plugin";
    public override void GetPluginDescription(out string result) => result = "少女前线2：追放 — China official server";
    public override void GetPluginAuthor(out string result) => result = "Hi3Helper.Plugin.GF2 contributors";
    public override unsafe void GetPluginCreationDate(out DateTime* result) { fixed (DateTime* p = &creation) result = p; }
    public override void GetPresetConfigCount(out int count) => count = 1;
    public override void GetPresetConfig(int index, out IPluginPresetConfig result)
        => result = index == 0 ? preset : throw new ArgumentOutOfRangeException(nameof(index));
    public override void GetPluginSelfUpdater(out IPluginSelfUpdate? selfUpdate) => selfUpdate = new SelfUpdate();
    public override void GetPluginAppIconUrl(out string result) => result = string.Empty;
    public override void GetNotificationPosterUrl(out string result) => result = string.Empty;
}
