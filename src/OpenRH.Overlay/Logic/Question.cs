using OpenRH.API.Diagnostics;

namespace OpenRH.Overlay.Logic;

/// <summary>A question or a notice in the middle of the main menu. Esc closes it without an answer.</summary>
internal sealed record Question(string Title, string Text, string Note, params (string Label, Action Chosen)[] Answers)
{
    /// <summary>What to ask or tell after a bad end of the game, or null.</summary>
    public static Question? After(IRhLoadedMods mods)
    {
        if (mods.LeftOut.Count > 0)
        {
            var one = mods.LeftOut.Count == 1;
            return new Question(
                one ? "A mod was left out" : "Some mods were left out",
                $"The game closed before or just after this menu twice in a row. So OpenRH started it without the code {(one ? "mod that is" : "mods that are")} new or changed since it last worked: {PlainWords.Names(mods.LeftOut)}.",
                $"{(one ? "It stays" : "They stay")} off until you switch {(one ? "it" : "them")} on again, on the Mods page.",
                ("OK", static () => { }));
        }

        if (mods.Suspicion is not { } suspicion || suspicion.Names.Count == 0)
        {
            return null;
        }

        var it = suspicion.Names.Count == 1 ? "it" : "them";
        var others = suspicion.OtherNewMods.Count == 0
            ? string.Empty
            : $" Also new, but switched in the game's own Mods menu: {PlainWords.Names(suspicion.OtherNewMods)}.";
        return new Question(
            "The game did not close normally last time",
            $"New or changed since it last did: {PlainWords.Names(suspicion.Names)}. That can be the reason, but it does not have to be. Leave {it} off from the next start?",
            $"You can switch code mods at any time on the Mods page.{others}",
            ($"Leave {it} off", () => mods.AnswerSuspicion(leaveOff: true, askAgain: true)),
            ($"Keep {it} on", () => mods.AnswerSuspicion(leaveOff: false, askAgain: true)),
            ("Never ask", () => mods.AnswerSuspicion(leaveOff: false, askAgain: false)));
    }
}
