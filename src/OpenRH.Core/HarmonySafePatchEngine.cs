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

    public Type? ResolveType(string targetTypeName)
    {
        if (string.IsNullOrWhiteSpace(targetTypeName))
        {
            return null;
        }

        var direct = Type.GetType(targetTypeName, throwOnError: false);
        if (direct is not null)
        {
            return direct;
        }

        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .OrderByDescending(IsPriorityGameAssembly)
            .ToArray();

        // 1. Exact full name or Il2Cpp.<name> match.
        var il2CppCandidate = targetTypeName.StartsWith("Il2Cpp.", StringComparison.Ordinal)
            ? targetTypeName
            : $"Il2Cpp.{targetTypeName}";

        foreach (var asm in assemblies)
        {
            var exact = asm.GetType(targetTypeName, throwOnError: false, ignoreCase: false);
            if (exact is not null)
            {
                return exact;
            }

            var prefixed = asm.GetType(il2CppCandidate, throwOnError: false, ignoreCase: false);
            if (prefixed is not null)
            {
                return prefixed;
            }
        }

        // 2. Short-name fallback only when unambiguous inside game assemblies.
        var shortMatches = new List<Type>();
        foreach (var asm in assemblies.Where(IsPriorityGameAssembly))
        {
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray();
            }

            foreach (var t in types)
            {
                if (string.Equals(t.Name, targetTypeName, StringComparison.Ordinal))
                {
                    shortMatches.Add(t);
                }
            }
        }

        return shortMatches.Count == 1 ? shortMatches[0] : null;
    }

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

    private static bool IsPriorityGameAssembly(Assembly asm)
    {
        var name = asm.GetName().Name ?? string.Empty;
        return string.Equals(name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Assembly-CSharp-firstpass", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase);
    }
}
