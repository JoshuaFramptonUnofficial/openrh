using System.Numerics;
using OpenRH.API;
using OpenRH.API.Assets;
using OpenRH.API.Components;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Game;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.API.Settings;
using OpenRH.API.Toolbox;
using OpenRH.Game;
using Xunit;

namespace OpenRH.Tests;

public sealed class EventPollerTests
{
    private readonly FakeGame _game = new();
    private readonly List<object> _events = new();
    private EventPoller _poller = null!;
    private int _frame;

    private void Start(bool subscribeToRays = true, bool subscribeToNews = true)
    {
        var bus = _game.Events;

        void Listen<T>() where T : class =>
            bus.Subscribe<T>(e => _events.Add(e));

        Listen<WorldReadyEvent>();
        Listen<WorldLeftEvent>();
        Listen<HourChangedEvent>();
        Listen<DayPartChangedEvent>();
        Listen<NewDayEvent>();
        Listen<WeatherChangedEvent>();
        Listen<PauseMenuEvent>();
        Listen<GameSavedEvent>();
        Listen<GameLoadedEvent>();
        Listen<TripodArrivalEvent>();
        Listen<TripodAppearedEvent>();
        Listen<TripodDiedEvent>();
        Listen<TripodPilotEvent>();
        Listen<AlienDiedEvent>();
        Listen<PlayerHurtEvent>();
        Listen<PlayerDiedEvent>();
        Listen<PlayerSpawnedEvent>();
        Listen<PlayerJoinedEvent>();
        Listen<PlayerLeftEvent>();
        Listen<PlayerVehicleEvent>();

        if (subscribeToRays)
        {
            Listen<HeatRayEvent>();
        }

        if (subscribeToNews)
        {
            Listen<WorldNewsEvent>();
        }

        _poller = new EventPoller(_game, _game);
    }

    // An integer frame counter avoids accumulating rounding errors on the clock.
    private void Run(double seconds = 1.2)
    {
        var frames = (int)Math.Round(seconds / 0.05);
        for (var i = 0; i < frames; i++)
        {
            _poller.Frame(_frame / 20.0);
            _frame++;
        }
    }

    private void EnterWorld(bool subscribeToRays = true, bool subscribeToNews = true)
    {
        Start(subscribeToRays, subscribeToNews);
        Run();
        _events.Clear();
    }

    private void Expect(params object[] expected) =>
        Assert.Equal<object>(expected, _events);

    private static RhPlayer Player(uint id, string name = "Alex", bool local = false) =>
        new(id, Vector3.Zero, new object(), name, local, true, 1f, false, false);

    private static RhTripod Tripod(uint id = 1, bool alive = true) =>
        new(id, Vector3.Zero, new object(), alive, false, false, null,
            alive ? RhTripodTask.Idle : RhTripodTask.Dead);

    private static RhAlien Alien(uint id, bool alive = true) =>
        new(id, new Vector3(1, 2, 3), new object(), alive, alive ? 1f : 0f);

    private static NewsState Report(uint id, int revision = 1, int count = 1) =>
        new(id, revision, RhNewsKind.Capture, new Vector3(10, 20, 30), "Bridge", count);

    private static WorldNewsEvent NewsEvent(NewsState report, bool isUpdate) =>
        new(report.Id, report.Kind, report.Place, report.PlaceName, report.Count, isUpdate);

    [Fact]
    public void MainMenuSendsNoEventsAtAll()
    {
        _game.IsInMainMenu = true;
        _game.IsWorldReady = false;
        _game.IsHost = false;
        _game.IsPauseMenuOpen = true;
        _game.TripodList = [Tripod()];
        _game.PlayerList = [Player(1)];
        _game.RayList = [new RayState(1, true, true)];
        _game.NewsList = [Report(1)];

        Start();
        Run(2);

        _game.Hour = 12;
        _game.LocalHealth = 25;
        _game.IsLocalDead = true;
        _game.NewsList = [Report(2)];
        _game.IsPauseMenuOpen = false;
        Run(2);

        Assert.Empty(_events);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorldReadyComesFirstAndOnceWithTheCorrectRoleThenTheInitialSpawn(bool isHost)
    {
        _game.IsHost = isHost;
        _game.IsGuest = !isHost;
        var tripod = Tripod();
        _game.TripodList = [tripod];

        Start();
        Run(3);

        Expect(
            new WorldReadyEvent(isHost),
            new PlayerSpawnedEvent(false),
            new TripodAppearedEvent(tripod, false));
    }

    [Fact]
    public void BrieflyLosingWorldReadinessDoesNotEndOrRestartTheWorld()
    {
        EnterWorld();

        _game.IsWorldReady = false;
        Run(0.6);
        _game.IsWorldReady = true;
        Run();

        Assert.Empty(_events);
    }

    [Theory]
    [InlineData("main menu")]
    [InlineData("lost connection")]
    [InlineData("loading save")]
    public void LeavingSendsWorldLeftOnceAndTheNextWorldAnnouncesItsTripodsAfresh(string reason)
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        Start();
        Run();

        Expect(
            new WorldReadyEvent(true),
            new PlayerSpawnedEvent(false),
            new TripodAppearedEvent(tripod, false));

        _events.Clear();

        switch (reason)
        {
            case "main menu":
                _game.IsInMainMenu = true;
                _game.IsWorldReady = false;
                break;

            case "lost connection":
                _game.IsHost = false;
                _game.IsGuest = false;
                _game.IsWorldReady = false;
                break;

            case "loading save":
                _game.IsLoadingSave = true;
                break;
        }

        Run(2);
        Expect(new WorldLeftEvent());

        _events.Clear();
        _game.IsInMainMenu = false;
        _game.IsWorldReady = true;
        _game.IsHost = true;
        _game.IsLoadingSave = false;
        Run(2);

        Expect(
            new WorldReadyEvent(true),
            new PlayerSpawnedEvent(false),
            new TripodAppearedEvent(tripod, false));
    }

    // SUSPECT: LookAtSession checks the connection when leaving but not when entering,
    // so a stale IsWorldReady can repeatedly announce and end a disconnected world.
    [Fact]
    public void LosingBothHostAndGuestStatusEndsTheWorldOnlyOnceEvenIfReadinessLingers()
    {
        EnterWorld();

        _game.IsHost = false;
        _game.IsGuest = false;
        Run(2);

        Expect(new WorldLeftEvent());

        _events.Clear();
        _game.IsGuest = true;
        Run();

        Expect(new WorldReadyEvent(false), new PlayerSpawnedEvent(false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APreviouslyObservedRestoreSendsGameLoadedAfterWorldReadyWithItsCompletionStatus(
        bool complete)
    {
        _game.IsWorldReady = false;
        _game.IsLoadingSave = true;
        _game.IsRestoring = true;
        _game.WasRestoredCompletely = complete;

        Start();
        Run();

        Assert.Empty(_events);

        _game.IsRestoring = false;
        Run(0.5);
        Assert.Empty(_events);

        _game.IsLoadingSave = false;
        _game.IsWorldReady = true;
        Run(2);

        Expect(
            new WorldReadyEvent(true),
            new GameLoadedEvent(complete),
            new PlayerSpawnedEvent(false));
    }

    [Fact]
    public void LoadingWithoutAnObservedRestoreDoesNotSendGameLoaded()
    {
        _game.IsLoadingSave = true;
        _game.WasRestoredCompletely = true;

        Start();
        Run();

        Assert.Empty(_events);

        _game.IsLoadingSave = false;
        Run(2);

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
    }

    [Fact]
    public void APreviousRestoreDoesNotSendGameLoadedAgainInAnUnrelatedWorld()
    {
        _game.IsLoadingSave = true;
        _game.IsRestoring = true;
        _game.WasRestoredCompletely = true;

        Start();
        Run();

        _game.IsLoadingSave = false;
        _game.IsRestoring = false;
        Run();

        Assert.Single(_events.OfType<GameLoadedEvent>());

        _game.IsInMainMenu = true;
        _game.IsWorldReady = false;
        Run();

        _events.Clear();
        _game.IsInMainMenu = false;
        _game.IsWorldReady = true;
        Run();

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
    }

    [Fact]
    public void TheFirstKnownTimeDayAndWeatherEstablishABaselineWithoutChangeEvents()
    {
        _game.Hour = 8.5f;
        _game.DayPart = RhDayPart.Morning;
        _game.DaysSurvived = 3;
        _game.Weather = new RhWeather(RhSky.Sparse, RhPrecipitation.None);

        Start();
        Run(3);

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
    }

    [Fact]
    public void TheFirstKnownValuesAfterAnUnknownWorldStateAreNotChanges()
    {
        EnterWorld();

        _game.Hour = 15;
        _game.DayPart = RhDayPart.Afternoon;
        _game.DaysSurvived = 7;
        _game.Weather = new RhWeather(RhSky.Cloudy, RhPrecipitation.None);
        Run(2);

        Assert.Empty(_events);
    }

    [Fact]
    public void HourChangesAreReportedOnceAndIgnoreMinutesAndUnknownReadings()
    {
        _game.Hour = 8.25f;
        EnterWorld();

        _game.Hour = 8.9f;
        Run();
        _game.Hour = null;
        Run();
        _game.Hour = 8.95f;
        Run();

        Assert.Empty(_events);

        _game.Hour = 9.1f;
        Run(3);

        Expect(new HourChangedEvent(9));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(24f)]
    public void MidnightIsReportedAsHourZero(float midnight)
    {
        _game.Hour = 23.9f;
        EnterWorld();

        _game.Hour = midnight;
        Run(2);

        Expect(new HourChangedEvent(0));
    }

    [Fact]
    public void AnHourJumpReportsOnlyTheNewHourEvenAcrossAnUnknownReading()
    {
        _game.Hour = 7;
        EnterWorld();

        _game.Hour = null;
        Run();
        Assert.Empty(_events);

        _game.Hour = 19.5f;
        Run(3);

        Expect(new HourChangedEvent(19));
    }

    [Fact]
    public void ADayPartChangeReportsTheLastKnownAndNewPartsExactlyOnce()
    {
        _game.DayPart = RhDayPart.Morning;
        EnterWorld();

        _game.DayPart = null;
        Run();
        Assert.Empty(_events);

        _game.DayPart = RhDayPart.Afternoon;
        Run(3);

        Expect(new DayPartChangedEvent(RhDayPart.Morning, RhDayPart.Afternoon));
    }

    [Fact]
    public void ANewDayIsReportedOnceEvenAfterAnUnknownDayCount()
    {
        _game.DaysSurvived = 4;
        EnterWorld();

        _game.DaysSurvived = null;
        Run();
        Assert.Empty(_events);

        _game.DaysSurvived = 5;
        Run(3);

        Expect(new NewDayEvent(5));
    }

    [Fact]
    public void AFallingDayCountDoesNotAnnounceANewDay()
    {
        _game.DaysSurvived = 8;
        EnterWorld();

        _game.DaysSurvived = 2;
        Run(3);

        Assert.Empty(_events);
    }

    [Fact]
    public void WeatherChangesReportTheLastKnownAndNewWeatherExactlyOnce()
    {
        var clear = new RhWeather(RhSky.Sparse, RhPrecipitation.None);
        var rain = new RhWeather(RhSky.Overcast, RhPrecipitation.Rain);
        _game.Weather = clear;
        EnterWorld();

        _game.Weather = null;
        Run();
        Assert.Empty(_events);

        _game.Weather = rain;
        Run(2);
        _game.Weather = new RhWeather(RhSky.Overcast, RhPrecipitation.Rain);
        Run();

        Expect(new WeatherChangedEvent(clear, rain));
    }

    [Fact]
    public void TheFirstHealthReadingDoesNotReportAnInjury()
    {
        _game.LocalHealth = 35;
        Start();
        Run();

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
    }

    [Fact]
    public void AHealthLossReportsItsAmountAndRemainingHealthOnce()
    {
        _game.LocalHealth = 85;
        EnterWorld();

        _game.LocalHealth = 62.5f;
        Run();

        Expect(new PlayerHurtEvent(22.5f, 62.5f));
    }

    [Fact]
    public void RemainingHealthIsNeverReportedBelowZero()
    {
        _game.LocalHealth = 5;
        EnterWorld();

        _game.LocalHealth = -2;
        Run();

        Expect(new PlayerHurtEvent(7, 0));
    }

    [Fact]
    public void HealingAndLossesBelowOneTenthDoNotReportAnInjury()
    {
        _game.LocalHealth = 50;
        EnterWorld();

        _game.LocalHealth = 75;
        Run(0.5);
        _game.LocalHealth = 74.95f;
        Run(0.5);

        Assert.Empty(_events);
    }

    [Fact]
    public void UnknownHealthDoesNotReportAnInjuryOrInventALossAcrossTheGap()
    {
        _game.LocalHealth = 100;
        EnterWorld();

        _game.LocalHealth = null;
        Run(0.5);
        _game.LocalHealth = 40;
        Run(0.5);

        Assert.Empty(_events);

        _game.LocalHealth = 30;
        Run(0.5);

        Expect(new PlayerHurtEvent(10, 30));
    }

    [Fact]
    public void DeathAndRespawnAreEachAnnouncedOnce()
    {
        _game.IsLocalDead = false;
        EnterWorld();

        _game.IsLocalDead = true;
        Run();
        Expect(new PlayerDiedEvent());

        _game.IsLocalDead = null;
        Run(0.5);
        _game.IsLocalDead = true;
        Run(0.5);
        Expect(new PlayerDiedEvent());

        _game.IsLocalDead = false;
        Run();

        Expect(new PlayerDiedEvent(), new PlayerSpawnedEvent(true));
    }

    [Fact]
    public void StartingDeadSendsNeitherAnInitialSpawnNorANewDeath()
    {
        _game.IsLocalDead = true;
        Start();
        Run();

        Expect(new WorldReadyEvent(true));

        _game.IsLocalDead = false;
        Run();

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATripodAlreadyPresentIsAnnouncedOnceWithItsRisingState(bool rising)
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        _game.Rising = rising;

        Start();
        Run(2);

        Expect(
            new WorldReadyEvent(true),
            new PlayerSpawnedEvent(false),
            new TripodAppearedEvent(tripod, rising));
    }

    [Fact]
    public void AnExistingWreckIsAnnouncedAsDeadWithoutATripodDiedEvent()
    {
        var wreck = Tripod(alive: false);
        _game.TripodList = [wreck];

        Start();
        Run(2);

        Expect(
            new WorldReadyEvent(true),
            new PlayerSpawnedEvent(false),
            new TripodAppearedEvent(wreck, false));

        Assert.False(Assert.Single(_events.OfType<TripodAppearedEvent>()).Tripod.IsAlive);
    }

    [Fact]
    public void ATripodSeenAliveThenDeadReportsItsDeathOnce()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        EnterWorld();

        var wreck = tripod with { IsAlive = false, Task = RhTripodTask.Dead };
        _game.TripodList = [wreck];
        Run(2);

        Expect(new TripodDiedEvent(wreck));
    }

    [Fact]
    public void ATripodThatVanishesAndReturnsIsNotAnnouncedAgain()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        EnterWorld();

        _game.TripodList = [];
        Run(2);
        _game.TripodList = [tripod with { Position = Vector3.One }];
        Run(2);

        Assert.Empty(_events);
    }

    [Fact]
    public void TakingChangingAndLeavingTripodControlsReportsEachPilotAndThenNull()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        EnterWorld();

        var first = tripod with { Pilot = "Alex" };
        var second = tripod with { Pilot = "Sam" };

        _game.TripodList = [first];
        Run();
        _game.TripodList = [second];
        Run();
        _game.TripodList = [tripod];
        Run();

        Expect(
            new TripodPilotEvent(first, "Alex"),
            new TripodPilotEvent(second, "Sam"),
            new TripodPilotEvent(tripod, null));
    }

    [Fact]
    public void OnlyAnAlienSeenAliveAndThenDeadReportsADeath()
    {
        var alreadyDead = Alien(1, false);
        var living = Alien(2);
        _game.AlienList = [alreadyDead, living];

        Start();
        Run();

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
        _events.Clear();

        var newlySeenDead = Alien(3, false);
        _game.AlienList = [alreadyDead, living, newlySeenDead];
        Run();

        Assert.Empty(_events);

        var dead = living with
        {
            IsAlive = false,
            Health = 0,
            Position = new Vector3(5, 6, 7)
        };

        _game.AlienList = [alreadyDead, dead, newlySeenDead];
        Run(2);

        Expect(new AlienDiedEvent(dead.Id, dead.Position, false, dead.Component));
    }

    [Fact]
    public void PlayersAlreadyPresentDoNotJoinEvenIfTheirNamesArriveLater()
    {
        var unnamed = Player(2, "");
        _game.PlayerList = [Player(1), unnamed];

        Start();
        Run();

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
        _events.Clear();

        _game.PlayerList = [Player(1), unnamed with { Name = "Sam" }];
        Run(11);

        Assert.Empty(_events);
    }

    [Fact]
    public void ANewPlayerWithAKnownNameIsAnnouncedOnce()
    {
        EnterWorld();

        var player = Player(1);
        _game.PlayerList = [player];
        Run(2);

        Expect(new PlayerJoinedEvent(player));
    }

    [Fact]
    public void ANewPlayerIsNotAnnouncedUntilTheirNameIsKnown()
    {
        EnterWorld();

        var unnamed = Player(1, "");
        _game.PlayerList = [unnamed];
        Run(3);

        Assert.Empty(_events);

        var named = unnamed with { Name = "Sam" };
        _game.PlayerList = [named];
        Run(2);

        Expect(new PlayerJoinedEvent(named));
    }

    [Fact]
    public void ANewPlayerStillWithoutANameIsAnnouncedOnceAfterTenSeconds()
    {
        EnterWorld();

        var unnamed = Player(1, "");
        _game.PlayerList = [unnamed];
        Run(10);

        Assert.Empty(_events);

        Run(0.6);
        Expect(new PlayerJoinedEvent(unnamed));

        _game.PlayerList = [unnamed with { Name = "Sam" }];
        Run(2);

        Expect(new PlayerJoinedEvent(unnamed));
    }

    [Fact]
    public void TheLocalPlayerNeverJoinsOrLeaves()
    {
        EnterWorld();

        _game.PlayerList = [Player(1, "Me", local: true)];
        Run(2);
        _game.PlayerList = [];
        Run(2);

        Assert.Empty(_events);
    }

    [Fact]
    public void MissingFromASinglePlayerListDoesNotCountAsLeavingOrRejoining()
    {
        var player = Player(1);
        _game.PlayerList = [player];

        Start();
        Run(0.25);
        _events.Clear();

        // The next normal look is at 0.25 seconds, and the following one at 0.50.
        _game.PlayerList = [];
        Run(0.25);
        _game.PlayerList = [player];
        Run();

        Assert.Empty(_events);
    }

    [Fact]
    public void APlayerMissingForLongerLeavesOnceWithTheLastKnownName()
    {
        var player = Player(7, "Alex");
        _game.PlayerList = [player];
        EnterWorld();

        _game.PlayerList = [player with { Name = "Sam" }];
        Run(0.5);
        _game.PlayerList = [player with { Name = "" }];
        Run(0.5);

        Assert.Empty(_events);

        _game.PlayerList = [];
        Run(2);

        Expect(new PlayerLeftEvent("Sam", 7));
    }

    [Fact]
    public void APlayerWhoDisappearsBeforeBeingAnnouncedSendsNeitherJoinNorLeave()
    {
        EnterWorld();

        _game.PlayerList = [Player(1, "")];
        Run(2);
        _game.PlayerList = [];
        Run(12);

        Assert.Empty(_events);
    }

    [Fact]
    public void GettingIntoAndOutOfAVehicleReportsEachChangeOnceAndOnlyEntryHasAVehicle()
    {
        var outside = Player(1);
        var inside = outside with { IsInVehicle = true };
        var vehicle = new object();

        _game.PlayerList = [outside];
        _game.Vehicle = vehicle;
        EnterWorld();

        _game.PlayerList = [inside];
        Run();
        _game.PlayerList = [outside];
        Run();

        Expect(
            new PlayerVehicleEvent(inside, true, vehicle),
            new PlayerVehicleEvent(outside, false, null));
    }

    [Fact]
    public void LeftAndRightHeatRaysStartAndStopIndependently()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];

        void SetRays(bool left, bool right)
        {
            _game.RayList =
            [
                new RayState(tripod.Id, true, left),
                new RayState(tripod.Id, false, right)
            ];
        }

        SetRays(false, false);
        Start();
        Run();

        Assert.Empty(_events.OfType<HeatRayEvent>());
        _events.Clear();

        SetRays(true, false);
        Run(0.5);
        SetRays(true, true);
        Run(0.5);
        SetRays(false, true);
        Run(0.5);
        SetRays(false, false);
        Run(0.5);

        Expect(
            new HeatRayEvent(tripod, true, true),
            new HeatRayEvent(tripod, true, false),
            new HeatRayEvent(tripod, false, true),
            new HeatRayEvent(tripod, false, false));

        Assert.True(_game.RaysCalls > 0);
    }

    [Fact]
    public void RayThatIsGoneWhileFiringStops()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        _game.RayList = [new RayState(tripod.Id, true, true)];
        Start();
        Run();
        _events.Clear();

        _game.TripodList = [];
        _game.RayList = [];
        Run(0.5);

        Expect(new HeatRayEvent(tripod, false, true));
    }

    [Fact]
    public void TwoRaysOnOneSideCountAsOne()
    {
        var tripod = Tripod();
        _game.TripodList = [tripod];
        _game.RayList = [new RayState(tripod.Id, true, true), new RayState(tripod.Id, true, false)];
        Start();
        Run(3);

        Assert.Equal(new HeatRayEvent(tripod, true, true), Assert.Single(_events.OfType<HeatRayEvent>()));
    }

    [Fact]
    public void SaveThatLoadsBetweenTwoLooksIsStillSeen()
    {
        Start();
        Run();
        _events.Clear();

        // One frame only, right after a look.
        _poller.Frame(_frame++ / 20.0);
        (_game.IsLoadingSave, _game.IsRestoring) = (true, true);
        _poller.Frame(_frame++ / 20.0);
        (_game.IsLoadingSave, _game.IsRestoring) = (false, false);
        Run();

        Assert.Single(_events.OfType<WorldLeftEvent>());
        Assert.Single(_events.OfType<WorldReadyEvent>());
        Assert.Single(_events.OfType<GameLoadedEvent>());
    }

    [Fact]
    public void HeatRaysAreNeverReadWithoutAHeatRaySubscriber()
    {
        _game.TripodList = [Tripod()];
        _game.RayList = [new RayState(1, true, true)];

        Start(subscribeToRays: false);
        Assert.False(_game.Events.HasSubscribers<HeatRayEvent>());

        Run(3);

        Assert.Equal(0, _game.RaysCalls);
        Assert.True(_game.NewsCalls > 0);
    }

    [Fact]
    public void ReportsAlreadyPresentOnTheFirstLookAreNotNews()
    {
        _game.NewsList = [Report(1), Report(2)];

        Start();
        Run(3);

        Expect(new WorldReadyEvent(true), new PlayerSpawnedEvent(false));
        Assert.True(_game.NewsCalls > 0);
    }

    [Fact]
    public void ANewReportIsSentOnceAndAHigherRevisionIsSentOnceAsAnUpdate()
    {
        var old = Report(1);
        _game.NewsList = [old];
        EnterWorld();

        var report = Report(2);
        _game.NewsList = [old, report];
        Run(3);

        Expect(NewsEvent(report, false));

        var updated = report with { Revision = 2, Count = 4 };
        _game.NewsList = [old, updated];
        Run(3);

        Expect(NewsEvent(report, false), NewsEvent(updated, true));

        _game.NewsList = [old, updated with { Count = 8 }];
        Run(3);

        Expect(NewsEvent(report, false), NewsEvent(updated, true));
    }

    [Fact]
    public void AnExistingReportGrowingAfterTheFirstLookIsAnUpdate()
    {
        var report = Report(1);
        _game.NewsList = [report];
        EnterWorld();

        var updated = report with { Revision = 3, Count = 5 };
        _game.NewsList = [updated];
        Run(2);

        Expect(NewsEvent(updated, true));
    }

    [Fact]
    public void NewsIsNeverReadWithoutAWorldNewsSubscriber()
    {
        _game.NewsList = [Report(1)];

        Start(subscribeToNews: false);
        Assert.False(_game.Events.HasSubscribers<WorldNewsEvent>());

        Run(3);

        Assert.Equal(0, _game.NewsCalls);
        Assert.True(_game.RaysCalls > 0);
    }

    [Fact]
    public void OpeningAndClosingThePauseMenuEachSendOneEvent()
    {
        EnterWorld();

        _game.IsPauseMenuOpen = true;
        Run();
        Expect(new PauseMenuEvent(true));

        _game.IsPauseMenuOpen = false;
        Run();

        Expect(new PauseMenuEvent(true), new PauseMenuEvent(false));
    }

    [Fact]
    public void PauseMenuChangesOutsideAWorldSendNoEvents()
    {
        _game.IsWorldReady = false;
        Start();
        Run();

        _game.IsPauseMenuOpen = true;
        Run();
        _game.IsPauseMenuOpen = false;
        Run();

        Assert.Empty(_events);
    }

    [Fact]
    public void LeavingWithThePauseMenuOpenClosesItBeforeWorldLeft()
    {
        EnterWorld();

        _game.IsPauseMenuOpen = true;
        Run();

        _game.IsInMainMenu = true;
        _game.IsWorldReady = false;
        Run(2);

        Expect(
            new PauseMenuEvent(true),
            new PauseMenuEvent(false),
            new WorldLeftEvent());
    }

    [Theory]
    [InlineData(0.5f, 0f)]
    [InlineData(0.5f, 200f)]
    [InlineData(3f, 30f)]
    [InlineData(10f, 5f)]
    [InlineData(30f, 200f)]
    public void FreeSpotsAlwaysBeginAtTheMiddle(float size, float within)
    {
        Assert.Equal((0f, 0f), FreeSpots.Around(size, within).First());
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(3f)]
    [InlineData(15f)]
    [InlineData(30f)]
    public void ZeroSearchDistanceReturnsOnlyTheMiddle(float size)
    {
        Assert.Equal((0f, 0f), Assert.Single(FreeSpots.Around(size, 0)));
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(0.5f, 200f)]
    [InlineData(1f, 12f)]
    [InlineData(3f, 30f)]
    [InlineData(7.5f, 41f)]
    [InlineData(30f, 200f)]
    public void FreeSpotsStayWithinTheSearchDistanceAndVisitRingsOutwards(
        float size, float within)
    {
        var spots = FreeSpots.Around(size, within).ToArray();
        Assert.True(spots.Length > 1);

        // Allow only the rounding noise of the single-precision polar coordinates.
        var tolerance = Math.Max(0.000001f, within * 0.000001f);
        var previousRadius = 0f;

        foreach (var (x, z) in spots)
        {
            var radius = MathF.Sqrt(x * x + z * z);

            Assert.InRange(radius, 0f, within + tolerance);
            Assert.True(
                radius + tolerance >= previousRadius,
                $"Radius decreased from {previousRadius} to {radius}.");

            previousRadius = radius;
        }
    }

    // SUSPECT: Around allows radius <= within + 0.001f, which can include an
    // entire ring outside the requested search distance, not just rounding noise.
    [Fact]
    public void FreeSpotsNeverIncludeARingJustBeyondTheRequestedDistance()
    {
        const float size = 4f;
        const float within = 2.9995f;

        foreach (var (x, z) in FreeSpots.Around(size, within))
        {
            var radius = MathF.Sqrt(x * x + z * z);
            Assert.InRange(radius, 0f, within + 0.000001f);
        }
    }

    [Fact]
    public void FreeSpotSearchStaysBelow110CandidatesAcrossSupportedSizesAndDistances()
    {
        for (var halfSize = 1; halfSize <= 60; halfSize++)
        {
            var size = halfSize / 2f;

            for (var within = 0; within <= 200; within++)
            {
                var count = FreeSpots.Around(size, within).Take(110).Count();

                Assert.True(
                    count is >= 1 and < 110,
                    $"Size {size}, distance {within}: found {count} or more candidates.");
            }
        }
    }

    private sealed class FakeGame :
        IRhContext,
        IGameDetails,
        IRhSession,
        IRhPlayers,
        IRhTripods,
        IRhAliens,
        IRhWorld
    {
        public FakeGame()
        {
            Session = this;
            Players = this;
            Tripods = this;
            Aliens = this;
            World = this;
        }

        public IRhEventBus Events { get; } = new RhEventBus();

        public IRhSession Session { get; set; }
        public IRhPlayers Players { get; set; }
        public IRhTripods Tripods { get; set; }
        public IRhAliens Aliens { get; set; }
        public IRhWorld World { get; set; }

        public Version ApiVersion => throw new NotSupportedException();
        public IRhGameInfo Game => throw new NotSupportedException();
        public ISafePatchRegistry Patches => throw new NotSupportedException();
        public IRhComponentRegistry Components => throw new NotSupportedException();
        public IRhAssetLoader Assets => throw new NotSupportedException();
        public IRhSettingsStore Settings => throw new NotSupportedException();
        public IRhOverlay Overlay => throw new NotSupportedException();

        public IRhLogger CreateLogger(string scope) => throw new NotSupportedException();

        public string? Problem => null;

        public bool IsInMainMenu { get; set; }
        public bool IsWorldReady { get; set; } = true;
        public bool IsHost { get; set; } = true;
        public bool IsGuest { get; set; }
        public bool IsAlone { get; set; }
        public bool IsPaused { get; set; }
        public bool IsPauseMenuOpen { get; set; }

        public bool IsLoadingSave { get; set; }
        public bool IsRestoring { get; set; }
        public bool WasRestoredCompletely { get; set; }
        public bool? IsLocalDead { get; set; } = false;
        public float? LocalHealth { get; set; } = 100f;

        public bool Rising { get; set; }
        public object? Vehicle { get; set; }

        public bool IsRising(RhTripod tripod) => Rising;
        public object? VehicleOf(RhPlayer player) => Vehicle;

        public IReadOnlyList<RayState> RayList { get; set; } = [];
        public IReadOnlyList<NewsState> NewsList { get; set; } = [];

        public int RaysCalls { get; private set; }
        public int NewsCalls { get; private set; }

        public IReadOnlyList<RayState> Rays()
        {
            RaysCalls++;
            return RayList;
        }

        public IReadOnlyList<NewsState> News()
        {
            NewsCalls++;
            return NewsList;
        }

        public IReadOnlyList<RhPlayer> PlayerList { get; set; } = [];
        public IReadOnlyList<RhTripod> TripodList { get; set; } = [];
        public IReadOnlyList<RhAlien> AlienList { get; set; } = [];

        IReadOnlyList<RhPlayer> IRhPlayers.All => PlayerList;
        IReadOnlyList<RhTripod> IRhTripods.All => TripodList;
        IReadOnlyList<RhAlien> IRhAliens.All => AlienList;

        public RhPlayer? Local => PlayerList.FirstOrDefault(p => p.IsLocal);
        public RhView? View => null;

        IReadOnlyList<RhTripod> IRhTripods.Alive =>
            TripodList.Where(t => t.IsAlive).ToArray();

        IReadOnlyList<RhAlien> IRhAliens.Alive =>
            AlienList.Where(a => a.IsAlive).ToArray();

        RhTripod? IRhTripods.Nearest(Vector3 place, float within) =>
            throw new NotSupportedException();

        RhAlien? IRhAliens.Nearest(Vector3 place, float within) =>
            throw new NotSupportedException();

        public float? Hour { get; set; }
        public RhDayPart? DayPart { get; set; }
        public bool IsNight => DayPart == RhDayPart.Night;
        public int? DaysSurvived { get; set; }
        public RhWeather? Weather { get; set; }
        public Vector3? Waypoint => null;

        public float? LandHeight(Vector3 place) => throw new NotSupportedException();

        public Vector3? Ground(Vector3 place, float depth = 100f) =>
            throw new NotSupportedException();

        public Vector3? FreeSpot(Vector3 near, float size = 3f, float within = 30f) =>
            throw new NotSupportedException();
    }
}
