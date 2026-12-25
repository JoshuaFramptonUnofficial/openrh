using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using OpenRH.API.Assets;
using OpenRH.API.Diagnostics;
using OpenRH.Overlay.Logic;
using OpenRH.Overlay.Logic.Audio;
using UnityEngine;

namespace OpenRH.Overlay.Game;

/// <summary>
/// Turns sound files into clips. Files are decoded on worker threads; the samples are handed to Unity in
/// slices, so even a long piece of music costs no visible hitch.
/// </summary>
internal sealed class SoundLoader
{
    private const int Workers = 2;
    private const int SliceValues = 240_000;
    private const int SlicesPerFrame = 3;
    private const long MaxTotalBytes = 1_000_000_000;

    private readonly IRhLogger _logger;
    private readonly Dictionary<Version, AudioClip> _clips = new();
    private readonly Dictionary<Version, string> _failed = new();
    private readonly List<Version> _waiting = new();

    // Until the result is taken, so decoded samples never pile up in memory.
    private readonly HashSet<Version> _decoding = new();
    private readonly ConcurrentQueue<Decoded> _decoded = new();
    private Il2CppStructArray<float>? _slice;
    private Upload? _upload;
    private long _bytes;

    public SoundLoader(IRhLogger logger) => _logger = logger;

    /// <summary>One state of a file: a changed file is a new version.</summary>
    internal readonly record struct Version(string Path, float GainDb, long Changed, long Size)
    {
        public static Version Of(SoundSource source)
        {
            var info = new FileInfo(source.Path);
            return new Version(source.Path, source.GainDb, info.Exists ? info.LastWriteTimeUtc.Ticks : 0, info.Exists ? info.Length : 0);
        }
    }

    private sealed record Decoded(Version Version, WavPcmData? Data, string? Error);

    private sealed class Upload
    {
        public Upload(Version version, WavPcmData data, AudioClip clip) => (Version, Data, Clip) = (version, data, clip);
        public Version Version { get; }
        public WavPcmData Data { get; }
        public AudioClip Clip { get; }
        public int Done { get; set; }
    }

    public int Remaining => _waiting.Count + _decoding.Count + (_upload is null ? 0 : 1);

    public AudioClip? Get(Version version) => _clips.TryGetValue(version, out var clip) && clip != null ? clip : null;

    public string? ErrorOf(Version version) => _failed.GetValueOrDefault(version);

    public void Request(Version version, bool first = false)
    {
        if (Get(version) is not null || _failed.ContainsKey(version) || _decoding.Contains(version) || _upload?.Version == version)
        {
            return;
        }

        _waiting.Remove(version);
        _waiting.Insert(first ? 0 : _waiting.Count, version);
    }

    public void ForgetWaiting() => _waiting.Clear();

    public void RetryFailed() => _failed.Clear();

    public void Unload(Version version)
    {
        if (_clips.Remove(version, out var clip) && clip != null)
        {
            _bytes -= BytesOf(clip.samples, clip.channels);
            UnityEngine.Object.Destroy(clip);
        }
    }

    public IEnumerable<Version> Loaded => _clips.Keys;

    /// <summary>Call once per frame.</summary>
    public void Update()
    {
        while (_waiting.Count > 0 && _decoding.Count < Workers)
        {
            var next = _waiting[0];
            _waiting.RemoveAt(0);
            _decoding.Add(next);
            _ = Task.Run(() => _decoded.Enqueue(Decode(next)));
        }

        if (_upload is null && _decoded.TryDequeue(out var decoded))
        {
            _decoding.Remove(decoded.Version);
            Begin(decoded);
        }

        if (_upload is not null)
        {
            try
            {
                Continue(_upload);
            }
            catch (Exception ex)
            {
                var broken = _upload;
                _upload = null;
                UnityEngine.Object.Destroy(broken.Clip);
                Fail(broken.Version, "the game could not take it", ex.ToString());
            }
        }
    }

    private static Decoded Decode(Version version)
    {
        try
        {
            return new Decoded(version, AudioFile.Load(version.Path, version.GainDb), null);
        }
        catch (Exception ex)
        {
            return new Decoded(version, null, ex.Message);
        }
    }

    private void Begin(Decoded decoded)
    {
        if (decoded.Data is not { } data)
        {
            Fail(decoded.Version, decoded.Error ?? "unknown error");
            return;
        }

        if (_bytes + BytesOf(data.SampleFrames, data.Channels) > MaxTotalBytes)
        {
            Fail(decoded.Version, "too many sounds are on: together they would need more than 1 GB of memory");
            return;
        }

        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(decoded.Version.Path), data.SampleFrames, data.Channels, data.SampleRate, false);
        if (clip == null)
        {
            Fail(decoded.Version, "the game could not take it");
            return;
        }

        // The game unloads unused assets on every load and cannot see that this one is in use.
        clip.hideFlags = HideFlags.HideAndDontSave;
        _upload = new Upload(decoded.Version, data, clip);
    }

    private void Continue(Upload upload)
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
            _clips[upload.Version] = upload.Clip;
            _bytes += BytesOf(upload.Data.SampleFrames, channels);
            _upload = null;
            _slice = Remaining == 0 ? null : _slice;
        }
    }

    private void Fail(Version version, string reason, string? details = null)
    {
        _failed[version] = reason;
        _logger.Warn($"Sound '{Path.GetFileName(version.Path)}' cannot be used: {details ?? reason}");
    }

    private static long BytesOf(int frames, int channels) => (long)frames * channels * sizeof(float);
}
