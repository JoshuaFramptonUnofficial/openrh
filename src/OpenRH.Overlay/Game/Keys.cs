using System.Runtime.CompilerServices;
using OpenRH.API.Overlay;
using UnityEngine.InputSystem;

namespace OpenRH.Overlay.Game;

/// <summary>Reads the keyboard by Unity Input System key names such as "Insert", alone or as "Ctrl+Insert".</summary>
internal static class Keys
{
    private static readonly Dictionary<string, string> Labels = new();
    private static string _parsedName = string.Empty;
    private static RhKeyCombo _combo = new(string.Empty);
    private static Key _parsed;
    private static List<Key>? _capturable;

    public static bool HasKeyboard => Keyboard.current is not null;

    public static bool IsKnown(string name) => Parse(name) != Key.None;

    public static bool Pressed(string name)
    {
        var key = Parse(name);
        var keyboard = Keyboard.current;
        if (keyboard is null || key == Key.None || !keyboard[key].wasPressedThisFrame)
        {
            return false;
        }

        // A key without Ctrl, Shift or Alt also works while one of them is held, for example to sprint.
        var held = Held(keyboard);
        return (held.Ctrl || !_combo.Ctrl) && (held.Shift || !_combo.Shift) && (held.Alt || !_combo.Alt);
    }

    /// <summary>The name for the player, from the keyboard layout where possible: "Ctrl + Insert".</summary>
    public static string Label(string name)
    {
        if (Labels.TryGetValue(name, out var label))
        {
            return label;
        }

        var key = Parse(name);
        if (key == Key.None || Keyboard.current is not { } keyboard)
        {
            return name;
        }

        string? shown = null;
        try
        {
            shown = keyboard[key].displayName;
        }
        catch
        {
            // The key's own name will do.
        }

        label = Spaced(_combo.Ctrl, _combo.Shift, _combo.Alt) + (string.IsNullOrWhiteSpace(shown) ? key.ToString() : shown);
        Labels[name] = label;
        return label;
    }

    /// <summary>"Ctrl + ..." while the player holds Ctrl, Shift or Alt; empty when none is held.</summary>
    public static string HeldText()
    {
        if (Keyboard.current is not { } keyboard)
        {
            return string.Empty;
        }

        var held = Held(keyboard);
        return held is (false, false, false) ? string.Empty : Spaced(held.Ctrl, held.Shift, held.Alt) + "...";
    }

    /// <summary>The key that went down in this frame with what is held, or null. Escape, Ctrl, Shift and Alt alone are not reported.</summary>
    public static RhKeyCombo? PressedCombination()
    {
        if (AnyPressed(modifiers: false) is not { } key)
        {
            return null;
        }

        var held = Held(Keyboard.current);
        return new RhKeyCombo(key, held.Ctrl, held.Shift, held.Alt);
    }

    /// <summary>True for keys that write or delete something in a text field.</summary>
    public static bool Writes(string name) =>
        Parse(name) is var key && !_combo.Ctrl && !_combo.Alt && key is (>= Key.Space and <= Key.Digit0) or Key.Backspace or Key.Delete or (>= Key.NumpadEnter and <= Key.Numpad9);

    public static bool EscapePressed() => Keyboard.current?.escapeKey.wasPressedThisFrame ?? false;

    /// <summary>The key that went down in this frame, or null. Escape is not reported.</summary>
    public static string? AnyPressed(bool modifiers = true)
    {
        var keyboard = Keyboard.current;
        if (keyboard is null)
        {
            return null;
        }

        _capturable ??= ListCapturable(keyboard);
        foreach (var key in _capturable)
        {
            if (keyboard[key].wasPressedThisFrame && (modifiers || !IsModifier(key)))
            {
                return key.ToString();
            }
        }

        return null;
    }

    /// <summary>True while the player types in the chat or in the dev menu.</summary>
    public static bool GameIsTyping()
    {
        try
        {
            return ReadTyping();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Tells the game that letters go into a text field, which turns its hotkeys off.</summary>
    public static void SetTyping(bool typing)
    {
        try
        {
            WriteTyping(typing);
        }
        catch
        {
            // The input lock already covers most keys.
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadTyping() => Il2Cpp.WotWInput.TextChatBlocksInput || Il2Cpp.WotWDevMenu.IsTextInputFocused;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteTyping(bool typing) => Il2Cpp.WotWDevMenu.SetTextInputFocused(typing);

    private static Key Parse(string name)
    {
        if (name != _parsedName)
        {
            _parsedName = name;
            _parsed = RhKeyCombo.TryParse(name, out _combo) && Enum.TryParse<Key>(_combo.Key, ignoreCase: true, out var key) && Enum.IsDefined(key)
                ? key
                : Key.None;
        }

        return _parsed;
    }

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt;

    private static (bool Ctrl, bool Shift, bool Alt) Held(Keyboard keyboard) => (
        keyboard[Key.LeftCtrl].isPressed || keyboard[Key.RightCtrl].isPressed,
        keyboard[Key.LeftShift].isPressed || keyboard[Key.RightShift].isPressed,
        keyboard[Key.LeftAlt].isPressed || keyboard[Key.RightAlt].isPressed);

    private static string Spaced(bool ctrl, bool shift, bool alt) => RhKeyCombo.Prefix(ctrl, shift, alt).Replace("+", " + ");

    // Not every value of the enum has a key on the device.
    private static List<Key> ListCapturable(Keyboard keyboard)
    {
        var keys = new List<Key>();
        foreach (var key in Enum.GetValues<Key>().Distinct())
        {
            if (key is Key.None or Key.Escape)
            {
                continue;
            }

            try
            {
                if (keyboard[key] is not null)
                {
                    keys.Add(key);
                }
            }
            catch
            {
                // No such key.
            }
        }

        return keys;
    }
}
