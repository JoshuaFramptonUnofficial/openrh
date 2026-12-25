using Il2CppInterop.Runtime;
using UnityEngine;

namespace OpenRH.Overlay.Ui;

internal enum Type
{
    Title,
    Section,
    Label,
    Help
}

/// <summary>
/// IMGUI drawing in real pixels. GUI.matrix is not used for scaling because it stretches the letters
/// instead of drawing them larger.
/// </summary>
internal sealed class Draw
{
    private const int MaxCachedHeights = 400;

    private readonly Dictionary<(Type, TextAnchor), GUIStyle> _styles = new();
    private readonly Dictionary<(string, Type, int), float> _heights = new();
    private readonly Dictionary<(string, Type), float> _widths = new();
    private GUIContent? _measure;
    private Font? _bodyFont;
    private Font? _titleFont;
    private bool _fontsLoaded;
    private Texture2D? _white;

    public float Scale { get; private set; } = 1f;

    public void SetScale(float scale)
    {
        // The game may unload its fonts on a scene change.
        var fontLost = (_bodyFont is not null && _bodyFont == null) || (_titleFont is not null && _titleFont == null);
        if (_fontsLoaded && !fontLost && Math.Abs(scale - Scale) < 0.001f)
        {
            return;
        }

        Scale = scale;
        _styles.Clear();
        _heights.Clear();
        _widths.Clear();
        if (!_fontsLoaded || fontLost)
        {
            _bodyFont = LoadFont("LibreFranklin-Regular");
            _titleFont = LoadFont("Oswald-Regular") ?? _bodyFont;
            _fontsLoaded = true;
        }
    }

    public float Px(float units) => MathF.Round(units * Scale);

    public float Hairline => MathF.Max(1f, MathF.Floor(Scale));

    public void Fill(Rect rect, uint rgba)
    {
        GUI.color = ToColor(rgba);
        GUI.DrawTexture(rect, _white ??= Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    public void Border(Rect rect, uint rgba)
    {
        var line = Hairline;
        Fill(new Rect(rect.x, rect.y, rect.width, line), rgba);
        Fill(new Rect(rect.x, rect.y + rect.height - line, rect.width, line), rgba);
        Fill(new Rect(rect.x, rect.y + line, line, rect.height - 2 * line), rgba);
        Fill(new Rect(rect.x + rect.width - line, rect.y + line, line, rect.height - 2 * line), rgba);
    }

    /// <summary>A small triangle made of lines, so it does not depend on the font.</summary>
    public void Arrow(float centreX, float centreY, bool up, uint rgba)
    {
        var rows = (int)Px(5f);
        for (var i = 0; i < rows; i++)
        {
            var half = up ? i : rows - 1 - i;
            Fill(new Rect(centreX - half, centreY - rows / 2f + i, 2 * half + 1, 1f), rgba);
        }
    }

    public void Text(Rect rect, string text, Type type, uint rgba, TextAnchor anchor = TextAnchor.UpperLeft)
    {
        GUI.color = ToColor(rgba);
        GUI.Label(rect, text, Style(type, anchor));
        GUI.color = Color.white;
    }

    public void Picture(Rect rect, Texture texture) => GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit, false);

    public float Height(string text, Type type, float width)
    {
        var key = (text, type, (int)width);
        if (!_heights.TryGetValue(key, out var height))
        {
            if (_heights.Count > MaxCachedHeights)
            {
                _heights.Clear();
            }

            height = MathF.Ceiling(Style(type, TextAnchor.UpperLeft).CalcHeight(Measure(text), width));
            _heights[key] = height;
        }

        return height;
    }

    public float Width(string text, Type type)
    {
        if (!_widths.TryGetValue((text, type), out var width))
        {
            if (_widths.Count > MaxCachedHeights)
            {
                _widths.Clear();
            }

            width = MathF.Ceiling(Style(type, TextAnchor.MiddleLeft).CalcSize(Measure(text)).x);
            _widths[(text, type)] = width;
        }

        return width;
    }

    public GUIStyle Style(Type type, TextAnchor anchor)
    {
        if (_styles.TryGetValue((type, anchor), out var style))
        {
            return style;
        }

        var size = type switch
        {
            Type.Title => Theme.TitleSize,
            Type.Section => Theme.SectionSize,
            Type.Label => Theme.LabelSize,
            _ => Theme.HelpSize
        };

        style = new GUIStyle
        {
            fontSize = Math.Max(8, (int)Px(size)),
            alignment = anchor,
            wordWrap = anchor == TextAnchor.UpperLeft,
            clipping = TextClipping.Clip,
            richText = false
        };
        var font = type is Type.Title or Type.Section ? _titleFont : _bodyFont;
        if (font != null)
        {
            style.font = font;
        }

        // White, because GUI.color sets the colour per call.
        style.normal.textColor = Color.white;
        style.focused.textColor = Color.white;
        _styles[(type, anchor)] = style;
        return style;
    }

    private GUIContent Measure(string text)
    {
        _measure ??= new GUIContent();
        _measure.text = text;
        return _measure;
    }

    private static Color ToColor(uint rgba) => new(
        ((rgba >> 24) & 0xFF) / 255f,
        ((rgba >> 16) & 0xFF) / 255f,
        ((rgba >> 8) & 0xFF) / 255f,
        (rgba & 0xFF) / 255f);

    // These are the fonts of the game's own menus. Without them Unity's default font is used.
    private static Font? LoadFont(string name)
    {
        var font = Resources.Load($"WotWSkin/Blackout/{name}", Il2CppType.Of<Font>())?.TryCast<Font>();
        if (font == null)
        {
            return null;
        }

        font.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return font;
    }
}
