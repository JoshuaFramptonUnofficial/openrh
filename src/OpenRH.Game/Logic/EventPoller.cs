using System.Numerics;
using OpenRH.API;
using OpenRH.API.Events;
using OpenRH.API.Toolbox;

namespace OpenRH.Game;

/// <summary>A heat ray as it is now.</summary>
internal readonly record struct RayState(uint TripodId, bool IsLeft, bool IsFiring);

/// <summary>A report of the game as it is now.</summary>
internal readonly record struct NewsState(uint Id, int Revision, RhNewsKind Kind, Vector3 Place, string PlaceName, int Count);

/// <summary>What the events need and the toolbox does not offer. Never throws.</summary>
internal interface IGameDetails
{
    /// <summary>True while a save is being read or put back into the world.</summary>
    bool IsLoadingSave { get; }

    /// <summary>True while the content of a save is put back into the world.</summary>
    bool IsRestoring { get; }

    /// <summary>True when the last save came back whole.</summary>
    bool WasRestoredCompletely { get; }

    /// <summary>Null when it is not known. Lying on the ground, waiting for help, is not dead.</summary>
    bool? IsLocalDead { get; }

    /// <summary>In the game's own numbers, or null when it is not known.</summary>
    float? LocalHealth { get; }

    bool IsRising(RhTripod tripod);

    object? VehicleOf(RhPlayer player);

    IReadOnlyList<RayState> Rays();

    IReadOnlyList<NewsState> News();
}

/// <summary>
/// Makes events out of what changes from one look to the next. Looking a few times a second costs little, needs no change
/// to the game, and cannot tell stories: a wreck that a save brings back did not die just now.
/// </summary>
internal sealed class EventPoller
{
    private const double SecondsForName = 10;

    private readonly IRhContext _game;
    private readonly IGameDetails _details;
    private readonly IRhEventBus _events;

    private double _nextFast;
    private double _nextNormal;
    private double _nextSlow;
    private bool _isInWorld;
    private bool _wasRestoring;
    private bool _wasLoading;
    private bool _wasPauseMenuOpen;

    private float? _health;
    private bool? _wasDead;
    private int? _hour;
    private RhDayPart? _dayPart;
    private int? _days;
    private RhWeather? _weather;
    private Dictionary<uint, KnownPlayer>? _players;
    private readonly Dictionary<uint, KnownTripod> _tripods = new();
    private Dictionary<uint, bool>? _aliens;
    private readonly Dictionary<(uint TripodId, bool IsLeft), RhTripod> _firing = new();
    private Dictionary<uint, int>? _news;

    public EventPoller(IRhContext game, IGameDetails details) => (_game, _details, _events) = (game, details, game.Events);

    private sealed class KnownPlayer
    {
        public string Name = string.Empty;
        public bool IsLocal;
        public bool IsInVehicle;
        public bool IsAnnounced;
        public double Since;
        public bool IsMissing;
    }

    private sealed class KnownTripod
    {
        public bool IsAlive;
        public string? Pilot;
    }

    /// <summary>Call once per frame.</summary>
    /// <param name="now">Seconds on a clock that never stands still.</param>
    public void Frame(double now)
    {
        LookAtPauseMenu();

        // In every frame, because loading a small save can be over before the next look.
        _wasLoading |= _details.IsLoadingSave;
        _wasRestoring |= _details.IsRestoring;
        if (now >= _nextNormal)
        {
            _nextNormal = now + 0.25;
            LookAtSession();
            if (_isInWorld)
            {
                LookAtPlayers(now);
                LookAtTripods();
                LookAtAliens();
            }
        }

        if (!_isInWorld)
        {
            return;
        }

        if (now >= _nextFast)
        {
            _nextFast = now + 0.1;
            LookAtThisPlayer();
            LookAtRays();
        }

        if (now >= _nextSlow)
        {
            _nextSlow = now + 1;
            LookAtTimeAndWeather();
            LookAtNews();
        }
    }

    private void LookAtPauseMenu()
    {
        var isOpen = _isInWorld && _game.Session.IsPauseMenuOpen;
        if (isOpen != _wasPauseMenuOpen)
        {
            _wasPauseMenuOpen = isOpen;
            _events.Publish(new PauseMenuEvent(isOpen));
        }
    }

    private void LookAtSession()
    {
        var session = _game.Session;
        var isLoading = _wasLoading;
        _wasLoading = false;
        _wasRestoring = _details.IsRestoring || (_wasRestoring && !session.IsInMainMenu);
        if (_isInWorld)
        {
            // Not "no longer ready": a screen in between or a moment without a body does not end the world.
            if (session.IsInMainMenu || isLoading || !(session.IsHost || session.IsGuest))
            {
                Leave();
            }

            return;
        }

        if (!session.IsWorldReady || session.IsInMainMenu || isLoading || !(session.IsHost || session.IsGuest))
        {
            return;
        }

        _isInWorld = true;
        (_nextFast, _nextSlow) = (0, 0);
        _events.Publish(new WorldReadyEvent(session.IsHost));
        if (_wasRestoring)
        {
            _wasRestoring = false;
            _events.Publish(new GameLoadedEvent(_details.WasRestoredCompletely));
        }

        _wasDead = _details.IsLocalDead;
        if (_wasDead != true)
        {
            _events.Publish(new PlayerSpawnedEvent(IsRespawn: false));
        }
    }

    private void Leave()
    {
        _isInWorld = false;
        (_health, _wasDead, _hour, _dayPart, _days, _weather) = (null, null, null, null, null, null);
        (_players, _aliens, _news) = (null, null, null);
        _tripods.Clear();
        _firing.Clear();
        LookAtPauseMenu();
        _events.Publish(new WorldLeftEvent());
    }

    private void LookAtThisPlayer()
    {
        var health = _details.LocalHealth;
        if (health is { } now && _health is { } before && before - now >= 0.1f)
        {
            _events.Publish(new PlayerHurtEvent(before - now, Math.Max(0f, now)));
        }

        _health = health;
        if (_details.IsLocalDead is not { } isDead || isDead == _wasDead)
        {
            return;
        }

        var wasKnown = _wasDead is not null;
        _wasDead = isDead;
        if (isDead)
        {
            _events.Publish(new PlayerDiedEvent());
        }
        else if (wasKnown)
        {
            _events.Publish(new PlayerSpawnedEvent(IsRespawn: true));
        }
    }

    private void LookAtPlayers(double now)
    {
        var isFirst = _players is null;
        _players ??= new();
        var all = _game.Players.All;
        foreach (var player in all)
        {
            if (!_players.TryGetValue(player.Id, out var known))
            {
                _players[player.Id] = known = new KnownPlayer
                {
                    IsLocal = player.IsLocal,
                    IsAnnounced = isFirst || player.IsLocal,
                    IsInVehicle = player.IsInVehicle,
                    Since = now
                };
            }

            known.IsMissing = false;
            known.Name = player.Name.Length > 0 ? player.Name : known.Name;
            if (!known.IsAnnounced && (known.Name.Length > 0 || now - known.Since >= SecondsForName))
            {
                known.IsAnnounced = true;
                _events.Publish(new PlayerJoinedEvent(player));
            }

            if (known.IsInVehicle != player.IsInVehicle)
            {
                known.IsInVehicle = player.IsInVehicle;
                _events.Publish(new PlayerVehicleEvent(player, player.IsInVehicle, player.IsInVehicle ? _details.VehicleOf(player) : null));
            }
        }

        // Only when missing twice: the game builds its list anew now and then.
        foreach (var id in _players.Keys.Where(id => all.All(p => p.Id != id)).ToArray())
        {
            var known = _players[id];
            if (!known.IsMissing)
            {
                known.IsMissing = true;
                continue;
            }

            _players.Remove(id);
            if (known.IsAnnounced && !known.IsLocal)
            {
                _events.Publish(new PlayerLeftEvent(known.Name, id));
            }
        }
    }

    // One that is gone stays known, because the game can switch a tripod off and on again.
    private void LookAtTripods()
    {
        foreach (var tripod in _game.Tripods.All)
        {
            if (!_tripods.TryGetValue(tripod.Id, out var known))
            {
                _tripods[tripod.Id] = known = new KnownTripod { IsAlive = tripod.IsAlive };
                _events.Publish(new TripodAppearedEvent(tripod, _details.IsRising(tripod)));
            }

            if (known.Pilot != tripod.Pilot)
            {
                known.Pilot = tripod.Pilot;
                _events.Publish(new TripodPilotEvent(tripod, tripod.Pilot));
            }

            if (known.IsAlive && !tripod.IsAlive)
            {
                _events.Publish(new TripodDiedEvent(tripod));
            }

            known.IsAlive = tripod.IsAlive;
        }
    }

    private void LookAtAliens()
    {
        _aliens ??= new();
        foreach (var alien in _game.Aliens.All)
        {
            if (!alien.IsAlive && _aliens.TryGetValue(alien.Id, out var wasAlive) && wasAlive)
            {
                _events.Publish(new AlienDiedEvent(alien.Id, alien.Position, WasPlayer: false, alien.Component));
            }

            _aliens[alien.Id] = alien.IsAlive;
        }
    }

    private void LookAtRays()
    {
        if (!_events.HasSubscribers<HeatRayEvent>())
        {
            _firing.Clear();
            return;
        }

        // A side can have more than one ray, and one that is gone does not fire any more.
        var firing = _details.Rays().Where(static r => r.IsFiring).Select(static r => (r.TripodId, r.IsLeft)).ToHashSet();
        if (firing.Count == _firing.Count && firing.All(_firing.ContainsKey))
        {
            return;
        }

        var tripods = _game.Tripods.All;
        foreach (var key in _firing.Keys.Where(k => !firing.Contains(k)).ToArray())
        {
            var before = _firing[key];
            _firing.Remove(key);
            _events.Publish(new HeatRayEvent(tripods.FirstOrDefault(t => t.Id == key.TripodId) ?? before, IsFiring: false, key.IsLeft));
        }

        foreach (var key in firing.Where(k => !_firing.ContainsKey(k)))
        {
            if (tripods.FirstOrDefault(t => t.Id == key.TripodId) is { } tripod)
            {
                _firing[key] = tripod;
                _events.Publish(new HeatRayEvent(tripod, IsFiring: true, key.IsLeft));
            }
        }
    }

    private void LookAtTimeAndWeather()
    {
        var world = _game.World;
        if (world.Hour is { } time)
        {
            var hour = (int)time % 24;
            if (_hour is not null && _hour != hour)
            {
                _hour = hour;
                _events.Publish(new HourChangedEvent(hour));
            }

            _hour = hour;
        }

        if (world.DayPart is { } part)
        {
            var before = _dayPart ?? part;
            _dayPart = part;
            if (before != part)
            {
                _events.Publish(new DayPartChangedEvent(before, part));
            }
        }

        if (world.DaysSurvived is { } days)
        {
            var before = _days ?? days;
            _days = days;
            if (days > before)
            {
                _events.Publish(new NewDayEvent(days));
            }
        }

        if (world.Weather is { } weather)
        {
            var before = _weather ?? weather;
            _weather = weather;
            if (before != weather)
            {
                _events.Publish(new WeatherChangedEvent(before, weather));
            }
        }
    }

    private void LookAtNews()
    {
        if (!_events.HasSubscribers<WorldNewsEvent>())
        {
            _news = null;
            return;
        }

        // What was reported before this world was ready, or before anybody asked, is no news.
        var isFirst = _news is null;
        _news ??= new();
        foreach (var report in _details.News())
        {
            var isKnown = _news.TryGetValue(report.Id, out var revision);
            if (isKnown && revision == report.Revision)
            {
                continue;
            }

            _news[report.Id] = report.Revision;
            if (!isFirst)
            {
                _events.Publish(new WorldNewsEvent(report.Id, report.Kind, report.Place, report.PlaceName, report.Count, IsUpdate: isKnown));
            }
        }
    }
}
