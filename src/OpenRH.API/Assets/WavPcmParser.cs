using System.Buffers.Binary;
using System.Text;

namespace OpenRH.API.Assets;

public sealed record WavPcmData(int Channels, int SampleRate, float[] Samples)
{
    public int SampleFrames => Channels > 0 ? Samples.Length / Channels : 0;
}

/// <summary>
/// Dependency-free RIFF WAV decoder (PCM 16-bit, PCM 24-bit, IEEE Float 32-bit) so OpenRH
/// modules can create Unity AudioClips at runtime without needing a matching Unity Editor.
/// </summary>
public static class WavPcmParser
{
    public static WavPcmData ParseFile(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }

    public static WavPcmData Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 44)
        {
            throw new InvalidDataException("WAV data too short.");
        }

        if (Encoding.ASCII.GetString(data[..4]) != "RIFF" ||
            Encoding.ASCII.GetString(data.Slice(8, 4)) != "WAVE")
        {
            throw new InvalidDataException("Not a valid RIFF/WAVE file.");
        }

        ushort audioFormat = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        ReadOnlySpan<byte> pcmBytes = default;
        bool hasFmt = false;
        bool hasData = false;

        int offset = 12;
        while (offset + 8 <= data.Length)
        {
            var chunkId = Encoding.ASCII.GetString(data.Slice(offset, 4));
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 4, 4));
            offset += 8;

            if (chunkSize < 0 || offset + chunkSize > data.Length)
            {
                break;
            }

            if (chunkId == "fmt " && chunkSize >= 16)
            {
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 4, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 14, 2));
                hasFmt = true;
            }
            else if (chunkId == "data")
            {
                pcmBytes = data.Slice(offset, chunkSize);
                hasData = true;
            }

            offset += chunkSize + (chunkSize & 1); // RIFF word alignment
        }

        if (!hasFmt || !hasData || channels == 0 || sampleRate <= 0)
        {
            throw new InvalidDataException("WAV missing required fmt or data chunks.");
        }

        float[] floats;
        if (audioFormat == 1 && bitsPerSample == 16)
        {
            int count = pcmBytes.Length / 2;
            floats = new float[count];
            for (int i = 0; i < count; i++)
            {
                short s = BinaryPrimitives.ReadInt16LittleEndian(pcmBytes.Slice(i * 2, 2));
                floats[i] = s / 32768f;
            }
        }
        else if (audioFormat == 1 && bitsPerSample == 24)
        {
            int count = pcmBytes.Length / 3;
            floats = new float[count];
            for (int i = 0; i < count; i++)
            {
                int b0 = pcmBytes[i * 3];
                int b1 = pcmBytes[i * 3 + 1];
                int b2 = (sbyte)pcmBytes[i * 3 + 2];
                int val = (b2 << 16) | (b1 << 8) | b0;
                floats[i] = val / 8388608f;
            }
        }
        else if (audioFormat == 3 && bitsPerSample == 32)
        {
            int count = pcmBytes.Length / 4;
            floats = new float[count];
            for (int i = 0; i < count; i++)
            {
                floats[i] = BinaryPrimitives.ReadSingleLittleEndian(pcmBytes.Slice(i * 4, 4));
            }
        }
        else
        {
            throw new NotSupportedException($"Unsupported WAV format={audioFormat}, bitsPerSample={bitsPerSample}.");
        }

        return new WavPcmData(channels, sampleRate, floats);
    }
}
