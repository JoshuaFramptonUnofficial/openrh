using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppWotW.Mods;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;
using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Game;

/// <summary>Loads the sounds the player wants, hands them to the game, and plays them on the overlay's page.</summary>
internal sealed class SoundReplacer
{
    private const double KeepUnusedSeconds = 90;
    private const double OthersCheckSeconds = 1;

    // The game looks through its objects in small steps. What spawned meanwhile from a prefab that was not
    // done yet is found by a second look.
    private const double SecondLookSeconds = 10;

    private readonly IRhLogger _logger;
    private readonly RhFaultGuard _oneShots;
    private readonly SoundLoader _loader;
    private readonly SwappedSounds _game = new();
    private readonly SoundLedger<AudioClip> _ledger;
    private readonly Dictionary<SoundCopy, double> _unusedSince = new();
    private Dictionary<string, SoundCopy> _wanted = new(StringComparer.Ordinal);
    private SoundVersion? _preview;
    private bool _previewPending;
    private AudioSource? _speaker;
    private bool _dirty;
    private double _nextCleanup;
    private double _nextOthersCheck;
    private double _secondLook = double.PositiveInfinity;

    public SoundReplacer(IRhLogger logger)
    {
        _logger = logger;
        _loader = new SoundLoader(logger);
        _ledger = new SoundLedger<AudioClip>(_game);
        _oneShots = new RhFaultGuard("one-off sounds", onTrip: logger.Error);
        Active = this;
    }

    /// <summary>For the patch below.</summary>
    public static SoundReplacer? Active { get; private set; }

    private static double Now => Environment.TickCount64 / 1000.0;

    /// <summary>How many sounds still have to be loaded before a change can be heard.</summary>
    public int Remaining => _loader.Remaining;

    public void Set(IReadOnlyDictionary<string, SoundSource> replacements, bool retryFailed = false)
    {
        if (retryFailed)
        {
            _loader.RetryFailed();
        }

        _wanted = SoundCopy.For(replacements, SoundVersion.Of);
        _loader.ForgetWaiting();
        foreach (var copy in _wanted.Values)
        {
            _loader.Request(copy);
        }

        if (_previewPending && _preview is { } preview)
        {
            RequestPreview(preview);
        }

        _dirty = true;
    }

    /// <summary>Why the file cannot be used, or null.</summary>
    public string? ErrorOf(SoundSource source) => _loader.ErrorOf(SoundVersion.Of(source));

    /// <summary>Call once per frame.</summary>
    public void Update()
    {
        _loader.Update();
        PlayPendingPreview();
        if (_dirty && _loader.Remaining == 0)
        {
            // Only then: a failure has to repeat, or the fault guard would never report it.
            Apply();
            _dirty = false;
        }

        if (Now >= _secondLook)
        {
            _secondLook = double.PositiveInfinity;
            _game.LookAgain();
        }

        if (Now >= _nextOthersCheck)
        {
            _nextOthersCheck = Now + OthersCheckSeconds;
            if (_game.OthersChanged())
            {
                _ledger.Correct();
            }
        }

        if (Now >= _nextCleanup)
        {
            _nextCleanup = Now + 10;
            UnloadUnused();
        }
    }

    /// <summary>What to play when the game is about to play this clip once.</summary>
    public AudioClip OneShot(AudioSource source, AudioClip clip)
    {
        // The preview plays exactly the file the player picked, also one that is not in use.
        if (!_ledger.HasGiven || _oneShots.IsTripped || clip == null || (_speaker != null && source.Pointer == _speaker.Pointer))
        {
            return clip!;
        }

        var result = clip;
        _oneShots.Run(() => result = SwappedSounds.Resolve(clip));
        return result;
    }

    public bool IsPlaying(string path) =>
        _preview?.Path == path && (_previewPending || (_speaker != null && _speaker.isPlaying));

    public void Play(SoundSource source)
    {
        Stop();
        var version = SoundVersion.Of(source);
        (_preview, _previewPending) = (version, true);
        RequestPreview(version);
    }

    public void Stop()
    {
        _previewPending = false;
        _preview = null;
        if (_speaker != null)
        {
            _speaker.Stop();
        }
    }

    private void Apply()
    {
        if (_ledger.Switch(_wanted, _loader.Get))
        {
            _secondLook = Now + SecondLookSeconds;
            _logger.Info(_ledger.Count == 0 ? "Sounds: the game's own." : $"Sounds: {_ledger.Count} game sounds are replaced.");
        }
    }

    private void UnloadUnused()
    {
        foreach (var copy in _loader.Loaded.ToArray())
        {
            if (!_ledger.MayUnload(copy) || copy.File == _preview || _dirty || _wanted.ContainsValue(copy))
            {
                _unusedSince.Remove(copy);
            }
            else if (!_unusedSince.TryGetValue(copy, out var since))
            {
                _unusedSince[copy] = Now;
            }
            else if (Now - since > KeepUnusedSeconds)
            {
                _unusedSince.Remove(copy);
                _loader.Unload(copy);
            }
        }
    }

    private void RequestPreview(SoundVersion file)
    {
        if (_loader.Get(file) is null)
        {
            _loader.Request(new SoundCopy(file, string.Empty), first: true);
        }
    }

    private void PlayPendingPreview()
    {
        if (!_previewPending || _preview is not { } file)
        {
            return;
        }

        if (_loader.ErrorOf(file) is not null)
        {
            Stop();
        }
        else if (_loader.Get(file) is { } clip)
        {
            _previewPending = false;

            // As a one-shot: a clip that sits in the source would itself be replaced by the game.
            Speaker().PlayOneShot(clip);
        }
    }

    private AudioSource Speaker()
    {
        if (_speaker == null)
        {
            var holder = new GameObject("OpenRH sound preview") { hideFlags = HideFlags.HideAndDontSave };
            _speaker = holder.AddComponent(Il2CppType.Of<AudioSource>()).Cast<AudioSource>();
            _speaker.playOnAwake = false;
            _speaker.spatialBlend = 0f;
            _speaker.ignoreListenerPause = true;
        }

        return _speaker;
    }
}

/// <summary>
/// The game's own way to swap sounds, the one its weapon mods use: SoundPackModRegistry.SetExtra. The game puts
/// the lists of all mods together (its sound packs win), undoes the last list at once and applies the new one to
/// all loaded objects, two milliseconds per frame, and again after each scene load.
/// </summary>
internal sealed class SwappedSounds : ISoundGame<AudioClip>
{
    private const string Owner = "openrh.sounds";
    private IntPtr _list;

    public bool Same(AudioClip a, AudioClip b) => a.Pointer == b.Pointer;

    public void Rename(AudioClip clip, string name) => clip.name = name;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Replace(IReadOnlyDictionary<string, AudioClip> clips)
    {
        var map = new Il2CppSystem.Collections.Generic.Dictionary<string, AudioClip>();
        foreach (var (name, clip) in clips)
        {
            map[name] = clip;
        }

        var loops = PlayingLoops();
        SoundPackModRegistry.SetExtra(Owner, map);
        _list = CurrentList();

        // Undoing gives a source its old clip, which stops it, and the game does not start it again.
        foreach (var (source, clip) in loops)
        {
            if (!source.isPlaying && source.clip != null && source.clip.Pointer != clip)
            {
                source.Play();
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public AudioClip? Replacement(string clip)
    {
        var list = SoundSwap.map;
        return list is not null && list.ContainsKey(clip) && list[clip] is { } found && found != null ? found : null;
    }

    public IReadOnlyDictionary<string, AudioClip> Originals(IReadOnlyCollection<string> names)
    {
        var found = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in LoadedSounds.All())
        {
            var name = clip.name;
            if (names.Contains(name) && !found.TryAdd(name, clip))
            {
                shared.Add(name);
            }
        }

        foreach (var name in shared)
        {
            found.Remove(name);
        }

        return found;
    }

    /// <summary>The clip the game plays instead of this one; without a replacement the clip itself.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static AudioClip Resolve(AudioClip clip) => SoundSwap.Resolve(clip) is { } found && found != null ? found : clip;

    /// <summary>True once after another mod has changed its replacements.</summary>
    public bool OthersChanged()
    {
        var list = CurrentList();
        if (list == _list)
        {
            return false;
        }

        _list = list;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void LookAgain()
    {
        if (CurrentList() != IntPtr.Zero)
        {
            SoundSwap.SweepLoaded();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IntPtr CurrentList() => SoundSwap.map?.Pointer ?? IntPtr.Zero;

    private static List<(AudioSource Source, IntPtr Clip)> PlayingLoops()
    {
        var loops = new List<(AudioSource, IntPtr)>();
        foreach (var item in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioSource>()))
        {
            var source = item == null ? null : item.TryCast<AudioSource>();
            if (source != null && source.isPlaying && source.loop && source.clip != null)
            {
                loops.Add((source, source.clip.Pointer));
            }
        }

        return loops;
    }
}

/// <summary>
/// The game swaps clips only in fields that Unity saves. Some of its classes keep a copy in a private field, the
/// main menu for example its hover and click sound (WotWMainMenu.hoverClip and clickClip, taken from an old button
/// when the menu opens), and go on playing the old clip. Such copies are played as one-shots, so they are swapped here.
/// The method without a volume calls this one.
/// </summary>
[RhSafePatch("openrh.overlay.one-shot-sounds", "UnityEngine.AudioSource", "PlayOneShot", 27720280, 27748924,
    ParameterTypeNames = new[] { "AudioClip", "Single" },
    Description = "Plays replaced sounds also where the game keeps its own copy of the old one, as in the main menu.")]
internal static class OneShotPatch
{
    internal static void Prefix(AudioSource __instance, ref AudioClip clip)
    {
        if (SoundReplacer.Active is { } sounds)
        {
            clip = sounds.OneShot(__instance, clip);
        }
    }
}

/// <summary>The sounds the game has loaded at this moment, those of mods included.</summary>
internal static class LoadedSounds
{
    public static HashSet<string> Names() => All().Select(c => c.name).ToHashSet(StringComparer.Ordinal);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IEnumerable<AudioClip> All()
    {
        foreach (var item in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()))
        {
            // Our own clips and those other code mods have made at runtime are marked this way.
            if (item != null && item.hideFlags != HideFlags.HideAndDontSave)
            {
                yield return item.Cast<AudioClip>();
            }
        }
    }
}
