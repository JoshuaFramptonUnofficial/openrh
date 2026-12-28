using System.Reflection;

namespace OpenRH.API.Patching;

/// <summary>What became of a patch.</summary>
public enum PatchState
{
    /// <summary>It runs, on a game build it was tested on or without a list of builds.</summary>
    Applied,

    /// <summary>It runs, but this game build is not in its list.</summary>
    AppliedUncheckedBuild,

    /// <summary>The player switched it off.</summary>
    DisabledByConfig,

    /// <summary>This game build is not in its list, and the player does not allow that.</summary>
    DisabledUncheckedBuild,

    /// <summary>The game has no such class (any more).</summary>
    DisabledMissingType,

    /// <summary>The class has no such method (any more).</summary>
    DisabledMissingMethod,

    /// <summary>Several methods have that name. State <c>ParameterTypeNames</c>.</summary>
    DisabledAmbiguousMethod,

    /// <summary>It does not fit the method, or applying it failed. The reason says which.</summary>
    DisabledError
}

/// <summary>
/// Marks a static patch holder class or method for discovery by <see cref="ISafePatchRegistry.RegisterAll"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class RhSafePatchAttribute : Attribute
{
    /// <summary>A name that never changes. Players use it to switch the patch off.</summary>
    public string Id { get; }

    /// <summary>The game's class, with its namespace when it has one.</summary>
    public string TargetTypeName { get; }

    /// <summary>The method. A constructor is <c>.ctor</c>.</summary>
    public string TargetMethodName { get; }

    /// <summary>The Steam builds you tried it on.</summary>
    public long[] TestedBuilds { get; }

    /// <summary>The types of the parameters, to pick one of several methods with the same name.</summary>
    public string[]? ParameterTypeNames { get; set; }

    /// <summary>What the patch does, for people who read the code.</summary>
    public string? Description { get; set; }

    /// <summary>Marks a static class whose methods <c>Prefix</c>, <c>Postfix</c>, <c>Finalizer</c> or <c>Transpiler</c> change a method of the game.</summary>
    public RhSafePatchAttribute(
        string id,
        string targetTypeName,
        string targetMethodName,
        params long[] testedBuilds)
    {
        Id = id;
        TargetTypeName = targetTypeName;
        TargetMethodName = targetMethodName;
        TestedBuilds = testedBuilds ?? Array.Empty<long>();
    }
}

/// <summary>Everything about one patch, for <see cref="ISafePatchRegistry.Apply"/>.</summary>
/// <param name="Id">A name that never changes.</param>
/// <param name="ModuleId">The module it belongs to.</param>
/// <param name="TargetTypeName">The game's class.</param>
/// <param name="TargetMethodName">The method.</param>
/// <param name="TestedBuilds">The Steam builds it was tried on.</param>
/// <param name="Prefix">Runs before the method.</param>
/// <param name="Postfix">Runs after it.</param>
/// <param name="Transpiler">Rewrites the method's code. Does not work on the game's own methods, which are not C# any more.</param>
/// <param name="Finalizer">Runs after it, also when it failed.</param>
/// <param name="ParameterTypeNames">Picks one of several methods with the same name.</param>
/// <param name="Description">What it does.</param>
public sealed record SafePatchDescriptor(
    string Id,
    string ModuleId,
    string TargetTypeName,
    string TargetMethodName,
    IReadOnlyList<long> TestedBuilds,
    MethodInfo? Prefix = null,
    MethodInfo? Postfix = null,
    MethodInfo? Transpiler = null,
    MethodInfo? Finalizer = null,
    IReadOnlyList<string>? ParameterTypeNames = null,
    string? Description = null);

/// <summary>What became of one patch.</summary>
/// <param name="Id">The patch.</param>
/// <param name="ModuleId">Its module.</param>
/// <param name="State">Whether it runs, or why not.</param>
/// <param name="TargetTypeName">The game's class as the patch names it.</param>
/// <param name="TargetMethodName">The method as the patch names it.</param>
/// <param name="TestedBuilds">The Steam builds it was tried on.</param>
/// <param name="ResolvedTarget">The method that was found.</param>
/// <param name="Reason">Why it is off, in words.</param>
public sealed record SafePatchResult(
    string Id,
    string ModuleId,
    PatchState State,
    string TargetTypeName,
    string TargetMethodName,
    IReadOnlyList<long> TestedBuilds,
    string? ResolvedTarget = null,
    string? Reason = null);

/// <summary>Applies patches after checking that they fit, and remembers what became of each.</summary>
public interface ISafePatchRegistry
{
    /// <summary>Every patch of this session.</summary>
    IReadOnlyList<SafePatchResult> Results { get; }

    /// <summary>Applies one patch from code. Marking a class with <see cref="RhSafePatchAttribute"/> is simpler.</summary>
    SafePatchResult Apply(SafePatchDescriptor descriptor);

    /// <summary>Applies every marked patch class of an assembly. OpenRH does this for your module.</summary>
    IReadOnlyList<SafePatchResult> RegisterAll(string moduleId, Assembly assembly);

    /// <summary>What became of one patch, or null when it is unknown.</summary>
    SafePatchResult? GetResult(string patchId);
}

/// <summary>
/// Low-level patch backend implemented by OpenRH.Core (HarmonyX) or a mock in unit tests.
/// </summary>
public interface ISafePatchEngine
{
    /// <summary>Finds a class of the game, or null.</summary>
    Type? ResolveType(string targetTypeName);

    /// <summary>Puts the patch in place.</summary>
    void ApplyPatch(
        string patchId,
        MethodBase target,
        MethodInfo? prefix,
        MethodInfo? postfix,
        MethodInfo? transpiler,
        MethodInfo? finalizer = null);
}

/// <summary>
/// Pure, testable coordinator that verifies target types, method signatures, game-build
/// checks, and kill-switches before handing off to <see cref="ISafePatchEngine"/>.
/// </summary>
public sealed class SafePatchCoordinator : ISafePatchRegistry
{
    private const BindingFlags TargetFlags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private const int MaxErrorLength = 500;

    private readonly ISafePatchEngine _engine;
    private readonly Func<long?> _getSteamBuildId;
    private readonly Func<string, bool> _isDisabledByConfig;
    private readonly Func<bool> _allowUncheckedBuilds;
    private readonly Action<string, bool>? _log;
    private readonly List<SafePatchResult> _results = new();
    private readonly Dictionary<string, SafePatchResult> _resultsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Type Holder, string Id, string TargetType, string TargetMethod, string Parameters), SafePatchResult> _appliedHolders = new();

    /// <summary>Creates a coordinator. For OpenRH itself; a mod does not need it.</summary>
    public SafePatchCoordinator(
        ISafePatchEngine engine,
        Func<long?> getSteamBuildId,
        Func<string, bool> isDisabledByConfig,
        Func<bool> allowUncheckedBuilds,
        Action<string, bool>? log = null)
    {
        _engine = engine;
        _getSteamBuildId = getSteamBuildId;
        _isDisabledByConfig = isDisabledByConfig;
        _allowUncheckedBuilds = allowUncheckedBuilds;
        _log = log;
    }

    /// <inheritdoc/>
    public IReadOnlyList<SafePatchResult> Results => _results;

    /// <inheritdoc/>
    public SafePatchResult? GetResult(string patchId)
    {
        return _resultsById.TryGetValue(patchId, out var result) ? result : null;
    }

    /// <inheritdoc/>
    public SafePatchResult Apply(SafePatchDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (string.IsNullOrWhiteSpace(descriptor.Id))
        {
            throw new ArgumentException("Patch Id is required.", nameof(descriptor));
        }

        if (descriptor.Prefix is null && descriptor.Postfix is null && descriptor.Transpiler is null && descriptor.Finalizer is null)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledError,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: "Patch declared no Prefix, Postfix, Transpiler, or Finalizer method."));
        }

        if (_isDisabledByConfig(descriptor.Id))
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledByConfig,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: "Disabled via UserData/OpenRH.cfg kill-switch."));
        }

        var currentBuild = _getSteamBuildId();
        var isBuildChecked = currentBuild.HasValue && descriptor.TestedBuilds.Contains(currentBuild.Value);
        if (!isBuildChecked && descriptor.TestedBuilds.Count > 0 && !_allowUncheckedBuilds())
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledUncheckedBuild,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: $"Game build {currentBuild?.ToString() ?? "unknown"} is not in tested builds [{string.Join(", ", descriptor.TestedBuilds)}] and unchecked patches are disabled."));
        }

        Type? targetType;
        try
        {
            targetType = _engine.ResolveType(descriptor.TargetTypeName);
        }
        catch (Exception ex)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledError,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: $"Error resolving type '{descriptor.TargetTypeName}': {ex.Message}"));
        }

        if (targetType is null)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledMissingType,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: $"Target type '{descriptor.TargetTypeName}' was not found in loaded assemblies."));
        }

        MethodBase? resolvedMethod;
        PatchState resolveState;
        string? resolveError;
        string resolvedDisplay;
        try
        {
            (resolvedMethod, resolveState, resolveError) = ResolveMethod(
                targetType,
                descriptor.TargetMethodName,
                descriptor.ParameterTypeNames);
            resolvedDisplay = resolvedMethod is null ? string.Empty : FormatMethodSignature(resolvedMethod);
        }
        catch (Exception ex)
        {
            // Reading members throws when a signature mentions a type the game no longer has.
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledError,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: $"Error resolving method '{descriptor.TargetMethodName}': {DescribeException(ex)}"));
        }

        if (resolvedMethod is null)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                resolveState,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                Reason: resolveError));
        }

        string? mismatch = null;
        try
        {
            mismatch = PatchSignatureValidator.Validate(
                resolvedMethod, descriptor.Prefix, descriptor.Postfix, descriptor.Finalizer);
        }
        catch (Exception ex)
        {
            // The check is advisory: if it cannot run, let Harmony decide.
            _log?.Invoke($"[SafePatch] {descriptor.Id}: signature check skipped: {DescribeException(ex)}", true);
        }

        if (mismatch is not null)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledError,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                ResolvedTarget: resolvedDisplay,
                Reason: $"Patch signature mismatch: {mismatch}"));
        }

        try
        {
            _engine.ApplyPatch(
                descriptor.Id,
                resolvedMethod,
                descriptor.Prefix,
                descriptor.Postfix,
                descriptor.Transpiler,
                descriptor.Finalizer);
        }
        catch (Exception ex)
        {
            return Record(new SafePatchResult(
                descriptor.Id,
                descriptor.ModuleId,
                PatchState.DisabledError,
                descriptor.TargetTypeName,
                descriptor.TargetMethodName,
                descriptor.TestedBuilds,
                ResolvedTarget: resolvedDisplay,
                Reason: $"Patch engine failed: {DescribeException(ex)}"));
        }

        var appliedState = (!isBuildChecked && descriptor.TestedBuilds.Count > 0)
            ? PatchState.AppliedUncheckedBuild
            : PatchState.Applied;

        var note = appliedState == PatchState.AppliedUncheckedBuild
            ? $"Applied on unchecked game build {currentBuild?.ToString() ?? "unknown"} (tested: {string.Join(", ", descriptor.TestedBuilds)})."
            : null;

        return Record(new SafePatchResult(
            descriptor.Id,
            descriptor.ModuleId,
            appliedState,
            descriptor.TargetTypeName,
            descriptor.TargetMethodName,
            descriptor.TestedBuilds,
            ResolvedTarget: resolvedDisplay,
            Reason: note));
    }

    /// <inheritdoc/>
    public IReadOnlyList<SafePatchResult> RegisterAll(string moduleId, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var added = new List<SafePatchResult>();

        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray();
            _log?.Invoke(
                $"[SafePatch] {moduleId}: {ex.Types.Length - types.Length} type(s) could not be loaded, so any patches in them are missing: {ex.LoaderExceptions.FirstOrDefault()?.Message}",
                true);
        }

        foreach (var holderType in types)
        {
            try
            {
                RegisterHolder(moduleId, holderType, added);
            }
            catch (Exception ex)
            {
                // One unreadable patch class must not stop the rest of the module's patches.
                added.Add(Record(new SafePatchResult(
                    holderType.FullName ?? holderType.Name,
                    moduleId,
                    PatchState.DisabledError,
                    string.Empty,
                    string.Empty,
                    Array.Empty<long>(),
                    Reason: $"Could not read patch class: {DescribeException(ex)}")));
            }
        }

        return added;
    }

    private void RegisterHolder(string moduleId, Type holderType, List<SafePatchResult> added)
    {
        var attrs = holderType.GetCustomAttributes<RhSafePatchAttribute>(inherit: false).ToArray();
        if (attrs.Length == 0)
        {
            return;
        }

        const BindingFlags patchFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var prefix = holderType.GetMethod("Prefix", patchFlags);
        var postfix = holderType.GetMethod("Postfix", patchFlags);
        var transpiler = holderType.GetMethod("Transpiler", patchFlags);
        var finalizer = holderType.GetMethod("Finalizer", patchFlags);

        foreach (var attr in attrs)
        {
            // An assembly with several modules is registered once per module; Harmony would run its
            // patches once per registration.
            var key = (holderType, attr.Id, attr.TargetTypeName, attr.TargetMethodName,
                string.Join(",", attr.ParameterTypeNames ?? Array.Empty<string>()));
            if (_appliedHolders.TryGetValue(key, out var existing))
            {
                added.Add(existing);
                continue;
            }

            var result = Apply(new SafePatchDescriptor(
                Id: attr.Id,
                ModuleId: moduleId,
                TargetTypeName: attr.TargetTypeName,
                TargetMethodName: attr.TargetMethodName,
                TestedBuilds: attr.TestedBuilds,
                Prefix: prefix,
                Postfix: postfix,
                Transpiler: transpiler,
                Finalizer: finalizer,
                ParameterTypeNames: attr.ParameterTypeNames,
                Description: attr.Description));
            added.Add(result);

            if (result.State is PatchState.Applied or PatchState.AppliedUncheckedBuild)
            {
                _appliedHolders[key] = result;
            }
        }
    }

    /// <summary>Finds the one method a patch means, or says why there is none.</summary>
    public static (MethodBase? Method, PatchState ErrorState, string? Error) ResolveMethod(
        Type targetType,
        string methodName,
        IReadOnlyList<string>? parameterTypeNames)
    {
        IEnumerable<MethodBase> candidates;
        if (string.Equals(methodName, ".ctor", StringComparison.Ordinal))
        {
            candidates = targetType.GetConstructors(TargetFlags);
        }
        else if (string.Equals(methodName, ".cctor", StringComparison.Ordinal))
        {
            candidates = targetType.TypeInitializer is not null
                ? new MethodBase[] { targetType.TypeInitializer }
                : Array.Empty<MethodBase>();
        }
        else
        {
            var methods = new List<MethodBase>();
            for (var cursor = targetType; cursor is not null; cursor = cursor.BaseType)
            {
                foreach (var m in cursor.GetMethods(TargetFlags))
                {
                    if (string.Equals(m.Name, methodName, StringComparison.Ordinal))
                    {
                        methods.Add(m);
                    }
                }

                if (methods.Count > 0)
                {
                    break;
                }
            }

            candidates = methods;
        }

        var list = candidates.ToList();
        if (list.Count == 0)
        {
            return (null, PatchState.DisabledMissingMethod,
                $"Method '{methodName}' was not found on '{targetType.FullName}'.");
        }

        if (parameterTypeNames is not null)
        {
            list = list.Where(m => ParametersMatch(m.GetParameters(), parameterTypeNames)).ToList();
            if (list.Count == 0)
            {
                return (null, PatchState.DisabledMissingMethod,
                    $"No overload of '{targetType.FullName}.{methodName}' matched parameters ({string.Join(", ", parameterTypeNames)}).");
            }
        }

        if (list.Count > 1)
        {
            return (null, PatchState.DisabledAmbiguousMethod,
                $"Multiple overloads ({list.Count}) of '{targetType.FullName}.{methodName}' matched; specify ParameterTypeNames.");
        }

        return (list[0], PatchState.Applied, null);
    }

    // Harmony's outer message is often just "IL Compile Error"; the cause is the innermost exception.
    private static string DescribeException(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException is not null)
        {
            inner = inner.InnerException;
        }

        var text = ReferenceEquals(inner, ex)
            ? ex.Message
            : $"{ex.Message} -> {inner.GetType().Name}: {inner.Message}";
        text = string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= MaxErrorLength ? text : text[..(MaxErrorLength - 3)] + "...";
    }

    private static bool ParametersMatch(ParameterInfo[] actual, IReadOnlyList<string> expected)
    {
        if (actual.Length != expected.Count)
        {
            return false;
        }

        for (var i = 0; i < actual.Length; i++)
        {
            var expectedName = expected[i].Trim();
            var pType = actual[i].ParameterType;
            var matchesFull = string.Equals(pType.FullName, expectedName, StringComparison.Ordinal);
            var matchesShort = string.Equals(pType.Name, expectedName, StringComparison.Ordinal);
            var matchesNoIl2CppPrefix = pType.FullName is not null &&
                pType.FullName.StartsWith("Il2Cpp", StringComparison.Ordinal) &&
                string.Equals(StripIl2CppNamespace(pType.FullName), expectedName, StringComparison.Ordinal);

            if (!matchesFull && !matchesShort && !matchesNoIl2CppPrefix)
            {
                return false;
            }
        }

        return true;
    }

    private static string StripIl2CppNamespace(string fullName)
    {
        return fullName.StartsWith("Il2Cpp.", StringComparison.Ordinal)
            ? fullName["Il2Cpp.".Length..]
            : fullName;
    }

    private static string FormatMethodSignature(MethodBase method)
    {
        var typeName = method.DeclaringType?.FullName ?? "<global>";
        var args = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name));
        return $"{typeName}.{method.Name}({args})";
    }

    private SafePatchResult Record(SafePatchResult result)
    {
        _results.Add(result);
        _resultsById[result.Id] = result;

        var isWarning = result.State is not PatchState.Applied;
        var summary = $"[SafePatch] {result.Id} -> {result.State}"
            + (result.ResolvedTarget is not null ? $" ({result.ResolvedTarget})" : string.Empty)
            + (result.Reason is not null ? $" — {result.Reason}" : string.Empty);
        _log?.Invoke(summary, isWarning);
        return result;
    }
}
