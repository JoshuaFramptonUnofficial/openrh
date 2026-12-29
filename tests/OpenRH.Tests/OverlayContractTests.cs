using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Settings;
using OpenRH.Core;
using Xunit;

namespace OpenRH.Tests;

public sealed class OverlayRegistryTests
{
    private sealed class FakeRenderer : IRhOverlayRenderer
    {
        public bool IsOpen { get; set; }
        public List<string> Toasts { get; } = new();
        public void ShowToast(string message) => Toasts.Add(message);
    }

    [Fact]
    public void Pages_AreSortedByOrderThenTitle()
    {
        var registry = new RhOverlayRegistry();
        registry.AddPage("a", "Zulu", 50);
        registry.AddPage("b", "bravo");
        registry.AddPage("c", "Alpha");
        registry.AddPage("d", "First", 1);

        Assert.Equal(new[] { "First", "Zulu", "Alpha", "bravo" }, registry.Pages.Select(p => p.Title));
        Assert.Equal(4, registry.Revision);
    }

    [Fact]
    public void AddPage_ReturnsExistingPage_ForSameModuleAndTitle()
    {
        var registry = new RhOverlayRegistry();
        var first = registry.AddPage("a", "Sounds").Section("One");

        Assert.Same(first, registry.AddPage("a", "Sounds", 5));
        Assert.NotSame(first, registry.AddPage("b", "Sounds"));
        Assert.Equal(2, registry.Pages.Count);
        Assert.Equal(2, registry.Revision);
        Assert.Throws<ArgumentException>(() => registry.AddPage("a", " "));
    }

    [Fact]
    public void Renderer_IsOptional_AndOnlyOneCanAttach()
    {
        var registry = new RhOverlayRegistry();
        registry.Toast("nobody is listening");
        Assert.False(registry.IsOpen);

        var renderer = new FakeRenderer { IsOpen = true };
        var attachment = registry.AttachRenderer(renderer);
        registry.Toast("hello");
        registry.Toast("  ");
        Assert.True(registry.IsOpen);
        Assert.Equal(new[] { "hello" }, renderer.Toasts);
        Assert.Throws<InvalidOperationException>(() => registry.AttachRenderer(new FakeRenderer()));

        attachment.Dispose();
        Assert.False(registry.IsOpen);
        registry.AttachRenderer(new FakeRenderer());
    }

    [Theory]
    [InlineData(0f, 10f, 2f, 4.9f, 4f)]
    [InlineData(0f, 10f, 2f, 5.1f, 6f)]
    [InlineData(1f, 10f, 4f, 100f, 10f)]
    [InlineData(-5f, 5f, 0f, -7f, -5f)]
    [InlineData(-5f, 5f, 0f, 1.234f, 1.234f)]
    [InlineData(2f, 5f, 1f, float.NaN, 2f)]
    public void Slider_SnapsToStepsAndRange(float min, float max, float step, float value, float expected)
    {
        var slider = new RhSlider("x", () => 0f, _ => { }, min, max, step, "0");
        Assert.Equal(expected, slider.Snap(value), 4);
    }

    [Fact]
    public void Slider_RejectsEmptyRange() =>
        Assert.Throws<ArgumentException>(() => new RhSlider("x", () => 0f, _ => { }, 1f, 1f, 0f, "0"));
}

public sealed class ModuleDispatcherTests
{
    private sealed class ListLogger : IRhLogger
    {
        public List<string> Lines { get; } = new();
        public void Info(string message) => Lines.Add(message);
        public void Warn(string message) => Lines.Add(message);
        public void Error(string message) => Lines.Add(message);
        public void Debug(string message) => Lines.Add(message);
    }

    private sealed class Healthy : OpenRhModule
    {
        public int Updates;
        public List<string> Scenes { get; } = new();
        public override void OnUpdate() => Updates++;
        public override void OnSceneLoaded(int buildIndex, string sceneName) => Scenes.Add($"+{buildIndex}{sceneName}");
        public override void OnSceneUnloaded(int buildIndex, string sceneName) => Scenes.Add($"-{buildIndex}{sceneName}");
    }

    private sealed class Broken : OpenRhModule
    {
        public int Updates;
        public int LateUpdates;

        public override void OnUpdate()
        {
            Updates++;
            throw new InvalidOperationException("boom");
        }

        public override void OnLateUpdate() => LateUpdates++;
    }

    // Shaped like a module built against API 0.1.0, with a method of its own that shares a new name.
    private sealed class OldModule : OpenRhModule
    {
        public int Calls;
        public void OnUpdate(int own) => Calls += own;
    }

    [Fact]
    public void FailingCallback_IsSwitchedOff_WithoutTouchingOthers()
    {
        var logger = new ListLogger();
        var dispatcher = new ModuleDispatcher(logger);
        var broken = new Broken();
        var healthy = new Healthy();
        dispatcher.Add("broken", broken);
        dispatcher.Add("healthy", healthy);

        for (var i = 0; i < 20; i++)
        {
            dispatcher.Update();
            dispatcher.LateUpdate();
        }

        Assert.Equal(5, broken.Updates);
        Assert.Equal(20, broken.LateUpdates);
        Assert.Equal(20, healthy.Updates);
        Assert.Equal(2, logger.Lines.Count);
        Assert.Contains("broken.OnUpdate", logger.Lines[0]);
        Assert.Contains("off until the game restarts", logger.Lines[1]);
    }

    [Fact]
    public void SceneCallbacks_ReceiveTheirArguments()
    {
        var dispatcher = new ModuleDispatcher(new ListLogger());
        var module = new Healthy();
        dispatcher.Add("m", module);
        dispatcher.SceneLoaded(3, "World");
        dispatcher.SceneUnloaded(3, "World");
        Assert.Equal(new[] { "+3World", "-3World" }, module.Scenes);
    }

    [Fact]
    public void ModulesWithoutTheCallbacks_AreNotCalled()
    {
        var dispatcher = new ModuleDispatcher(new ListLogger());
        var module = new OldModule();
        dispatcher.Add("old", module);
        dispatcher.Update();
        dispatcher.FixedUpdate();
        dispatcher.Gui();
        dispatcher.SceneLoaded(0, "Menu");
        Assert.Equal(0, module.Calls);
    }

    [Fact]
    public void PerFrameCallbacks_DoNotAllocate()
    {
        var dispatcher = new ModuleDispatcher(new ListLogger());
        dispatcher.Add("m", new Healthy());
        dispatcher.Update();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            dispatcher.Update();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public sealed class SettingTests
{
    private sealed class FakeStore : IRhSettingsStore
    {
        public Dictionary<string, object?> Values { get; } = new();
        public int Saves;

        public T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null)
        {
            if (!Values.TryGetValue(key, out var value))
            {
                Values[key] = value = defaultValue;
            }

            return (T)value!;
        }

        public void Set<T>(string moduleId, string key, T value) => Values[key] = value;
        public void Save(string moduleId) => Saves++;
    }

    [Fact]
    public void Setting_ReadsSavedValue_StoresChanges_AndRaisesChangedOnce()
    {
        var store = new FakeStore();
        store.Values["Volume"] = 0.4f;
        var setting = new RhSetting<float>(store, "m", "Volume", 1f, "How loud.");
        var seen = new List<float>();
        setting.Changed += seen.Add;

        Assert.Equal(0.4f, setting.Value);
        setting.Value = 0.4f;
        setting.Value = 0.7f;
        Assert.Equal(0.7f, store.Values["Volume"]);
        setting.Reset();

        Assert.Equal(1f, setting.Value);
        Assert.Equal(new[] { 0.7f, 1f }, seen);
        Assert.Equal(2, store.Saves);
    }

    [Fact]
    public void Debouncer_SavesOnce_AfterTheLastRequest()
    {
        long now = 0;
        var saved = new List<string>();
        var debouncer = new SaveDebouncer(saved.Add, nowMs: () => now);

        debouncer.Request("a");
        now = 900;
        debouncer.Request("a");
        now = 1500;
        debouncer.FlushDue();
        Assert.Empty(saved);

        now = 1900;
        debouncer.FlushDue();
        debouncer.FlushDue();
        Assert.Equal(new[] { "a" }, saved);
    }

    [Fact]
    public void Debouncer_FlushesEverythingOnQuit_EvenWhenOneSaveFails()
    {
        var saved = new List<string>();
        var debouncer = new SaveDebouncer(
            id =>
            {
                if (id == "bad")
                {
                    throw new IOException("disk full");
                }

                saved.Add(id);
            },
            nowMs: () => 0);

        debouncer.Request("bad");
        debouncer.Request("good");
        debouncer.Request("saved-already");
        debouncer.Forget("saved-already");
        debouncer.FlushAll();
        debouncer.FlushAll();
        Assert.Equal(new[] { "good" }, saved);
    }
}
