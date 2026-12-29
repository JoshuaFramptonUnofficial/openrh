using Il2Cpp;
using Il2CppMirror;
using Il2CppPolymindGames.UserInterface;
using Il2CppWotW.Save;
using OpenRH.API.Toolbox;
using UnityEngine;

namespace OpenRH.Game.Groups;

internal sealed class SessionGroup : IRhSession
{
    public string? Problem => null;

    public bool IsInMainMenu => Ask.For("main menu", static () => WotWGameContext.InMainMenu, false);

    // The two screens are the ones the game itself asks before it sends the first tripod.
    public bool IsWorldReady => !IsInMainMenu
        && Ask.For("world ready, player", static () => WotWSkills30.LocalCharacter != null || PlayersGroup.LocalSource() is not null, false)
        && !Ask.For("world ready, start screen", static () => WotWStartGameGuard.IsShowing, false)
        && !Ask.For("world ready, loading screen", static () => WotWLoadingProgressUI.VisualsHeld, false)
        && !Ask.For("world ready, save", static () => SaveManager.IsLoading || (SaveManager.Instance != null && SaveManager.Instance.IsRestoring), false);

    public bool IsHost => Ask.For("host", static () => NetworkServer.active, false);

    public bool IsGuest => Ask.For("guest", static () => NetworkClient.active && !NetworkServer.active, false);

    public bool IsAlone => IsHost && !Ask.For("multiplayer", static () => WotWSessionNotifications.IsMultiplayer, false);

    public bool IsPaused => Ask.For("paused", static () => Time.timeScale <= 0f, false);

    public bool IsPauseMenuOpen => Ask.For("pause menu", static () => PauseMenu.Local != null && PauseMenu.Local.Paused, false);

    /// <summary>Why the world cannot be changed right now, or null.</summary>
    public string? WhyNotChange() => !IsWorldReady ? "Start or load a game first" : IsHost ? null : "Only the host can do this";
}
