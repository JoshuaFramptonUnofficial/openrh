using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Ui;

internal sealed partial class OverlayWindow
{
    public event Action? QuestionAnswered;

    /// <summary>A question in the main menu, instead of the pages.</summary>
    public void DrawQuestion(Question question)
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
        var titleHeight = _draw.Height(question.Title, Type.Title, inner);
        var textHeight = _draw.Height(question.Text, Type.Label, inner);
        var noteHeight = _draw.Height(question.Note, Type.Label, inner);
        var buttonHeight = _draw.Px(Theme.ControlHeight);
        var height = pad * 2f + titleHeight + textHeight + noteHeight + buttonHeight + gap * 3f;
        var panel = new Rect(MathF.Round((Screen.width - width) / 2f), MathF.Round((Screen.height - height) / 2f), width, height);

        var x = panel.x + pad;
        var title = new Rect(x, panel.y + pad, inner, titleHeight);
        var text = new Rect(x, title.yMax + gap, inner, textHeight);
        var note = new Rect(x, text.yMax + gap, inner, noteHeight);
        if (Repainting)
        {
            _draw.Fill(screen, Theme.Shade);
            _draw.Fill(panel, Theme.Panel);
            _draw.Border(panel, Theme.Line);
            _draw.Text(title, question.Title, Type.Title, Theme.Text);
            _draw.Text(text, question.Text, Type.Label, Theme.Text);
            _draw.Text(note, question.Note, Type.Label, Theme.TextMuted);
        }

        for (var i = 0; i < question.Answers.Length; i++)
        {
            var (label, chosen) = question.Answers[i];
            var button = new Rect(x, note.yMax + gap, ButtonWidth(label), buttonHeight);
            if (Button(button, label, question, i, true))
            {
                Later(this, () =>
                {
                    QuestionAnswered?.Invoke();
                    chosen();
                });
            }

            x += button.width + _draw.Px(Theme.ButtonGap);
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
