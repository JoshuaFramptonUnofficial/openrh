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

    /// <summary>The module the page belongs to.</summary>
    public string ModuleId { get; }

    /// <summary>The title of the page.</summary>
    public string Title { get; }

    /// <summary>Smaller numbers are listed first.</summary>
    public int Order { get; }

    /// <summary>The controls, from top to bottom.</summary>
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

    /// <summary>A line of text that stays the same.</summary>
    public RhOverlayPage Text(string text) => Add(new RhText(() => text));

    /// <summary>A switch for a value of your own.</summary>
    public RhOverlayPage Toggle(string label, Func<bool> get, Action<bool> set, string? help = null, Func<string?>? disabledReason = null) =>
        Add(new RhToggle(label, get, set) { Help = help, DisabledReason = disabledReason });

    /// <summary>A switch for a saved setting, with a Reset button.</summary>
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

    /// <summary>A number for a saved setting, with a Reset button. The format is as in the other <c>Slider</c>.</summary>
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

/// <summary>One control of an overlay page. Made by the methods of <see cref="RhOverlayPage"/>.</summary>
public abstract class RhControl
{
    /// <summary>Smaller text under the control.</summary>
    public string? Help { get; init; }

    /// <summary>Returns why the control is unavailable right now, or null when it can be used.</summary>
    public Func<string?>? DisabledReason { get; init; }
}

/// <summary>A title with the controls after it.</summary>
public sealed class RhSection : RhControl
{
    /// <summary>Creates a title.</summary>
    public RhSection(string title) => Title = title;

    /// <summary>The title.</summary>
    public string Title { get; }
}

/// <summary>A line of text.</summary>
public sealed class RhText : RhControl
{
    /// <summary>Creates a line of text.</summary>
    public RhText(Func<string> text) => Text = text;

    /// <summary>Gives the text to show.</summary>
    public Func<string> Text { get; }
}

/// <summary>A switch.</summary>
public sealed class RhToggle : RhControl
{
    /// <summary>Creates a switch.</summary>
    public RhToggle(string label, Func<bool> get, Action<bool> set) => (Label, Get, Set) = (label, get, set);

    /// <summary>The text beside it.</summary>
    public string Label { get; }

    /// <summary>Gives the value now.</summary>
    public Func<bool> Get { get; }

    /// <summary>Called with the new value.</summary>
    public Action<bool> Set { get; }

    /// <summary>Value the renderer offers as reset, or null when there is none.</summary>
    public bool? Default { get; init; }
}

/// <summary>A number on a track.</summary>
public sealed class RhSlider : RhControl
{
    /// <summary>Creates a slider. <paramref name="max"/> must be greater than <paramref name="min"/>.</summary>
    public RhSlider(string label, Func<float> get, Action<float> set, float min, float max, float step, string format)
    {
        if (!(max > min))
        {
            throw new ArgumentException($"Slider '{label}': max must be greater than min.");
        }

        (Label, Get, Set, Min, Max, Step, Format) = (label, get, set, min, max, step, format);
    }

    /// <summary>The text beside it.</summary>
    public string Label { get; }

    /// <summary>Gives the value now.</summary>
    public Func<float> Get { get; }

    /// <summary>Called with the new value.</summary>
    public Action<float> Set { get; }

    /// <summary>The smallest value.</summary>
    public float Min { get; }

    /// <summary>The largest value.</summary>
    public float Max { get; }

    /// <summary>Distance between values, or 0 for no steps.</summary>
    public float Step { get; }

    /// <summary>How the number is written, such as <c>0%</c>.</summary>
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

/// <summary>One of a list.</summary>
public sealed class RhChoice : RhControl
{
    /// <summary>Creates a list to pick from.</summary>
    public RhChoice(string label, Func<IReadOnlyList<string>> options, Func<int> getIndex, Action<int> setIndex) =>
        (Label, Options, GetIndex, SetIndex) = (label, options, getIndex, setIndex);

    /// <summary>The text beside it.</summary>
    public string Label { get; }

    /// <summary>Gives the names to pick from.</summary>
    public Func<IReadOnlyList<string>> Options { get; }

    /// <summary>Gives the position of the picked one.</summary>
    public Func<int> GetIndex { get; }

    /// <summary>Called with the position the player picks.</summary>
    public Action<int> SetIndex { get; }
}

/// <summary>A button.</summary>
public sealed class RhButton : RhControl
{
    /// <summary>Creates a button.</summary>
    public RhButton(string label, Action onClick) => (Label, OnClick) = (label, onClick);

    /// <summary>The text on it.</summary>
    public string Label { get; }

    /// <summary>Called when it is pressed.</summary>
    public Action OnClick { get; }
}

/// <summary>A key the player can change.</summary>
public sealed class RhKeyBind : RhControl
{
    /// <summary>Creates a key setting.</summary>
    public RhKeyBind(string label, Func<string> get, Action<string> set) => (Label, Get, Set) = (label, get, set);

    /// <summary>The text beside it.</summary>
    public string Label { get; }

    /// <summary>Gives the value now.</summary>
    public Func<string> Get { get; }

    /// <summary>Called with the new value.</summary>
    public Action<string> Set { get; }

    /// <summary>Key the renderer offers as reset, or null when there is none.</summary>
    public string? Default { get; init; }

    /// <summary>True when the value may be a combination such as "Ctrl+Insert".</summary>
    public bool AllowsCombination { get; init; }
}

/// <summary>Rows that come and go.</summary>
public sealed class RhList : RhControl
{
    /// <summary>Creates a list of rows.</summary>
    public RhList(Func<IReadOnlyList<RhListRow>> rows, string emptyText) => (Rows, EmptyText) = (rows, emptyText);

    /// <summary>Gives the rows to show.</summary>
    public Func<IReadOnlyList<RhListRow>> Rows { get; }

    /// <summary>Shown when there are no rows.</summary>
    public string EmptyText { get; }
}

/// <summary>One row of a list.</summary>
/// <param name="Text">The text of the row.</param>
/// <param name="Actions">Its buttons.</param>
public sealed record RhListRow(string Text, params RhRowAction[] Actions)
{
    /// <summary>Smaller text under the row's text.</summary>
    public string? Detail { get; init; }
}

/// <summary>A picture across the page.</summary>
public sealed class RhPicture : RhControl
{
    /// <summary>Creates a picture.</summary>
    public RhPicture(Func<object?> texture, float maxHeight) => (Texture, MaxHeight) = (texture, maxHeight);

    /// <summary>Gives the texture, or null for none.</summary>
    public Func<object?> Texture { get; }

    /// <summary>In overlay units: 1080 is the height of the screen.</summary>
    public float MaxHeight { get; }
}

/// <summary>A button in a row.</summary>
/// <param name="Label">The text on the button.</param>
/// <param name="OnClick">Called when it is pressed.</param>
public sealed record RhRowAction(string Label, Action OnClick);
