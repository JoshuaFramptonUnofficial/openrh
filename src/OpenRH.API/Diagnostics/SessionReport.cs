using OpenRH.API.Patching;

namespace OpenRH.API.Diagnostics;

/// <summary>Writes to the loader's log, which Redline shows on its OpenRH page.</summary>
public interface IRhLogger
{
    /// <summary>Something worth knowing.</summary>
    void Info(string message);

    /// <summary>Something went wrong and the mod copes.</summary>
    void Warn(string message);

    /// <summary>Something does not work.</summary>
    void Error(string message);

    /// <summary>Only written when the loader's debug mode is on.</summary>
    void Debug(string message);
}

/// <summary>One module as it is shown to players.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Version">Its version.</param>
/// <param name="Author">Who made it.</param>
/// <param name="Status"><c>Active</c>, <c>Dormant</c> (the mod it belongs to is off), <c>IncompatibleVersion</c> (needs a newer OpenRH) or <c>Error</c>.</param>
/// <param name="Note">Why it is not active.</param>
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

/// <summary>One patch as it stands in <c>last-session.json</c>.</summary>
/// <param name="Id">The patch.</param>
/// <param name="ModuleId">Its module.</param>
/// <param name="State">The name of a <see cref="PatchState"/>.</param>
/// <param name="TargetType">The game's class.</param>
/// <param name="TargetMethod">The method.</param>
/// <param name="TestedBuilds">The Steam builds it was tried on.</param>
/// <param name="ResolvedTarget">The method that was found.</param>
/// <param name="Reason">Why it is off.</param>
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
    /// <summary>Makes the summary of a result.</summary>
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

    /// <summary>The loader underneath and its version.</summary>
    string RuntimeHost { get; }
}

/// <summary>Used by contexts that do not track loaded mods, such as test doubles.</summary>
public sealed class RhNoLoadedMods : IRhLoadedMods
{
    /// <summary>The only one there is.</summary>
    public static readonly RhNoLoadedMods Instance = new();

    /// <inheritdoc/>
    public IReadOnlyList<ModuleSummary> Modules => Array.Empty<ModuleSummary>();

    /// <inheritdoc/>
    public IReadOnlyList<string> LegacyMelonMods => Array.Empty<string>();

    /// <inheritdoc/>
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
