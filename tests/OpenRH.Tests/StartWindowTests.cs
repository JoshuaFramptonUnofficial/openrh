using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using OpenRH.Core.StartWindow;
using Xunit;

namespace OpenRH.Tests;

public sealed class WaitPlanTests
{
    private const long Start = 5_000;
    private readonly WaitPlan _plan = new(Start);

    [Fact]
    public void Opens_OnlyAfterAQuietTime_AndOnlyWithWorkForMods()
    {
        Assert.False(_plan.ShouldOpen(Start + WaitPlan.QuietMs - 1, hasWork: true));
        Assert.True(_plan.ShouldOpen(Start + WaitPlan.QuietMs, hasWork: true));
        Assert.False(_plan.ShouldOpen(Start + WaitPlan.QuietMs, hasWork: false));
    }

    [Fact]
    public void AFrame_StartsTheQuietTimeAgain()
    {
        _plan.Frame(Start + 1_500);
        Assert.False(_plan.ShouldOpen(Start + WaitPlan.QuietMs, hasWork: true));
        Assert.True(_plan.ShouldOpen(Start + 1_500 + WaitPlan.QuietMs, hasWork: true));
    }

    [Fact]
    public void TheFirstFrameOfTheFirstScene_MustBeFinished()
    {
        _plan.Frame(Start + 1);
        _plan.SceneLoaded();
        _plan.Frame(Start + 2);
        Assert.False(_plan.IsOver(Start + 20_000));

        _plan.Frame(Start + 20_001);
        Assert.True(_plan.IsOver(Start + 20_001));
        Assert.Equal("first frame", _plan.EndReason);
        Assert.False(_plan.ShouldOpen(Start + 90_000, hasWork: true));
    }

    [Fact]
    public void MoreScenes_DoNotStartTheCountAgain()
    {
        _plan.SceneLoaded();
        _plan.Frame(Start + 1);
        _plan.SceneLoaded();
        _plan.Frame(Start + 2);
        Assert.True(_plan.IsOver(Start + 2));
    }

    [Fact]
    public void ManyFrames_AreEnoughWithoutAScene()
    {
        for (var i = 0; i < 59; i++)
        {
            _plan.Frame(Start + i);
        }

        Assert.False(_plan.IsOver(Start + 59));
        _plan.Frame(Start + 60);
        Assert.True(_plan.IsOver(Start + 60));
    }

    [Fact]
    public void ClosingTheGame_AndTheTimeLimit_EndIt()
    {
        Assert.False(_plan.IsOver(Start + WaitPlan.LimitMs - 1));
        Assert.True(_plan.IsOver(Start + WaitPlan.LimitMs));
        Assert.Equal("time limit", _plan.EndReason);

        var other = new WaitPlan(Start);
        other.End("game closed");
        Assert.True(other.IsOver(Start));
    }
}

public sealed class WaitPlanBeforeTheModsTests
{
    private const long Start = 5_000;
    private readonly WaitPlan _plan = new(Start, preparing: true);

    [Fact]
    public void ARebuild_OpensItAtOnce_EvenWithoutMods()
    {
        Assert.True(_plan.ShouldOpen(Start, hasWork: false, rebuild: true));
        Assert.False(_plan.ShouldOpen(Start, hasWork: true));
        Assert.True(_plan.ShouldOpen(Start + WaitPlan.QuietMs, hasWork: true));
    }

    [Fact]
    public void AfterTheRebuild_OnlyTheModsCount()
    {
        _plan.ModsBegin(Start + 150_000);
        Assert.False(_plan.IsPreparing);
        Assert.False(_plan.ShouldOpen(Start + 150_000, hasWork: false, rebuild: true));
        Assert.True(_plan.ShouldOpen(Start + 150_000, hasWork: true, rebuild: true));
    }

    [Fact]
    public void TheModsGetTheirWholeTime_AfterALongRebuild()
    {
        var end = Start + WaitPlan.LimitMs + 60_000;
        Assert.False(_plan.IsOver(end));
        _plan.ModsBegin(end);
        Assert.False(_plan.IsOver(end + WaitPlan.LimitMs - 1));
        Assert.True(_plan.IsOver(end + WaitPlan.LimitMs));
        Assert.True(new WaitPlan(Start, preparing: true).IsOver(Start + WaitPlan.PrepareLimitMs));
    }

    [Fact]
    public void AGameThatRunsWithoutTheLoader_ClosesIt()
    {
        _plan.GameAnswers(Start, answers: true);
        _plan.GameAnswers(Start + 5_000, answers: false);
        _plan.GameAnswers(Start + 6_000, answers: true);
        _plan.GameAnswers(Start + 6_000 + WaitPlan.RunsWithoutUsMs - 1, answers: true);
        Assert.False(_plan.IsOver(Start + 20_000));
        _plan.GameAnswers(Start + 6_000 + WaitPlan.RunsWithoutUsMs, answers: true);
        Assert.Equal("the game runs without mods", _plan.EndReason);
    }

    [Fact]
    public void OnceTheModsLoad_AGameWindowThatAnswersIsNoReason()
    {
        _plan.ModsBegin(Start);
        _plan.GameAnswers(Start, answers: true);
        _plan.GameAnswers(Start + 60_000, answers: true);
        Assert.False(_plan.IsOver(Start + 60_000));
    }
}

public sealed class RebuildCheckTests : IDisposable
{
    private readonly string _game = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "openrh-rebuild-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void AFirstStart_AndAChangedGame_NeedARebuild()
    {
        Assert.False(RebuildCheck.IsNeeded(_game)); // No game here.

        File.WriteAllText(Path.Combine(_game, "GameAssembly.dll"), "one");
        Assert.True(RebuildCheck.IsNeeded(_game));

        // As in the package: a file without a hash.
        WriteConfig("UnityVersion = \"6000.7.0\"");
        Assert.True(RebuildCheck.IsNeeded(_game));

        var hash = Convert.ToHexString(SHA512.HashData(Encoding.ASCII.GetBytes("one")));
        WriteConfig($"GameAssemblyHash = \"{hash}\"");
        Assert.False(RebuildCheck.IsNeeded(_game));

        File.WriteAllText(Path.Combine(_game, "GameAssembly.dll"), "two");
        Assert.True(RebuildCheck.IsNeeded(_game));
    }

    private void WriteConfig(string line)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_game, "MelonLoader", "Dependencies", "Il2CppAssemblyGenerator")).FullName;
        File.WriteAllText(Path.Combine(folder, "Config.cfg"), $"[Il2CppAssemblyGenerator]\n{line}\n");
    }
}

public sealed class WaitTextTests
{
    [Fact]
    public void OnlyWaitsThatDoNotComeBack_SaySo()
    {
        const string once = "This only happens once";
        Assert.StartsWith(once, WaitText.Rebuilding.Explanation);
        Assert.StartsWith(once, WaitText.For(new UnpackProgress(1, 2)).Explanation);
        Assert.DoesNotContain("once", WaitText.For(null).Explanation);
    }

    [Fact]
    public void KnownSize_GivesARoundedDownPercentage()
    {
        var text = WaitText.For(new UnpackProgress(1_330_000_000, 3_085_687_308));
        Assert.Equal("43% (1.3 of 3.1 GB)", text.Progress);
        Assert.Equal(0.431, text.Fraction!.Value, 3);
        Assert.StartsWith("99%", WaitText.For(new UnpackProgress(999, 1_000)).Progress);
        Assert.Equal("50% (150 of 300 MB)", WaitText.For(new UnpackProgress(150_000_000, 300_000_000)).Progress);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(100L)]
    public void NoOrImpossibleSize_GivesNoPercentage(long? total)
    {
        var text = WaitText.For(new UnpackProgress(250_000_000, total));
        Assert.Null(text.Fraction);
        Assert.Equal("250 MB so far", text.Progress);
    }

    [Fact]
    public void LoadingAndUnpacking_SayDifferentThings()
    {
        var loading = WaitText.For(null);
        Assert.Null(loading.Fraction);
        Assert.Empty(loading.Progress);
        Assert.NotEqual(loading.Title, WaitText.For(new UnpackProgress(0, null)).Title);
        Assert.Equal("64 s since the start", WaitText.Elapsed(64_999));
    }
}

public sealed class UnpackWatchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "openrh-unpack-" + Guid.NewGuid().ToString("N"));
    private readonly string _mods;
    private readonly string _cache;

    public UnpackWatchTests()
    {
        _mods = Directory.CreateDirectory(Path.Combine(_root, "Mods")).FullName;
        _cache = Path.Combine(_root, "WotWMods", "PackageCache", "v1");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AFirstStart_IsSeenFromTheNewFolder_UntilItIsDone()
    {
        AddArchive("a.wotwmod", ("a.bundle", 100_000), ("mod.json", 10));
        var watch = new UnpackWatch(_mods, _cache);
        Assert.Null(watch.Look());

        var payload = BeginUnpacking("1");
        Assert.Equal(new UnpackProgress(0, null), watch.Look());

        Write(payload, "a.bundle", 40_000);
        Assert.Equal(new UnpackProgress(40_000, 100_010), watch.Look());

        Write(payload, "a.bundle", 100_000);
        Assert.Null(watch.Look()); // Only the small file is missing: the game is checking and loading.

        Write(payload, "mod.json", 10);
        Assert.Null(watch.Look());

        // The game gives the finished folder its lasting name.
        Directory.Move(payload, payload.Replace("extract-", "payload-"));
        Assert.Null(watch.Look());
    }

    [Fact]
    public void ALaterStart_IgnoresFoldersThatWereThere_AlsoUnfinishedOnes()
    {
        Write(Path.Combine(_cache, "hash-1", "payload-1"), "a.bundle", 100);
        Write(BeginUnpacking("2"), "a.bundle", 50);
        Assert.Null(new UnpackWatch(_mods, _cache).Look());
    }

    [Fact]
    public void AFileThatIsStillOpen_IsMeasuredAtItsPresentSize()
    {
        AddArchive("a.wotwmod", ("a.bundle", 100_000));
        var watch = new UnpackWatch(_mods, _cache);
        using var file = File.Create(Path.Combine(BeginUnpacking("1"), "a.bundle"));
        foreach (var written in new[] { 20_000, 60_000 })
        {
            file.Write(new byte[written - (int)file.Position]);
            file.Flush();
            Assert.Equal(new UnpackProgress(written, 100_000), watch.Look());
        }
    }

    [Fact]
    public void TheTotal_IsOnlyGiven_WhenOneArchiveFits()
    {
        AddArchive("a.wotwmod", ("same.bundle", 1_000), ("a.txt", 10));
        AddArchive("b.wotwmod", ("same.bundle", 2_000), ("folder/b.txt", 10));
        File.WriteAllText(Path.Combine(_mods, "broken.wotwmod"), "no archive");
        var watch = new UnpackWatch(_mods, _cache);
        var payload = BeginUnpacking("1");

        Write(payload, "same.bundle", 500);
        Assert.Equal(new UnpackProgress(500, null), watch.Look());

        Write(payload, Path.Combine("folder", "b.txt"), 10);
        Assert.Equal(new UnpackProgress(510, 2_010), watch.Look());

        Write(payload, "unknown.txt", 1);
        Assert.Equal(new UnpackProgress(511, null), watch.Look());
    }

    [Fact]
    public void MissingFolders_MeanNoMods()
    {
        var nowhere = Path.Combine(_root, "nowhere");
        Assert.Empty(UnpackWatch.InstalledArchives(nowhere));
        Assert.Null(new UnpackWatch(nowhere, nowhere).Look());
    }

    private void AddArchive(string name, params (string Path, int Size)[] files)
    {
        using var zip = ZipFile.Open(Path.Combine(_mods, name), ZipArchiveMode.Create);
        foreach (var (path, size) in files)
        {
            using var stream = zip.CreateEntry(path).Open();
            stream.Write(new byte[size]);
        }
    }

    private string BeginUnpacking(string id) => Directory.CreateDirectory(Path.Combine(_cache, "hash-" + id, "extract-" + id)).FullName;

    private static void Write(string folder, string path, int size)
    {
        var full = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, new byte[size]);
    }
}
