using OpenRH.API.Patching;

namespace OpenRH.API.Diagnostics;

public interface IRhLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message);
    void Debug(string message);
}

public sealed record ModuleSummary(
    string Id,
    string Name,
    string Version,
    string Author,
    string Status,
    string? Note = null)
{
    /// <summary>SHA-256 of the module's DLL (lower-case hex), or null when the file is unknown.</summary>
    public string? DllSha256 { get; init; }
}

public sealed record SafePatchSummary(
    string Id,
    string ModuleId,
    string State,
    string TargetType,
    string TargetMethod,
    IReadOnlyList<long> TestedBuilds,
    string? ResolvedTarget = null,
    string? Reason = null)
{
    public static SafePatchSummary FromResult(SafePatchResult result) => new(
        result.Id,
        result.ModuleId,
        result.State.ToString(),
        result.TargetTypeName,
        result.TargetMethodName,
        result.TestedBuilds,
        result.ResolvedTarget,
        result.Reason);
}

/// <summary>Read-only view of what the loader found in this session.</summary>
public interface IRhLoadedMods
{
    /// <summary>Every OpenRH module that was found, including the ones that are not running.</summary>
    IReadOnlyList<ModuleSummary> Modules { get; }

    /// <summary>Code mods that use the loader directly, as "Name vVersion (Author)".</summary>
    IReadOnlyList<string> LegacyMelonMods { get; }

    string RuntimeHost { get; }
}

/// <summary>Used by contexts that do not track loaded mods, such as test doubles.</summary>
public sealed class RhNoLoadedMods : IRhLoadedMods
{
    public static readonly RhNoLoadedMods Instance = new();

    public IReadOnlyList<ModuleSummary> Modules => Array.Empty<ModuleSummary>();
    public IReadOnlyList<string> LegacyMelonMods => Array.Empty<string>();
    public string RuntimeHost => string.Empty;
}

/// <summary>
/// Structured diagnostic summary written to OpenRH/last-session.json so Redline
/// can attach clean loader/patch state to player bug reports.
/// </summary>
public sealed record OpenRhSessionReport(
    string OpenRhVersion,
    string RuntimeHost,
    string StartedAtUtc,
    long? SteamBuildId,
    string? UnityVersion,
    bool AllowUncheckedBuildPatches,
    IReadOnlyList<string> ActiveDataModIds,
    IReadOnlyList<ModuleSummary> OpenRhModules,
    IReadOnlyList<string> LegacyMelonMods,
    IReadOnlyList<SafePatchSummary> Patches)
{
    /// <summary>SHA-256 of OpenRH.Core.dll (lower-case hex), or null when the file is unknown.</summary>
    public string? CoreDllSha256 { get; init; }
}
