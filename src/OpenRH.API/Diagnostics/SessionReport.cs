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
    string? Note = null);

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
    IReadOnlyList<SafePatchSummary> Patches);
