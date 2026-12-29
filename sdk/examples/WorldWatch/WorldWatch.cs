using System.Numerics;
using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Overlay;
using OpenRH.API.Toolbox;

/// <summary>
/// Shows live what OpenRH knows about the world and what has just happened, with buttons to try the rest. It uses
/// none of the game's classes. Everything also goes to the log.
/// </summary>
[OpenRhModule(ModInfo.Id, ModInfo.Name, ModInfo.Version, ModInfo.Author)]
public sealed class WorldWatch : OpenRhModule
{
    private const int MostEvents = 20;

    private readonly List<RhListRow> _happened = new();
    private IRhContext _game = null!;
    private IRhLogger _log = null!;
    private IRhPlayingSound? _sound;
    private string _ping = string.Empty;
    private int _vehicle;

    public override void OnInitialize(IRhContext context)
    {
        _game = context;
        _log = context.CreateLogger(ModInfo.Name);
        _ping = context.Assets.ResolveModuleAssetPath(ModInfo.Id, "ping.wav");
        context.Sound.Prepare(_ping);

        AddPage();
        Listen();

        // What the toolbox says goes to the log once in every world.
        context.Events.Subscribe<WorldReadyEvent>(_ => context.Timers.In(5, WriteDown, untilWorldLeft: true));
    }

    private void AddPage()
    {
        #region live
        _game.Overlay.AddPage(ModInfo.Id, "World watch")
            .Section("Now")
            .Text(() => _game.World.Problem ?? $"{Time(_game.World.Hour)}, {_game.World.DayPart}, day {_game.World.DaysSurvived}")
            .Text(() => $"Weather: {_game.World.Weather?.Sky}, {_game.World.Weather?.Precipitation}")
            .Text(() => $"{Game()}, {_game.Players.All.Count} playing, {_game.Tripods.Alive.Count} tripods, {_game.Aliens.Alive.Count} aliens")
            .Text(Nearest)
            #endregion
            .Text(Me)
            .Text(Ground)
            .Section("What happened")
            .List(() => _happened, "Nothing yet.")
            .Section("Try it: for everyone")
            .Button("Message to me", () => Tell("Message to me", _game.Say.ToMe("World watch says hello.")))
            .Button("Sound", () => Play(() => _game.Sound.Play(_ping)))
            .Button("Sound 20 m ahead", () => Play(() => _game.Sound.PlayAt(_ping, Ahead(20))))
            .Button("Sound on the nearest tripod, again and again", () => Play(() => _game.Tripods.Nearest(Here) is { } tripod
                ? _game.Sound.PlayOn(_ping, tripod, reach: 300, loop: true)
                : RhResult<IRhPlayingSound>.Failed("There is no tripod")))
            .Button("Stop the sound", () => _sound?.Stop())
            .Button("Timer of 5 seconds", () => _game.Timers.In(5, () => Happened("The timer ran")))
            .Section("Try it: only the host")
            .Text(() => _game.Change.Problem ?? "You are the host, so all of these work.")
            .Button("Message to everyone", () => Tell("Message to everyone", _game.Say.ToEveryone("World watch says hello to everyone.")), disabledReason: NotNow)
            .Button("Nine in the evening", () => Tell("Evening", _game.Change.SetHour(21)), disabledReason: NotNow)
            .Button("Noon", () => Tell("Noon", _game.Change.SetHour(12)), disabledReason: NotNow)
            .Button("Rain", () => Tell("Rain", _game.Change.SetPrecipitation(RhPrecipitation.Rain)), disabledReason: NotNow)
            .Button("Snow", () => Tell("Snow", _game.Change.SetPrecipitation(RhPrecipitation.Snow2)), disabledReason: NotNow)
            .Button("Few clouds", () => Tell("Few clouds", _game.Change.SetSky(RhSky.Sparse)), disabledReason: NotNow)
            .Button("Weather by itself", () => Tell("Weather by itself", _game.Change.SetWeatherAutomatic()), disabledReason: NotNow)
            .Choice("Vehicle", () => _game.Change.VehicleKinds, () => _vehicle, i => _vehicle = i)
            .Button("Put it in front of me", () => Spawn(false), disabledReason: NotNow)
            .Button("The same with a crew", () => Spawn(true), disabledReason: NotNow)
            .Button("A soldier", () => Tell("Soldier", _game.Change.SpawnSoldier(Spot(1, 10))), disabledReason: NotNow)
            .Button("Three bandages", () => Tell("Bandages", _game.Change.DropItem("Bandages", Spot(1, 3), 3)), disabledReason: NotNow)
            .Button("A tripod, 150 m ahead", () => Tell("Tripod", _game.Change.SpawnTripod(Spot(20, 150))), disabledReason: NotNow);
    }

    #region events
    private void Listen()
    {
        On<WorldReadyEvent>(e => $"The world is ready, you are {(e.IsHost ? "the host" : "a guest")}");
        On<HourChangedEvent>(e => $"It is {e.Hour}:00");
        On<TripodAppearedEvent>(e => $"A tripod is here{(e.IsRising ? ", still in the ground" : "")}{(e.Tripod.IsAlive ? "" : ", a wreck")}");
        On<TripodDiedEvent>(e => $"A tripod died, {Away(e.Tripod.Position)}");
        #endregion
        On<WorldLeftEvent>(_ => "You left the world");
        On<GameLoadedEvent>(e => $"A save was loaded, {(e.IsComplete ? "all of it" : "not all of it")}");
        On<GameSavedEvent>(e => $"The game was saved in slot {e.Slot}");
        On<PauseMenuEvent>(e => $"The pause menu was {(e.IsOpen ? "opened" : "closed")}");
        On<DayPartChangedEvent>(e => $"{e.Before} is over, {e.Now} begins");
        On<NewDayEvent>(e => $"Day {e.DaysSurvived}");
        On<WeatherChangedEvent>(e => $"Weather: {e.Now.Sky}, {e.Now.Precipitation}");
        On<TripodArrivalEvent>(e => $"Arrival: {e.Stage}, {Away(e.Place)}{(e.IsStorm ? "" : ", without a storm")}");
        On<TripodRiseFinishedEvent>(e => $"A tripod is out of the ground, {(e.TripodController is null ? "but which?" : "with its controller")}");
        On<UberpodConvertedEvent>(e => $"A tripod is an Uberpod now, {(e.TripodController is null ? "but which?" : "with its controller")}");
        On<ProbeBuiltEvent>(e => $"A probe was built, {(e.ProbeLogic is null ? "but which?" : "with its object")}");
        On<TripodPilotEvent>(e => e.Pilot is null ? "A tripod is on its own again" : $"{e.Pilot} controls a tripod");
        On<HeatRayEvent>(e => $"The {(e.IsLeft ? "left" : "right")} heat ray {(e.IsFiring ? "fires" : "stops")}, {Away(e.Tripod.Position)}");
        On<AlienDiedEvent>(e => $"An alien died, {Away(e.Place)}{(e.WasPlayer ? ", it was a player" : "")}");
        On<PlayerHurtEvent>(e => $"You lost {e.Amount:0.#} health, {e.Health:0.#} left");
        On<PlayerDiedEvent>(_ => "You died");
        On<PlayerSpawnedEvent>(e => e.IsRespawn ? "You are back" : "You are in the world");
        On<PlayerJoinedEvent>(e => $"{e.Player.Name} joined");
        On<PlayerLeftEvent>(e => $"{e.Name} left");
        On<PlayerVehicleEvent>(e => $"{e.Player.Name} got {(e.IsInside ? "into" : "out of")} a vehicle");
        On<WorldNewsEvent>(e => $"News: {e.Kind} {(e.PlaceName.Length > 0 ? "at " + e.PlaceName : "")}, {e.Count}{(e.IsUpdate ? ", again" : "")}");
    }

    private void On<TEvent>(Func<TEvent, string> text) => _game.Events.Subscribe<TEvent>(e => Happened(text(e)));

    private void Happened(string what)
    {
        _log.Info(what);
        _happened.Insert(0, new RhListRow($"{Time(_game.World.Hour)}  {what}"));
        if (_happened.Count > MostEvents)
        {
            _happened.RemoveAt(MostEvents);
        }
    }

    #region tell
    private void Tell(string what, RhResult result) => Happened(result.Ok ? $"{what}: done" : $"{what}: {result.Problem}");
    #endregion

    #region spawn
    private void Spawn(bool withCrew)
    {
        var kinds = _game.Change.VehicleKinds;
        if (_vehicle >= 0 && _vehicle < kinds.Count)
        {
            var made = _game.Change.SpawnVehicle(kinds[_vehicle], Spot(6, 15), withCrew: withCrew);
            Happened(made.Ok ? $"{kinds[_vehicle]}: {made.Value}" : $"{kinds[_vehicle]}: {made.Problem}");
        }
    }

    private Vector3 Spot(float size, float metres) => _game.World.FreeSpot(Ahead(metres), size) ?? Ahead(metres);
    #endregion

    private void Play(Func<RhResult<IRhPlayingSound>> play)
    {
        _sound?.Stop();
        var result = play();
        _sound = result.Value;
        Happened(result.Ok ? "A sound plays" : $"Sound: {result.Problem}");
    }

    private void WriteDown()
    {
        _log.Info($"{Game()}; {Time(_game.World.Hour)}, {_game.World.DayPart}, day {_game.World.DaysSurvived}; {_game.World.Weather}");
        _log.Info($"{Me()} {Ground()} {Nearest()}");
        _log.Info($"Players: {string.Join("; ", _game.Players.All.Select(p => $"{p.Name}, alive {p.IsAlive}, health {p.Health}, vehicle {p.IsInVehicle}"))}");
        _log.Info($"Tripods: {string.Join("; ", _game.Tripods.All.Select(t => $"{t.Id}, alive {t.IsAlive}, Uberpod {t.IsUberpod}, 2005 {t.Is2005}, {t.Task}, {Away(t.Position)}"))}");
        _log.Info($"Vehicles: {string.Join(", ", _game.Change.VehicleKinds)}. Creatures: {string.Join(", ", _game.Change.CreatureKinds)}.");
        _log.Info($"{_game.Change.ItemNames.Count} items: {string.Join(", ", _game.Change.ItemNames)}");
    }

    private Vector3 Here => _game.Players.View?.Position ?? Vector3.Zero;

    private Vector3 Ahead(float metres) => _game.Players.View is { } view
        ? view.Position + Vector3.Normalize(new Vector3(view.Direction.X, 0.001f, view.Direction.Z)) * metres
        : Vector3.Zero;

    private string Game() => _game.Session.IsAlone ? "Alone" : _game.Session.IsHost ? "Host" : _game.Session.IsGuest ? "Guest" : "No game";

    private string Me() => _game.Players.Local is { } me
        ? $"You: {me.Name}, health {me.Health:P0}, {(me.IsPilotingTripod ? "in a tripod" : me.IsInVehicle ? "in a vehicle" : "on foot")}."
        : "You are not in a world.";

    private string Ground() => $"Land here at {_game.World.LandHeight(Here):0.0} m, ground at {_game.World.Ground(Here)?.Y:0.0} m, "
        + (_game.World.Waypoint is { } mark ? $"your mark is {Away(mark)}." : "no mark on the map.");

    private string Nearest() => _game.Tripods.Nearest(Here) is { } tripod
        ? $"Nearest tripod: {Away(tripod.Position)}, {tripod.Task}{(tripod.Is2005 ? ", from 2005" : "")}."
        : "No tripod.";

    private string Away(Vector3 place) => $"{Vector3.Distance(Here, place):0} m away";

    private string? NotNow() => _game.Change.Problem;

    private static string Time(float? hour) => hour is { } h ? $"{(int)h:00}:{(int)(h % 1 * 60):00}" : "--:--";
}
