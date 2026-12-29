using Il2CppMarsFPSKit;
using Il2CppWotW.Mods;
using OpenRH.API.Toolbox;

namespace OpenRH.Game.Groups;

internal sealed class SayGroup : IRhSay
{
    /// <summary>The game cuts off the rest.</summary>
    private const int MostCharacters = 200;

    private readonly SessionGroup _session;

    public SayGroup(SessionGroup session) => _session = session;

    public string? Problem => _session.IsWorldReady ? null : "Start or load a game first";

    public RhResult ToMe(string text) => Problem is { } problem ? RhResult.Failed(problem) : string.IsNullOrWhiteSpace(text) ? RhResult.Failed("There is nothing to say") : Ask.Do("message for this player", () =>
    {
        var game = Kit_IngameMain.instance;
        if (game == null)
        {
            return RhResult.Failed("The chat is not there");
        }

        if (game.chat != null)
        {
            game.chat.ReceiveChatNotice(text);
        }
        else
        {
            game.DisplayMessage(text);
        }

        return RhResult.Done;
    });

    public RhResult ToEveryone(string text) => _session.WhyNotChange() is { } problem ? RhResult.Failed(problem) : string.IsNullOrWhiteSpace(text) ? RhResult.Failed("There is nothing to say") : Ask.Do("message for everyone", () =>
    {
        GameScriptRegistry.Broadcast(text.Length > MostCharacters ? text[..(MostCharacters - 1)] + "…" : text);
        return RhResult.Done;
    });
}
