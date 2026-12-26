using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Ui;

/// <summary>
/// Draws the pages. Every clickable thing is identified by its control instead of by IMGUI's running
/// control numbers, so rows may appear and disappear at any time.
/// </summary>
internal sealed partial class OverlayWindow
{
    private const string SearchControl = "openrh.overlay.search";
    private const int MaxSearchLength = 40;

    private readonly IRhContext _context;
    private readonly RhOverlayRegistry _registry;
    private readonly IRhLogger _logger;
    private readonly Draw _draw = new();
    private readonly List<Row> _rows = new();
    private readonly List<(string Group, List<RhOverlayPage> Pages)> _groups = new();
    private readonly Queue<(object Owner, Action Action)> _pending = new();
    private readonly HashSet<object> _reported = new();

    private RhOverlayPage? _page;
    private int _groupsRevision = -1;
    private int _rowsFrame = -1;
    private string _query = string.Empty;
    private string _rowsQuery = string.Empty;
    private float _scroll;
    private float _sidebarScroll;
    private float _contentHeight;
    private float _rowWidth;
    private float _sidebarHeight;

    private Vector2 _mouse;
    private Rect _clip;
    private EventType _event;
    private object? _hotOwner;
    private int _hotPart;
    private string _hotTag = string.Empty;
    private float _dragValue;
    private float _dragOffset;
    private RhChoice? _openChoice;

    public OverlayWindow(IRhContext context, RhOverlayRegistry registry, IRhLogger logger)
    {
        _context = context;
        _registry = registry;
        _logger = logger;
    }

    public float TextSize { get; set; } = 1f;
    public string KeyName { get; set; } = string.Empty;
    public bool SearchFocused { get; private set; }

    /// <summary>What the player holds while choosing a key, such as "Ctrl + ...", or empty.</summary>
    public string HeldKeys { get; set; } = string.Empty;

    /// <summary>The key setting that is waiting for a key press.</summary>
    public RhKeyBind? Capturing { get; private set; }

    public event Action? CloseRequested;

    public void Opened()
    {
        _groupsRevision = -1;
        _rowsFrame = -1;
        ForgetPointer();
        if (_page is not null)
        {
            Later(_page, _page.NotifyShown);
        }
    }

    public void Closed()
    {
        ForgetPointer();
        Capturing = null;
        SearchFocused = false;
        _query = string.Empty;
        _pending.Clear();
        GUIUtility.keyboardControl = 0;
    }

    /// <summary>Runs clicks and changes outside of drawing, where mod code can do anything it likes.</summary>
    public void RunPending()
    {
        while (_pending.Count > 0)
        {
            var (owner, action) = _pending.Dequeue();
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _logger.Warn($"'{Describe(owner)}' failed: {ex}");
                _registry.Toast($"{Describe(owner)} did not work. Details are in the log.");
            }
        }
    }

    /// <summary>Ends the wait for a key press. Null keeps the old key.</summary>
    public void FinishCapture(string? key)
    {
        if (Capturing is { } control && key is not null)
        {
            Later(control, () => control.Set(key));
        }

        Capturing = null;
    }

    public void DrawToasts(ToastQueue toasts)
    {
        if (toasts.Count == 0 || Event.current.type != EventType.Repaint)
        {
            return;
        }

        UpdateScale();
        var height = _draw.Px(40f);
        var y = Screen.height - _draw.Px(96f);
        for (var i = toasts.Count - 1; i >= 0; i--)
        {
            var width = MathF.Min(_draw.Width(toasts[i], Type.Label) + _draw.Px(40f), Screen.width - _draw.Px(48f));
            var rect = new Rect(MathF.Round((Screen.width - width) / 2f), y, width, height);
            _draw.Fill(rect, Theme.Panel);
            _draw.Border(rect, Theme.Line);
            _draw.Text(Inset(rect, _draw.Px(20f)), toasts[i], Type.Label, Theme.Text, TextAnchor.MiddleLeft);
            y -= height + _draw.Px(8f);
        }
    }

    public void DrawPanel()
    {
        var current = Event.current;
        _event = current.type;
        _mouse = current.mousePosition;
        if (_event == EventType.MouseDown)
        {
            // The release is lost when the player switches to another window while holding the button.
            _hotOwner = null;
        }

        UpdateScale();
        RefreshGroups();

        var width = MathF.Min(_draw.Px(Theme.PanelWidth), Screen.width - _draw.Px(Theme.ScreenMargin) * 2f);
        var height = MathF.Min(_draw.Px(Theme.PanelHeight), Screen.height - _draw.Px(Theme.ScreenMargin) * 2f);
        var panel = new Rect(MathF.Round((Screen.width - width) / 2f), MathF.Round((Screen.height - height) / 2f), width, height);
        var sidebar = new Rect(panel.x, panel.y, _draw.Px(Theme.SidebarWidth), panel.height);
        var header = new Rect(sidebar.xMax, panel.y, panel.width - sidebar.width, _draw.Px(Theme.HeaderHeight));
        var footer = new Rect(sidebar.xMax, panel.yMax - _draw.Px(Theme.FooterHeight), header.width, _draw.Px(Theme.FooterHeight));
        var content = new Rect(header.x, header.yMax, header.width, footer.y - header.yMax);
        _clip = panel;

        if (Repainting)
        {
            _draw.Fill(panel, Theme.Panel);
            _draw.Fill(sidebar, Theme.Sidebar);
            _draw.Fill(new Rect(sidebar.xMax - _draw.Hairline, panel.y, _draw.Hairline, panel.height), Theme.Line);
            _draw.Fill(new Rect(header.x, header.yMax - _draw.Hairline, header.width, _draw.Hairline), Theme.Line);
            _draw.Fill(new Rect(footer.x, footer.y, footer.width, _draw.Hairline), Theme.Line);
            _draw.Border(panel, Theme.Line);
        }

        DrawSidebar(sidebar);
        DrawHeader(header);
        DrawFooter(footer);
        BuildRows(content.width - _draw.Px(Theme.Pad) * 2f);
        DrawContent(content);

        // Nothing under the panel may react to these.
        if (_event is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.ScrollWheel
            && (panel.Contains(_mouse) || _hotOwner is not null))
        {
            current.Use();
        }

        if (_event == EventType.MouseUp)
        {
            _hotOwner = null;
        }
    }

    private bool Repainting => _event == EventType.Repaint;

    private bool Searching => _query.Trim().Length > 0;

    private void UpdateScale()
    {
        // Not while something is held, or the text size slider would move away under the pointer.
        if (_hotOwner is null)
        {
            _draw.SetScale(MathF.Max(0.5f, Screen.height / Theme.ReferenceHeight) * TextSize);
        }
    }

    private void RefreshGroups()
    {
        if (_groupsRevision == _registry.Revision)
        {
            return;
        }

        _groupsRevision = _registry.Revision;
        _groups.Clear();
        var names = new Dictionary<string, string>();
        foreach (var module in _context.Loaded.Modules)
        {
            names[module.Id] = module.Name;
        }

        names[OverlayModule.Id] = "OpenRH";
        foreach (var page in _registry.Pages)
        {
            var index = _groups.FindIndex(g => g.Pages[0].ModuleId == page.ModuleId);
            if (index < 0)
            {
                index = _groups.Count;
                _groups.Add((names.TryGetValue(page.ModuleId, out var name) ? name : page.ModuleId, new List<RhOverlayPage>()));
            }

            _groups[index].Pages.Add(page);
        }

        if (_page is null && _groups.Count > 0)
        {
            Show(_groups[0].Pages[0]);
        }
    }

    private void Show(RhOverlayPage page)
    {
        _page = page;
        _query = string.Empty;
        _scroll = 0f;
        _openChoice = null;
        _rowsFrame = -1;
        Capturing = null;
        GUIUtility.keyboardControl = 0;
        Later(page, page.NotifyShown);
    }

    private void DrawSidebar(Rect area)
    {
        var inset = _draw.Px(Theme.PageItemInset);
        var search = new Rect(area.x + inset, area.y + _draw.Px(18f), area.width - inset * 2f, _draw.Px(Theme.SearchHeight));
        DrawSearch(search);

        var list = new Rect(area.x, search.yMax + _draw.Px(8f), area.width - _draw.Hairline, area.yMax - search.yMax - _draw.Px(16f));
        Scroll(list, ref _sidebarScroll, _sidebarHeight, this, 1);
        var outerMouse = _mouse;
        var outerClip = _clip;
        BeginClip(list);
        try
        {
            DrawPageList(list, inset);
        }
        finally
        {
            GUI.EndGroup();
            (_mouse, _clip) = (outerMouse, outerClip);
        }
    }

    private void DrawPageList(Rect list, float inset)
    {
        var y = -_sidebarScroll;
        foreach (var (group, pages) in _groups)
        {
            if (Repainting)
            {
                _draw.Text(new Rect(inset * 2f, y, list.width - inset * 3f, _draw.Px(Theme.GroupHeight) - _draw.Px(6f)), group, Type.Help, Theme.TextMuted, TextAnchor.LowerLeft);
            }

            y += _draw.Px(Theme.GroupHeight);
            foreach (var page in pages)
            {
                var item = new Rect(inset, y, list.width - inset * 2f, _draw.Px(Theme.PageItemHeight));
                var selected = !Searching && page == _page;
                if (Repainting)
                {
                    if (selected || Hover(item))
                    {
                        _draw.Fill(item, selected ? Theme.RaisedHover : Theme.Raised);
                    }

                    if (selected)
                    {
                        _draw.Fill(new Rect(item.x, item.y, _draw.Px(3f), item.height), Theme.Accent);
                    }

                    _draw.Text(new Rect(item.x + inset, item.y, item.width - inset * 2f, item.height), page.Title, Type.Label, Theme.Text, TextAnchor.MiddleLeft);
                }

                if (Click(item, page, 0))
                {
                    Show(page);
                }

                y += item.height;
            }

            y += _draw.Px(8f);
        }

        _sidebarHeight = y + _sidebarScroll;
    }

    private void DrawSearch(Rect rect)
    {
        if (Repainting)
        {
            _draw.Fill(rect, Theme.Raised);
            _draw.Border(rect, SearchFocused ? Theme.Accent : Theme.Line);
            if (_query.Length == 0 && !SearchFocused)
            {
                _draw.Text(Inset(rect, _draw.Px(12f)), "Search settings", Type.Label, Theme.TextMuted, TextAnchor.MiddleLeft);
            }
        }

        // IMGUI's text field has no "click elsewhere to leave" of its own.
        if (_event == EventType.MouseDown && !rect.Contains(_mouse) && SearchFocused)
        {
            GUIUtility.keyboardControl = 0;
        }

        GUI.SetNextControlName(SearchControl);
        var typed = GUI.TextField(Inset(rect, _draw.Px(12f)), _query, MaxSearchLength, _draw.Style(Type.Label, TextAnchor.MiddleLeft)) ?? string.Empty;
        if (typed != _query)
        {
            _query = typed;
            _scroll = 0f;
            _openChoice = null;
        }

        SearchFocused = GUI.GetNameOfFocusedControl() == SearchControl && GUIUtility.keyboardControl != 0;
    }

    private void DrawHeader(Rect area)
    {
        var pad = _draw.Px(Theme.Pad);
        var close = new Rect(area.xMax - pad - _draw.Px(76f), area.y + (area.height - _draw.Px(Theme.ControlHeight)) / 2f, _draw.Px(76f), _draw.Px(Theme.ControlHeight));
        if (Button(close, "Close", this, 0, true))
        {
            Later(this, () => CloseRequested?.Invoke());
        }

        if (Repainting)
        {
            var title = Searching ? "Search results" : _page?.Title ?? "OpenRH";
            _draw.Text(new Rect(area.x + pad, area.y, close.x - area.x - pad * 2f, area.height), title, Type.Title, Theme.Text, TextAnchor.MiddleLeft);
        }
    }

    private void DrawFooter(Rect area)
    {
        if (!Repainting)
        {
            return;
        }

        var inner = Inset(area, _draw.Px(Theme.Pad));
        var hint = Capturing is { } control
            ? control.AllowsCombination
                ? "Press the new key, alone or together with Ctrl, Shift or Alt. Esc keeps the old one."
                : "Press the new key. Esc keeps the old one."
            : $"{KeyName} or Esc closes this. The game keeps running.";
        _draw.Text(inner, hint, Type.Help, Theme.TextMuted, TextAnchor.MiddleLeft);
        _draw.Text(inner, $"OpenRH {OpenRhVersion.CurrentString}", Type.Help, Theme.TextMuted, TextAnchor.MiddleRight);
    }

    private void BuildRows(float width)
    {
        if (_rowsFrame == Time.frameCount && _rowsQuery == _query)
        {
            return;
        }

        (_rowsFrame, _rowsQuery, _rowWidth) = (Time.frameCount, _query, width);
        _rows.Clear();
        if (Searching)
        {
            AddSearchResults();
        }
        else if (_page is not null)
        {
            foreach (var control in _page.Controls)
            {
                AddRow(control);
            }
        }

        var y = _draw.Px(Theme.ContentTop);
        foreach (var row in _rows)
        {
            row.Y = y;
            row.Height = Measure(row, width, first: ReferenceEquals(row, _rows[0]));
            y += row.Height;
        }

        _contentHeight = y + _draw.Px(Theme.Pad);
    }

    private void AddSearchResults()
    {
        foreach (var (group, pages) in _groups)
        {
            foreach (var page in pages)
            {
                var headed = false;
                foreach (var control in page.Controls)
                {
                    if (!ControlSearch.Matches(page, control, _query))
                    {
                        continue;
                    }

                    if (!headed)
                    {
                        AddRow(new RhSection($"{group}: {page.Title}"));
                        headed = true;
                    }

                    AddRow(control);
                }
            }
        }

        if (_rows.Count == 0)
        {
            _rows.Add(new Row(null) { Text = "Nothing found. Try another word." });
        }
    }

    private void AddRow(RhControl control)
    {
        // Buttons that need no explanation share a line.
        if (control is RhButton { Help: null } button && _rows.Count > 0 && _rows[^1] is { Buttons: not null, Help: null } line
            && button.DisabledReason is null && FitsBeside(line, button))
        {
            line.Buttons.Add(button);
            return;
        }

        var row = new Row(control);
        try
        {
            row.Read();
            if (control is RhButton single)
            {
                row.Buttons = new List<RhButton> { single };
            }
        }
        catch (Exception ex)
        {
            if (_reported.Add(control))
            {
                _logger.Warn($"'{Describe(control)}' could not be shown: {ex}");
            }

            row = new Row(null) { Text = $"{Describe(control)} could not be read. Details are in the log." };
        }

        _rows.Add(row);
    }

    private bool FitsBeside(Row line, RhButton button)
    {
        var used = ButtonWidth(button.Label);
        foreach (var other in line.Buttons!)
        {
            used += ButtonWidth(other.Label) + _draw.Px(Theme.ButtonGap);
        }

        return used <= _rowWidth;
    }

    private float Measure(Row row, float width, bool first)
    {
        var pad = _draw.Px(Theme.RowPad);
        switch (row.Control)
        {
            case null:
            case RhText:
                return row.Text.Length == 0 ? 0f : _draw.Height(row.Text, Type.Label, width) + pad;
            case RhSection:
                return _draw.Px(Theme.SectionHeight) + (first ? 0f : _draw.Px(Theme.SectionTop));
            case RhPicture picture:
                return row.Texture == null ? 0f : PictureSize(row.Texture!, picture, width).y + pad * 2f;
            case RhButton:
                row.HelpHeight = row.Help is null ? 0f : _draw.Height(row.Help, Type.Help, width - ButtonWidth(row.Text) - _draw.Px(Theme.ColumnGap));
                return MathF.Max(_draw.Px(Theme.ControlHeight), row.HelpHeight) + pad * 1.5f;
            case RhList:
                return MeasureList(row, width);
        }

        var labelWidth = LabelWidth(width);
        row.HelpHeight = string.IsNullOrEmpty(row.Help) ? 0f : _draw.Height(row.Help, Type.Help, labelWidth);
        var text = _draw.Height(row.Text, Type.Label, labelWidth) + (row.HelpHeight > 0f ? row.HelpHeight + _draw.Px(Theme.LabelGap) : 0f);
        var height = MathF.Max(_draw.Px(Theme.RowMinHeight), text + pad * 2f);
        if (row.Control is RhChoice choice && choice == _openChoice && row.Enabled)
        {
            height += OptionsHeight(row);
        }

        return height;
    }

    private float MeasureList(Row row, float width)
    {
        if (row.Items.Count == 0)
        {
            return _draw.Height(row.Text, Type.Label, width) + _draw.Px(Theme.RowPad) * 2f;
        }

        row.ItemHeights = new float[row.Items.Count];
        var total = 0f;
        for (var i = 0; i < row.Items.Count; i++)
        {
            var textWidth = width - ActionsWidth(row.Items[i]);
            var height = _draw.Height(row.Items[i].Text, Type.Label, textWidth);
            if (!string.IsNullOrEmpty(row.Items[i].Detail))
            {
                height += _draw.Px(Theme.LabelGap) + _draw.Height(row.Items[i].Detail!, Type.Help, textWidth);
            }

            row.ItemHeights[i] = MathF.Max(height, row.Items[i].Actions.Length > 0 ? _draw.Px(Theme.ControlHeight) : 0f) + _draw.Px(Theme.RowPad) * 2f;
            total += row.ItemHeights[i];
        }

        return total;
    }

    private void DrawContent(Rect area)
    {
        Scroll(area, ref _scroll, _contentHeight, this, 2);
        var outerMouse = _mouse;
        var outerClip = _clip;
        BeginClip(area);
        try
        {
            DrawRows(area);
        }
        finally
        {
            GUI.EndGroup();
            (_mouse, _clip) = (outerMouse, outerClip);
        }
    }

    private void DrawRows(Rect area)
    {
        var pad = _draw.Px(Theme.Pad);
        var width = area.width - pad * 2f;
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var rect = new Rect(pad, row.Y - _scroll, width, row.Height);
            if (row.Height <= 0f || rect.yMax < 0f || rect.y > area.height)
            {
                continue;
            }

            DrawRow(row, rect);

            // Separators only between settings, not around headings and text.
            if (Repainting && IsSetting(row) && i + 1 < _rows.Count && IsSetting(_rows[i + 1]))
            {
                _draw.Fill(new Rect(rect.x, rect.yMax - _draw.Hairline, rect.width, _draw.Hairline), Theme.Line);
            }
        }
    }

    private static bool IsSetting(Row row) => row.Control is RhToggle or RhSlider or RhChoice or RhKeyBind;

    private void DrawRow(Row row, Rect rect)
    {
        var pad = _draw.Px(Theme.RowPad);
        switch (row.Control)
        {
            case null:
            case RhText:
                if (Repainting)
                {
                    _draw.Text(rect, row.Text, Type.Label, Theme.TextMuted);
                }

                return;
            case RhSection:
                if (Repainting)
                {
                    var line = new Rect(rect.x, rect.yMax - _draw.Px(Theme.SectionHeight), rect.width, _draw.Px(Theme.SectionHeight) - _draw.Px(8f));
                    _draw.Text(line, row.Text, Type.Section, Theme.Text, TextAnchor.LowerLeft);
                }

                return;
            case RhPicture picture:
                if (Repainting && row.Texture != null)
                {
                    var size = PictureSize(row.Texture!, picture, rect.width);
                    _draw.Picture(new Rect(rect.x, rect.y + pad, size.x, size.y), row.Texture!);
                }

                return;
            case RhButton:
                DrawButtons(row, rect);
                return;
            case RhList:
                DrawList(row, rect);
                return;
        }

        var labelWidth = LabelWidth(rect.width);
        var baseHeight = rect.height;
        if (row.Control is RhChoice open && open == _openChoice && row.Enabled)
        {
            baseHeight -= OptionsHeight(row);
        }

        if (Repainting)
        {
            var labelHeight = _draw.Height(row.Text, Type.Label, labelWidth);
            var textHeight = labelHeight + (row.HelpHeight > 0f ? row.HelpHeight + _draw.Px(Theme.LabelGap) : 0f);
            var y = rect.y + MathF.Round((baseHeight - textHeight) / 2f);
            _draw.Text(new Rect(rect.x, y, labelWidth, labelHeight), row.Text, Type.Label, row.Enabled ? Theme.Text : Theme.TextDisabled);
            if (row.HelpHeight > 0f)
            {
                _draw.Text(new Rect(rect.x, y + labelHeight + _draw.Px(Theme.LabelGap), labelWidth, row.HelpHeight), row.Help!, Type.Help, Theme.TextMuted);
            }
        }

        var controlHeight = _draw.Px(Theme.ControlHeight);
        var control = new Rect(rect.xMax - _draw.Px(Theme.ControlWidth), rect.y + MathF.Round((baseHeight - controlHeight) / 2f), _draw.Px(Theme.ControlWidth), controlHeight);
        switch (row.Control)
        {
            case RhToggle toggle:
                DrawToggle(row, toggle, control);
                break;
            case RhSlider slider:
                DrawSlider(row, slider, control);
                break;
            case RhChoice choice:
                DrawChoice(row, choice, control);
                break;
            case RhKeyBind key:
                DrawKeyBind(row, key, control);
                break;
        }
    }

    private void DrawToggle(Row row, RhToggle toggle, Rect area)
    {
        var box = new Rect(area.xMax - _draw.Px(Theme.SwitchWidth), area.y + (area.height - _draw.Px(Theme.SwitchHeight)) / 2f, _draw.Px(Theme.SwitchWidth), _draw.Px(Theme.SwitchHeight));
        var hit = new Rect(box.x - _draw.Px(48f), area.y, area.xMax - box.x + _draw.Px(48f), area.height);
        if (Repainting)
        {
            var knob = _draw.Px(Theme.SwitchKnob);
            var gap = (box.height - knob) / 2f;
            _draw.Fill(box, row.On && row.Enabled ? Theme.Accent : row.Enabled && Hover(hit) ? Theme.RaisedHover : Theme.Raised);
            _draw.Border(box, row.On && row.Enabled ? Theme.Accent : Theme.Outline);
            _draw.Fill(new Rect(row.On ? box.xMax - gap - knob : box.x + gap, box.y + gap, knob, knob), row.Enabled ? Theme.Text : Theme.TextDisabled);
            _draw.Text(new Rect(hit.x, area.y, box.x - hit.x - _draw.Px(12f), area.height), row.ValueText, Type.Label, row.Enabled ? Theme.TextMuted : Theme.TextDisabled, TextAnchor.MiddleRight);
        }

        if (row.Enabled && Click(hit, toggle, 0))
        {
            var on = !row.On;
            Later(toggle, () => toggle.Set(on));
        }

        if (row.CanReset && row.Enabled)
        {
            Reset(new Rect(hit.x - _draw.Px(Theme.ResetWidth), area.y, _draw.Px(Theme.ResetWidth), area.height), toggle, () => toggle.Set(toggle.Default!.Value));
        }
    }

    private void DrawSlider(Row row, RhSlider slider, Rect area)
    {
        var reset = _draw.Px(Theme.ResetWidth);
        var valueWidth = _draw.Px(Theme.ValueWidth);
        var knobWidth = _draw.Px(Theme.SliderKnobWidth);
        var track = new Rect(area.x + reset + _draw.Px(8f), area.y, area.width - reset - valueWidth - _draw.Px(8f), area.height);
        var held = _hotOwner == slider && _hotPart == 0;
        if (row.Enabled && (held || _event == EventType.MouseDown) && _event is EventType.MouseDown or EventType.MouseDrag)
        {
            if (_event == EventType.MouseDown && Hover(track) && Event.current.button == 0)
            {
                held = true;
                (_hotOwner, _hotPart, _hotTag) = (slider, 0, string.Empty);
                _dragValue = row.Value;
            }

            if (held)
            {
                var part = Math.Clamp((_mouse.x - track.x - knobWidth / 2f) / (track.width - knobWidth), 0f, 1f);
                var value = slider.Snap(slider.Min + part * (slider.Max - slider.Min));
                if (value != _dragValue)
                {
                    _dragValue = value;
                    Later(slider, () => slider.Set(value));
                }
            }
        }

        if (Repainting)
        {
            var shown = held ? _dragValue : row.Value;
            var part = Math.Clamp((shown - slider.Min) / (slider.Max - slider.Min), 0f, 1f);
            var lineHeight = _draw.Px(Theme.SliderTrack);
            var line = new Rect(track.x, track.y + MathF.Round((track.height - lineHeight) / 2f), track.width, lineHeight);
            var knobX = track.x + MathF.Round(part * (track.width - knobWidth));
            _draw.Fill(line, Theme.Line);
            _draw.Fill(new Rect(line.x, line.y, knobX - line.x, line.height), row.Enabled ? Theme.Accent : Theme.Outline);
            var knobHeight = _draw.Px(Theme.SliderKnobHeight);
            _draw.Fill(new Rect(knobX, track.y + MathF.Round((track.height - knobHeight) / 2f), knobWidth, knobHeight), row.Enabled ? Theme.Text : Theme.TextDisabled);
            var text = held ? Row.Format(slider, shown) : row.ValueText;
            _draw.Text(new Rect(track.xMax, area.y, valueWidth, area.height), text, Type.Label, row.Enabled ? Theme.Text : Theme.TextDisabled, TextAnchor.MiddleRight);
        }

        if (row.CanReset && row.Enabled && !held)
        {
            Reset(new Rect(area.x, area.y, reset, area.height), slider, () => slider.Set(slider.Snap(slider.Default!.Value)));
        }
    }

    private void DrawChoice(Row row, RhChoice choice, Rect area)
    {
        var enabled = row.Enabled && row.Options.Count > 0;
        var isOpen = choice == _openChoice && enabled;
        if (Repainting)
        {
            _draw.Fill(area, enabled && Hover(area) ? Theme.RaisedHover : Theme.Raised);
            _draw.Border(area, Theme.Outline);
            var text = new Rect(area.x + _draw.Px(12f), area.y, area.width - _draw.Px(44f), area.height);
            _draw.Text(text, row.ValueText, Type.Label, enabled ? Theme.Text : Theme.TextDisabled, TextAnchor.MiddleLeft);
            _draw.Arrow(area.xMax - _draw.Px(18f), area.y + area.height / 2f, isOpen, enabled ? Theme.TextMuted : Theme.TextDisabled);
        }

        if (enabled && Click(area, choice, 0))
        {
            _openChoice = isOpen ? null : choice;
            _rowsFrame = -1;
        }

        if (!isOpen)
        {
            return;
        }

        var options = new Rect(area.x, area.yMax + _draw.Px(Theme.OptionGap), area.width, row.Options.Count * _draw.Px(Theme.OptionHeight));
        if (Repainting)
        {
            _draw.Fill(options, Theme.Raised);
            _draw.Border(options, Theme.Line);
        }

        for (var i = 0; i < row.Options.Count; i++)
        {
            var height = _draw.Px(Theme.OptionHeight);
            var item = new Rect(options.x, options.y + i * height, options.width, height);
            if (item.yMax < 0f || item.y > _clip.height)
            {
                continue;
            }

            if (Repainting)
            {
                if (Hover(item))
                {
                    _draw.Fill(item, Theme.RaisedHover);
                }

                if (i == row.Index)
                {
                    _draw.Fill(new Rect(item.x, item.y, _draw.Px(3f), item.height), Theme.Accent);
                }

                _draw.Text(new Rect(item.x + _draw.Px(12f), item.y, item.width - _draw.Px(24f), item.height), row.Options[i], Type.Label, Theme.Text, TextAnchor.MiddleLeft);
            }

            if (Click(item, choice, i + 1, row.Options[i]))
            {
                var index = i;
                _openChoice = null;
                _rowsFrame = -1;
                Later(choice, () => choice.SetIndex(index));
            }
        }
    }

    private void DrawKeyBind(Row row, RhKeyBind key, Rect area)
    {
        var capturing = Capturing == key;
        var text = !capturing ? row.ValueText : HeldKeys.Length > 0 ? HeldKeys : "Press a key";
        var width = MathF.Max(_draw.Px(Theme.ButtonMinWidth), _draw.Width(text, Type.Label) + _draw.Px(Theme.ButtonPad) * 2f);
        var button = new Rect(area.xMax - width, area.y, width, area.height);
        if (Button(button, text, key, 0, row.Enabled))
        {
            Capturing = capturing ? null : key;
        }

        if (capturing && Repainting)
        {
            _draw.Border(button, Theme.Accent);
        }

        if (row.CanReset && row.Enabled && !capturing)
        {
            var reset = _draw.Px(Theme.ResetWidth);
            Reset(new Rect(button.x - reset - _draw.Px(8f), area.y, reset, area.height), key, () => key.Set(key.Default!));
        }
    }

    private void DrawButtons(Row row, Rect rect)
    {
        var x = rect.x;
        var height = _draw.Px(Theme.ControlHeight);
        var y = rect.y + MathF.Round((rect.height - height) / 2f);
        foreach (var button in row.Buttons!)
        {
            var width = ButtonWidth(button.Label);
            if (Button(new Rect(x, y, width, height), button.Label, button, 0, row.Enabled))
            {
                Later(button, button.OnClick);
            }

            x += width + _draw.Px(Theme.ButtonGap);
        }

        if (Repainting && row.Help is not null)
        {
            x += _draw.Px(Theme.ColumnGap) - _draw.Px(Theme.ButtonGap);
            _draw.Text(new Rect(x, rect.y + MathF.Round((rect.height - row.HelpHeight) / 2f), rect.xMax - x, row.HelpHeight), row.Help, Type.Help, Theme.TextMuted);
        }
    }

    private void DrawList(Row row, Rect rect)
    {
        var pad = _draw.Px(Theme.RowPad);
        if (row.Items.Count == 0)
        {
            if (Repainting)
            {
                _draw.Text(new Rect(rect.x, rect.y + pad, rect.width, rect.height - pad), row.Text, Type.Label, Theme.TextMuted);
            }

            return;
        }

        var list = (RhList)row.Control!;
        var y = rect.y;
        for (var i = 0; i < row.Items.Count; i++)
        {
            var item = row.Items[i];
            var height = row.ItemHeights[i];
            if (Repainting)
            {
                var width = rect.width - ActionsWidth(item);
                var labelHeight = _draw.Height(item.Text, Type.Label, width);
                _draw.Text(new Rect(rect.x, y + pad, width, labelHeight), item.Text, Type.Label, Theme.Text);
                if (!string.IsNullOrEmpty(item.Detail))
                {
                    var top = y + pad + labelHeight + _draw.Px(Theme.LabelGap);
                    _draw.Text(new Rect(rect.x, top, width, y + height - top), item.Detail, Type.Help, Theme.TextMuted);
                }

                if (i + 1 < row.Items.Count)
                {
                    _draw.Fill(new Rect(rect.x, y + height - _draw.Hairline, rect.width, _draw.Hairline), Theme.Line);
                }
            }

            var x = rect.xMax;
            for (var a = item.Actions.Length - 1; a >= 0; a--)
            {
                var action = item.Actions[a];
                var width = ButtonWidth(action.Label);
                x -= width;
                var button = new Rect(x, y + MathF.Round((height - _draw.Px(Theme.ControlHeight)) / 2f), width, _draw.Px(Theme.ControlHeight));

                // The row's text is part of the identity: the list may change between press and release.
                if (Button(button, action.Label, list, i * 16 + a, true, item.Text))
                {
                    Later(action, action.OnClick);
                }

                x -= _draw.Px(Theme.ButtonGap);
            }

            y += height;
        }
    }

    private bool Button(Rect rect, string text, object owner, int part, bool enabled, string tag = "")
    {
        if (Repainting)
        {
            var pressed = _hotOwner == owner && _hotPart == part && _hotTag == tag;
            _draw.Fill(rect, enabled && (Hover(rect) || pressed) ? Theme.RaisedHover : Theme.Raised);
            _draw.Border(rect, enabled ? Theme.Outline : Theme.Line);
            _draw.Text(rect, text, Type.Label, enabled ? Theme.Text : Theme.TextDisabled, TextAnchor.MiddleCenter);
        }

        return enabled && Click(rect, owner, part, tag);
    }

    private void Reset(Rect rect, object owner, Action reset)
    {
        if (Repainting)
        {
            _draw.Text(rect, "Reset", Type.Help, Hover(rect) ? Theme.Text : Theme.TextMuted, TextAnchor.MiddleCenter);
        }

        if (Click(rect, owner, -1))
        {
            Later(owner, reset);
        }
    }

    private bool Hover(Rect rect) => _clip.Contains(_mouse) && rect.Contains(_mouse);

    private bool Click(Rect rect, object owner, int part, string tag = "")
    {
        if (_event == EventType.MouseDown && _hotOwner is null && Hover(rect) && Event.current.button == 0)
        {
            (_hotOwner, _hotPart, _hotTag) = (owner, part, tag);
            return false;
        }

        if (_event != EventType.MouseUp || _hotOwner != owner || _hotPart != part || _hotTag != tag)
        {
            return false;
        }

        _hotOwner = null;
        return Hover(rect);
    }

    private void BeginClip(Rect area)
    {
        GUI.BeginGroup(area);
        _mouse = new Vector2(_mouse.x - area.x, _mouse.y - area.y);
        _clip = new Rect(0f, 0f, area.width, area.height);
    }

    private void Scroll(Rect area, ref float offset, float contentHeight, object owner, int part)
    {
        var max = MathF.Max(0f, contentHeight - area.height);
        if (_event == EventType.ScrollWheel && area.Contains(_mouse))
        {
            offset += Event.current.delta.y * _draw.Px(Theme.WheelStep);
        }

        if (max > 0f)
        {
            var width = _draw.Px(Theme.ScrollBar);
            var size = MathF.Max(_draw.Px(32f), area.height * area.height / contentHeight);
            var bar = new Rect(area.xMax - width - _draw.Px(4f), area.y + (area.height - size) * Math.Clamp(offset / max, 0f, 1f), width, size);
            var hit = new Rect(bar.x - _draw.Px(4f), bar.y, width + _draw.Px(8f), bar.height);
            var held = _hotOwner == owner && _hotPart == part;
            if (_event == EventType.MouseDown && _hotOwner is null && Hover(hit) && Event.current.button == 0)
            {
                (_hotOwner, _hotPart, _hotTag) = (owner, part, string.Empty);
                _dragOffset = _mouse.y - bar.y;
            }
            else if (held && _event == EventType.MouseDrag)
            {
                offset = (_mouse.y - _dragOffset - area.y) / MathF.Max(1f, area.height - size) * max;
            }

            if (Repainting)
            {
                _draw.Fill(bar, held || Hover(hit) ? Theme.TextDisabled : Theme.Outline);
            }
        }

        offset = Math.Clamp(offset, 0f, max);
    }

    private void Later(object owner, Action action) => _pending.Enqueue((owner, action));

    private void ForgetPointer()
    {
        _hotOwner = null;
        _openChoice = null;
    }

    private float OptionsHeight(Row row) => row.Options.Count * _draw.Px(Theme.OptionHeight) + _draw.Px(Theme.OptionGap);

    private float LabelWidth(float width) => width - _draw.Px(Theme.ControlWidth) - _draw.Px(Theme.ColumnGap);

    private float ButtonWidth(string label) =>
        MathF.Max(_draw.Px(Theme.ButtonMinWidth), _draw.Width(label, Type.Label) + _draw.Px(Theme.ButtonPad) * 2f);

    private float ActionsWidth(RhListRow item)
    {
        var width = item.Actions.Length > 0 ? _draw.Px(Theme.ColumnGap) : 0f;
        foreach (var action in item.Actions)
        {
            width += ButtonWidth(action.Label) + _draw.Px(Theme.ButtonGap);
        }

        return width;
    }

    private Vector2 PictureSize(Texture texture, RhPicture picture, float width)
    {
        var scale = MathF.Min(width / texture.width, _draw.Px(picture.MaxHeight) / texture.height);
        return new Vector2(MathF.Round(texture.width * scale), MathF.Round(texture.height * scale));
    }

    private static Rect Inset(Rect rect, float x) => new(rect.x + x, rect.y, rect.width - x * 2f, rect.height);

    private static string Describe(object owner) => owner switch
    {
        RhControl control => ControlSearch.LabelOf(control) ?? "A part of this page",
        RhOverlayPage page => page.Title,
        RhRowAction action => action.Label,
        _ => "The overlay"
    };
}
