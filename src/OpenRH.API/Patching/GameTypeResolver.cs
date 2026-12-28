using System.Reflection;

namespace OpenRH.API.Patching;

/// <summary>
/// Resolves a patch target type name against loaded assemblies. Shared by OpenRH.Core and the
/// offline preflight so both agree on what a name means.
/// </summary>
public static class GameTypeResolver
{
    /// <summary>Finds a class by its name, with or without <c>Il2Cpp.</c> in front. A name without its namespace works when only one class of the game has it. Null when there is none, or more than one.</summary>
    public static Type? Resolve(string targetTypeName, IEnumerable<Assembly> loadedAssemblies)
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

        var assemblies = loadedAssemblies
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

    private static bool IsPriorityGameAssembly(Assembly asm)
    {
        var name = asm.GetName().Name ?? string.Empty;
        return string.Equals(name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Assembly-CSharp-firstpass", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase);
    }
}
