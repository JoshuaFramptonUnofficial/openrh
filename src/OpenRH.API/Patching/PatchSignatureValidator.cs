using System.Reflection;

namespace OpenRH.API.Patching;

/// <summary>
/// Checks Prefix/Postfix/Finalizer parameters against a target using the injection rules of
/// HarmonyX 2.10.2 (the version MelonLoader ships), so mistakes are named before Harmony fails.
/// Anything not clearly wrong is accepted.
/// </summary>
public static class PatchSignatureValidator
{
    private const BindingFlags FieldFlags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Returns a description of the first mismatch, or null if none was found.</summary>
    public static string? Validate(MethodBase target, MethodInfo? prefix, MethodInfo? postfix, MethodInfo? finalizer)
    {
        return Check(target, prefix, "Prefix", isPostfix: false)
            ?? Check(target, postfix, "Postfix", isPostfix: true)
            ?? Check(target, finalizer, "Finalizer", isPostfix: false);
    }

    private static string? Check(MethodBase target, MethodInfo? patch, string kind, bool isPostfix)
    {
        if (patch is null)
        {
            return null;
        }

        var parameters = patch.GetParameters();

        // A non-void postfix whose first parameter has its return type receives the value passed through.
        var skip = isPostfix && patch.ReturnType != typeof(void)
            && parameters.Length > 0 && parameters[0].ParameterType == patch.ReturnType ? 1 : 0;

        var originals = target.GetParameters();
        foreach (var parameter in parameters.Skip(skip))
        {
            // [HarmonyArgument] renames parameters; leave those to Harmony.
            if (HasHarmonyArgument(parameter.CustomAttributes)
                || HasHarmonyArgument(patch.CustomAttributes)
                || (patch.DeclaringType is not null && HasHarmonyArgument(patch.DeclaringType.CustomAttributes)))
            {
                continue;
            }

            var problem = CheckParameter(target, originals, parameter);
            if (problem is not null)
            {
                var available = originals.Length == 0 ? "(none)" : string.Join(", ", originals.Select(p => p.Name));
                return $"{kind} parameter '{parameter.Name}' {problem} Target {target.DeclaringType?.FullName}.{target.Name} has parameters: {available}.";
            }
        }

        return null;
    }

    private static string? CheckParameter(MethodBase target, ParameterInfo[] originals, ParameterInfo parameter)
    {
        var name = parameter.Name ?? string.Empty;
        var type = parameter.ParameterType;

        switch (name)
        {
            // Harmony accepts these with any type; __instance is simply null on a static target.
            case "__instance":
            case "__originalMethod":
            case "__runOriginal":
            case "__args":
            case "__state":
            case "__exception":
                return null;
            case "__result":
                var returnType = (target as MethodInfo)?.ReturnType ?? typeof(void);
                if (returnType == typeof(void))
                {
                    return "cannot be used: the target returns void.";
                }

                var wanted = type.IsByRef && !returnType.IsByRef ? type.GetElementType()! : type;
                return wanted.IsAssignableFrom(returnType)
                    ? null
                    : $"has type {wanted.Name}, which cannot receive the return type {returnType.Name}.";
        }

        if (name.StartsWith("___", StringComparison.Ordinal))
        {
            return HasField(target.DeclaringType, name[3..]) ? null : "names a field that does not exist on the target type.";
        }

        int index;
        if (name.StartsWith("__", StringComparison.Ordinal))
        {
            if (!int.TryParse(name[2..], out index) || index < 0 || index >= originals.Length)
            {
                return "is not a known injection or a valid argument index.";
            }
        }
        else
        {
            index = Array.FindIndex(originals, p => string.Equals(p.Name, name, StringComparison.Ordinal));
            if (index < 0)
            {
                // Harmony also accepts delegates that bind to a method on the target.
                return typeof(Delegate).IsAssignableFrom(type) ? null : "does not match any parameter of the target.";
            }
        }

        var originalType = originals[index].ParameterType;
        return Compatible(Element(type), Element(originalType), byValue: !type.IsByRef && !originalType.IsByRef)
            ? null
            : $"has type {Element(type).Name}, but the target's parameter is {Element(originalType).Name}.";
    }

    private static Type Element(Type type) => type.IsByRef ? type.GetElementType()! : type;

    private static bool Compatible(Type patch, Type original, bool byValue)
    {
        // Downcasts and interfaces may be fine at runtime, so only unrelated types are rejected.
        return patch.IsAssignableFrom(original)
            || original.IsAssignableFrom(patch)
            || patch.IsInterface
            || original.IsInterface
            || patch.ContainsGenericParameters
            || original.ContainsGenericParameters
            || (IsIntegral(patch) && IsIntegral(original))
            || (byValue && ((IsFloating(patch) && IsFloating(original)) || (IsPointerSized(patch) && IsPointerSized(original))));
    }

    // Harmony loads the argument as is; by value the runtime converts between these on the stack.
    private static bool IsFloating(Type type) => type == typeof(float) || type == typeof(double);

    private static bool IsPointerSized(Type type) => type.IsPointer || IsIntegral(type);

    private static bool IsIntegral(Type type) =>
        type.IsEnum || (type.IsPrimitive && type != typeof(float) && type != typeof(double));

    private static bool HasField(Type? type, string fieldName)
    {
        // "___3" addresses a declared field by position.
        if (int.TryParse(fieldName, out var position))
        {
            return type is not null && position >= 0 && position < type.GetFields(FieldFlags).Length;
        }

        for (; type is not null; type = type.BaseType)
        {
            if (type.GetField(fieldName, FieldFlags) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasHarmonyArgument(IEnumerable<CustomAttributeData> attributes) =>
        attributes.Any(a => a.AttributeType.Name.StartsWith("HarmonyArgument", StringComparison.Ordinal));
}
