using System.Globalization;
using OpenRH.API.Overlay;
using OpenRH.Overlay.Game;
using UnityEngine;

namespace OpenRH.Overlay.Ui;

/// <summary>
/// What one control looks like in this frame. IMGUI draws a frame in several passes, so values are read
/// once and every pass uses the same ones.
/// </summary>
internal sealed class Row
{
    public Row(RhControl? control) => Control = control;

    public RhControl? Control { get; }
    public float Y;
    public float Height;

    /// <summary>Set on headings, paragraphs and rows that could not be read.</summary>
    public string Text = string.Empty;
    public string? Help;
    public float HelpHeight;
    public bool Enabled = true;

    public bool On;
    public float Value;
    public string ValueText = string.Empty;
    public bool CanReset;
    public IReadOnlyList<string> Options = Array.Empty<string>();
    public int Index = -1;
    public IReadOnlyList<RhListRow> Items = Array.Empty<RhListRow>();
    public float[] ItemHeights = Array.Empty<float>();
    public List<RhButton>? Buttons;
    public Texture? Texture;

    /// <summary>Reads the control. Mod code runs here and may throw.</summary>
    public void Read()
    {
        if (Control is null)
        {
            return;
        }

        var reason = Control.DisabledReason?.Invoke();
        Enabled = reason is null;
        Help = reason ?? Control.Help;

        switch (Control)
        {
            case RhSection section:
                Text = section.Title;
                break;
            case RhText text:
                Text = text.Text() ?? string.Empty;
                break;
            case RhToggle toggle:
                Text = toggle.Label;
                On = toggle.Get();
                ValueText = On ? "On" : "Off";
                CanReset = toggle.Default is { } usual && usual != On;
                break;
            case RhSlider slider:
                Text = slider.Label;
                Value = slider.Get();
                ValueText = Format(slider, Value);
                CanReset = slider.Default is { } number && MathF.Abs(slider.Snap(number) - Value) > (slider.Max - slider.Min) * 0.0005f;
                break;
            case RhChoice choice:
                Text = choice.Label;
                Options = choice.Options();
                Index = choice.GetIndex();
                ValueText = Index >= 0 && Index < Options.Count ? Options[Index] : "None";
                break;
            case RhKeyBind key:
                Text = key.Label;
                var name = key.Get();
                ValueText = Keys.Label(name);
                CanReset = key.Default is not null && key.Default != name;
                break;
            case RhList list:
                Items = list.Rows();
                Text = list.EmptyText;
                break;
            case RhPicture picture:
                Texture = picture.Texture() as Texture;
                break;
            case RhButton button:
                Text = button.Label;
                break;
        }
    }

    public static string Format(RhSlider slider, float value)
    {
        try
        {
            return value.ToString(slider.Format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
