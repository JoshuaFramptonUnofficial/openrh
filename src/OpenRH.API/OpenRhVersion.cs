namespace OpenRH.API;

/// <summary>
/// Semantic version constants and simple comparison helpers for OpenRH API compatibility checks.
/// </summary>
public static class OpenRhVersion
{
    public const string CurrentString = "0.3.0";
    public static readonly Version Current = new(0, 3, 0);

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
    public string MinimumVersion { get; }

    public RequiresOpenRhAttribute(string minimumVersion)
    {
        MinimumVersion = minimumVersion;
    }
}
