using System.Numerics;

namespace OpenRH.API.Toolbox;

/// <summary>
/// A group of the toolbox. When something cannot be known, a question answers with false, null or an empty
/// list, and a change answers with a <see cref="RhResult"/> that says why. Nothing in here throws.
/// Use it on Unity's main thread, where all of OpenRH's calls and events come.
/// </summary>
public interface IRhToolGroup
{
    /// <summary>Why the group is of no use right now, in words for the player, or null when it is. Fits the <c>disabledReason</c> of a button.</summary>
    string? Problem { get; }
}

/// <summary>What kind of game is running.</summary>
public interface IRhSession : IRhToolGroup
{
    /// <summary>True in the main menu.</summary>
    bool IsInMainMenu { get; }

    /// <summary>True when the world is loaded, the loading screens are gone and the player is in it.</summary>
    bool IsWorldReady { get; }

    /// <summary>True when this computer decides what happens: alone, or as the host.</summary>
    bool IsHost { get; }

    /// <summary>True when the player joined somebody else's game.</summary>
    bool IsGuest { get; }

    /// <summary>True in a single player game.</summary>
    bool IsAlone { get; }

    /// <summary>True while time stands still.</summary>
    bool IsPaused { get; }

    /// <summary>True while the pause menu is open. With other players, time goes on behind it.</summary>
    bool IsPauseMenuOpen { get; }
}

/// <summary>The people who play.</summary>
public interface IRhPlayers : IRhToolGroup
{
    /// <summary>The player at this computer, or null outside of a world.</summary>
    RhPlayer? Local { get; }

    /// <summary>Everybody, with the player at this computer.</summary>
    IReadOnlyList<RhPlayer> All { get; }

    /// <summary>Where the player at this computer looks, or null when there is no picture.</summary>
    RhView? View { get; }
}

/// <summary>The tripods in the world.</summary>
public interface IRhTripods : IRhToolGroup
{
    /// <summary>All of them, with the wrecks.</summary>
    IReadOnlyList<RhTripod> All { get; }

    /// <summary>The ones that are alive.</summary>
    IReadOnlyList<RhTripod> Alive { get; }

    /// <summary>The nearest living one, or null when there is none <paramref name="within"/> that many metres.</summary>
    RhTripod? Nearest(Vector3 place, float within = float.PositiveInfinity);
}

/// <summary>The aliens outside of their tripods.</summary>
public interface IRhAliens : IRhToolGroup
{
    /// <summary>All of them, with the dead ones.</summary>
    IReadOnlyList<RhAlien> All { get; }

    /// <summary>The ones that are alive.</summary>
    IReadOnlyList<RhAlien> Alive { get; }

    /// <summary>The nearest living one, or null when there is none <paramref name="within"/> that many metres.</summary>
    RhAlien? Nearest(Vector3 place, float within = float.PositiveInfinity);
}

/// <summary>Time, weather and ground.</summary>
public interface IRhWorld : IRhToolGroup
{
    /// <summary>The time of day in hours, from 0 to 24: 21.5 is half past nine in the evening.</summary>
    float? Hour { get; }

    /// <summary>Which part of the day it is.</summary>
    RhDayPart? DayPart { get; }

    /// <summary>True in the dark hours.</summary>
    bool IsNight { get; }

    /// <summary>How many days the players have survived.</summary>
    int? DaysSurvived { get; }

    /// <summary>The weather.</summary>
    RhWeather? Weather { get; }

    /// <summary>How high the land is there, without roads, floors and roofs. Null when that part of the map is not loaded.</summary>
    float? LandHeight(Vector3 place);

    /// <summary>The first solid thing under the place: land, a road, a floor or a roof. Looks from 2 metres above it to <paramref name="depth"/> metres below.</summary>
    Vector3? Ground(Vector3 place, float depth = 100f);

    /// <summary>A free and level spot on solid ground near the place, for something that needs <paramref name="size"/> metres. Asks the game many questions, so not every frame.</summary>
    Vector3? FreeSpot(Vector3 near, float size = 3f, float within = 30f);

    /// <summary>Where the player at this computer put the mark on the map, or null.</summary>
    Vector3? Waypoint { get; }
}

/// <summary>
/// Changes the world for everybody. Only the host can: for guests every call answers with a problem. It uses the
/// calls that the game made for its own Lua scripts, with their limits.
/// </summary>
public interface IRhChange : IRhToolGroup
{
    /// <summary>Sets the time of day, from 0 to 24. The day stays the same.</summary>
    RhResult SetHour(float hour);

    /// <summary>Sets the clouds. They stay until <see cref="SetWeatherAutomatic"/>.</summary>
    RhResult SetSky(RhSky sky);

    /// <summary>Lets it rain or snow. It stays until <see cref="SetWeatherAutomatic"/>.</summary>
    RhResult SetPrecipitation(RhPrecipitation precipitation);

    /// <summary>The game decides about the weather again.</summary>
    RhResult SetWeatherAutomatic();

    /// <summary>What <see cref="SpawnVehicle"/> knows: the game's own vehicles, <c>car</c> for any civilian car, and the car mods that are on.</summary>
    IReadOnlyList<string> VehicleKinds { get; }

    /// <summary>
    /// Puts a vehicle on the ground at that place. <c>car:1</c>, <c>car:2</c> and so on pick a civilian car. With a crew,
    /// a tank or truck looks for tripods, and an aircraft starts at least 70 metres up. Gives back the <c>GameObject</c>.
    /// </summary>
    RhResult<object> SpawnVehicle(string kind, Vector3 place, float heading = 0f, bool withCrew = false);

    /// <summary>The creature mods that are on.</summary>
    IReadOnlyList<string> CreatureKinds { get; }

    /// <summary>Puts a creature of a mod at that place. Gives back the <c>GameObject</c>.</summary>
    RhResult<object> SpawnCreature(string kind, Vector3 place, float heading = 0f);

    /// <summary>Lets a tripod stand at that place. The game keeps its limit of tripods and wants two seconds between two of them.</summary>
    RhResult SpawnTripod(Vector3 place, float heading = 0f);

    /// <summary>Puts one soldier at that place.</summary>
    RhResult SpawnSoldier(Vector3 place, float heading = 0f);

    /// <summary>The names that <see cref="DropItem"/> knows.</summary>
    IReadOnlyList<string> ItemNames { get; }

    /// <summary>Lays items on the ground, such as <c>Bandages</c>.</summary>
    RhResult DropItem(string name, Vector3 place, int count = 1);

    /// <summary>
    /// Everything else that <c>game.admin</c> can do in a Lua script, such as <c>heal_players</c> or <c>air_support</c>. The names,
    /// and what the numbers mean, are in the guide <i>Lua scripts</i> of the game's Mod SDK.
    /// </summary>
    RhResult RunAdminTool(string action, string text = "", params double[] numbers);
}

/// <summary>Messages in the game's chat.</summary>
public interface IRhSay : IRhToolGroup
{
    /// <summary>A line that only the player at this computer sees.</summary>
    RhResult ToMe(string text);

    /// <summary>A line for everybody, also for players without OpenRH. Only the host can. At most 200 characters.</summary>
    RhResult ToEveryone(string text);
}

/// <summary>
/// Plays the sound files of your mod: WAV, OGG or MP3. The player's master volume counts. A file is read in the background
/// the first time, so that sound comes a moment later. Sounds at a place or on something end when the player leaves the world;
/// <see cref="Play"/> goes on until you stop it.
/// </summary>
public interface IRhSound : IRhToolGroup
{
    /// <summary>Reads a file now, so that it plays at once later.</summary>
    RhResult Prepare(string file);

    /// <summary>Plays a file everywhere, like music. The volume is from 0 to 1. <paramref name="loop"/> repeats it until you stop it.</summary>
    RhResult<IRhPlayingSound> Play(string file, float volume = 1f, bool loop = false);

    /// <summary>Plays a file at a place. From <paramref name="reach"/> metres away it cannot be heard any more.</summary>
    RhResult<IRhPlayingSound> PlayAt(string file, Vector3 place, float reach = 60f, float volume = 1f, bool loop = false);

    /// <summary>Plays a file on something that moves: one of the toolbox's things, or a <c>GameObject</c> or <c>Component</c> of the game.</summary>
    RhResult<IRhPlayingSound> PlayOn(string file, object target, float reach = 60f, float volume = 1f, bool loop = false);
}

/// <summary>A sound that is being played.</summary>
public interface IRhPlayingSound
{
    /// <summary>True until it has ended, also while the file is still being read.</summary>
    bool IsPlaying { get; }

    /// <summary>From 0 to 1.</summary>
    float Volume { get; set; }

    /// <summary>Ends it.</summary>
    void Stop();
}

/// <summary>
/// Runs something later. Time that the game stands still does not count, and a long hitch counts as a short one.
/// Dispose what you get to call it off.
/// </summary>
public interface IRhTimers
{
    /// <summary>Runs the action once, in that many seconds. With <paramref name="untilWorldLeft"/> it is called off when the player leaves the world.</summary>
    IDisposable In(double seconds, Action action, bool untilWorldLeft = false);

    /// <summary>Runs the action again and again, the first time in that many seconds. An action that keeps failing is called off.</summary>
    IDisposable Every(double seconds, Action action, bool untilWorldLeft = false);

    /// <summary>Runs the action once, in the next frame, also while the game is paused. May be called from another thread, to get back to the game's own.</summary>
    IDisposable NextFrame(Action action);
}
