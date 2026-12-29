using System.Numerics;
using OpenRH.API.Toolbox;

namespace OpenRH.API.Events;

// Sent by OpenRH.Game. Which of them guests get, and which also come for what a loaded save brings back, is in docs/events.md.

/// <summary>The world is loaded and the player is in it. The place to begin.</summary>
/// <param name="IsHost">True when this computer decides what happens: alone, or as the host.</param>
public sealed record WorldReadyEvent(bool IsHost);

/// <summary>The player left the world. Forget everything that was in it.</summary>
public sealed record WorldLeftEvent;

/// <summary>A new hour began.</summary>
/// <param name="Hour">From 0 to 23.</param>
public sealed record HourChangedEvent(int Hour);

/// <summary>Morning, afternoon, evening or night began.</summary>
/// <param name="Before">What it was.</param>
/// <param name="Now">What it is.</param>
public sealed record DayPartChangedEvent(RhDayPart Before, RhDayPart Now);

/// <summary>The players survived another day.</summary>
/// <param name="DaysSurvived">How many days it is now.</param>
public sealed record NewDayEvent(int DaysSurvived);

/// <summary>The clouds, the rain or the snow changed.</summary>
/// <param name="Before">The weather it was.</param>
/// <param name="Now">The weather it is.</param>
public sealed record WeatherChangedEvent(RhWeather Before, RhWeather Now);

/// <summary>The pause menu was opened or closed.</summary>
/// <param name="IsOpen">True when it was opened.</param>
public sealed record PauseMenuEvent(bool IsOpen);

/// <summary>The game was saved.</summary>
/// <param name="Slot">The number of the save.</param>
public sealed record GameSavedEvent(int Slot);

/// <summary>A save was loaded and everything in it is back.</summary>
/// <param name="IsComplete">False when the game says that a part of it could not be brought back.</param>
public sealed record GameLoadedEvent(bool IsComplete);

/// <summary>How far the arrival of a tripod is.</summary>
public enum RhArrivalStage
{
    /// <summary>The storm gathers.</summary>
    Storm,

    /// <summary>Lightning strikes the place.</summary>
    Lightning,

    /// <summary>The ground breaks.</summary>
    GroundBreaks,

    /// <summary>The tripod comes out.</summary>
    Rising,

    /// <summary>It stands.</summary>
    Risen
}

/// <summary>The arrival of a tripod reached its next stage.</summary>
/// <param name="Stage">The stage that begins.</param>
/// <param name="Place">Where the tripod comes out.</param>
/// <param name="IsStorm">False when it comes with a meteor or a tornado instead of a lightning storm.</param>
/// <param name="Sequence">The game's <c>RisingSequenceSync</c>.</param>
public sealed record TripodArrivalEvent(RhArrivalStage Stage, Vector3 Place, bool IsStorm, object Sequence);

/// <summary>A tripod is in the world: it rose, was spawned, or came with a loaded save.</summary>
/// <param name="Tripod">The tripod. A wreck, when <see cref="RhTripod.IsAlive"/> is false.</param>
/// <param name="IsRising">True when it is still in the ground.</param>
public sealed record TripodAppearedEvent(RhTripod Tripod, bool IsRising);

/// <summary>A tripod died.</summary>
/// <param name="Tripod">The tripod.</param>
public sealed record TripodDiedEvent(RhTripod Tripod);

/// <summary>A tripod began to fire one of its heat rays, or stopped.</summary>
/// <param name="Tripod">The tripod.</param>
/// <param name="IsFiring">True when it began.</param>
/// <param name="IsLeft">Which of its two rays.</param>
public sealed record HeatRayEvent(RhTripod Tripod, bool IsFiring, bool IsLeft);

/// <summary>A player took the controls of a tripod, or left them.</summary>
/// <param name="Tripod">The tripod.</param>
/// <param name="Pilot">The player's name, or null when the tripod is on its own again.</param>
public sealed record TripodPilotEvent(RhTripod Tripod, string? Pilot);

/// <summary>An alien died.</summary>
/// <param name="Id">The game's number for it.</param>
/// <param name="Place">Where.</param>
/// <param name="WasPlayer">True when a person played it.</param>
/// <param name="Component">The game's <c>AlienAIController</c>, or its <c>EldePodHealth</c> when a person played it.</param>
public sealed record AlienDiedEvent(uint Id, Vector3 Place, bool WasPlayer, object Component);

/// <summary>The player at this computer was hurt.</summary>
/// <param name="Amount">How much health it cost.</param>
/// <param name="Health">What is left, in the game's own numbers: usually 100 at most.</param>
public sealed record PlayerHurtEvent(float Amount, float Health);

/// <summary>The player at this computer died.</summary>
public sealed record PlayerDiedEvent;

/// <summary>The player at this computer is in the world, for the first time or again after dying.</summary>
/// <param name="IsRespawn">True after dying.</param>
public sealed record PlayerSpawnedEvent(bool IsRespawn);

/// <summary>Somebody else is in the game now.</summary>
/// <param name="Player">The player. Comes as soon as the name is known.</param>
public sealed record PlayerJoinedEvent(RhPlayer Player);

/// <summary>Somebody else left the game.</summary>
/// <param name="Name">The player's name.</param>
/// <param name="Id">The game's number for the player.</param>
public sealed record PlayerLeftEvent(string Name, uint Id);

/// <summary>A player got into a vehicle, or out of it.</summary>
/// <param name="Player">The player.</param>
/// <param name="IsInside">True when the player got in.</param>
/// <param name="Vehicle">The game's <c>BCG_EnterExitVehicle</c>, or null when it is gone or not known here.</param>
public sealed record PlayerVehicleEvent(RhPlayer Player, bool IsInside, object? Vehicle);

/// <summary>What a report is about.</summary>
public enum RhNewsKind
{
    /// <summary>Something this version of OpenRH does not know.</summary>
    Other,

    /// <summary>People were caught.</summary>
    Capture,

    /// <summary>A building fell.</summary>
    Collapse,

    /// <summary>A tripod was brought down.</summary>
    TripodDown,

    /// <summary>An aircraft crashed.</summary>
    CrashSite,

    /// <summary>A convoy was lost.</summary>
    ConvoyLost,

    /// <summary>The military lost something.</summary>
    MilitaryLoss,

    /// <summary>A tripod was seen.</summary>
    Sighting,

    /// <summary>A tripod arrived.</summary>
    Arrival,

    /// <summary>Many people died.</summary>
    MassCasualty,

    /// <summary>A player was lost.</summary>
    PlayerLost
}

/// <summary>The game's own report of something that happened somewhere, as it is shown on the map. The game looks every second or so, puts things that are close together into one report, and sends it again when it grows.</summary>
/// <param name="Id">The number of the report.</param>
/// <param name="Kind">What it is about.</param>
/// <param name="Place">Where.</param>
/// <param name="PlaceName">The name of the place, or empty.</param>
/// <param name="Count">How many.</param>
/// <param name="IsUpdate">True when the report was sent before and has grown.</param>
public sealed record WorldNewsEvent(uint Id, RhNewsKind Kind, Vector3 Place, string PlaceName, int Count, bool IsUpdate);
