using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.Overlay.Logic;
using Xunit;

namespace OpenRH.Tests;

public sealed class OverlayLogicTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "openrh-overlay-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Touch(params string[] parts)
    {
        var path = Path.Combine(parts.Prepend(_root).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[] { 1 });
    }

    [Fact]
    public void ImageHeader_ReadsPngAndJpeg_AndRejectsOthers()
    {
        var png = new byte[24];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        (png[18], png[19], png[22], png[23]) = (0x0F, 0x00, 0x08, 0x70);
        Assert.True(ImageHeader.TryReadSize(png, out var width, out var height));
        Assert.Equal((3840, 2160), (width, height));

        // An APP0 segment, a Huffman table (0xC4, not a frame), then a progressive frame (0xC2).
        byte[] jpeg =
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 1, 2, 0xFF, 0xC4, 0x00, 0x03, 9,
            0xFF, 0xC2, 0x00, 0x11, 8, 0x04, 0x38, 0x07, 0x80, 3, 0, 0, 0
        };
        Assert.True(ImageHeader.TryReadSize(jpeg, out width, out height));
        Assert.Equal((1920, 1080), (width, height));

        Assert.False(ImageHeader.TryReadSize(jpeg.AsSpan(0, 15), out _, out _));
        Assert.False(ImageHeader.TryReadSize("GIF89a and more text here"u8, out _, out _));
        Assert.False(ImageHeader.TryReadSize(Array.Empty<byte>(), out _, out _));
    }

    [Fact]
    public void PictureLibrary_ListsOwnPicturesFirst_ThenThoseOfMods()
    {
        Touch("user", "OpenRH", "LoadingScreens", "b.PNG");
        Touch("user", "OpenRH", "LoadingScreens", "a.jpg");
        Touch("user", "OpenRH", "LoadingScreens", "notes.txt");
        Touch("assets", "some.mod", "LoadingScreens", "ship.jpeg");
        Touch("assets", "sounds.only", "Audio", "horn.wav");
        var library = new PictureLibrary(Path.Combine(_root, "user"), Path.Combine(_root, "assets"));
        library.Refresh();

        Assert.Equal(new[] { "own/a.jpg", "own/b.PNG", "some.mod/ship.jpeg" }, library.Files.Select(f => f.Key));
        Assert.Equal(new[] { "own", "some.mod" }, library.SetIds);
        Assert.Equal("ship", library.Find("SOME.MOD/ship.jpeg")?.Name);
        Assert.Null(library.Find("own/gone.png"));
    }

    [Fact]
    public void PictureLibrary_WorksWithoutAnyFolder()
    {
        var library = new PictureLibrary(Path.Combine(_root, "none"), Path.Combine(_root, "none"));
        library.Refresh();
        Assert.Empty(library.Files);
    }

    [Fact]
    public void RandomPicture_StaysTheSameDuringOneLoad_AndNeverRepeats()
    {
        var pool = Enumerable.Range(0, 3).Select(i => new PictureFile("own", $"{i}.png")).ToArray();
        var random = new RandomPicture(new Random(1));
        var first = random.For(100, 0, pool);
        Assert.NotNull(first);
        Assert.Same(first, random.For(100, 60, pool));

        var previous = first;
        for (var original = 101; original < 150; original++)
        {
            var next = random.For(original, 60, pool);
            Assert.NotEqual(previous, next);
            previous = next;
        }

        Assert.NotEqual(previous, random.For(149, 60 + RandomPicture.SameLoadSeconds, pool));
        Assert.Null(random.For(1, 0, Array.Empty<PictureFile>()));
        Assert.Same(pool[0], random.For(1, 0, pool.Take(1).ToArray()));
    }

    [Fact]
    public void Toasts_KeepTheNewestThree_AndExpire()
    {
        var toasts = new ToastQueue();
        foreach (var text in new[] { "a", "b", "c", "b", "d" })
        {
            toasts.Add(text, 0);
        }

        Assert.Equal(new[] { "c", "b", "d" }, Enumerable.Range(0, toasts.Count).Select(i => toasts[i]));
        toasts.Expire(ToastQueue.Seconds);
        Assert.Equal(0, toasts.Count);
    }

    [Fact]
    public void Search_NeedsEveryWord_InLabelHelpOrPageTitle()
    {
        var page = new RhOverlayRegistry().AddPage("m", "Sounds")
            .Section("Volume")
            .Slider("Horn", () => 1f, _ => { }, 0f, 1f, help: "How loud the tripod is.");
        var slider = page.Controls[1];
        Assert.True(ControlSearch.Matches(page, slider, "horn"));
        Assert.True(ControlSearch.Matches(page, slider, "sounds LOUD"));
        Assert.False(ControlSearch.Matches(page, slider, "horn screen"));
        Assert.False(ControlSearch.Matches(page, page.Controls[0], "volume"));
    }

    [Fact]
    public void PlainWords_DescribeEveryState()
    {
        SafePatchResult Patch(PatchState state) => new("id", "m", state, "T", "M", Array.Empty<long>(), Reason: "why");

        Assert.Equal("No mod changes the game's code.", PlainWords.PatchTotals(Array.Empty<SafePatchResult>()));
        Assert.Equal(
            "2 of 3 changes to the game are working. One of them was not tested with this game version.",
            PlainWords.PatchTotals(new[] { Patch(PatchState.Applied), Patch(PatchState.AppliedUncheckedBuild), Patch(PatchState.DisabledError) }));
        Assert.Contains("why", PlainWords.Patch(Patch(PatchState.DisabledError)));
        foreach (var state in Enum.GetValues<PatchState>().Where(PlainWords.IsProblem))
        {
            Assert.EndsWith(".", PlainWords.Patch(Patch(state)).Replace("why", "why."));
        }

        var module = new ModuleSummary("m", "Mod", "1.0", "Someone", "Error", "It broke.");
        Assert.Equal("By Someone. Failed to start. It broke.", PlainWords.ModuleDetail(module));
        Assert.Equal("By Someone. Running.", PlainWords.ModuleDetail(module with { Status = "Active", Note = null }));
    }
}

public sealed class OverlayPageTests
{
    [Fact]
    public void Page_CanBeRebuiltWhenShown()
    {
        var page = new RhOverlayRegistry().AddPage("m", "Options");
        var shown = 0;
        page.WhenShown(() => page.Clear().Text($"{++shown}"));
        page.NotifyShown();
        page.NotifyShown();
        Assert.Equal("2", Assert.IsType<RhText>(Assert.Single(page.Controls)).Text());
    }
}

public sealed class QuestionTests
{
    private sealed class Mods : IRhLoadedMods
    {
        public IReadOnlyList<ModuleSummary> Modules => Array.Empty<ModuleSummary>();
        public IReadOnlyList<string> LegacyMelonMods => Array.Empty<string>();
        public string RuntimeHost => string.Empty;
        public CrashSuspicion? Suspicion { get; init; }
        public IReadOnlyList<string> LeftOut { get; init; } = Array.Empty<string>();
        public List<(bool LeaveOff, bool AskAgain)> Answers { get; } = new();
        public void AnswerSuspicion(bool leaveOff, bool askAgain) => Answers.Add((leaveOff, askAgain));
    }

    [Fact]
    public void NothingHappened_NothingToAsk() => Assert.Null(Question.After(new Mods()));

    [Fact]
    public void Suspicion_NamesTheModsAndPassesTheAnswerOn()
    {
        var mods = new Mods { Suspicion = new CrashSuspicion(new[] { "a.b", "c.d" }, new[] { "Lamps", "Fog" }, new[] { "some.wotwmod" }) };
        var question = Question.After(mods)!;

        Assert.Contains("Lamps and Fog", question.Text);
        Assert.Contains("some.wotwmod", question.Note);
        foreach (var (_, chosen) in question.Answers)
        {
            chosen();
        }

        Assert.Equal(new[] { (true, true), (false, true), (false, false) }, mods.Answers);
    }

    [Fact]
    public void LeftOutMods_AreToldFirst()
    {
        var question = Question.After(new Mods { LeftOut = new[] { "Lamps" }, Suspicion = new CrashSuspicion(new[] { "c.d" }, new[] { "Fog" }, Array.Empty<string>()) })!;

        Assert.Contains("Lamps", question.Text);
        Assert.Single(question.Answers);
    }

    [Fact]
    public void ModuleDetail_TellsTimeAndNextStart()
    {
        var running = new ModuleSummary("a.b", "Lamps", "1.0.0", "Someone", "Active");
        Assert.Equal("By Someone. Running. Takes 0.13 ms of a frame, 2.5 ms at worst.", PlainWords.ModuleDetail(running, new ModuleTime(0.126, 2.5), true));
        Assert.Equal("By Someone. Running. Off from the next start of the game.", PlainWords.ModuleDetail(running, null, false));
        Assert.Equal("By Someone. Switched off. On again from the next start of the game.", PlainWords.ModuleDetail(running with { Status = "Disabled" }, null, true));
    }
}
