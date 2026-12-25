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
    private readonly Dictionary<SoundCopy, AudioClip> _clips = new();
    private readonly Dictionary<SoundVersion, string> _failed = new();
    private readonly List<SoundCopy> _waiting = new();

    // Until the result is taken, so decoded samples never pile up in memory.
    private readonly HashSet<SoundCopy> _decoding = new();
    private readonly ConcurrentQueue<Decoded> _decoded = new();
    private Il2CppStructArray<float>? _slice;
    private Upload? _upload;
    private long _bytes;

    public SoundLoader(IRhLogger logger) => _logger = logger;

    private sealed record Decoded(SoundCopy Copy, WavPcmData? Data, string? Error);

    private sealed class Upload
    {
        public Upload(SoundCopy copy, WavPcmData data, AudioClip clip) => (Copy, Data, Clip) = (copy, data, clip);
        public SoundCopy Copy { get; }
        public WavPcmData Data { get; }
        public AudioClip Clip { get; }
        public int Done { get; set; }
    }

    public int Remaining => _waiting.Count + _decoding.Count + (_upload is null ? 0 : 1);

    public AudioClip? Get(SoundCopy copy) => _clips.TryGetValue(copy, out var clip) && clip != null ? clip : null;

    /// <summary>The file in any of its copies.</summary>
    public AudioClip? Get(SoundVersion file) => _clips.FirstOrDefault(c => c.Key.File == file && c.Value != null).Value;

    public string? ErrorOf(SoundVersion file) => _failed.GetValueOrDefault(file);

    public void Request(SoundCopy copy, bool first = false)
    {
        if (Get(copy) is not null || _failed.ContainsKey(copy.File) || _decoding.Contains(copy) || _upload?.Copy == copy)
        {
            return;
        }

        _waiting.Remove(copy);
        _waiting.Insert(first ? 0 : _waiting.Count, copy);
    }

    public void ForgetWaiting() => _waiting.Clear();

    public void RetryFailed() => _failed.Clear();

    /// <summary>Only for a clip that nothing refers to.</summary>
    public void Unload(SoundCopy copy)
    {
        if (_clips.Remove(copy, out var clip) && clip != null)
        {
            _bytes -= BytesOf(clip.samples, clip.channels);
            UnityEngine.Object.Destroy(clip);
        }
    }

    public IEnumerable<SoundCopy> Loaded => _clips.Keys;

    /// <summary>Call once per frame.</summary>
    public void Update()
    {
        while (_waiting.Count > 0 && _decoding.Count < Workers)
        {
            var next = _waiting[0];
            _waiting.RemoveAt(0);
            if (_failed.ContainsKey(next.File))
            {
                continue;
            }

            _decoding.Add(next);
            _ = Task.Run(() => _decoded.Enqueue(Decode(next)));
        }

        if (_upload is null && _decoded.TryDequeue(out var decoded))
        {
            _decoding.Remove(decoded.Copy);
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
                Fail(broken.Copy.File, "the game could not take it", ex.ToString());
            }
        }
    }

    private static Decoded Decode(SoundCopy copy)
    {
        try
        {
            return new Decoded(copy, AudioFile.Load(copy.File.Path, copy.File.GainDb), null);
        }
        catch (Exception ex)
        {
            return new Decoded(copy, null, ex.Message);
        }
    }

    private void Begin(Decoded decoded)
    {
        if (decoded.Data is not { } data)
        {
            Fail(decoded.Copy.File, decoded.Error ?? "unknown error");
            return;
        }

        if (_bytes + BytesOf(data.SampleFrames, data.Channels) > MaxTotalBytes)
        {
            Fail(decoded.Copy.File, "the sounds of this session would need more than 1 GB of memory; turn some off and restart the game");
            return;
        }

        var clip = AudioClip.Create(decoded.Copy.FileName, data.SampleFrames, data.Channels, data.SampleRate, false);
        if (clip == null)
        {
            Fail(decoded.Copy.File, "the game could not take it");
            return;
        }

        // The game unloads unused assets on every load and cannot see that this one is in use.
        clip.hideFlags = HideFlags.HideAndDontSave;
        _upload = new Upload(decoded.Copy, data, clip);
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
            _clips[upload.Copy] = upload.Clip;
            _bytes += BytesOf(upload.Data.SampleFrames, channels);
            _upload = null;
            _slice = Remaining == 0 ? null : _slice;
        }
    }

    private void Fail(SoundVersion file, string reason, string? details = null)
    {
        _failed[file] = reason;
        _logger.Warn($"Sound '{Path.GetFileName(file.Path)}' cannot be used: {details ?? reason}");
    }

    private static long BytesOf(int frames, int channels) => (long)frames * channels * sizeof(float);
}
