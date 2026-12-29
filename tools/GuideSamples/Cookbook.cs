// Not checked, because these parts of the API were not in the brief. Compare them with the source:
// - _game.Events.Subscribe<T>(handler) as the way to listen to an event
// - IRhLogger.Error(string), and that IRhLogger is in one of the namespaces below
// - the names Players, Tripods, World, Session, Say, Sound and Timers on IRhContext
// - that RhSetting<T>.Value can be set and saves itself
// - the disabledReason parameter of Button
// This file has not been compiled yet.
using Il2Cpp;
using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Settings;
using OpenRH.API.Toolbox;

namespace GuideSamples;

/// <summary>The samples of docs/cookbook.md. Only compiled, never run.</summary>
internal sealed class Cookbook
{
    private readonly IRhContext _game;
    private readonly IRhLogger _log;
    private readonly RhSetting<int> _deadTripods;
    private readonly RhSetting<string> _key;

    public Cookbook(IRhContext game, IRhLogger log)
    {
        _game = game;
        _log = log;
        _deadTripods = new RhSetting<int>(game.Settings, ModInfo.Id, "DeadTripods", 0, "Tripods that died.");
        _key = new RhSetting<string>(game.Settings, ModInfo.Id, "VehicleKey", "PageDown", "The key that calls a car.");
    }

    public void Nightfall()
    {
        #region nightfall
        _game.Events.Subscribe<DayPartChangedEvent>(e =>
        {
            if (e.Now == RhDayPart.Night)
            {
                _game.Overlay.Toast("Night falls. Find a place to hide.");
            }
        });
        #endregion
    }

    public void Supplies()
    {
        #region supplies
        _game.Events.Subscribe<WorldReadyEvent>(e =>
        {
            if (!e.IsHost) return;

            _game.Timers.Every(600, () =>
            {
                var living = _game.Players.All.Where(player => player.IsAlive).ToList();
                if (living.Count == 0) return;

                var chosen = living[System.Random.Shared.Next(living.Count)];
                if (_game.World.FreeSpot(chosen.Position) is { } spot)
                {
                    _game.Change.DropItem("Bandages", spot, 3);
                }
            }, untilWorldLeft: true);
        });
        #endregion
    }

    public void TripodWarning()
    {
        #region tripod-warning
        var wasNear = false;
        _game.Timers.Every(1, () =>
        {
            var me = _game.Players.Local;
            var isNear = me is not null && _game.Tripods.Nearest(me.Position, within: 200f) is not null;
            if (isNear && !wasNear)
            {
                _game.Overlay.Toast("A tripod is near.");
            }

            wasNear = isNear;
        });
        #endregion
    }

    public void ArrivalSiren()
    {
        #region arrival-siren
        var file = _game.Assets.ResolveModuleAssetPath(ModInfo.Id, "siren.ogg");
        IRhPlayingSound? siren = null;
        _game.Events.Subscribe<TripodArrivalEvent>(e =>
        {
            if (e.Stage is RhArrivalStage.Storm or RhArrivalStage.Risen)
            {
                siren?.Stop();
                siren = null;
            }

            if (e.Stage == RhArrivalStage.Storm)
            {
                siren = _game.Sound.PlayAt(file, e.Place, reach: 400f, loop: true).Value;
            }
        });
        _game.Events.Subscribe<WorldLeftEvent>(_ => siren?.Stop());
        #endregion
    }

    public void CountDeadTripods()
    {
        #region count-dead-tripods
        _game.Events.Subscribe<TripodDiedEvent>(_ => _deadTripods.Value++);

        _game.Overlay.AddPage(ModInfo.Id, "Tripods")
            .Section("Tripods")
            .Text(() => $"Tripods that died: {_deadTripods.Value}");
        #endregion
    }

    public void OnUpdate()
    {
        #region call-vehicle
        if (!_game.Overlay.IsOpen && WasPressed(_key.Value) && _game.Players.View is { } view)
        {
            if (_game.World.FreeSpot(view.Ahead(15f), size: 6f) is not { } spot)
            {
                _game.Overlay.Toast("There is no room for a car here.");
            }
            else if (_game.Change.SpawnVehicle("car", spot).Problem is { } problem)
            {
                _game.Overlay.Toast(problem);
            }
        }
        #endregion
    }

    public void ArrivalStorm()
    {
        #region arrival-storm
        _game.Events.Subscribe<TripodArrivalEvent>(e =>
        {
            if (!_game.Session.IsHost) return;

            if (e.Stage == RhArrivalStage.Storm)
            {
                _game.Change.SetPrecipitation(RhPrecipitation.HeavyRain);
            }
            else if (e.Stage == RhArrivalStage.Risen)
            {
                _game.Change.SetWeatherAutomatic();
            }
        });
        #endregion
    }

    public void Welcome()
    {
        #region welcome
        _game.Events.Subscribe<PlayerJoinedEvent>(e =>
        {
            if (_game.Session.IsHost)
            {
                _game.Say.ToEveryone($"Welcome, {e.Player.Name}!");
            }
        });
        #endregion
    }

    public void Heartbeat()
    {
        #region heartbeat
        var file = _game.Assets.ResolveModuleAssetPath(ModInfo.Id, "heartbeat.ogg");
        IRhPlayingSound? heartbeat = null;
        void StopHeartbeat()
        {
            heartbeat?.Stop();
            heartbeat = null;
        }

        _game.Events.Subscribe<PlayerHurtEvent>(e =>
        {
            if (e.Health is > 0f and < 25f && heartbeat is null)
                heartbeat = _game.Sound.Play(file, 0.7f, loop: true).Value;
        });
        _game.Events.Subscribe<PlayerDiedEvent>(_ => StopHeartbeat());
        _game.Events.Subscribe<WorldLeftEvent>(_ => StopHeartbeat());
        _game.Timers.Every(1, () =>
        {
            if (_game.Players.Local?.Health > 0.4f) StopHeartbeat();
        });
        #endregion
    }

    public void HostButton()
    {
        #region host-button
        _game.Overlay.AddPage(ModInfo.Id, "Time")
            .Section("Time")
            .Button("Make it noon", () =>
            {
                if (_game.Change.SetHour(12f).Problem is { } problem)
                {
                    _game.Overlay.Toast(problem);
                }
            }, disabledReason: () => _game.Change.Problem);
        #endregion
    }

    public void RedLights()
    {
        #region red-lights
        _game.Events.Subscribe<TripodAppearedEvent>(e =>
        {
            if (e.Tripod.Component is TripodAIController controller && controller != null)
            {
                foreach (var light in controller.GetComponentsInChildren<UnityEngine.Light>(true))
                {
                    light.color = UnityEngine.Color.red;
                }
            }
        });
        #endregion
    }

    public void SlowWork(string path)
    {
        #region slow-work
        Task.Run(() =>
        {
            try
            {
                var lines = File.ReadAllLines(path);
                _game.Timers.NextFrame(() => _game.Overlay.Toast($"The file has {lines.Length} lines."));
            }
            catch (Exception error)
            {
                _game.Timers.NextFrame(() => _log.Error($"The file could not be read: {error}"));
            }
        });
        #endregion
    }

    private static bool WasPressed(string text) => text.Length > 0;
}
