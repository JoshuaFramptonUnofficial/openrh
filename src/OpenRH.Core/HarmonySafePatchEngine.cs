using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;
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

        // HarmonyX replaces these arrays instead of changing them, so the references are a snapshot.
        var info = target.ToPatchInfo();
        var before = (info.prefixes, info.postfixes, info.transpilers, info.finalizers, info.ilmanipulators);

        try
        {
            _harmony.Patch(
                target,
                prefix: prefixHm,
                postfix: postfixHm,
                transpiler: transpilerHm,
                finalizer: finalizerHm,
                ilmanipulator: null);
        }
        catch
        {
            (info.prefixes, info.postfixes, info.transpilers, info.finalizers, info.ilmanipulators) = before;
            Rebuild(target, info);
            throw;
        }
    }

    // When Patch throws, HarmonyX keeps the failed patch registered and leaves the target without its
    // detour, so patches already on that method stop running and later ones fail as well.
    private void Rebuild(MethodBase target, PatchInfo info)
    {
        var patchCount = info.prefixes.Length + info.postfixes.Length + info.transpilers.Length
            + info.finalizers.Length + info.ilmanipulators.Length;
        if (patchCount == 0)
        {
            return;
        }

        try
        {
            // HarmonyX has no public rebuild; unpatching an owner without patches does only that.
            _harmony.CreateProcessor(target).Unpatch(HarmonyPatchType.All, "openrh.no-such-owner");
        }
        catch
        {
            // The caller reports the original failure.
        }
    }
}
