using System.Reflection;
using HarmonyLib;
using OpenRH.API.Patching;

namespace OpenRH.Core;

internal sealed class HarmonySafePatchEngine : ISafePatchEngine
{
    private readonly HarmonyLib.Harmony _harmony;

    public HarmonySafePatchEngine(string harmonyId = "openrh.core.safepatch")
    {
        _harmony = new HarmonyLib.Harmony(harmonyId);
    }

    public Type? ResolveType(string targetTypeName) =>
        GameTypeResolver.Resolve(targetTypeName, AppDomain.CurrentDomain.GetAssemblies());

    public void ApplyPatch(
        string patchId,
        MethodBase target,
        MethodInfo? prefix,
        MethodInfo? postfix,
        MethodInfo? transpiler,
        MethodInfo? finalizer = null)
    {
        var prefixHm = prefix is not null ? new HarmonyMethod(prefix) : null;
        var postfixHm = postfix is not null ? new HarmonyMethod(postfix) : null;
        var transpilerHm = transpiler is not null ? new HarmonyMethod(transpiler) : null;
        var finalizerHm = finalizer is not null ? new HarmonyMethod(finalizer) : null;

        _harmony.Patch(
            target,
            prefix: prefixHm,
            postfix: postfixHm,
            transpiler: transpilerHm,
            finalizer: finalizerHm,
            ilmanipulator: null);
    }
}
