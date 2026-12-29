using Il2Cpp;
using Il2CppMirror;
using Il2CppWotW.Mods;
using OpenRH.API.Toolbox;

namespace OpenRH.Game.Groups;

internal sealed class TripodsGroup : IRhTripods
{
    private readonly SessionGroup _session;

    public TripodsGroup(SessionGroup session) => _session = session;

    public string? Problem => _session.IsWorldReady ? null : "Start or load a game first";

    public IReadOnlyList<RhTripod> All => Ask.For<IReadOnlyList<RhTripod>>("tripods",
        static () => Convert.ReadAll("one of the tripods", Sources(), Read), Array.Empty<RhTripod>());

    public IReadOnlyList<RhTripod> Alive => Ask.For<IReadOnlyList<RhTripod>>("living tripods",
        static () => Convert.ReadAll("one of the tripods", Sources().Where(static t => !t.dead), Read), Array.Empty<RhTripod>());

    public RhTripod? Nearest(System.Numerics.Vector3 place, float within) => Ask.For("nearest tripod", () =>
    {
        TripodAIController? nearest = null;
        var distance = within;
        foreach (var tripod in Sources())
        {
            var metres = System.Numerics.Vector3.Distance(Place(tripod), place);
            if (!tripod.dead && metres <= distance)
            {
                (nearest, distance) = (tripod, metres);
            }
        }

        return nearest is null ? null : Read(nearest);
    }, null);

    internal static IEnumerable<TripodAIController> Sources() => Convert.Walk(TripodAIController.s_live).Where(static t => t != null);

    internal static RhTripod Read(TripodAIController tripod) => new(
        tripod.netId,
        Place(tripod),
        tripod,
        !tripod.dead,
        tripod.isuber,
        Ask.For("2005 tripod", () => Legacy2005Restoration.IsEnabledOn(tripod.gameObject), false),
        PilotOf(tripod),
        TaskOf(tripod));

    /// <summary>The object itself stands somewhere below its body.</summary>
    internal static System.Numerics.Vector3 Place(TripodAIController tripod) =>
        (tripod.head != null ? tripod.head.bounds.center : tripod.transform.position).ToNumerics();

    internal static string? PilotOf(TripodAIController tripod)
    {
        if (!tripod.PlayerControlled)
        {
            return null;
        }

        var name = tripod.playercontroller != null ? tripod.playercontroller.ControllingSteamPlayerName : null;
        return string.IsNullOrWhiteSpace(name) ? "A player" : name;
    }

    private static RhTripodTask TaskOf(TripodAIController tripod)
    {
        if (tripod.dead)
        {
            return RhTripodTask.Dead;
        }

        if (!NetworkServer.active)
        {
            return tripod.PlayerControlled ? RhTripodTask.PlayerControlled : RhTripodTask.Unknown;
        }

        return tripod.CurrentState switch
        {
            TripodAIController.TripodState.Dead => RhTripodTask.Dead,
            TripodAIController.TripodState.PlayerControlled => RhTripodTask.PlayerControlled,
            TripodAIController.TripodState.Sick => RhTripodTask.Sick,
            TripodAIController.TripodState.Capturing => RhTripodTask.Capturing,
            TripodAIController.TripodState.Harvesting => RhTripodTask.Harvesting,
            TripodAIController.TripodState.DroppingAliens => RhTripodTask.DroppingAliens,
            TripodAIController.TripodState.Probing => RhTripodTask.Probing,
            TripodAIController.TripodState.GoingToProbe => RhTripodTask.GoingToProbe,
            TripodAIController.TripodState.SquadMove => RhTripodTask.SquadMove,
            TripodAIController.TripodState.SquadCommand => RhTripodTask.SquadCommand,
            TripodAIController.TripodState.AttackingMilitary => RhTripodTask.AttackingMilitary,
            TripodAIController.TripodState.Chasing => RhTripodTask.Chasing,
            TripodAIController.TripodState.Wandering => RhTripodTask.Wandering,
            TripodAIController.TripodState.Idle => RhTripodTask.Idle,
            _ => RhTripodTask.Unknown
        };
    }
}
