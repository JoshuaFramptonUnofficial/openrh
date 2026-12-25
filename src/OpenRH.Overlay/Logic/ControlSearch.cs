using OpenRH.API.Overlay;

namespace OpenRH.Overlay.Logic;

internal static class ControlSearch
{
    public static string? LabelOf(RhControl control) => control switch
    {
        RhToggle toggle => toggle.Label,
        RhSlider slider => slider.Label,
        RhChoice choice => choice.Label,
        RhButton button => button.Label,
        RhKeyBind key => key.Label,
        _ => null
    };

    /// <summary>True when every word of the query is in the label, the help text or the page title.</summary>
    public static bool Matches(RhOverlayPage page, RhControl control, string query)
    {
        var label = LabelOf(control);
        if (label is null)
        {
            return false;
        }

        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Has(label, word) && !Has(control.Help, word) && !Has(page.Title, word))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Has(string? text, string word) =>
        text is not null && text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
}
