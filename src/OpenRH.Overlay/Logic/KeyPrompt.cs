using OpenRH.API.Overlay;

namespace OpenRH.Overlay.Logic;

/// <summary>The question at the first start: which key opens the overlay?</summary>
internal sealed class KeyPrompt
{
    private readonly Func<RhKeyCombo, string?> _warn;

    public KeyPrompt(string current, Func<RhKeyCombo, string?> warn) => (Current, Candidate, _warn) = (current, current, warn);

    /// <summary>The key that stays when the player skips the question.</summary>
    public string Current { get; }

    public string Candidate { get; private set; }

    /// <summary>Why the last press was refused, or what to know about the candidate.</summary>
    public string? Note { get; private set; }

    /// <summary>Takes a key press. True when it answers the question with the candidate.</summary>
    public bool Press(RhKeyCombo combo)
    {
        if (!combo.HasModifier && combo.Key is "Enter" or "NumpadEnter")
        {
            return true;
        }

        if (KeyAdvice.Refuse(combo) is { } reason)
        {
            Note = reason;
            return false;
        }

        Candidate = combo.ToString();
        Note = _warn(combo);
        return false;
    }
}
