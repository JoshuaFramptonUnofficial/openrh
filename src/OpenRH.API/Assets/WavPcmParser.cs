using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace OpenRH.API.Assets;

/// <summary>A decoded sound.</summary>
/// <param name="Channels">1 for mono, 2 for stereo.</param>
/// <param name="SampleRate">Samples a second, such as 48000.</param>
/// <param name="Samples">The values from -1 to 1. With two channels: left, right, left, right.</param>
public sealed record WavPcmData(int Channels, int SampleRate, float[] Samples)
{
    /// <summary>Samples for each channel.</summary>
    public int SampleFrames => Channels > 0 ? Samples.Length / Channels : 0;
}

/// <summary>
/// Dependency-free RIFF WAV decoder (PCM 8, 16, 24 and 32 bit, and 32-bit float) so OpenRH
/// modules can create Unity AudioClips at runtime without needing a matching Unity Editor.
/// </summary>
public static class WavPcmParser
{
    private const int Pcm = 1;
    private const int IeeeFloat = 3;
    private const int Extensible = 0xFFFE;

    /// <summary>Reads a WAV file.</summary>
    public static WavPcmData ParseFile(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }

    /// <summary>Reads a WAV from memory. Throws <see cref="InvalidDataException"/> when it is not one, or has a format it does not know.</summary>
    public static WavPcmData Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 44)
        {
            throw new InvalidDataException("WAV data too short.");
        }

        if (!data.StartsWith("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("Not a valid RIFF/WAVE file.");
        }

        int format = 0;
        int channels = 0;
        int sampleRate = 0;
        int bits = 0;
        ReadOnlySpan<byte> pcm = default;
        bool hasData = false;

        int offset = 12;
        while (offset + 8 <= data.Length && !hasData)
        {
            var id = data.Slice(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4, 4));
            offset += 8;

            // Programs that write a WAV as a stream leave the size of the last chunk at 0xFFFFFFFF.
            var length = (int)Math.Min(size, (uint)(data.Length - offset));
            var chunk = data.Slice(offset, length);
            if (id.SequenceEqual("fmt "u8) && length >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                if (format == Extensible && length >= 26)
                {
                    format = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);
                }
            }
            else if (id.SequenceEqual("data"u8))
            {
                pcm = chunk;
                hasData = true;
            }

            offset = (int)Math.Min((long)offset + length + (length & 1), data.Length); // RIFF word alignment
        }

        if (!hasData || channels == 0 || sampleRate <= 0)
        {
            throw new InvalidDataException("WAV missing required fmt or data chunks.");
        }

        var samples = (format, bits) switch
        {
            (Pcm, 8) => From8(pcm),
            (Pcm, 16) => From16(pcm),
            (Pcm, 24) => From24(pcm),
            (Pcm, 32) => From32(pcm),
            (IeeeFloat, 32) => MemoryMarshal.Cast<byte, float>(pcm[..(pcm.Length & ~3)]).ToArray(),
            _ => throw new InvalidDataException($"Unsupported WAV format={format}, bitsPerSample={bits}.")
        };

        return new WavPcmData(channels, sampleRate, samples);
    }

    private static float[] From8(ReadOnlySpan<byte> pcm)
    {
        var samples = new float[pcm.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (pcm[i] - 128) / 128f;
        }

        return samples;
    }

    private static float[] From16(ReadOnlySpan<byte> pcm)
    {
        var values = MemoryMarshal.Cast<byte, short>(pcm[..(pcm.Length & ~1)]);
        var samples = new float[values.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = values[i] / 32768f;
        }

        return samples;
    }

    private static float[] From24(ReadOnlySpan<byte> pcm)
    {
        var samples = new float[pcm.Length / 3];
        for (int i = 0; i < samples.Length; i++)
        {
            int at = i * 3;
            samples[i] = ((pcm[at + 2] << 24) | (pcm[at + 1] << 16) | (pcm[at] << 8)) / 2147483648f;
        }

        return samples;
    }

    private static float[] From32(ReadOnlySpan<byte> pcm)
    {
        var values = MemoryMarshal.Cast<byte, int>(pcm[..(pcm.Length & ~3)]);
        var samples = new float[values.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = values[i] / 2147483648f;
        }

        return samples;
    }
}
