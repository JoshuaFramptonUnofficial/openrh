using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using OpenRH.API.Assets;
using OpenRH.API.Diagnostics;
using OpenRH.API.Toolbox;
using OpenRH.Overlay.Logic.Audio;
using UnityEngine;
using Place = System.Numerics.Vector3;

namespace OpenRH.Game.Groups;

/// <summary>
/// Plays the sound files of mods. Files are decoded on worker threads and handed to Unity in slices.
/// Everything but the decoding happens on the main thread.
/// </summary>
internal sealed class SoundGroup : IRhSound
{
    private const int Workers = 2;
    private const int SliceValues = 240_000;
    private const int SlicesPerFrame = 3;
    private const long MaxClipBytes = 500_000_000;
    private const int MaxPlaying = 64;
    private const int MaxIdle = 16;

    private readonly IRhLogger _logger;
    private readonly List<Playing> _playing = new();
    private readonly Stack<AudioSource> _idle = new();

    private readonly Dictionary<FileVersion, LoadedClip> _clips = new();
    private readonly Dictionary<FileVersion, string> _failed = new();
    private readonly HashSet<FileVersion> _noRoomLogged = new();
    private readonly Queue<FileVersion> _waiting = new();

    // Waiting, being decoded or being uploaded.
    private readonly HashSet<FileVersion> _loading = new();
    private readonly ConcurrentQueue<Decoded> _decoded = new();

    // Counts until the result is taken, so decoded samples never pile up in memory.
    private int _decoding;
    private Upload? _upload;
    private Il2CppStructArray<float>? _slice;
    private long _bytes;
    private long _uses;

    public SoundGroup(IRhLogger logger) => _logger = logger;

    private readonly record struct FileVersion(string FullPath, long Written, long Length)
    {
        public string Name => Path.GetFileName(FullPath);
    }

    private sealed record Decoded(FileVersion File, WavPcmData? Data, string? Error, bool MayWorkLater = false);

    private sealed class LoadedClip
    {
        public LoadedClip(AudioClip clip, long bytes) => (Clip, Bytes) = (clip, bytes);
        public AudioClip Clip { get; }
        public long Bytes { get; }
        public long LastUse { get; set; }
    }

    private sealed class Upload
    {
        public Upload(FileVersion file, WavPcmData data, AudioClip clip) => (File, Data, Clip) = (file, data, clip);
        public FileVersion File { get; }
        public WavPcmData Data { get; }
        public AudioClip Clip { get; }
        public int Done { get; set; }
    }

    private sealed class Playing : IRhPlayingSound
    {
        private readonly SoundGroup _group;
        private float _volume;

        public Playing(SoundGroup group, FileVersion file, float volume, bool loop)
        {
            (_group, File, Loop) = (group, file, loop);
            _volume = CleanVolume(volume);
        }

        public FileVersion File { get; }
        public bool Loop { get; }

        /// <summary>Null for a sound that is heard everywhere.</summary>
        public float? Reach { get; init; }

        public Vector3 Place { get; set; }
        public bool Follows { get; set; }
        public UnityEngine.Object? Target { get; init; }
        public Transform? TargetTransform { get; init; }

        /// <summary>Only between start and end: afterwards the source belongs to another sound.</summary>
        public AudioSource? Source { get; set; }

        public bool Started { get; set; }
        public bool Paused { get; set; }
        public bool Ended { get; set; }

        public bool IsPlaying => !Ended;

        public float Volume
        {
            get => _volume;
            set
            {
                Ask.Do("change the volume of a sound", () =>
                {
                    _volume = CleanVolume(value);
                    if (Source != null)
                    {
                        Source.volume = _volume;
                    }

                    return RhResult.Done;
                });
            }
        }

        public void Stop() => Ask.Do("stop a sound", () =>
        {
            _group.End(this);
            return RhResult.Done;
        });
    }

    public string? Problem => null;

    public RhResult Prepare(string file) => Ask.Do("prepare a sound", () =>
    {
        if (Find(file, out var version) is { } problem)
        {
            return RhResult.Failed(problem);
        }

        if (ClipOf(version) is null)
        {
            Request(version);
        }

        return RhResult.Done;
    });

    public RhResult<IRhPlayingSound> Play(string file, float volume = 1f, bool loop = false) =>
        Ask.Do("play a sound", () => Add(file, version => new Playing(this, version, volume, loop)));

    public RhResult<IRhPlayingSound> PlayAt(string file, Place place, float reach = 60f, float volume = 1f, bool loop = false) =>
        !place.IsFinite() ? RhResult<IRhPlayingSound>.Failed("That is no place") : Ask.Do("play a sound at a place", () => Add(file, version => new Playing(this, version, volume, loop)
        {
            Reach = CleanReach(reach),
            Place = place.ToUnity()
        }));

    public RhResult<IRhPlayingSound> PlayOn(string file, object target, float reach = 60f, float volume = 1f, bool loop = false) => Ask.Do("play a sound on something", () =>
    {
        var thing = (target is RhThing known ? known.Component : target) as UnityEngine.Object;
        if (thing is not (GameObject or Component))
        {
            return RhResult<IRhPlayingSound>.Failed("A sound can only be played on something of the game");
        }

        if (thing == null)
        {
            return RhResult<IRhPlayingSound>.Failed("What the sound should be played on is gone");
        }

        return Add(file, version =>
        {
            var transform = thing is GameObject whole ? whole.transform : ((Component)thing).transform;
            return new Playing(this, version, volume, loop)
            {
                Reach = CleanReach(reach),
                Place = transform.position,
                Follows = true,
                Target = thing,
                TargetTransform = transform
            };
        });
    });

    /// <summary>Call once per frame.</summary>
    public void Frame()
    {
        LoadFiles();

        var pause = Time.timeScale <= 0f;
        for (var i = _playing.Count - 1; i >= 0; i--)
        {
            var sound = _playing[i];
            try
            {
                if (!Continue(sound, pause))
                {
                    End(sound);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn($"Sound '{sound.File.Name}' ended: {ex}");
                End(sound);
            }
        }
    }

    /// <summary>What was heard at a place has no place any more. Sounds that are heard everywhere go on.</summary>
    public void WorldLeft()
    {
        for (var i = _playing.Count - 1; i >= 0; i--)
        {
            if (_playing[i].Reach is not null)
            {
                End(_playing[i]);
            }
        }
    }

    private RhResult<IRhPlayingSound> Add(string file, Func<FileVersion, Playing> create)
    {
        if (Find(file, out var version) is { } problem)
        {
            return RhResult<IRhPlayingSound>.Failed(problem);
        }

        if (_playing.Count >= MaxPlaying)
        {
            return RhResult<IRhPlayingSound>.Failed("Too many sounds at once");
        }

        Playing? sound = null;
        try
        {
            sound = create(version);
            _playing.Add(sound);
            if (ClipOf(version) is not { } clip)
            {
                Request(version);
            }
            else if (Time.timeScale > 0f)
            {
                Start(sound, clip);
            }

            return RhResult<IRhPlayingSound>.Done(sound);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Sound '{version.Name}' could not be started: {ex}");
            if (sound is not null)
            {
                End(sound);
            }

            return RhResult<IRhPlayingSound>.Failed($"The game could not play the sound {version.Name}");
        }
    }

    /// <summary>Gives back what is wrong with the file, or null.</summary>
    private string? Find(string file, out FileVersion version)
    {
        version = default;
        var name = Path.GetFileName(file);
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return $"The sound {name} is not there";
            }

            version = new FileVersion(info.FullName, info.LastWriteTimeUtc.Ticks, info.Length);
        }
        catch (Exception)
        {
            return $"The sound {name} is not there";
        }

        if (!AudioFile.IsSupported(version.FullPath))
        {
            return $"The sound {name} cannot be played: use WAV, OGG or MP3";
        }

        return _failed.TryGetValue(version, out var reason) ? $"The sound {name} cannot be played: {reason}" : null;
    }

    /// <summary>False when the sound is over.</summary>
    private bool Continue(Playing sound, bool pause)
    {
        if (sound.Follows)
        {
            if (sound.Target == null || sound.TargetTransform == null)
            {
                if (sound.Loop)
                {
                    return false;
                }

                sound.Follows = false;
            }
            else
            {
                sound.Place = sound.TargetTransform.position;
            }
        }

        if (!sound.Started)
        {
            if (ClipOf(sound.File) is not { } clip)
            {
                Request(sound.File);
            }
            else if (!pause)
            {
                Start(sound, clip);
            }

            return true;
        }

        var source = sound.Source;
        if (source == null || source.clip == null)
        {
            return false;
        }

        if (sound.Follows)
        {
            source.transform.position = sound.Place;
        }

        if (pause != sound.Paused)
        {
            sound.Paused = pause;
            if (pause)
            {
                source.Pause();
            }
            else
            {
                source.UnPause();
            }

            return true;
        }

        // A paused source, or one behind a paused listener, may say that it is not playing.
        return pause || AudioListener.pause || source.isPlaying;
    }

    private void Start(Playing sound, AudioClip clip)
    {
        var source = Rent();
        sound.Source = source;
        sound.Started = true;

        source.clip = clip;
        source.loop = sound.Loop;
        source.volume = sound.Volume;
        source.transform.position = sound.Place;
        if (sound.Reach is { } reach)
        {
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = Math.Max(1f, reach * 0.05f);
            source.maxDistance = reach;
            source.dopplerLevel = 0f;
        }
        else
        {
            source.spatialBlend = 0f;
        }

        source.Play();
    }

    private void End(Playing sound)
    {
        if (sound.Ended)
        {
            return;
        }

        sound.Ended = true;
        _playing.Remove(sound);
        if (_clips.TryGetValue(sound.File, out var loaded))
        {
            loaded.LastUse = ++_uses;
        }

        var source = sound.Source;
        sound.Source = null;
        if (source != null)
        {
            Return(source);
        }
    }

    private void EndAll(FileVersion file)
    {
        for (var i = _playing.Count - 1; i >= 0; i--)
        {
            if (_playing[i].File == file)
            {
                End(_playing[i]);
            }
        }
    }

    private AudioSource Rent()
    {
        while (_idle.TryPop(out var idle))
        {
            if (idle != null)
            {
                return idle;
            }
        }

        // Hidden like this, a level change does not remove it.
        var holder = new GameObject("OpenRH sound") { hideFlags = HideFlags.HideAndDontSave };
        var source = holder.AddComponent<AudioSource>();
        source.playOnAwake = false;
        return source;
    }

    private void Return(AudioSource source)
    {
        source.Stop();
        source.clip = null;
        if (_idle.Count < MaxIdle)
        {
            _idle.Push(source);
        }
        else
        {
            UnityEngine.Object.Destroy(source.gameObject);
        }
    }

    /// <summary>The clip when it is ready. Asking counts as a use.</summary>
    private AudioClip? ClipOf(FileVersion file)
    {
        if (!_clips.TryGetValue(file, out var loaded))
        {
            return null;
        }

        if (loaded.Clip == null)
        {
            Unload(file);
            return null;
        }

        loaded.LastUse = ++_uses;
        return loaded.Clip;
    }

    private void Unload(FileVersion file)
    {
        if (_clips.Remove(file, out var loaded))
        {
            _bytes -= loaded.Bytes;
            if (loaded.Clip != null)
            {
                UnityEngine.Object.Destroy(loaded.Clip);
            }
        }
    }

    private void Request(FileVersion file)
    {
        if (_loading.Add(file))
        {
            _waiting.Enqueue(file);
        }
    }

    private void LoadFiles()
    {
        while (_decoding < Workers && _waiting.TryDequeue(out var next))
        {
            _decoding++;
            _ = Task.Run(() => _decoded.Enqueue(Decode(next)));
        }

        if (_upload is null && _decoded.TryDequeue(out var decoded))
        {
            _decoding--;
            try
            {
                BeginUpload(decoded);
            }
            catch (Exception ex)
            {
                Fail(decoded.File, "the game could not take it", ex.ToString());
            }
        }

        if (_upload is { } upload)
        {
            try
            {
                ContinueUpload(upload);
            }
            catch (Exception ex)
            {
                _upload = null;
                if (upload.Clip != null)
                {
                    UnityEngine.Object.Destroy(upload.Clip);
                }

                Fail(upload.File, "the game could not take it", ex.ToString());
            }
        }

        if (_loading.Count == 0)
        {
            _slice = null;
        }
    }

    private static Decoded Decode(FileVersion file)
    {
        try
        {
            return new Decoded(file, AudioFile.Load(file.FullPath, 0f), null);
        }
        catch (Exception ex)
        {
            // Another program can hold the file for a moment.
            return new Decoded(file, null, ex.Message, ex is IOException or UnauthorizedAccessException && ex is not InvalidDataException);
        }
    }

    private void BeginUpload(Decoded decoded)
    {
        if (decoded.Data is not { } data)
        {
            Fail(decoded.File, decoded.Error ?? "unknown error", mayWorkLater: decoded.MayWorkLater);
            return;
        }

        if (BytesOf(data) > MaxClipBytes)
        {
            Fail(decoded.File, "it is too long");
            return;
        }

        if (!MakeRoom(BytesOf(data)))
        {
            // Not a fault of the file: it may fit when other sounds have ended.
            _loading.Remove(decoded.File);
            if (_noRoomLogged.Add(decoded.File))
            {
                _logger.Warn($"Sound '{decoded.File.Name}' is not played: the sounds that are playing need all of the memory for sounds");
            }

            EndAll(decoded.File);
            return;
        }

        var clip = AudioClip.Create(decoded.File.Name, data.SampleFrames, data.Channels, data.SampleRate, false);
        if (clip == null)
        {
            Fail(decoded.File, "the game could not take it");
            return;
        }

        // The game unloads unused assets on every load and cannot see that this one is in use.
        clip.hideFlags = HideFlags.HideAndDontSave;
        _upload = new Upload(decoded.File, data, clip);
    }

    private void ContinueUpload(Upload upload)
    {
        var (samples, channels) = (upload.Data.Samples, upload.Data.Channels);
        var total = upload.Data.SampleFrames * channels;
        for (var i = 0; i < SlicesPerFrame && upload.Done < total; i++)
        {
            var count = Math.Min(SliceValues / channels * channels, total - upload.Done);
            if (_slice is null || _slice.Length != count)
            {
                _slice = new Il2CppStructArray<float>(count);
            }

            samples.AsSpan(upload.Done, count).CopyTo(_slice.AsSpan());
            if (!upload.Clip.SetData(_slice, upload.Done / channels))
            {
                throw new InvalidOperationException("SetData returned false.");
            }

            upload.Done += count;
        }

        if (upload.Done >= total)
        {
            var bytes = BytesOf(upload.Data);
            _clips[upload.File] = new LoadedClip(upload.Clip, bytes) { LastUse = ++_uses };
            _bytes += bytes;
            _loading.Remove(upload.File);
            _upload = null;
        }
    }

    /// <summary>Unloads what was used longest ago until that many bytes fit. False when the rest is in use.</summary>
    private bool MakeRoom(long bytes)
    {
        while (_bytes + bytes > MaxClipBytes)
        {
            FileVersion? oldest = null;
            var lastUse = long.MaxValue;
            foreach (var (file, loaded) in _clips)
            {
                if (loaded.LastUse < lastUse && !_playing.Exists(s => s.File == file))
                {
                    (oldest, lastUse) = (file, loaded.LastUse);
                }
            }

            if (oldest is not { } unused)
            {
                return false;
            }

            Unload(unused);
        }

        return true;
    }

    private void Fail(FileVersion file, string reason, string? details = null, bool mayWorkLater = false)
    {
        _loading.Remove(file);
        if (!mayWorkLater)
        {
            _failed[file] = reason;
        }

        _logger.Warn($"Sound '{file.Name}' cannot be played: {details ?? reason}");
        EndAll(file);
    }

    private static long BytesOf(WavPcmData data) => (long)data.SampleFrames * data.Channels * sizeof(float);

    private static float CleanVolume(float volume) => float.IsNaN(volume) ? 1f : Math.Clamp(volume, 0f, 1f);

    private static float CleanReach(float reach) => float.IsNaN(reach) ? 60f : Math.Clamp(reach, 1f, 5000f);
}
