using System.Numerics;

namespace OpenRH.API.Toolbox;

/// <summary>
/// Holds the groups of the toolbox. The part of OpenRH that knows the game's classes puts them in, each on its
/// own; until then, and when one cannot start, the group answers that it is not available.
/// </summary>
public sealed class RhToolbox
{
    /// <summary>What a missing group answers.</summary>
    public const string Missing = "This part of OpenRH is not available";

    private static readonly NotAvailable None = new();

    /// <summary>A toolbox that answers everything with "not available", for contexts without one, such as test doubles.</summary>
    public static readonly RhToolbox Empty = new();

    /// <summary>See <see cref="IRhContext.Session"/>.</summary>
    public IRhSession Session { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Players"/>.</summary>
    public IRhPlayers Players { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Tripods"/>.</summary>
    public IRhTripods Tripods { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Aliens"/>.</summary>
    public IRhAliens Aliens { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.World"/>.</summary>
    public IRhWorld World { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Change"/>.</summary>
    public IRhChange Change { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Say"/>.</summary>
    public IRhSay Say { get; private set; } = None;

    /// <summary>See <see cref="IRhContext.Sound"/>.</summary>
    public IRhSound Sound { get; private set; } = None;

    /// <summary>Puts a group in. An object may be several groups at once.</summary>
    public void Attach(IRhToolGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (ReferenceEquals(this, Empty))
        {
            throw new InvalidOperationException("The empty toolbox stays empty.");
        }

        Session = group as IRhSession ?? Session;
        Players = group as IRhPlayers ?? Players;
        Tripods = group as IRhTripods ?? Tripods;
        Aliens = group as IRhAliens ?? Aliens;
        World = group as IRhWorld ?? World;
        Change = group as IRhChange ?? Change;
        Say = group as IRhSay ?? Say;
        Sound = group as IRhSound ?? Sound;
    }

    private sealed class NotAvailable : IRhSession, IRhPlayers, IRhTripods, IRhAliens, IRhWorld, IRhChange, IRhSay, IRhSound
    {
        private static readonly RhResult No = RhResult.Failed(Missing);
        private static readonly RhResult<object> NoObject = RhResult<object>.Failed(Missing);
        private static readonly RhResult<IRhPlayingSound> NoSound = RhResult<IRhPlayingSound>.Failed(Missing);

        public string? Problem => Missing;
        public bool IsInMainMenu => false;
        public bool IsWorldReady => false;
        public bool IsHost => false;
        public bool IsGuest => false;
        public bool IsAlone => false;
        public bool IsPaused => false;
        public bool IsPauseMenuOpen => false;
        public RhPlayer? Local => null;
        public RhView? View => null;
        IReadOnlyList<RhPlayer> IRhPlayers.All => Array.Empty<RhPlayer>();
        IReadOnlyList<RhTripod> IRhTripods.All => Array.Empty<RhTripod>();
        IReadOnlyList<RhTripod> IRhTripods.Alive => Array.Empty<RhTripod>();
        IReadOnlyList<RhAlien> IRhAliens.Alive => Array.Empty<RhAlien>();
        IReadOnlyList<RhAlien> IRhAliens.All => Array.Empty<RhAlien>();
        RhTripod? IRhTripods.Nearest(Vector3 place, float within) => null;
        RhAlien? IRhAliens.Nearest(Vector3 place, float within) => null;
        public float? Hour => null;
        public RhDayPart? DayPart => null;
        public bool IsNight => false;
        public int? DaysSurvived => null;
        public RhWeather? Weather => null;
        public Vector3? Waypoint => null;
        public float? LandHeight(Vector3 place) => null;
        public Vector3? Ground(Vector3 place, float depth) => null;
        public Vector3? FreeSpot(Vector3 near, float size, float within) => null;
        public RhResult SetHour(float hour) => No;
        public RhResult SetSky(RhSky sky) => No;
        public RhResult SetPrecipitation(RhPrecipitation precipitation) => No;
        public RhResult SetWeatherAutomatic() => No;
        public IReadOnlyList<string> VehicleKinds => Array.Empty<string>();
        public IReadOnlyList<string> CreatureKinds => Array.Empty<string>();
        public IReadOnlyList<string> ItemNames => Array.Empty<string>();
        public RhResult<object> SpawnVehicle(string kind, Vector3 place, float heading, bool withCrew) => NoObject;
        public RhResult<object> SpawnCreature(string kind, Vector3 place, float heading) => NoObject;
        public RhResult SpawnTripod(Vector3 place, float heading) => No;
        public RhResult SpawnSoldier(Vector3 place, float heading) => No;
        public RhResult DropItem(string name, Vector3 place, int count) => No;
        public RhResult RunAdminTool(string action, string text, params double[] numbers) => No;
        public RhResult ToMe(string text) => No;
        public RhResult ToEveryone(string text) => No;
        public RhResult Prepare(string file) => No;
        public RhResult<IRhPlayingSound> Play(string file, float volume, bool loop) => NoSound;
        public RhResult<IRhPlayingSound> PlayAt(string file, Vector3 place, float reach, float volume, bool loop) => NoSound;
        public RhResult<IRhPlayingSound> PlayOn(string file, object target, float reach, float volume, bool loop) => NoSound;
    }
}

/// <summary>A context whose toolbox can be filled. For OpenRH itself.</summary>
public interface IRhToolboxHost
{
    /// <summary>The toolbox behind the context's groups.</summary>
    RhToolbox Toolbox { get; }
}

/// <summary>Timers for contexts without any, such as test doubles: they never run.</summary>
public sealed class RhNoTimers : IRhTimers, IDisposable
{
    /// <summary>The only one there is.</summary>
    public static readonly RhNoTimers Instance = new();

    /// <inheritdoc/>
    public IDisposable In(double seconds, Action action, bool untilWorldLeft = false) => this;

    /// <inheritdoc/>
    public IDisposable Every(double seconds, Action action, bool untilWorldLeft = false) => this;

    /// <inheritdoc/>
    public IDisposable NextFrame(Action action) => this;

    /// <summary>Does nothing.</summary>
    public void Dispose()
    {
    }
}
