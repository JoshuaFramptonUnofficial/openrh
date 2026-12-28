namespace OpenRH.API.Overlay;

/// <summary>
/// A key, alone or together with Ctrl, Shift and Alt (left or right). Written as <c>"Insert"</c> or
/// <c>"Ctrl+Shift+Insert"</c>; <see cref="Key"/> is a Unity Input System key name.
/// </summary>
/// <param name="Key">The key, such as <c>Insert</c>.</param>
/// <param name="Ctrl">Ctrl is held too.</param>
/// <param name="Shift">Shift is held too.</param>
/// <param name="Alt">Alt is held too.</param>
public sealed record RhKeyCombo(string Key, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    /// <summary>True when Ctrl, Shift or Alt belongs to it.</summary>
    public bool HasModifier => Ctrl || Shift || Alt;

    /// <summary>Only checks the form. Whether a key of that name exists is up to the game's keyboard.</summary>
    public static bool TryParse(string? text, out RhKeyCombo combo)
    {
        combo = new RhKeyCombo(string.Empty);
        var parts = (text ?? string.Empty).Split('+', StringSplitOptions.TrimEntries);
        var (ctrl, shift, alt) = (false, false, false);
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                    ctrl = true;
                    break;
                case "shift":
                    shift = true;
                    break;
                case "alt":
                    alt = true;
                    break;
                default:
                    return false;
            }
        }

        if (parts[^1].Length == 0)
        {
            return false;
        }

        combo = new RhKeyCombo(parts[^1], ctrl, shift, alt);
        return true;
    }

    /// <summary>The held keys as text that goes before the key, such as "Ctrl+Shift+".</summary>
    public static string Prefix(bool ctrl, bool shift, bool alt) =>
        (ctrl ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "");

    /// <summary>The form that <see cref="TryParse"/> reads.</summary>
    public override string ToString() => Prefix(Ctrl, Shift, Alt) + Key;
}
