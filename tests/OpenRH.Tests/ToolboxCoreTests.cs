using System.Diagnostics;
using System.Numerics;
using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Toolbox;
using OpenRH.Core;
using Xunit;

namespace OpenRH.Tests;

public sealed class ToolboxCoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly ListLogger _log = new();

    private static readonly NotedModule Known = new("known", "Known", "aaa");
    private static readonly NotedModule Added = new("added", "Added", "bbb");
    private static readonly NotedModule Changed = Known with { Sha256 = "ccc" };
    private static readonly NotedModule Own = new("OpenRH.tools", "Tools", "ddd");

    public ToolboxCoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Nested_code_counts_only_for_the_module_currently_running()
    {
        long now = 0;
        var book = new ModuleBook(() => now);
        var a = book.Of("A");
        var b = book.Of("B");

        var outer = book.Enter(a);
        now = 10;
        var inner = book.Enter(b);
        now = 40;
        book.Leave(inner);
        now = 60;
        book.Leave(outer);

        Assert.Null(outer);
        Assert.Same(a, inner);
        Assert.Equal(30L, a.Ticks);
        Assert.Equal(30L, b.Ticks);
    }

    [Fact]
    public void Five_second_average_includes_idle_frames_and_worst_keeps_the_peak()
    {
        long now = 0;
        var book = new ModuleBook(() => now);
        var meter = book.Of("A");
        var second = Stopwatch.Frequency;

        var before = book.Enter(meter);
        now = second;
        book.Leave(before);
        book.EndFrame();

        before = book.Enter(meter);
        now = 3 * second;
        book.Leave(before);
        book.EndFrame();

        now = 5 * second - 1;
        book.EndFrame();
        Assert.Null(book.TimeOf("A"));

        now++;
        book.EndFrame();
        Assert.Equivalent(new ModuleTime(750, 2000), book.TimeOf("A"), strict: true);

        now = 10 * second;
        book.EndFrame();
        Assert.Equivalent(new ModuleTime(0, 0), book.TimeOf("A"), strict: true);
    }

    [Fact]
    public void Delegate_uses_its_assembly_name_until_a_module_registers_it()
    {
        var book = new ModuleBook();
        Action action = static () => { };
        var assembly = action.Method.Module.Assembly;

        Assert.Equal(assembly.GetName().Name, book.Of(action).ModuleId);

        book.Register(assembly, "first");
        book.Register(assembly, "second");

        Assert.Same(book.Of("first"), book.Of(action));
    }

    [Fact]
    public void Other_threads_cannot_change_the_running_modules_time()
    {
        long now = 0;
        var book = new ModuleBook(() => now);
        var a = book.Of("A");
        var b = book.Of("B");
        var before = book.Enter(a);
        ModuleMeter? other = a;

        now = 10;
        OnOtherThread(() =>
        {
            other = book.Enter(b);
            now = 20;
            book.Leave(other);
        });

        Assert.Null(other);
        Assert.Equal(0L, a.Ticks);
        Assert.Equal(0L, b.Ticks);

        now = 30;
        book.Leave(before);

        Assert.Equal(30L, a.Ticks);
        Assert.Equal(0L, b.Ticks);
    }

    [Fact]
    public void Enter_and_leave_allocate_nothing()
    {
        var book = new ModuleBook(static () => 0);
        var a = book.Of("A");
        var b = book.Of("B");

        void Run()
        {
            var outer = book.Enter(a);
            var inner = book.Enter(b);
            book.Leave(inner);
            book.Leave(outer);
        }

        Run();
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++)
        {
            Run();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void Five_consecutive_errors_switch_code_off_and_log_only_twice()
    {
        var book = new ModuleBook();
        var code = new GuardedCode("example", book, book.Of("A"), _log);
        var calls = 0;
        var first = new InvalidOperationException("first failure");

        void Fail()
        {
            calls++;
            if (calls == 1)
            {
                throw first;
            }

            throw new InvalidOperationException($"failure {calls}");
        }

        for (var i = 0; i < 4; i++)
        {
            code.Run(Fail);
        }

        Assert.False(code.IsOff);
        code.Run(Fail);
        Assert.True(code.IsOff);
        code.Run(Fail);

        Assert.Equal(5, calls);
        Assert.Equal($"example threw: {first}", Assert.Single(_log.Warnings));
        var error = Assert.Single(_log.Errors);
        Assert.Contains("failed 5 times in a row", error);
        Assert.Contains("is off", error);
        Assert.Contains("failure 5", error);
    }

    [Fact]
    public void A_success_restarts_the_error_count_without_logging_another_first_error()
    {
        var book = new ModuleBook();
        var code = new GuardedCode("example", book, book.Of("A"), _log);

        static void Fail() => throw new InvalidOperationException("failure");

        for (var i = 0; i < 4; i++)
        {
            code.Run(Fail);
        }

        code.Run(static () => { });

        for (var i = 0; i < 4; i++)
        {
            code.Run(Fail);
        }

        Assert.False(code.IsOff);
        Assert.Empty(_log.Errors);

        code.Run(Fail);

        Assert.True(code.IsOff);
        Assert.Single(_log.Warnings);
        Assert.Single(_log.Errors);
    }

    [Fact]
    public void A_broken_listener_stops_after_five_errors_without_stopping_the_next_listener()
    {
        var bus = new ModuleEventBus(new ModuleBook(), _log);
        var attempts = 0;
        var received = new List<int>();

        using var broken = bus.Subscribe<int>(_ =>
        {
            attempts++;
            throw new InvalidOperationException("broken listener");
        });
        using var healthy = bus.Subscribe<int>(received.Add);

        for (var i = 1; i <= 7; i++)
        {
            bus.Publish(i);
        }

        Assert.Equal(5, attempts);
        Assert.Equal(Enumerable.Range(1, 7), received);
        Assert.Single(_log.Warnings);
        Assert.Single(_log.Errors);
    }

    [Fact]
    public void A_listener_can_publish_the_same_event_type_with_another_value()
    {
        var bus = new ModuleEventBus(new ModuleBook(), _log);
        var received = new List<int>();

        using var subscription = bus.Subscribe<int>(value =>
        {
            received.Add(value);
            if (value == 1)
            {
                bus.Publish(2);
            }
        });

        bus.Publish(1);

        Assert.Equal(new[] { 1, 2 }, received);
        Assert.Empty(_log.Errors);
        Assert.Empty(_log.Warnings);
    }

    [Fact]
    public void HasSubscribers_tracks_the_subscription_until_disposal()
    {
        var bus = new ModuleEventBus(new ModuleBook(), _log);

        Assert.False(bus.HasSubscribers<int>());
        var subscription = bus.Subscribe<int>(static _ => { });
        Assert.True(bus.HasSubscribers<int>());
        Assert.False(bus.HasSubscribers<string>());

        subscription.Dispose();

        Assert.False(bus.HasSubscribers<int>());
    }

    [Fact]
    public void In_runs_once_when_the_delay_elapses()
    {
        var timers = Timers();
        var calls = 0;
        using var timer = timers.In(0.5, () => calls++);

        timers.Frame(0.25, false);
        Assert.Equal(0, calls);
        timers.Frame(0.25, false);
        Assert.Equal(1, calls);
        timers.Frame(0.25, false);

        Assert.Equal(1, calls);
        Assert.Equal(0, timers.Count);
    }

    [Fact]
    public void Every_repeats_at_its_interval_until_disposed()
    {
        var timers = Timers();
        var calls = 0;
        var timer = timers.Every(0.25, () => calls++);

        timers.Frame(0.125, false);
        Assert.Equal(0, calls);
        timers.Frame(0.125, false);
        Assert.Equal(1, calls);
        timers.Frame(0.25, false);
        Assert.Equal(2, calls);

        timer.Dispose();
        timers.Frame(0.25, false);

        Assert.Equal(2, calls);
        Assert.Equal(0, timers.Count);
    }

    [Fact]
    public void Paused_frames_do_not_advance_timers()
    {
        var timers = Timers();
        var calls = 0;
        using var timer = timers.In(0.25, () => calls++);

        timers.Frame(0.125, false);
        timers.Frame(0.25, true);
        timers.Frame(0.25, true);
        Assert.Equal(0, calls);

        timers.Frame(0.125, false);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void A_sixty_second_frame_counts_as_only_the_longest_allowed_frame()
    {
        var timers = Timers();
        var calls = new List<int>();
        using var first = timers.In(ModuleTimers.LongestFrame, () => calls.Add(1));
        using var second = timers.In(2 * ModuleTimers.LongestFrame, () => calls.Add(2));

        timers.Frame(60, false);
        Assert.Equal(new[] { 1 }, calls);

        timers.Frame(ModuleTimers.LongestFrame, false);
        Assert.Equal(new[] { 1, 2 }, calls);
    }

    [Fact]
    public void NextFrame_started_inside_a_timer_waits_for_the_following_frame()
    {
        var timers = Timers();
        var calls = new List<int>();

        using var first = timers.NextFrame(() =>
        {
            calls.Add(1);
            timers.NextFrame(() => calls.Add(2));
        });

        timers.Frame(0, false);
        Assert.Equal(new[] { 1 }, calls);

        timers.Frame(0, false);
        Assert.Equal(new[] { 1, 2 }, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorldLeft_cancels_only_world_timers_whether_queued_or_active(bool queued)
    {
        var timers = Timers();
        var calls = new List<string>();

        using var worldOnce = timers.In(0.25, () => calls.Add("world once"), untilWorldLeft: true);
        using var worldRepeat = timers.Every(0.25, () => calls.Add("world repeat"), untilWorldLeft: true);
        using var once = timers.In(0.25, () => calls.Add("once"));
        using var repeat = timers.Every(0.25, () => calls.Add("repeat"));

        if (!queued)
        {
            timers.Frame(0, false);
        }

        timers.WorldLeft();
        timers.Frame(0.25, false);
        timers.Frame(0.25, false);

        Assert.Equal(new[] { "once", "repeat", "repeat" }, calls);
    }

    [Fact]
    public void NextFrame_from_another_thread_runs_on_the_frame_thread()
    {
        var timers = Timers();
        var frameThread = Environment.CurrentManagedThreadId;
        var schedulingThread = 0;
        var callbackThread = 0;

        OnOtherThread(() =>
        {
            schedulingThread = Environment.CurrentManagedThreadId;
            timers.NextFrame(() => callbackThread = Environment.CurrentManagedThreadId);
        });

        Assert.NotEqual(frameThread, schedulingThread);
        Assert.Equal(0, callbackThread);

        timers.Frame(0, false);

        Assert.Equal(frameThread, callbackThread);
    }

    [Fact]
    public void A_repeating_timer_that_always_throws_ends_after_five_attempts()
    {
        var timers = Timers();
        var calls = 0;

        using var timer = timers.Every(0.25, () =>
        {
            calls++;
            throw new InvalidOperationException("broken timer");
        });

        for (var i = 0; i < 7; i++)
        {
            timers.Frame(0.25, false);
        }

        Assert.Equal(5, calls);
        Assert.Equal(0, timers.Count);
        Assert.Single(_log.Warnings);
        Assert.Single(_log.Errors);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-1.0)]
    public void Invalid_timer_delays_act_like_zero_without_breaking_other_timers(double seconds)
    {
        var timers = Timers();
        var once = 0;
        var repeated = 0;
        var normal = 0;

        using var first = timers.In(seconds, () => once++);
        using var second = timers.Every(seconds, () => repeated++);
        using var third = timers.In(0.25, () => normal++);

        timers.Frame(0, false);
        Assert.Equal(1, once);
        Assert.Equal(1, repeated);
        Assert.Equal(0, normal);

        timers.Frame(0.25, false);
        Assert.Equal(1, once);
        Assert.Equal(2, repeated);
        Assert.Equal(1, normal);
    }

    [Fact]
    public void A_clean_start_leaves_no_suspicion()
    {
        CleanStart([Known]);
        CleanStart([Known, Added]);

        var next = Start([Known, Added]);

        Assert.Null(next.Suspicion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_crash_names_only_the_new_or_changed_module(bool changed)
    {
        var suspect = changed ? Changed : Added;
        var stable = new NotedModule("stable", "Stable", "eee");
        CleanStart([Known, stable]);

        Start([stable, suspect]).ReachedMenu();
        var next = Start([stable, suspect]);

        AssertSuspect(next, suspect);
    }

    [Fact]
    public void A_crash_with_nothing_new_names_nobody()
    {
        CleanStart([Known]);

        Start([Known]).ReachedMenu();
        var next = Start([Known]);

        Assert.Null(next.Suspicion);
    }

    [Fact]
    public void A_crash_before_any_normal_close_names_nobody()
    {
        Start([Added]).ReachedMenu();

        var next = Start([Added]);

        Assert.Null(next.Suspicion);
    }

    [Fact]
    public void OpenRh_modules_are_never_suspects()
    {
        CleanStart([Known]);

        Start([Known, Own]).ReachedMenu();
        var next = Start([Known, Own]);

        Assert.Null(next.Suspicion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_removed_or_replaced_module_is_not_named(bool replaced)
    {
        CleanStart([Known]);
        Start([Known, Added]).ReachedMenu();

        var next = replaced
            ? Start([Known, Added with { Sha256 = "replacement" }])
            : Start([Known]);

        Assert.Null(next.Suspicion);
    }

    [Fact]
    public void Trust_stops_questions_until_the_modules_hash_changes()
    {
        CleanStart([Known]);
        Start([Known, Added]).ReachedMenu();

        var question = Start([Known, Added]);
        AssertSuspect(question, Added);
        question.Trust([Added.Id]);
        Assert.Null(question.Suspicion);
        question.ReachedMenu();

        var trusted = Start([Known, Added]);
        Assert.Null(trusted.Suspicion);
        trusted.ReachedMenu();

        var replacement = Added with { Sha256 = "replacement" };
        var changed = Start([Known, replacement]);
        Assert.Null(changed.Suspicion);
        changed.ReachedMenu();

        AssertSuspect(Start([Known, replacement]), replacement);
    }

    [Fact]
    public void MayAsk_false_suppresses_suspicion()
    {
        CleanStart([Known]);
        Start([Known, Added]).ReachedMenu();

        var next = Start([Known, Added], mayAsk: false);

        Assert.Null(next.Suspicion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_two_consecutive_failures_before_the_menu_leave_out_new_modules(bool hasGoodStart)
    {
        if (hasGoodStart)
        {
            CleanStart([Known]);
        }

        NotedModule[] modules = hasGoodStart ? [Known, Added, Own] : [Added, Own];

        Start(modules, out var initial);
        Assert.Empty(initial);

        Start(modules, out var afterOne);
        Assert.Empty(afterOne);

        Start(modules, out var afterTwo);
        Assert.Equal(Added, Assert.Single(afterTwo));
    }

    [Fact]
    public void Reaching_the_menu_resets_the_failed_start_count()
    {
        CleanStart([Known]);
        NotedModule[] modules = [Known, Added];

        Start(modules);
        Start(modules).ReachedMenu();
        Start(modules, out var afterMenu);
        Start(modules, out var afterOne);
        Start(modules, out var afterTwo);

        Assert.Empty(afterMenu);
        Assert.Empty(afterOne);
        Assert.Equal(Added, Assert.Single(afterTwo));
    }

    [Fact]
    public void Closing_normally_before_the_menu_does_not_make_a_module_good()
    {
        CleanStart([Known]);
        Start([Known, Added]).ClosedNormally();

        var crash = Start([Known, Added]);
        Assert.Null(crash.Suspicion);
        crash.ReachedMenu();

        AssertSuspect(Start([Known, Added]), Added);
    }

    [Fact]
    public void OtherNewMods_lists_only_new_data_mod_ids_from_the_crashed_start()
    {
        CleanStart([Known], ["old.wotwmod"]);

        Start([Known, Added], ["old.wotwmod", "new.wotwmod"]).ReachedMenu();
        var next = Start([Known, Added], ["old.wotwmod", "new.wotwmod", "later.wotwmod"]);

        AssertSuspect(next, Added, "new.wotwmod");
    }

    [Fact]
    public void Unreadable_start_notes_are_logged_and_replaced_with_a_fresh_history()
    {
        File.WriteAllText(Path.Combine(_folder, "start-notes.json"), "{broken");

        var fresh = Start([Known], out var leftOut);

        Assert.Null(fresh.Suspicion);
        Assert.Empty(leftOut);
        var warning = Assert.Single(_log.Warnings);
        Assert.Contains("start-notes.json", warning);
        Assert.Contains("could not be read", warning);

        fresh.ReachedMenu();
        fresh.ClosedNormally();
        Start([Known, Added]).ReachedMenu();

        AssertSuspect(Start([Known, Added]), Added);
        Assert.Single(_log.Warnings);
    }

    [Fact]
    public void Every_empty_toolbox_group_explains_why_it_is_unavailable()
    {
        var box = new RhToolbox();
        IRhToolGroup[] groups =
        [
            box.Session, box.Players, box.Tripods, box.Aliens,
            box.World, box.Change, box.Say, box.Sound
        ];

        Assert.All(groups, group => Assert.Equal(RhToolbox.Missing, group.Problem));
    }

    [Fact]
    public void Empty_session_and_player_queries_return_false_null_or_empty()
    {
        var box = new RhToolbox();

        Assert.False(box.Session.IsInMainMenu);
        Assert.False(box.Session.IsWorldReady);
        Assert.False(box.Session.IsHost);
        Assert.False(box.Session.IsGuest);
        Assert.False(box.Session.IsAlone);
        Assert.False(box.Session.IsPaused);
        Assert.False(box.Session.IsPauseMenuOpen);
        Assert.Null(box.Players.Local);
        Assert.Null(box.Players.View);
        Assert.Empty(box.Players.All);
    }

    [Fact]
    public void Empty_tripod_and_alien_queries_find_nothing()
    {
        var box = new RhToolbox();

        Assert.Empty(box.Tripods.All);
        Assert.Empty(box.Tripods.Alive);
        Assert.Null(box.Tripods.Nearest(Vector3.Zero));
        Assert.Empty(box.Aliens.All);
        Assert.Null(box.Aliens.Nearest(Vector3.Zero));
    }

    [Fact]
    public void Empty_world_queries_return_no_information()
    {
        var world = new RhToolbox().World;

        Assert.Null(world.Hour);
        Assert.Null(world.DayPart);
        Assert.False(world.IsNight);
        Assert.Null(world.DaysSurvived);
        Assert.Null(world.Weather);
        Assert.Null(world.Waypoint);
        Assert.Null(world.LandHeight(Vector3.Zero));
        Assert.Null(world.Ground(Vector3.Zero));
        Assert.Null(world.FreeSpot(Vector3.Zero));
    }

    [Fact]
    public void Empty_change_group_lists_nothing_and_rejects_every_change()
    {
        var change = new RhToolbox().Change;
        var place = Vector3.Zero;

        Assert.Empty(change.VehicleKinds);
        Assert.Empty(change.CreatureKinds);
        Assert.Empty(change.ItemNames);
        Assert.False(change.SetHour(12).Ok);
        Assert.False(change.SetSky(default).Ok);
        Assert.False(change.SetPrecipitation(default).Ok);
        Assert.False(change.SetWeatherAutomatic().Ok);
        Assert.False(change.SpawnVehicle("car", place).Ok);
        Assert.False(change.SpawnCreature("creature", place).Ok);
        Assert.False(change.SpawnTripod(place).Ok);
        Assert.False(change.SpawnSoldier(place).Ok);
        Assert.False(change.DropItem("Bandages", place).Ok);
        Assert.False(change.RunAdminTool("heal_players").Ok);
    }

    [Fact]
    public void Empty_chat_and_sound_groups_reject_every_call()
    {
        var box = new RhToolbox();

        Assert.False(box.Say.ToMe("hello").Ok);
        Assert.False(box.Say.ToEveryone("hello").Ok);
        Assert.False(box.Sound.Prepare("sound.wav").Ok);
        Assert.False(box.Sound.Play("sound.wav").Ok);
        Assert.False(box.Sound.PlayAt("sound.wav", Vector3.Zero).Ok);
        Assert.False(box.Sound.PlayOn("sound.wav", new object()).Ok);
    }

    [Fact]
    public void Attaching_one_group_leaves_every_other_group_unchanged()
    {
        var box = new RhToolbox();
        var session = box.Session;
        var players = box.Players;
        var tripods = box.Tripods;
        var aliens = box.Aliens;
        var world = box.World;
        var change = box.Change;
        var sound = box.Sound;
        var say = new AvailableSay();

        box.Attach(say);

        Assert.Same(say, box.Say);
        Assert.Null(box.Say.Problem);
        Assert.True(box.Say.ToMe("hello").Ok);
        Assert.Same(session, box.Session);
        Assert.Same(players, box.Players);
        Assert.Same(tripods, box.Tripods);
        Assert.Same(aliens, box.Aliens);
        Assert.Same(world, box.World);
        Assert.Same(change, box.Change);
        Assert.Same(sound, box.Sound);
    }

    [Fact]
    public void Shared_empty_toolbox_refuses_attached_groups()
    {
        Assert.Throws<InvalidOperationException>(() => RhToolbox.Empty.Attach(new AvailableSay()));
        Assert.Equal(RhToolbox.Missing, RhToolbox.Empty.Say.Problem);
        Assert.False(RhToolbox.Empty.Say.ToMe("hello").Ok);
    }

    private ModuleTimers Timers() => new(new ModuleBook(), _log);

    private StartNotes Start(
        NotedModule[] modules,
        string[]? dataMods = null,
        bool mayAsk = true) =>
        Start(modules, out _, dataMods, mayAsk);

    private StartNotes Start(
        NotedModule[] modules,
        out IReadOnlyList<NotedModule> leftOut,
        string[]? dataMods = null,
        bool mayAsk = true)
    {
        var notes = new StartNotes(_folder, _log);
        leftOut = notes.Begin("2025-01-01T00:00:00Z", modules, dataMods ?? [], mayAsk);
        return notes;
    }

    private void CleanStart(NotedModule[] modules, string[]? dataMods = null)
    {
        var notes = Start(modules, dataMods);
        notes.ReachedMenu();
        notes.ClosedNormally();
    }

    private static void AssertSuspect(StartNotes notes, NotedModule suspect, params string[] otherNewMods)
    {
        var expected = new CrashSuspicion(
            new[] { suspect.Id },
            new[] { suspect.Name },
            otherNewMods);

        Assert.Equivalent(expected, notes.Suspicion, strict: true);
    }

    private static void OnOtherThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private sealed class AvailableSay : IRhSay
    {
        public string? Problem => null;
        public RhResult ToMe(string text) => RhResult.Done;
        public RhResult ToEveryone(string text) => RhResult.Done;
    }

    private sealed class ListLogger : IRhLogger
    {
        public List<string> Information { get; } = new();
        public List<string> Warnings { get; } = new();
        public List<string> Errors { get; } = new();
        public List<string> DebugMessages { get; } = new();

        public void Info(string message) => Information.Add(message);
        public void Warn(string message) => Warnings.Add(message);
        public void Error(string message) => Errors.Add(message);
        public void Debug(string message) => DebugMessages.Add(message);
    }
}
