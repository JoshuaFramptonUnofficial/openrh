using Il2Cpp;
using OpenRH.API.Toolbox;

namespace OpenRH.Game.Groups;

internal sealed class AliensGroup : IRhAliens
{
    private readonly SessionGroup _session;

    public AliensGroup(SessionGroup session) => _session = session;

    public string? Problem => _session.IsWorldReady ? null : "Start or load a game first";

    public IReadOnlyList<RhAlien> All => Ask.For<IReadOnlyList<RhAlien>>("aliens",
        static () => Convert.ReadAll("one of the aliens", Sources(), Read), Array.Empty<RhAlien>());

    public IReadOnlyList<RhAlien> Alive => All.Where(static a => a.IsAlive).ToArray();

    public RhAlien? Nearest(System.Numerics.Vector3 place, float within) =>
        All.Where(a => a.IsAlive && a.DistanceTo(place) <= within).MinBy(a => a.DistanceTo(place));

    internal static IEnumerable<AlienAIController> Sources() => Convert.Walk(AlienAIController.s_live).Where(static a => a != null);

    internal static RhAlien Read(AlienAIController alien) => new(
        alien.netId,
        alien.transform.position.ToNumerics(),
        alien,
        !alien.isDead,
        alien.isDead || alien.MaxHealth <= 0f ? 0f : Math.Clamp(alien.Health / alien.MaxHealth, 0f, 1f));
}
