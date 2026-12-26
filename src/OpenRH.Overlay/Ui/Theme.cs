namespace OpenRH.Overlay.Ui;

/// <summary>Sizes are for a screen 1080 pixels high and are scaled from there.</summary>
internal static class Theme
{
    public const float ReferenceHeight = 1080f;

    public const float PanelWidth = 1120f;
    public const float PanelHeight = 760f;
    public const float ScreenMargin = 24f;
    public const float SidebarWidth = 248f;
    public const float HeaderHeight = 72f;
    public const float FooterHeight = 40f;
    public const float Pad = 28f;

    public const float PromptWidth = 640f;
    public const float PromptKeyHeight = 72f;

    public const float SearchHeight = 36f;
    public const float PageItemHeight = 36f;
    public const float GroupHeight = 34f;
    public const float PageItemInset = 12f;

    public const float ContentTop = 16f;
    public const float RowPad = 12f;
    public const float RowMinHeight = 52f;
    public const float LabelGap = 4f;
    public const float SectionTop = 24f;
    public const float SectionHeight = 36f;
    public const float ColumnGap = 24f;
    public const float ControlWidth = 344f;
    public const float ControlHeight = 32f;
    public const float ButtonPad = 16f;
    public const float ButtonGap = 8f;
    public const float ButtonMinWidth = 104f;
    public const float OptionHeight = 32f;
    public const float OptionGap = 4f;

    public const float SwitchWidth = 44f;
    public const float SwitchHeight = 22f;
    public const float SwitchKnob = 16f;
    public const float SliderTrack = 4f;
    public const float SliderKnobWidth = 10f;
    public const float SliderKnobHeight = 20f;
    public const float ValueWidth = 84f;
    public const float ResetWidth = 56f;
    public const float ScrollBar = 6f;
    public const float WheelStep = 24f;

    public const int TitleSize = 28;
    public const int SectionSize = 20;
    public const int LabelSize = 17;
    public const int HelpSize = 14;

    // The game's own menu greys, warmed a little; see WOTW.UI.WotWBlackout in the game.
    public const uint Panel = 0x161413F7;
    public const uint Shade = 0x00000099;
    public const uint Sidebar = 0x100F0EFF;
    public const uint Raised = 0x24211FFF;
    public const uint RaisedHover = 0x302C2AFF;
    public const uint Line = 0x35312EFF;
    public const uint Outline = 0x5A544FFF;
    public const uint Text = 0xECE9E3FF;
    public const uint TextMuted = 0xA9A49DFF;
    public const uint TextDisabled = 0x77726CFF;
    public const uint Accent = 0xB4513DFF;
}
