using Il2Cpp;
using OpenRH.API.Toolbox;
using UnityEngine;

namespace OpenRH.Game.Groups;

internal sealed class PlayersGroup : IRhPlayers
{
    private readonly SessionGroup _session;

    public PlayersGroup(SessionGroup session) => _session = session;

    public string? Problem => _session.IsWorldReady ? null : "Start or load a game first";

    public RhPlayer? Local => Ask.For("this player", static () => LocalSource() is { } player ? Read(player) : null, null);

    public IReadOnlyList<RhPlayer> All => Ask.For<IReadOnlyList<RhPlayer>>("players",
        static () => Convert.ReadAll("one of the players", Sources(), Read), Array.Empty<RhPlayer>());

    public RhView? View => Ask.For("view", static () =>
    {
        var camera = WotWDevMenu.ViewCamera();
        camera = camera != null ? camera : Camera.main;
        return camera != null ? new RhView(camera.transform.position.ToNumerics(), camera.transform.forward.ToNumerics()) : null;
    }, null);

    internal static IEnumerable<PlayerAssignment> Sources() => Convert.Walk(TripodSpawner.ActivePlayers).Where(static p => p != null);

    internal static PlayerAssignment? LocalSource() => Sources().FirstOrDefault(static p => p.isLocalPlayer);

    internal static RhPlayer Read(PlayerAssignment player)
    {
        var health = player.NetHealth01;
        var name = Name(player);
        return new RhPlayer(
            player.netId,
            player.ServerSurfacePosition.ToNumerics(),
            player,
            name,
            player.isLocalPlayer,
            !player.SbIsDead30 && !player.IsDowned,
            health >= 0f ? Math.Clamp(health, 0f, 1f) : null,
            Body(player) is { } body && VehicleOf(body, player.isLocalPlayer).IsInside,
            IsPilot(player, name));
    }

    internal static string Name(PlayerAssignment player) => player.RosterDisplayName ?? string.Empty;

    internal static BCG_EnterExitPlayer? Body(PlayerAssignment player)
    {
        if (player.isLocalPlayer && BCG_EnterExitPlayer.Local != null)
        {
            return BCG_EnterExitPlayer.Local;
        }

        var body = player.GetComponentInChildren<BCG_EnterExitPlayer>(true);
        return body != null ? body : null;
    }

    /// <summary>The vehicle itself is only known on the computer of the one who sits in it, and on some others.</summary>
    internal static (bool IsInside, BCG_EnterExitVehicle? Vehicle) VehicleOf(BCG_EnterExitPlayer body, bool isLocal)
    {
        var vehicle = body.inVehicle;
        return vehicle != null ? (true, vehicle) : (!isLocal && body.syncedVehicleNetId != 0, null);
    }

    private static bool IsPilot(PlayerAssignment player, string name) => player.isLocalPlayer
        ? TripodPlayerController.LocalPilotController() != null
        : name.Length > 0 && TripodsGroup.Sources().Any(t => TripodsGroup.PilotOf(t) == name);
}
