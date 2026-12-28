using OpenRH.API;
using OpenRH.API.Overlay;
using OpenRH.API.Settings;
using UnityEngine.InputSystem;

/// <summary>A page with saved settings, and a key the player can change.</summary>
[OpenRhModule(ModInfo.Id, ModInfo.Name, ModInfo.Version, ModInfo.Author)]
public sealed class SettingsPage : OpenRhModule
{
    private IRhContext _context = null!;
    private RhSetting<bool> _enabled = null!;
    private RhSetting<float> _hours = null!;
    private RhSetting<string> _key = null!;

    public override void OnInitialize(IRhContext context)
    {
        _context = context;

        #region settings
        _enabled = new RhSetting<bool>(context.Settings, ModInfo.Id, "Enabled", true, "Show the time when the key is pressed.");
        _hours = new RhSetting<float>(context.Settings, ModInfo.Id, "HoursToAdd", 0f, "Hours to add to Greenwich time.");
        _key = new RhSetting<string>(context.Settings, ModInfo.Id, "Key", "PageDown", "The key that shows the time.");
        #endregion

        #region page
        context.Overlay.AddPage(ModInfo.Id, "Clock")
            .Section("Clock")
            .Text(() => $"It is {Time()}.")
            .Toggle("Show the time", _enabled)
            .Slider("Hours to add", _hours, -12f, 12f, 1f, "0 h", disabledReason: () => _enabled.Value ? null : "Switch the clock on first.")
            .KeyCombination("Key", _key)
            .Section("Try it")
            .Button("Show the time now", Show);
        #endregion
    }

    #region key
    public override void OnUpdate()
    {
        // While the overlay is open, keys belong to it.
        if (_enabled.Value && !_context.Overlay.IsOpen && WasPressed(_key.Value))
        {
            Show();
        }
    }

    private static bool WasPressed(string text)
    {
        var keyboard = Keyboard.current;
        if (keyboard is null || !RhKeyCombo.TryParse(text, out var combo) || !Enum.TryParse<Key>(combo.Key, out var key))
        {
            return false;
        }

        return keyboard[key].wasPressedThisFrame
            && keyboard.ctrlKey.isPressed == combo.Ctrl
            && keyboard.shiftKey.isPressed == combo.Shift
            && keyboard.altKey.isPressed == combo.Alt;
    }
    #endregion

    private void Show() => _context.Overlay.Toast(Time());

    private string Time() => DateTime.UtcNow.AddHours(_hours.Value).ToString("HH:mm");
}
