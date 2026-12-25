using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppWotW.Mods;
using OpenRH.API.Diagnostics;
using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Game;

/// <summary>
/// Plays other sounds instead of the game's, through the same door as the game's weapon mods:
/// SoundPackModRegistry.SetExtra. The game then swaps the clips everywhere, two milliseconds per frame,
/// again after each scene load, and puts the originals back when the list changes. Its own sound packs win.
/// </summary>
internal sealed class SoundReplacer
{
    private const string Owner = "openrh.sounds";

    // Longer than a horn or a voice line, so a sound that is still playing can finish.
    private const double KeepUnusedSeconds = 90;

    private readonly IRhLogger _logger;
    private readonly SoundLoader _loader;
    private readonly Dictionary<SoundLoader.Version, double> _unusedSince = new();
    private Dictionary<string, SoundLoader.Version> _wanted = new(StringComparer.Ordinal);
    private Dictionary<string, IntPtr> _applied = new(StringComparer.Ordinal);
    private SoundLoader.Version? _preview;
    private bool _previewPending;
    private AudioSource? _speaker;
    private bool _dirty;
    private double _nextCleanup;

    public SoundReplacer(IRhLogger logger)
    {
        _logger = logger;
        _loader = new SoundLoader(logger);
    }

    private static double Now => Environment.TickCount64 / 1000.0;

    /// <summary>How many sounds still have to be loaded before a change can be heard.</summary>
    public int Remaining => _loader.Remaining;

    public void Set(IReadOnlyDictionary<string, SoundSource> replacements, bool retryFailed = false)
    {
        if (retryFailed)
        {
            _loader.RetryFailed();
        }

        var versions = new Dictionary<SoundSource, SoundLoader.Version>();
        foreach (var source in replacements.Values)
        {
            versions.TryAdd(source, SoundLoader.Version.Of(source));
        }

        _wanted = replacements.ToDictionary(r => r.Key, r => versions[r.Value], StringComparer.Ordinal);
        _loader.ForgetWaiting();
        foreach (var version in versions.Values)
        {
            _loader.Request(version);
        }

        if (_previewPending && _preview is { } preview)
        {
            _loader.Request(preview, first: true);
        }

        _dirty = true;
    }

    /// <summary>Why the file cannot be used, or null.</summary>
    public string? ErrorOf(SoundSource source) => _loader.ErrorOf(SoundLoader.Version.Of(source));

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

        if (Now >= _nextCleanup)
        {
            _nextCleanup = Now + 10;
            UnloadUnused();
        }
    }

    public bool IsPlaying(string path) =>
        _preview?.Path == path && (_previewPending || (_speaker != null && _speaker.isPlaying));

    public void Play(SoundSource source)
    {
        Stop();
        var version = SoundLoader.Version.Of(source);
        (_preview, _previewPending) = (version, true);
        _loader.Request(version, first: true);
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Apply()
    {
        var clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        foreach (var (name, version) in _wanted)
        {
            if (_loader.Get(version) is { } clip)
            {
                clips[name] = clip;
            }
        }

        // Handing over a list makes the game look through all of its objects again.
        if (clips.Count == _applied.Count && clips.All(c => _applied.TryGetValue(c.Key, out var old) && old == c.Value.Pointer))
        {
            return;
        }

        var map = new Il2CppSystem.Collections.Generic.Dictionary<string, AudioClip>();
        foreach (var (name, clip) in clips)
        {
            map[name] = clip;
        }

        SoundPackModRegistry.SetExtra(Owner, map);
        _applied = clips.ToDictionary(c => c.Key, c => c.Value.Pointer, StringComparer.Ordinal);
        _logger.Info(clips.Count == 0 ? "Sounds: the game's own." : $"Sounds: {clips.Count} game sounds are replaced.");
    }

    private void UnloadUnused()
    {
        var used = _wanted.Values.ToHashSet();
        if (_preview is { } preview)
        {
            used.Add(preview);
        }

        foreach (var version in _loader.Loaded.ToArray())
        {
            if (used.Contains(version) || _dirty)
            {
                _unusedSince.Remove(version);
            }
            else if (!_unusedSince.TryGetValue(version, out var since))
            {
                _unusedSince[version] = Now;
            }
            else if (Now - since > KeepUnusedSeconds)
            {
                _unusedSince.Remove(version);
                _loader.Unload(version);
            }
        }
    }

    private void PlayPendingPreview()
    {
        if (!_previewPending || _preview is not { } version)
        {
            return;
        }

        if (_loader.ErrorOf(version) is not null)
        {
            Stop();
        }
        else if (_loader.Get(version) is { } clip)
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

/// <summary>The names of the sounds the game has loaded at this moment, those of mods included.</summary>
internal static class LoadedSounds
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static HashSet<string> Names()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()))
        {
            // Our own clips have the names of the files.
            if (item != null && item.hideFlags != HideFlags.HideAndDontSave)
            {
                names.Add(item.name);
            }
        }

        return names;
    }
}
