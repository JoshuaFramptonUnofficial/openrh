using OpenRH.API.Settings;

namespace OpenRH.API.Overlay;

/// <summary>
/// One page of the overlay, built from simple controls. Every method returns the page, so calls chain.
/// Getters run every frame the page is visible: keep them cheap. Setters and clicks run on the main thread.
/// </summary>
public sealed class RhOverlayPage
{
    private readonly List<RhControl> _controls = new();
    private Action? _shown;

    internal RhOverlayPage(string moduleId, string title, int order)
    {
        ModuleId = moduleId;
        Title = title;
        Order = order;
    }

    public string ModuleId { get; }
    public string Title { get; }
    public int Order { get; }
    public IReadOnlyList<RhControl> Controls => _controls;

    /// <summary>
    /// Runs the action each time the player opens this page. Use it to look things up again, or to
    /// <see cref="Clear"/> and rebuild a page whose controls are not known beforehand.
    /// </summary>
    public RhOverlayPage WhenShown(Action refresh)
    {
        _shown += refresh;
        return this;
    }

    /// <summary>Removes all controls. Not from inside a getter: those run while the page is drawn.</summary>
    public RhOverlayPage Clear()
    {
        _controls.Clear();
        return this;
    }

    /// <summary>Called by the renderer.</summary>
    public void NotifyShown() => _shown?.Invoke();

    /// <summary>Starts a titled group; the controls after it belong to it.</summary>
    public RhOverlayPage Section(string title) => Add(new RhSection(title));

    /// <summary>A line of text that may change, such as a status.</summary>
    public RhOverlayPage Text(Func<string> text) => Add(new RhText(text));

    public RhOverlayPage Text(string text) => Add(new RhText(() => text));

    public RhOverlayPage Toggle(string label, Func<bool> get, Action<bool> set, string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhToggle(label, get, set) { Help = help, DisabledReason = disabledReason });

    public RhOverlayPage Toggle(string label, RhSetting<bool> setting, string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhToggle(label, () => setting.Value, v => setting.Value = v)
        {
            Help = help ?? setting.Description,
            DisabledReason = disabledReason,
            Default = setting.DefaultValue
        });

    /// <summary>A number. The format is a .NET number format plus unit, for example <c>"0 km/h"</c> or <c>"0%"</c>.</summary>
    public RhOverlayPage Slider(string label, Func<float> get, Action<float> set, float min, float max, float step = 0f,
        string format = "0.##", string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhSlider(label, get, set, min, max, step, format) { Help = help, DisabledReason = disabledReason });

    public RhOverlayPage Slider(string label, RhSetting<float> setting, float min, float max, float step = 0f,
        string format = "0.##", string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhSlider(label, () => setting.Value, v => setting.Value = v, min, max, step, format)
        {
            Help = help ?? setting.Description,
            DisabledReason = disabledReason,
            Default = setting.DefaultValue
        });

    /// <summary>Picks one of a list that may change while the game runs.</summary>
    public RhOverlayPage Choice(string label, Func<IReadOnlyList<string>> options, Func<int> getIndex, Action<int> setIndex,
        string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhChoice(label, options, getIndex, setIndex) { Help = help, DisabledReason = disabledReason });

    /// <summary>A button. A disabledReason returns why it cannot be used right now, or null when it can.</summary>
    public RhOverlayPage Button(string label, Action onClick, string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhButton(label, onClick) { Help = help, DisabledReason = disabledReason });

    /// <summary>A key the player can change. The value is a Unity Input System key name such as <c>"Insert"</c>.</summary>
    public RhOverlayPage KeyBind(string label, RhSetting<string> setting, string? help = null) =>
        Add(new RhKeyBind(label, () => setting.Value, v => setting.Value = v) { Help = help ?? setting.Description, Default = setting.DefaultValue });

    /// <summary>
    /// Like <see cref="KeyBind"/>, but the player may add Ctrl, Shift and Alt. The value may then be
    /// <c>"Ctrl+Insert"</c>; read it with <see cref="RhKeyCombo.TryParse"/>.
    /// </summary>
    public RhOverlayPage KeyCombination(string label, RhSetting<string> setting, string? help = null) =>
        Add(new RhKeyBind(label, () => setting.Value, v => setting.Value = v)
        {
            Help = help ?? setting.Description,
            Default = setting.DefaultValue,
            AllowsCombination = true
        });

    /// <summary>Rows that come and go, each with its own buttons, for example the vehicles that are spawned now.</summary>
    public RhOverlayPage List(Func<IReadOnlyList<RhListRow>> rows, string emptyText) => Add(new RhList(rows, emptyText));

    /// <summary>
    /// A picture across the page. The function returns a UnityEngine.Texture, or null to leave the picture out.
    /// The caller keeps ownership of the texture.
    /// </summary>
    public RhOverlayPage Picture(Func<object?> texture, float maxHeight = 240f) => Add(new RhPicture(texture, maxHeight));

    private RhOverlayPage Add(RhControl control)
    {
        _controls.Add(control);
        return this;
    }
}

public abstract class RhControl
{
    public string? Help { get; init; }

    /// <summary>Returns why the control is unavailable right now, or null when it can be used.</summary>
    public Func<string?>? DisabledReason { get; init; }
}

public sealed class RhSection : RhControl
{
    public RhSection(string title) => Title = title;
    public string Title { get; }
}

public sealed class RhText : RhControl
{
    public RhText(Func<string> text) => Text = text;
    public Func<string> Text { get; }
}

public sealed class RhToggle : RhControl
{
    public RhToggle(string label, Func<bool> get, Action<bool> set) => (Label, Get, Set) = (label, get, set);
    public string Label { get; }
    public Func<bool> Get { get; }
    public Action<bool> Set { get; }

    /// <summary>Value the renderer offers as reset, or null when there is none.</summary>
    public bool? Default { get; init; }
}

public sealed class RhSlider : RhControl
{
    public RhSlider(string label, Func<float> get, Action<float> set, float min, float max, float step, string format)
    {
        if (!(max > min))
        {
            throw new ArgumentException($"Slider '{label}': max must be greater than min.");
        }

        (Label, Get, Set, Min, Max, Step, Format) = (label, get, set, min, max, step, format);
    }

    public string Label { get; }
    public Func<float> Get { get; }
    public Action<float> Set { get; }
    public float Min { get; }
    public float Max { get; }

    /// <summary>Distance between values, or 0 for no steps.</summary>
    public float Step { get; }
    public string Format { get; }

    /// <summary>Value the renderer offers as reset, or null when there is none.</summary>
    public float? Default { get; init; }

    /// <summary>Rounds to the nearest step and keeps the value in range.</summary>
    public float Snap(float value)
    {
        if (float.IsNaN(value))
        {
            return Min;
        }

        if (Step > 0f)
        {
            value = Min + MathF.Round((value - Min) / Step) * Step;
        }

        return Math.Clamp(value, Min, Max);
    }
}

public sealed class RhChoice : RhControl
{
    public RhChoice(string label, Func<IReadOnlyList<string>> options, Func<int> getIndex, Action<int> setIndex) =>
        (Label, Options, GetIndex, SetIndex) = (label, options, getIndex, setIndex);

    public string Label { get; }
    public Func<IReadOnlyList<string>> Options { get; }
    public Func<int> GetIndex { get; }
    public Action<int> SetIndex { get; }
}

public sealed class RhButton : RhControl
{
    public RhButton(string label, Action onClick) => (Label, OnClick) = (label, onClick);
    public string Label { get; }
    public Action OnClick { get; }
}

public sealed class RhKeyBind : RhControl
{
    public RhKeyBind(string label, Func<string> get, Action<string> set) => (Label, Get, Set) = (label, get, set);
    public string Label { get; }
    public Func<string> Get { get; }
    public Action<string> Set { get; }

    /// <summary>Key the renderer offers as reset, or null when there is none.</summary>
    public string? Default { get; init; }

    /// <summary>True when the value may be a combination such as "Ctrl+Insert".</summary>
    public bool AllowsCombination { get; init; }
}

public sealed class RhList : RhControl
{
    public RhList(Func<IReadOnlyList<RhListRow>> rows, string emptyText) => (Rows, EmptyText) = (rows, emptyText);
    public Func<IReadOnlyList<RhListRow>> Rows { get; }
    public string EmptyText { get; }
}

public sealed record RhListRow(string Text, params RhRowAction[] Actions)
{
    /// <summary>Smaller text under the row's text.</summary>
    public string? Detail { get; init; }
}

public sealed class RhPicture : RhControl
{
    public RhPicture(Func<object?> texture, float maxHeight) => (Texture, MaxHeight) = (texture, maxHeight);
    public Func<object?> Texture { get; }

    /// <summary>In overlay units: 1080 is the height of the screen.</summary>
    public float MaxHeight { get; }
}

public sealed record RhRowAction(string Label, Action OnClick);
