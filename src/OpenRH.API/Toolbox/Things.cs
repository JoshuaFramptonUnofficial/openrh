using System.Numerics;

namespace OpenRH.API.Toolbox;

/// <summary>
/// Something in the world, as it was when you asked. It does not change afterwards: ask again for its new place.
/// </summary>
/// <param name="Id">The game's number for it. The same on every computer, and as long as it exists.</param>
/// <param name="Position">Where it is, in metres. In the starter project, <c>ToUnity()</c> turns it into Unity's kind of place.</param>
/// <param name="Component">The game's own object, for what the toolbox does not offer. It may be gone a moment later.</param>
public abstract record RhThing(uint Id, Vector3 Position, object Component)
{
    /// <summary>Metres to another place.</summary>
    public float DistanceTo(Vector3 place) => Vector3.Distance(Position, place);
}

/// <summary>A player.</summary>
/// <param name="Id">The game's number for the player.</param>
/// <param name="Position">Where the player is.</param>
/// <param name="Component">The game's <c>PlayerAssignment</c>.</param>
/// <param name="Name">The name others see. Empty for a moment after joining.</param>
/// <param name="IsLocal">True for the player at this computer.</param>
/// <param name="IsAlive">False when dead or lying on the ground, waiting for help.</param>
/// <param name="Health">From 0 to 1, or null when it is not known yet.</param>
/// <param name="IsInVehicle">True in a car, tank or aircraft.</param>
/// <param name="IsPilotingTripod">True while the player controls a tripod.</param>
public sealed record RhPlayer(uint Id, Vector3 Position, object Component, string Name, bool IsLocal, bool IsAlive,
    float? Health, bool IsInVehicle, bool IsPilotingTripod) : RhThing(Id, Position, Component);

/// <summary>Where the player at this computer looks from, and in which direction.</summary>
/// <param name="Position">The place of the eye.</param>
/// <param name="Direction">The direction, one metre long.</param>
public sealed record RhView(Vector3 Position, Vector3 Direction)
{
    /// <summary>The place that many metres ahead.</summary>
    public Vector3 Ahead(float metres) => Position + Direction * metres;
}

/// <summary>What a tripod is busy with.</summary>
public enum RhTripodTask
{
    /// <summary>Not known, as always for guests: the game only tells the host.</summary>
    Unknown,

    /// <summary>It is a wreck.</summary>
    Dead,

    /// <summary>A player controls it.</summary>
    PlayerControlled,

    /// <summary>It is ill.</summary>
    Sick,

    /// <summary>It catches somebody.</summary>
    Capturing,

    /// <summary>It empties its cages.</summary>
    Harvesting,

    /// <summary>It lets aliens out.</summary>
    DroppingAliens,

    /// <summary>Its probe searches a place.</summary>
    Probing,

    /// <summary>It walks to a place to search it.</summary>
    GoingToProbe,

    /// <summary>It walks with its group.</summary>
    SquadMove,

    /// <summary>It follows an order of its group.</summary>
    SquadCommand,

    /// <summary>It fights the military.</summary>
    AttackingMilitary,

    /// <summary>It hunts somebody.</summary>
    Chasing,

    /// <summary>It walks around.</summary>
    Wandering,

    /// <summary>It stands.</summary>
    Idle
}

/// <summary>A tripod, or its wreck.</summary>
/// <param name="Id">The game's number for it.</param>
/// <param name="Position">Where its head is.</param>
/// <param name="Component">The game's <c>TripodAIController</c>.</param>
/// <param name="IsAlive">False for a wreck.</param>
/// <param name="IsUberpod">True for an Uberpod.</param>
/// <param name="Is2005">True for a tripod of the 2005 film.</param>
/// <param name="Pilot">The name of the player who controls it, or null.</param>
/// <param name="Task">What it is doing. Only the host knows.</param>
public sealed record RhTripod(uint Id, Vector3 Position, object Component, bool IsAlive, bool IsUberpod, bool Is2005,
    string? Pilot, RhTripodTask Task) : RhThing(Id, Position, Component);

/// <summary>An alien that is outside of its tripod and not played by a person.</summary>
/// <param name="Id">The game's number for it.</param>
/// <param name="Position">Where it is.</param>
/// <param name="Component">The game's <c>AlienAIController</c>.</param>
/// <param name="IsAlive">False for a dead one.</param>
/// <param name="Health">From 0 to 1.</param>
public sealed record RhAlien(uint Id, Vector3 Position, object Component, bool IsAlive, float Health) : RhThing(Id, Position, Component);

/// <summary>A part of the day.</summary>
public enum RhDayPart
{
    /// <summary>From about six in the morning.</summary>
    Morning,

    /// <summary>From noon.</summary>
    Afternoon,

    /// <summary>The hours before night.</summary>
    Evening,

    /// <summary>From about eight in the evening to six in the morning.</summary>
    Night
}

/// <summary>How many clouds there are.</summary>
public enum RhSky
{
    /// <summary>Few clouds.</summary>
    Sparse,

    /// <summary>Clouds.</summary>
    Cloudy,

    /// <summary>Storm clouds.</summary>
    Stormy,

    /// <summary>All grey.</summary>
    Overcast
}

/// <summary>What falls from the sky. Rain and snow also make the sky overcast.</summary>
public enum RhPrecipitation
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A little rain.</summary>
    LightRain,

    /// <summary>Rain.</summary>
    Rain,

    /// <summary>A lot of rain.</summary>
    HeavyRain,

    /// <summary>The game's first of five kinds of snow.</summary>
    Snow0,

    /// <summary>The second kind.</summary>
    Snow1,

    /// <summary>The third kind.</summary>
    Snow2,

    /// <summary>The fourth kind.</summary>
    Snow3,

    /// <summary>The fifth kind.</summary>
    Snow4,

    /// <summary>A blizzard. The game makes it; a mod cannot set it.</summary>
    Blizzard
}

/// <summary>The weather.</summary>
/// <param name="Sky">How many clouds there are.</param>
/// <param name="Precipitation">What falls.</param>
public sealed record RhWeather(RhSky Sky, RhPrecipitation Precipitation)
{
    /// <summary>True in rain of any strength.</summary>
    public bool IsRaining => Precipitation is >= RhPrecipitation.LightRain and <= RhPrecipitation.HeavyRain;

    /// <summary>True in snow of any strength.</summary>
    public bool IsSnowing => Precipitation >= RhPrecipitation.Snow0;
}
