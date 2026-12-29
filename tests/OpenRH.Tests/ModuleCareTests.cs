using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;
using OpenRH.Core;
using Xunit;

namespace OpenRH.Tests;

public sealed class ModuleCareTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "openrh-care-" + Guid.NewGuid().ToString("N"));

    private sealed class Quiet : IRhLogger
    {
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Debug(string message) { }
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private static NotedModule Module(string id, string hash = "1") => new(id, id + " name", hash);

    private StartNotes Start(out IReadOnlyList<NotedModule> leftOut, params NotedModule[] modules)
    {
        var notes = new StartNotes(_folder, new Quiet());
        leftOut = notes.Begin("now", modules, Array.Empty<string>(), mayAsk: true);
        return notes;
    }

    private void GoodStart(params NotedModule[] modules)
    {
        var notes = Start(out _, modules);
        notes.ReachedMenu();
        notes.ClosedNormally();
    }

    [Fact]
    public void KeptOnMod_IsNotAskedAboutAgain_ButStillLeftOutWhenTheGameNoLongerStarts()
    {
        GoodStart(Module("a.old"));
        Start(out _, Module("a.old"), Module("b.new")).ReachedMenu();

        var asked = Start(out _, Module("a.old"), Module("b.new"));
        Assert.Equal(new[] { "b.new" }, asked.Suspicion!.ModuleIds);
        asked.Trust(asked.Suspicion.ModuleIds);

        // This start and the next one do not reach the menu.
        Assert.Null(Start(out var afterOne, Module("a.old"), Module("b.new")).Suspicion);
        Assert.Empty(afterOne);
        Start(out var afterTwo, Module("a.old"), Module("b.new"));
        Assert.Equal("b.new", Assert.Single(afterTwo).Id);
    }

    [Fact]
    public void ModThePlayerLeavesOff_IsNotGoodAfterwards()
    {
        GoodStart(Module("a.old"));
        Start(out _, Module("a.old"), Module("b.new")).ReachedMenu();
        var asked = Start(out _, Module("a.old"), Module("b.new"));
        asked.ReachedMenu();
        asked.Reject(asked.Suspicion!.ModuleIds);
        asked.ClosedNormally();

        // Switched on again later, and it goes wrong again.
        Start(out _, Module("a.old"), Module("b.new")).ReachedMenu();
        Assert.Equal(new[] { "b.new" }, Start(out _, Module("a.old"), Module("b.new")).Suspicion!.ModuleIds);
    }

    [Fact]
    public void TwoModulesInOneDll_FailApart()
    {
        var book = new ModuleBook();
        var timers = new ModuleTimers(book, new Quiet());
        var (first, second) = (0, 0);
        var assembly = typeof(ModuleCareTests).Assembly;

        book.BeginStart(assembly, "one");
        timers.NextFrame(() => first++);
        book.EndStart(failed: true);
        book.BeginStart(assembly, "two");
        timers.NextFrame(() => second++);
        book.EndStart(failed: false);
        timers.NextFrame(() => second++);
        timers.Frame(0.1, isPaused: false);

        Assert.Equal((0, 2), (first, second));
    }

    [Fact]
    public void ListenersAndTimersOfAModThatFailedToStart_StaySilent()
    {
        var book = new ModuleBook();
        var bus = new ModuleEventBus(book, new Quiet());
        var timers = new ModuleTimers(book, new Quiet());
        var calls = 0;
        bus.Subscribe<string>(_ => calls++);
        timers.NextFrame(() => calls++);
        book.Of((Action)(() => { })).IsOff = true;

        bus.Publish("x");
        timers.Frame(1, isPaused: false);

        Assert.Equal(0, calls);
    }

    [Fact]
    public void RepeatingTimers_StandStillInAPause_WhileNextFrameRuns()
    {
        var timers = new ModuleTimers(new ModuleBook(), new Quiet());
        var (every, next) = (0, 0);
        timers.Every(0, () => every++);
        timers.NextFrame(() => next++);

        timers.Frame(0.1, isPaused: true);
        timers.Frame(0.1, isPaused: true);
        Assert.Equal((0, 1), (every, next));
        timers.Frame(0.1, isPaused: false);
        Assert.Equal(1, every);
    }

    [Fact]
    public void Overlaps_NameOnlyMethodsThatSeveralModsReallyChange()
    {
        SafePatchResult Patch(string mod, string method, PatchState state = PatchState.Applied) =>
            new($"{mod}.{method}", mod, state, "T", method, Array.Empty<long>(), "T." + method);

        var overlap = Assert.Single(LoadedMods.FindOverlaps(new[]
        {
            Patch("a", "Shared"), Patch("b", "Shared", PatchState.AppliedUncheckedBuild), Patch("a", "Twice"), Patch("a", "Twice"),
            Patch("a", "Failed"), Patch("b", "Failed", PatchState.DisabledError)
        }));

        Assert.Equal("T.Shared", overlap.Method);
        Assert.Equal(new[] { "a", "b" }, overlap.ModuleIds);
    }

    [Fact]
    public void SwitchedOffAndLeftOutMods_AreListedAndNeverStarted()
    {
        SampleModule.Starts = 0;
        IReadOnlyList<NotedModule>? offered = null;
        var loader = new OpenRhModuleLoader(new FakeContext(), new Quiet(), isDisabled: id => id == "care.off");
        loader.ScanAssembly(typeof(ModuleCareTests).Assembly);
        loader.StartCandidates(modules =>
        {
            offered = modules;
            return modules.Where(m => m.Id == "care.left-out").ToArray();
        });

        Assert.DoesNotContain(offered!, m => m.Id == "care.off");
        var states = loader.Modules.Where(m => m.Summary.Id.StartsWith("care.")).ToDictionary(m => m.Summary.Id, m => m.Summary.Status);
        Assert.Equal("Disabled", states["care.off"]);
        Assert.Equal("Disabled", states["care.left-out"]);
        Assert.Equal(0, SampleModule.Starts);
    }

    private class SampleModule : OpenRhModule
    {
        public static int Starts;
        public SampleModule() => Starts++;
    }

    [OpenRhModule("care.off", "Off", "1.0.0", "Test")]
    private sealed class OffModule : SampleModule { }

    [OpenRhModule("care.left-out", "Left out", "1.0.0", "Test")]
    private sealed class LeftOutModule : SampleModule { }

    private sealed class FakeContext : IRhContext
    {
        public Version ApiVersion => OpenRhVersion.Current;
        public OpenRH.API.Game.IRhGameInfo Game => throw new NotSupportedException();
        public ISafePatchRegistry Patches => throw new NotSupportedException();
        public OpenRH.API.Events.IRhEventBus Events => throw new NotSupportedException();
        public OpenRH.API.Components.IRhComponentRegistry Components => throw new NotSupportedException();
        public OpenRH.API.Assets.IRhAssetLoader Assets => throw new NotSupportedException();
        public OpenRH.API.Settings.IRhSettingsStore Settings => throw new NotSupportedException();
        public OpenRH.API.Overlay.IRhOverlay Overlay => throw new NotSupportedException();
        public IRhLogger CreateLogger(string scope) => new Quiet();
    }
}
