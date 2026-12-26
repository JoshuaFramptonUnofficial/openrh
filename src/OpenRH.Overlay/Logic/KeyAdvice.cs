using OpenRH.API.Overlay;

namespace OpenRH.Overlay.Logic;

/// <summary>Which keys are a bad choice for a key the player picks, and why.</summary>
internal static class KeyAdvice
{
    // Bound by the game in build 27655002, besides all letters. Most are read directly, so holding
    // Ctrl, Shift or Alt does not stop the game from reacting.
    private static readonly HashSet<string> UsedByGame = new(StringComparer.OrdinalIgnoreCase)
    {
        "Space", "Tab", "Enter", "RightBracket",
        "LeftShift", "RightShift", "LeftCtrl", "RightCtrl", "LeftAlt", "RightAlt",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11"
    };

    /// <summary>Why this cannot be used at all, or null.</summary>
    public static string? Refuse(RhKeyCombo combo)
    {
        if (Is(combo, "Escape"))
        {
            return "Esc closes the overlay, so it cannot be used.";
        }

        if (Is(combo, "PrintScreen", "LeftWindows", "RightWindows", "LeftMeta", "RightMeta", "LeftCommand", "RightCommand", "LeftApple", "RightApple", "ContextMenu")
            || (combo.Alt && Is(combo, "F4", "Tab", "Enter", "Space")))
        {
            return "Windows uses that itself. Please pick another key.";
        }

        return null;
    }

    /// <summary>What the player should know before using it, or null.</summary>
    public static string? Warn(RhKeyCombo combo)
    {
        if (combo.Shift && Is(combo, "Tab"))
        {
            return "Steam opens its own overlay with Shift + Tab.";
        }

        if (!combo.HasModifier && Is(combo, "F12"))
        {
            return "Steam takes screenshots with F12, unless you changed that.";
        }

        if (!combo.HasModifier && Is(combo, "Home"))
        {
            return "ReShade opens its menu with Home, unless you changed that.";
        }

        if (UsedByGame.Contains(combo.Key) || (combo.Key.Length == 1 && char.IsLetter(combo.Key[0])))
        {
            return combo.HasModifier
                ? "The game uses this key too and may react to it, even in a combination."
                : "The game uses this key too, so both would react to it.";
        }

        return null;
    }

    /// <summary>Which other key setting on a page has the same key, or null.</summary>
    public static string? Clash(RhKeyCombo combo, IEnumerable<RhOverlayPage> pages, RhKeyBind? own = null)
    {
        foreach (var page in pages)
        {
            foreach (var control in page.Controls)
            {
                if (control is RhKeyBind other && other != own && RhKeyCombo.TryParse(Read(other), out var used) && Same(combo, used, other.AllowsCombination))
                {
                    return $"\"{other.Label}\" on the page {page.Title} uses this key too.";
                }
            }
        }

        return null;
    }

    // A mod that only knows single keys reacts whether or not Ctrl, Shift or Alt is held.
    private static bool Same(RhKeyCombo combo, RhKeyCombo used, bool usesCombinations) =>
        Is(combo, used.Key) && (!usesCombinations || combo with { Key = used.Key } == used);

    private static string? Read(RhKeyBind key)
    {
        try
        {
            return key.Get();
        }
        catch
        {
            return null;
        }
    }

    private static bool Is(RhKeyCombo combo, params string[] keys) => keys.Contains(combo.Key, StringComparer.OrdinalIgnoreCase);
}
