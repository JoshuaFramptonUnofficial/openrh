using System.Runtime.CompilerServices;
using UnityEngine.InputSystem;

namespace OpenRH.Overlay.Game;

/// <summary>Reads the keyboard by Unity Input System key names such as "Insert".</summary>
internal static class Keys
{
    private static string _parsedName = string.Empty;
    private static Key _parsed;
    private static List<Key>? _capturable;

    public static bool IsKnown(string name) => Enum.TryParse<Key>(name, ignoreCase: true, out var key) && key != Key.None && Enum.IsDefined(key);

    public static bool Pressed(string name)
    {
        var key = Parse(name);
        var keyboard = Keyboard.current;
        return keyboard is not null && key != Key.None && keyboard[key].wasPressedThisFrame;
    }

    /// <summary>True for keys that write or delete something in a text field.</summary>
    public static bool Writes(string name) =>
        Parse(name) is (>= Key.Space and <= Key.Digit0) or Key.Backspace or Key.Delete or (>= Key.NumpadEnter and <= Key.Numpad9);

    public static bool EscapePressed() => Keyboard.current?.escapeKey.wasPressedThisFrame ?? false;

    /// <summary>The key that went down in this frame, or null. Escape is not reported.</summary>
    public static string? AnyPressed()
    {
        var keyboard = Keyboard.current;
        if (keyboard is null)
        {
            return null;
        }

        _capturable ??= ListCapturable(keyboard);
        foreach (var key in _capturable)
        {
            if (keyboard[key].wasPressedThisFrame)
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
            _parsed = Enum.TryParse<Key>(name, ignoreCase: true, out var key) ? key : Key.None;
        }

        return _parsed;
    }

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
