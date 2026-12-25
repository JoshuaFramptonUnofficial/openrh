using System.Buffers.Binary;
using OpenRH.API.Assets;

namespace OpenRH.Overlay.Logic.Audio;

/// <summary>
/// Decodes an OGG Vorbis file to samples, written from the Vorbis I specification. The game's build of
/// Unity has no code to load OGG files at runtime, and this way no other library is needed.
/// </summary>
internal sealed class OggVorbisDecoder
{
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly int[] _blockSizes = new int[2];
    private readonly VorbisCodebook[] _codebooks;
    private readonly VorbisFloor[] _floors;
    private readonly VorbisResidue[] _residues;
    private readonly Mapping[] _mappings;
    private readonly (bool Long, int Mapping)[] _modes;
    private readonly InverseMdct[] _mdct;
    private readonly float[][] _slopes;
    private readonly float[][] _spectrum;
    private readonly float[][] _block;
    private readonly float[][] _previous;
    private readonly bool[] _silent;
    private int _previousSize;

    private sealed record Mapping((int Magnitude, int Angle)[] Couplings, int[] Mux, int[] Floors, int[] Residues);

    private OggVorbisDecoder(byte[] identification, byte[] setup)
    {
        var bits = new VorbisBits(identification, 7);
        if (bits.Read(32) != 0)
        {
            throw new InvalidDataException("this version of Vorbis is unknown");
        }

        _channels = (int)bits.Read(8);
        _sampleRate = (int)bits.Read(32);
        bits.Skip(96);
        _blockSizes[0] = 1 << (int)bits.Read(4);
        _blockSizes[1] = 1 << (int)bits.Read(4);
        if (_channels == 0 || _sampleRate <= 0 || _blockSizes[0] < 64 || _blockSizes[1] > 8192 || _blockSizes[0] > _blockSizes[1])
        {
            throw Damaged();
        }

        bits = new VorbisBits(setup, 7);
        _codebooks = ReadList(bits, 8, () => new VorbisCodebook(bits));
        ReadList(bits, 6, () => bits.Read(16));
        _floors = ReadList(bits, 6, () => new VorbisFloor(bits, _codebooks));
        _residues = ReadList(bits, 6, () => new VorbisResidue(bits, _codebooks));
        _mappings = ReadList(bits, 6, () => ReadMapping(bits));
        _modes = ReadList(bits, 6, () =>
        {
            var isLong = bits.ReadFlag();
            bits.Skip(32);
            return (isLong, Check((int)bits.Read(8), _mappings.Length));
        });
        if (!bits.ReadFlag() || bits.AtEnd)
        {
            throw Damaged();
        }

        _mdct = _blockSizes.Select(size => new InverseMdct(size)).ToArray();
        _slopes = _blockSizes.Select(size => Slope(size / 2)).ToArray();
        _spectrum = PerChannel(_blockSizes[1] / 2);
        _block = PerChannel(_blockSizes[1]);
        _previous = PerChannel(_blockSizes[1] / 2);
        _silent = new bool[_channels];
    }

    /// <summary>Throws <see cref="InvalidDataException"/> with a reason the player can read.</summary>
    public static WavPcmData Decode(byte[] file, Action<int, int, long>? checkSize = null)
    {
        using var packets = OggPackets.OfFirstVorbisStream(file, out var length, out var packetCount).GetEnumerator();
        var identification = Header(packets, 1);
        Header(packets, 3);
        var decoder = new OggVorbisDecoder(identification, Header(packets, 5));
        checkSize?.Invoke(decoder._channels, decoder._sampleRate, length);

        // A damaged length must not reserve more memory than the packets can fill.
        length = Math.Min(length, (long)packetCount * (decoder._blockSizes[1] / 2));
        var samples = new float[checked((int)(length * decoder._channels))];
        var at = 0;
        while (at < samples.Length && packets.MoveNext())
        {
            at += decoder.DecodePacket(packets.Current, samples.AsSpan(at));
        }

        if (at < samples.Length)
        {
            Array.Resize(ref samples, at);
        }

        return new WavPcmData(decoder._channels, decoder._sampleRate, samples);
    }

    /// <summary>Decodes one block and writes what is finished by it. Returns the number of values written.</summary>
    private int DecodePacket(byte[] packet, Span<float> output)
    {
        var bits = new VorbisBits(packet, 0);
        if (packet.Length == 0 || bits.ReadFlag())
        {
            return 0;
        }

        var mode = _modes[Check((int)bits.Read(VorbisBits.WidthOf(_modes.Length - 1)), _modes.Length)];
        var size = _blockSizes[mode.Long ? 1 : 0];
        if (mode.Long)
        {
            bits.Skip(2);
        }

        DecodeSpectrum(bits, _mappings[mode.Mapping], size);
        var written = Overlap(size, output);
        _previousSize = size;
        return written;
    }

    private void DecodeSpectrum(VorbisBits bits, Mapping mapping, int size)
    {
        var half = size / 2;
        var curves = new int[_channels][];
        for (var channel = 0; channel < _channels; channel++)
        {
            Array.Clear(_spectrum[channel], 0, half);
            curves[channel] = _floors[mapping.Floors[mapping.Mux[channel]]].Read(bits)!;
            _silent[channel] = curves[channel] is null;
        }

        foreach (var (magnitude, angle) in mapping.Couplings)
        {
            if (!_silent[magnitude] || !_silent[angle])
            {
                _silent[magnitude] = _silent[angle] = false;
            }
        }

        for (var submap = 0; submap < mapping.Residues.Length; submap++)
        {
            var channels = Enumerable.Range(0, _channels).Where(c => mapping.Mux[c] == submap).ToArray();
            _residues[mapping.Residues[submap]].Read(
                bits, channels.Select(c => _spectrum[c]).ToArray(), channels.Select(c => _silent[c]).ToArray(), half);
        }

        for (var i = mapping.Couplings.Length - 1; i >= 0; i--)
        {
            Decouple(_spectrum[mapping.Couplings[i].Magnitude], _spectrum[mapping.Couplings[i].Angle], half);
        }

        for (var channel = 0; channel < _channels; channel++)
        {
            if (curves[channel] is null)
            {
                Array.Clear(_spectrum[channel], 0, half);
            }
            else
            {
                _floors[mapping.Floors[mapping.Mux[channel]]].Apply(curves[channel], _spectrum[channel], half);
            }

            _mdct[size == _blockSizes[1] ? 1 : 0].Run(_spectrum[channel], _block[channel]);
        }
    }

    /// <summary>
    /// Adds the rising half of this block to the falling half of the one before. Finished samples run from
    /// the middle of the previous block to the middle of this one.
    /// </summary>
    private int Overlap(int size, Span<float> output)
    {
        var half = size / 2;
        var previousHalf = _previousSize / 2;
        var frames = _previousSize == 0 ? 0 : Math.Min((previousHalf + half) / 2, output.Length / _channels);
        var overlap = Math.Min(previousHalf, half);
        var slope = _slopes[overlap == _blockSizes[0] / 2 ? 0 : 1];
        var overlapStart = (previousHalf - overlap) / 2;
        var blockStart = (previousHalf - half) / 2;

        for (var channel = 0; channel < _channels; channel++)
        {
            var previous = _previous[channel];
            var block = _block[channel];
            for (var i = 0; i < frames; i++)
            {
                var step = i - overlapStart;
                float value;
                if (step < 0)
                {
                    value = previous[i];
                }
                else if (step >= overlap)
                {
                    value = block[i - blockStart];
                }
                else
                {
                    value = (previous[i] * slope[overlap - 1 - step]) + (block[i - blockStart] * slope[step]);
                }

                output[(i * _channels) + channel] = value;
            }

            Array.Copy(block, half, previous, 0, half);
        }

        return frames * _channels;
    }

    private static void Decouple(float[] magnitude, float[] angle, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (m, a) = (magnitude[i], angle[i]);
            if (m > 0f)
            {
                (magnitude[i], angle[i]) = a > 0f ? (m, m - a) : (m + a, m);
            }
            else
            {
                (magnitude[i], angle[i]) = a > 0f ? (m, m + a) : (m - a, m);
            }
        }
    }

    private Mapping ReadMapping(VorbisBits bits)
    {
        if (bits.Read(16) != 0)
        {
            throw Damaged();
        }

        var submaps = bits.ReadFlag() ? (int)bits.Read(4) + 1 : 1;
        var couplings = Array.Empty<(int, int)>();
        if (bits.ReadFlag())
        {
            var width = VorbisBits.WidthOf(_channels - 1);
            couplings = new (int, int)[bits.Read(8) + 1];
            for (var i = 0; i < couplings.Length; i++)
            {
                couplings[i] = (Check((int)bits.Read(width), _channels), Check((int)bits.Read(width), _channels));
            }
        }

        bits.Skip(2);
        var mux = new int[_channels];
        for (var i = 0; submaps > 1 && i < _channels; i++)
        {
            mux[i] = Check((int)bits.Read(4), submaps);
        }

        var (floors, residues) = (new int[submaps], new int[submaps]);
        for (var i = 0; i < submaps; i++)
        {
            bits.Skip(8);
            floors[i] = Check((int)bits.Read(8), _floors.Length);
            residues[i] = Check((int)bits.Read(8), _residues.Length);
        }

        return new Mapping(couplings, mux, floors, residues);
    }

    private static T[] ReadList<T>(VorbisBits bits, int countWidth, Func<T> read)
    {
        var items = new T[bits.Read(countWidth) + 1];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = read();
        }

        return items;
    }

    private static byte[] Header(IEnumerator<byte[]> packets, byte type)
    {
        if (!packets.MoveNext() || packets.Current.Length < 7 || packets.Current[0] != type)
        {
            throw Damaged();
        }

        return packets.Current;
    }

    private static float[] Slope(int length)
    {
        var slope = new float[length];
        for (var i = 0; i < length; i++)
        {
            var sine = Math.Sin((i + 0.5) / length * Math.PI / 2);
            slope[i] = (float)Math.Sin(Math.PI / 2 * sine * sine);
        }

        return slope;
    }

    private float[][] PerChannel(int length) => Enumerable.Range(0, _channels).Select(_ => new float[length]).ToArray();

    internal static int Check(int index, int count) => index < count ? index : throw Damaged();

    internal static InvalidDataException Damaged() => new("the file is damaged");
}

/// <summary>Splits an OGG file into the packets of its first Vorbis stream.</summary>
internal static class OggPackets
{
    private const int HeaderBytes = 27;

    public static IEnumerable<byte[]> OfFirstVorbisStream(byte[] file, out long length, out int packetCount)
    {
        var pages = Pages(file);
        if (pages.Count == 0)
        {
            throw new InvalidDataException("it is not an OGG file");
        }

        var first = pages.FindIndex(p => IsVorbisStart(file, p));
        if (first < 0)
        {
            throw new InvalidDataException("it is an OGG file, but not with Vorbis sound (Opus is not supported)");
        }

        pages = pages.FindAll(p => p.Serial == pages[first].Serial);
        length = Math.Max(0, pages.Max(p => p.Position));
        packetCount = pages.Sum(p => file.AsSpan(p.Start + HeaderBytes, p.Segments).ToArray().Count(size => size < 255));
        return Split(file, pages);
    }

    private sealed record Page(int Start, int Segments, int Body, int End, uint Serial, long Position);

    private static bool IsVorbisStart(byte[] file, Page page) =>
        file.AsSpan(page.Body, page.End - page.Body).StartsWith("\u0001vorbis"u8);

    private static List<Page> Pages(byte[] file)
    {
        var pages = new List<Page>();
        var at = 0;
        while (at + HeaderBytes <= file.Length && file.AsSpan(at, 4).SequenceEqual("OggS"u8))
        {
            int segments = file[at + 26];
            var body = at + HeaderBytes + segments;
            if (body > file.Length)
            {
                break;
            }

            var size = 0;
            for (var i = 0; i < segments; i++)
            {
                size += file[at + HeaderBytes + i];
            }

            // A cut off last page is dropped; what came before still plays.
            if (body + size > file.Length)
            {
                break;
            }

            pages.Add(new Page(at, segments, body, body + size,
                BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 14)),
                BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(at + 6))));
            at = body + size;
        }

        return pages;
    }

    private static IEnumerable<byte[]> Split(byte[] file, List<Page> pages)
    {
        using var packet = new MemoryStream();
        foreach (var page in pages)
        {
            var at = page.Body;
            for (var i = 0; i < page.Segments; i++)
            {
                int size = file[page.Start + HeaderBytes + i];
                packet.Write(file, at, size);
                at += size;
                if (size < 255)
                {
                    yield return packet.ToArray();
                    packet.SetLength(0);
                }
            }
        }
    }
}
