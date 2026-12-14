using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hi3Helper.Plugin.Core;
using Hi3Helper.Plugin.Core.Management;
using Hi3Helper.Plugin.GF2.Utils;

namespace Hi3Helper.Plugin.GF2;

public partial class Exports : SharedStaticV1Ext<Exports>
{
    static Exports()
    {
        Load<Gf2Plugin>(!RuntimeFeature.IsDynamicCodeCompiled ? new GameVersion(1, 0, 0, 0) : default);
        Gf2Diagnostics.Initialize();
    }

    [UnmanagedCallersOnly(EntryPoint = "TryGetApiExport", CallConvs = [typeof(CallConvCdecl)])]
    public static unsafe int TryGetApiExport(char* exportName, void** delegateP)
    {
        if (exportName != null && delegateP != null && MemoryMarshal.CreateReadOnlySpanFromNullTerminated(exportName).SequenceEqual("SetLoggerCallback"))
        {
            *delegateP = (void*)Gf2Diagnostics.Setter;
            return 0;
        }
        return TryGetApiExportPointer(exportName, delegateP);
    }
}
