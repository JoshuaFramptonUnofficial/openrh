using OpenRH.Overlay.Game;
using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Ui;

internal sealed partial class OverlayWindow
{
    private const string PromptTitle = "Choose your OpenRH key";
    private const string PromptText = "This key opens and closes the OpenRH overlay, where you find your mods and their settings. Press the key you want, alone or together with Ctrl, Shift or Alt.";
    private const string PromptLater = "You can change it at any time in the overlay, on the OpenRH page.";

    public event Action? PromptAnswered;

    /// <summary>The question at the first start, instead of the pages.</summary>
    public void DrawKeyPrompt(KeyPrompt prompt)
    {
        var current = Event.current;
        _event = current.type;
        _mouse = current.mousePosition;
        if (_event == EventType.MouseDown)
        {
            _hotOwner = null;
        }

        UpdateScale();
        var screen = new Rect(0f, 0f, Screen.width, Screen.height);
        _clip = screen;

        var pad = _draw.Px(Theme.Pad);
        var gap = _draw.Px(16f);
        var width = MathF.Min(_draw.Px(Theme.PromptWidth), Screen.width - _draw.Px(Theme.ScreenMargin) * 2f);
        var inner = width - pad * 2f;
        var note = prompt.Note ?? PromptLater;
        var titleHeight = _draw.Height(PromptTitle, Type.Title, inner);
        var textHeight = _draw.Height(PromptText, Type.Label, inner);
        var keyHeight = _draw.Px(Theme.PromptKeyHeight);

        // Room for two lines, so the button stays in place when the note changes.
        var noteHeight = MathF.Max(_draw.Height(note, Type.Label, inner), _draw.Px(Theme.LabelSize * 2.6f));
        var buttonHeight = _draw.Px(Theme.ControlHeight);
        var height = pad * 2f + titleHeight + textHeight + keyHeight + noteHeight + buttonHeight + gap * 4f;
        var panel = new Rect(MathF.Round((Screen.width - width) / 2f), MathF.Round((Screen.height - height) / 2f), width, height);

        var x = panel.x + pad;
        var y = panel.y + pad;
        var title = new Rect(x, y, inner, titleHeight);
        var text = new Rect(x, title.yMax + gap, inner, textHeight);
        var key = new Rect(x, text.yMax + gap, inner, keyHeight);
        var noteRect = new Rect(x, key.yMax + gap, inner, noteHeight);
        var button = new Rect(x, noteRect.yMax + gap, ButtonWidth("Use this key"), buttonHeight);
        if (Repainting)
        {
            _draw.Fill(screen, Theme.Shade);
            _draw.Fill(panel, Theme.Panel);
            _draw.Border(panel, Theme.Line);
            _draw.Text(title, PromptTitle, Type.Title, Theme.Text);
            _draw.Text(text, PromptText, Type.Label, Theme.Text);
            _draw.Fill(key, Theme.Raised);
            _draw.Border(key, Theme.Accent);
            _draw.Text(key, HeldKeys.Length > 0 ? HeldKeys : Keys.Label(prompt.Candidate), Type.Title, Theme.Text, TextAnchor.MiddleCenter);
            _draw.Text(noteRect, note, Type.Label, prompt.Note is null ? Theme.TextMuted : Theme.Text);
            _draw.Text(new Rect(button.xMax + gap, button.y, panel.xMax - pad - button.xMax - gap, buttonHeight),
                $"Enter does the same. Esc keeps {Keys.Label(prompt.Current)}.", Type.Help, Theme.TextMuted, TextAnchor.MiddleRight);
        }

        if (Button(button, "Use this key", prompt, 0, true))
        {
            Later(this, () => PromptAnswered?.Invoke());
        }

        if (_event == EventType.MouseUp)
        {
            _hotOwner = null;
        }

        if (_event is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.ScrollWheel)
        {
            current.Use();
        }
    }
}
