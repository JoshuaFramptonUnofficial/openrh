namespace OpenRH.API;

/// <summary>
/// Semantic version constants and simple comparison helpers for OpenRH API compatibility checks.
/// </summary>
public static class OpenRhVersion
{
    /// <summary>The version of OpenRH this file belongs to, as text.</summary>
    public const string CurrentString = "0.4.0";

    /// <summary>The same version, for comparing.</summary>
    public static readonly Version Current = TryParse(CurrentString, out var version) ? version : new Version(0, 0, 0);

    /// <summary>Reads a version such as <c>0.3.1</c> or <c>v0.3.1-beta.1</c>.</summary>
    public static bool TryParse(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var dashIndex = trimmed.IndexOf('-');
        if (dashIndex >= 0)
        {
            trimmed = trimmed[..dashIndex];
        }

        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        return Version.TryParse(trimmed, out version!);
    }

    /// <summary>True when the version is at least the required one. Compares with the running OpenRH unless <paramref name="actual"/> is given.</summary>
    public static bool IsSatisfied(string? minimumRequired, Version? actual = null)
    {
        if (string.IsNullOrWhiteSpace(minimumRequired))
        {
            return true;
        }

        if (!TryParse(minimumRequired, out var required))
        {
            return false;
        }

        var current = actual ?? Current;
        return current >= required;
    }
}

/// <summary>
/// Declares the minimum OpenRH version required by a mod assembly.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequiresOpenRhAttribute : Attribute
{
    /// <summary>The oldest OpenRH the mod works with.</summary>
    public string MinimumVersion { get; }

    /// <summary>States the oldest OpenRH the mod works with. On an older one the mod stays off and the log says why.</summary>
    public RequiresOpenRhAttribute(string minimumVersion)
    {
        MinimumVersion = minimumVersion;
    }
}
