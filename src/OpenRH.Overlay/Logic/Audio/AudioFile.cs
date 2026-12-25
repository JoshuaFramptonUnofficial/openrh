using OpenRH.API.Assets;

namespace OpenRH.Overlay.Logic.Audio;

/// <summary>Reads WAV, OGG and MP3 files. Failures are an <see cref="InvalidDataException"/> with a reason for the player.</summary>
internal static class AudioFile
{
    public const long MaxFileBytes = 200_000_000;
    public const int MaxSeconds = 600;
    private const long MaxValues = 100_000_000;
    private const float LoudestPeak = 0.989f;

    public static bool IsSupported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".ogg" or ".mp3";

    /// <summary>Safe to call on any thread.</summary>
    public static WavPcmData Load(string path, float gainDb)
    {
        if (new FileInfo(path).Length > MaxFileBytes)
        {
            throw new InvalidDataException("the file is larger than 200 MB");
        }

        var data = Decode(path);
        CheckSize(data.Channels, data.SampleRate, data.SampleFrames);
        ApplyGain(data.Samples, gainDb);
        MakeSafe(data.Samples);
        return data;
    }

    private static WavPcmData Decode(string path)
    {
        try
        {
            // What the file is decides, not its name: renamed files are common.
            var bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan().StartsWith("OggS"u8))
            {
                return OggVorbisDecoder.Decode(bytes, CheckSize);
            }

            if (bytes.AsSpan().StartsWith("RIFF"u8))
            {
                return ParseWav(bytes);
            }

            return OperatingSystem.IsWindows()
                ? Mp3Decoder.Decode(path, CheckSize)
                : throw new InvalidDataException("it is not a WAV or OGG file");
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException or DivideByZeroException)
        {
            throw new InvalidDataException("the file is damaged", ex);
        }
    }

    private static WavPcmData ParseWav(byte[] bytes)
    {
        try
        {
            return WavPcmParser.Parse(bytes);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("this kind of WAV cannot be read; save it as a normal 16-bit WAV or as OGG", ex);
        }
    }

    private static void CheckSize(int channels, int sampleRate, long frames)
    {
        if (channels is < 1 or > 8 || sampleRate is < 4000 or > 192000)
        {
            throw new InvalidDataException($"{channels} channels at {sampleRate} Hz is not supported");
        }

        if (frames <= 0)
        {
            throw new InvalidDataException("there is no sound in it");
        }

        if (frames > (long)MaxSeconds * sampleRate)
        {
            throw new InvalidDataException($"it is longer than {MaxSeconds / 60} minutes");
        }

        if (frames * channels > MaxValues)
        {
            throw new InvalidDataException("it needs too much memory; use a lower sample rate or fewer channels");
        }
    }

    /// <summary>Makes the sound louder or quieter, but never so loud that it distorts.</summary>
    internal static void ApplyGain(float[] samples, float gainDb)
    {
        if (gainDb == 0f)
        {
            return;
        }

        var factor = MathF.Pow(10f, gainDb / 20f);
        if (gainDb > 0f)
        {
            var peak = 0f;
            foreach (var sample in samples)
            {
                peak = MathF.Max(peak, MathF.Abs(sample));
            }

            factor = peak == 0f ? 1f : MathF.Max(1f, MathF.Min(factor, LoudestPeak / peak));
        }

        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] *= factor;
        }
    }

    /// <summary>
    /// Damaged files can hold values that are not numbers, or enormous ones. One of those in the game's
    /// mixer can silence everything else.
    /// </summary>
    internal static void MakeSafe(float[] samples)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = float.IsNaN(samples[i]) ? 0f : Math.Clamp(samples[i], -1f, 1f);
        }
    }
}
