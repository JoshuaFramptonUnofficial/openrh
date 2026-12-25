using System.Reflection;
using OpenRH.API;
using OpenRH.API.Assets;
using OpenRH.API.Events;
using OpenRH.API.Game;
using OpenRH.API.Patching;
using Xunit;

namespace OpenRH.Tests;

public sealed class SafePatchCoordinatorTests
{
    private sealed class FakeTarget
    {
        public bool UsesLegacy2005CloseHornRoute() => true;
        public void SoundOrder(int order) { }
        public void SoundOrder(int order, bool distant) { }
    }

    private static class SamplePatchHolder
    {
        public static bool Prefix() => true;
    }

    [RhSafePatch("attr.patch.ok", nameof(FakeTarget), nameof(FakeTarget.UsesLegacy2005CloseHornRoute), 27615308)]
    private static class AttributePatchHolder
    {
        public static void Postfix() { }
    }

    private sealed class MockPatchEngine : ISafePatchEngine
    {
        public Dictionary<string, Type> Types { get; } = new(StringComparer.Ordinal);
        public List<(string Id, MethodBase Target)> Applied { get; } = new();
        public Exception? ThrowOnApply { get; set; }

        public Type? ResolveType(string targetTypeName) =>
            Types.TryGetValue(targetTypeName, out var t) ? t : null;

        public void ApplyPatch(
            string patchId,
            MethodBase target,
            MethodInfo? prefix,
            MethodInfo? postfix,
            MethodInfo? transpiler,
            MethodInfo? finalizer = null)
        {
            if (ThrowOnApply is not null)
            {
                throw ThrowOnApply;
            }

            Applied.Add((patchId, target));
        }
    }

    private static MethodInfo SamplePrefix =>
        typeof(SamplePatchHolder).GetMethod(nameof(SamplePatchHolder.Prefix), BindingFlags.Public | BindingFlags.Static)!;

    [Fact]
    public void Applies_WhenBuildAndSignatureMatch()
    {
        var engine = new MockPatchEngine();
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var coordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 27615308,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => false);

        var result = coordinator.Apply(new SafePatchDescriptor(
            Id: "05revive.ho2.close-horn",
            ModuleId: "05revive",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.UsesLegacy2005CloseHornRoute),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        Assert.Equal(PatchState.Applied, result.State);
        Assert.Single(engine.Applied);
        Assert.Contains("UsesLegacy2005CloseHornRoute()", result.ResolvedTarget);
    }

    [Fact]
    public void DisablesOnlyFailingPatch_WhenTypeOrMethodIsMissing()
    {
        var engine = new MockPatchEngine();
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var coordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 27615308,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => true);

        var missingType = coordinator.Apply(new SafePatchDescriptor(
            Id: "p.missing.type",
            ModuleId: "mod",
            TargetTypeName: "RemovedGameClass",
            TargetMethodName: "Run",
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        var missingMethod = coordinator.Apply(new SafePatchDescriptor(
            Id: "p.missing.method",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: "RenamedMethod",
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        Assert.Equal(PatchState.DisabledMissingType, missingType.State);
        Assert.Equal(PatchState.DisabledMissingMethod, missingMethod.State);
        Assert.Empty(engine.Applied);
    }

    [Fact]
    public void DisambiguatesOverloads_AndRejectsAmbiguousTargets()
    {
        var engine = new MockPatchEngine();
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var coordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 27615308,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => true);

        var ambiguous = coordinator.Apply(new SafePatchDescriptor(
            Id: "p.ambiguous",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.SoundOrder),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        var disambiguated = coordinator.Apply(new SafePatchDescriptor(
            Id: "p.exact",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.SoundOrder),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix,
            ParameterTypeNames: new[] { "Int32", "Boolean" }));

        Assert.Equal(PatchState.DisabledAmbiguousMethod, ambiguous.State);
        Assert.Equal(PatchState.Applied, disambiguated.State);
        Assert.Single(engine.Applied);
    }

    [Fact]
    public void RespectsKillSwitch_AndUncheckedBuildPolicy()
    {
        var engine = new MockPatchEngine();
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var strictCoordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 99999999,
            isDisabledByConfig: id => id == "p.killed",
            allowUncheckedBuilds: () => false);

        var killed = strictCoordinator.Apply(new SafePatchDescriptor(
            Id: "p.killed",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.UsesLegacy2005CloseHornRoute),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        var blockedBuild = strictCoordinator.Apply(new SafePatchDescriptor(
            Id: "p.unchecked",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.UsesLegacy2005CloseHornRoute),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        var permissiveCoordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 99999999,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => true);

        var allowedBuild = permissiveCoordinator.Apply(new SafePatchDescriptor(
            Id: "p.unchecked.ok",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.UsesLegacy2005CloseHornRoute),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        Assert.Equal(PatchState.DisabledByConfig, killed.State);
        Assert.Equal(PatchState.DisabledUncheckedBuild, blockedBuild.State);
        Assert.Equal(PatchState.AppliedUncheckedBuild, allowedBuild.State);
    }

    [Fact]
    public void RegisterAll_DiscoversRhSafePatchAttributes()
    {
        var engine = new MockPatchEngine();
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var coordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 27615308,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => true);

        var results = coordinator.RegisterAll("test.module", typeof(SafePatchCoordinatorTests).Assembly);

        var found = Assert.Single(results, r => r.Id == "attr.patch.ok");
        Assert.Equal(PatchState.Applied, found.State);
    }

    [Fact]
    public void IsolatesEngineExceptions()
    {
        var engine = new MockPatchEngine
        {
            ThrowOnApply = new InvalidOperationException("Detour failed")
        };
        engine.Types[nameof(FakeTarget)] = typeof(FakeTarget);

        var coordinator = new SafePatchCoordinator(
            engine,
            getSteamBuildId: () => 27615308,
            isDisabledByConfig: _ => false,
            allowUncheckedBuilds: () => true);

        var result = coordinator.Apply(new SafePatchDescriptor(
            Id: "p.boom",
            ModuleId: "mod",
            TargetTypeName: nameof(FakeTarget),
            TargetMethodName: nameof(FakeTarget.UsesLegacy2005CloseHornRoute),
            TestedBuilds: new long[] { 27615308 },
            Prefix: SamplePrefix));

        Assert.Equal(PatchState.DisabledError, result.State);
        Assert.Contains("Detour failed", result.Reason);
    }
}

public sealed class PatchSignatureTests
{
    private sealed class Target
    {
        private int _count = 0;
        public void IsEnabledOn(object tripod) => _count++;
        public static int Sum(int left, int right) => left + right;
    }

    private static class Patches
    {
        public static void WrongName(object go) { }
        public static void RightName(ref object tripod, object __instance, object __state) { }
        public static void ByIndex(object __0, object[] __args, int ____count) { }
        public static void BadIndex(object __1) { }
        public static void BadField(int ___missing) { }
        public static void Sum(ref int __result, int left, ref int __1) { }
        public static void WrongArgumentType(string left) { }
        public static void WrongResultType(string __result) { }
        public static void VoidResult(object __result) { }
        public static int Passthrough(int value, int right) => value;
    }

    private sealed class Engine : ISafePatchEngine
    {
        public int Applied { get; private set; }
        public Exception? ThrowOnApply { get; set; }

        public Type? ResolveType(string targetTypeName) => typeof(Target);

        public void ApplyPatch(
            string patchId,
            MethodBase target,
            MethodInfo? prefix,
            MethodInfo? postfix,
            MethodInfo? transpiler,
            MethodInfo? finalizer = null)
        {
            if (ThrowOnApply is not null)
            {
                throw ThrowOnApply;
            }

            Applied++;
        }
    }

    private static MethodInfo Patch(string name) => typeof(Patches).GetMethod(name)!;

    private static SafePatchResult Apply(Engine engine, string target, string postfix)
    {
        var coordinator = new SafePatchCoordinator(engine, () => 1, _ => false, () => false);
        return coordinator.Apply(new SafePatchDescriptor(
            "test", "test", nameof(Target), target, new long[] { 1 }, Postfix: Patch(postfix)));
    }

    [Fact]
    public void RejectsUnknownParameterName_BeforeCallingEngine()
    {
        var engine = new Engine();
        var result = Apply(engine, nameof(Target.IsEnabledOn), nameof(Patches.WrongName));

        Assert.Equal(PatchState.DisabledError, result.State);
        Assert.Contains("'go'", result.Reason);
        Assert.Contains("has parameters: tripod.", result.Reason);
        Assert.Equal(0, engine.Applied);
    }

    [Theory]
    [InlineData(nameof(Target.IsEnabledOn), nameof(Patches.RightName))]
    [InlineData(nameof(Target.IsEnabledOn), nameof(Patches.ByIndex))]
    [InlineData(nameof(Target.Sum), nameof(Patches.Sum))]
    [InlineData(nameof(Target.Sum), nameof(Patches.Passthrough))]
    public void AcceptsValidSignatures(string target, string postfix)
    {
        var result = Apply(new Engine(), target, postfix);

        Assert.Null(result.Reason);
        Assert.Equal(PatchState.Applied, result.State);
    }

    [Theory]
    [InlineData(nameof(Target.IsEnabledOn), nameof(Patches.BadIndex))]
    [InlineData(nameof(Target.IsEnabledOn), nameof(Patches.BadField))]
    [InlineData(nameof(Target.IsEnabledOn), nameof(Patches.VoidResult))]
    [InlineData(nameof(Target.Sum), nameof(Patches.WrongArgumentType))]
    [InlineData(nameof(Target.Sum), nameof(Patches.WrongResultType))]
    public void RejectsInvalidSignatures(string target, string postfix)
    {
        var result = Apply(new Engine(), target, postfix);

        Assert.Equal(PatchState.DisabledError, result.State);
        Assert.StartsWith("Patch signature mismatch:", result.Reason);
    }

    [Fact]
    public void EngineFailure_ReportsInnermostMessageOnOneLineAndCapped()
    {
        var engine = new Engine
        {
            ThrowOnApply = new InvalidOperationException(
                "IL Compile Error",
                new ArgumentException("first line\r\nsecond line " + new string('x', 2000)))
        };

        var result = Apply(engine, nameof(Target.IsEnabledOn), nameof(Patches.RightName));

        Assert.Contains("IL Compile Error -> ArgumentException: first line second line", result.Reason);
        Assert.DoesNotContain("\n", result.Reason);
        Assert.True(result.Reason!.Length < 600);
    }
}

public sealed class ParsersAndHelpersTests
{
    [Fact]
    public void SteamManifestParser_ExtractsBuildId()
    {
        const string sampleAcf = """
            "AppState"
            {
                "appid"     "5266200"
                "buildid"   "27615308"
                "TargetBuildID" "27615308"
            }
            """;

        Assert.Equal(27615308L, SteamManifestParser.TryParseBuildId(sampleAcf));
        Assert.Null(SteamManifestParser.TryParseBuildId(""));
    }

    [Fact]
    public void WotWProfileParser_ReadsRealRedHorizonFormatAndFallbacks()
    {
        const string realJson = """
            {
              "formatVersion": 1,
              "enabledTripodModId": "legacy05.module3-active-26369083",
              "enabledCreatureModIds": ["example.creature"],
              "enabledContentModIds": ["example.content"],
              "enabledLocalModIds": ["legacy05.module3-active-26369083-og"]
            }
            """;

        var ids = WotWProfileParser.ParseEnabledModIds(realJson);
        Assert.Contains("legacy05.module3-active-26369083", ids);
        Assert.Contains("example.creature", ids);
        Assert.Contains("example.content", ids);
        Assert.Contains("legacy05.module3-active-26369083-og", ids);
        Assert.Empty(WotWProfileParser.ParseEnabledModIds("{ invalid json"));
    }

    [Fact]
    public void EventBus_IsolatesSubscriberExceptions_AndSupportsUnsubscribe()
    {
        var errors = new List<string>();
        var bus = new RhEventBus(errors.Add);
        var received = 0;

        using var sub1 = bus.Subscribe<SceneLoadedEvent>(_ => throw new InvalidOperationException("bad mod"));
        var sub2 = bus.Subscribe<SceneLoadedEvent>(_ => received++);

        bus.Publish(new SceneLoadedEvent(1, "MainMenu"));
        Assert.Equal(1, received);
        Assert.Single(errors);

        sub2.Dispose();
        bus.Publish(new SceneLoadedEvent(2, "Gameplay"));
        Assert.Equal(1, received);
    }

    [Fact]
    public void SafeAssetPath_BlocksTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), "openrh-test-assets");
        var ok = SafeAssetPath.ResolveUnderRoot(root, "05revive", "audio/05sneak_walk.bundle");
        Assert.EndsWith(Path.Combine("05revive", "audio", "05sneak_walk.bundle"), ok);

        Assert.Throws<UnauthorizedAccessException>(() =>
            SafeAssetPath.ResolveUnderRoot(root, "05revive", "../../Windows/win.ini"));
        Assert.Throws<ArgumentException>(() =>
            SafeAssetPath.ResolveUnderRoot(root, "../escape", "file.bundle"));
    }

    [Fact]
    public void OpenRhVersion_ChecksMinimumRequirements()
    {
        Assert.True(OpenRhVersion.IsSatisfied("0.1.0", new Version(0, 1, 0)));
        Assert.True(OpenRhVersion.IsSatisfied("v0.1.0-beta.1", new Version(0, 2, 0)));
        Assert.False(OpenRhVersion.IsSatisfied("0.2.0", new Version(0, 1, 0)));
    }

    [Fact]
    public void FaultGuard_TripsAfterThreshold_AndStopsRunning()
    {
        string? trippedMsg = null;
        var guard = new OpenRH.API.Diagnostics.RhFaultGuard("audio", maxConsecutiveErrors: 2, msg => trippedMsg = msg);
        var ran = 0;

        Assert.False(guard.Run(() => { ran++; throw new InvalidOperationException("err 1"); }));
        Assert.False(guard.IsTripped);
        Assert.False(guard.Run(() => { ran++; throw new InvalidOperationException("err 2"); }));
        Assert.True(guard.IsTripped);
        Assert.Contains("audio", trippedMsg);

        // Once tripped, action is skipped cleanly.
        Assert.False(guard.Run(() => ran++));
        Assert.Equal(2, ran);
    }

    [Fact]
    public void WavPcmParser_Decodes16BitStereoWav()
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + 8);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((ushort)1); // PCM
            bw.Write((ushort)2); // stereo
            bw.Write(48000);
            bw.Write(48000 * 4);
            bw.Write((ushort)4);
            bw.Write((ushort)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(8);
            bw.Write((short)16384);
            bw.Write((short)-16384);
            bw.Write((short)0);
            bw.Write((short)32767);
        }

        var pcm = WavPcmParser.Parse(ms.ToArray());
        Assert.Equal(2, pcm.Channels);
        Assert.Equal(48000, pcm.SampleRate);
        Assert.Equal(2, pcm.SampleFrames);
        Assert.InRange(pcm.Samples[0], 0.49f, 0.51f);
        Assert.InRange(pcm.Samples[1], -0.51f, -0.49f);
    }
}
