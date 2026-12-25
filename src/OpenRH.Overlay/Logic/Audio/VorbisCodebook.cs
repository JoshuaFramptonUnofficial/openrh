namespace OpenRH.Overlay.Logic.Audio;

internal sealed class VorbisCodebook
{
    private const int FastBits = 10;
    private const int Unassigned = int.MinValue;

    private readonly int _entries;

    // Huffman tree: a positive value is the next node, a negative one is the entry -value - 1.
    private readonly List<(int Zero, int One)> _nodes = new() { (Unassigned, Unassigned) };
    private readonly (int Value, int Length)[] _fast = new (int, int)[1 << FastBits];

    public VorbisCodebook(VorbisBits bits)
    {
        if (bits.Read(24) != 0x564342)
        {
            throw OggVorbisDecoder.Damaged();
        }

        Dimensions = (int)bits.Read(16);
        _entries = (int)bits.Read(24);

        // The last check is that of the reference decoder: a few damaged bytes could ask for gigabytes.
        if (Dimensions == 0 || _entries == 0 || VorbisBits.WidthOf(Dimensions) + VorbisBits.WidthOf(_entries) > 24)
        {
            throw OggVorbisDecoder.Damaged();
        }

        BuildTree(ReadLengths(bits));
        Vectors = ReadVectors(bits);
    }

    public int Dimensions { get; }

    /// <summary>Dimensions values per entry, or null for a book that only holds numbers.</summary>
    public float[]? Vectors { get; }

    /// <summary>The next entry, or -1 at the end of the packet.</summary>
    public int Decode(VorbisBits bits)
    {
        var (value, length) = _fast[bits.Peek(FastBits)];
        bits.Consume(length);
        while (value > 0 && !bits.AtEnd)
        {
            value = bits.ReadFlag() ? _nodes[value].One : _nodes[value].Zero;
        }

        return bits.AtEnd || value == Unassigned ? -1 : -value - 1;
    }

    private int[] ReadLengths(VorbisBits bits)
    {
        var lengths = new int[_entries];
        if (!bits.ReadFlag())
        {
            var sparse = bits.ReadFlag();
            for (var i = 0; i < _entries && !bits.AtEnd; i++)
            {
                lengths[i] = !sparse || bits.ReadFlag() ? (int)bits.Read(5) + 1 : 0;
            }
        }
        else
        {
            var length = (int)bits.Read(5) + 1;
            for (var i = 0; i < _entries; length++)
            {
                var count = (int)bits.Read(VorbisBits.WidthOf(_entries - i));
                if (count > _entries - i || length > 32 || bits.AtEnd)
                {
                    throw OggVorbisDecoder.Damaged();
                }

                Array.Fill(lengths, length, i, count);
                i += count;
            }
        }

        return bits.AtEnd ? throw OggVorbisDecoder.Damaged() : lengths;
    }

    /// <summary>Each entry in turn takes the first free leaf of its length, zero branches first.</summary>
    private void BuildTree(int[] lengths)
    {
        var free = new uint[33];
        var used = 0;
        for (var entry = 0; entry < lengths.Length; entry++)
        {
            var length = lengths[entry];
            if (length == 0)
            {
                continue;
            }

            uint code;
            if (used++ == 0)
            {
                // free[n] is the only free code of n bits; all others hang below a shorter free one.
                code = 0;
                for (var i = 1; i <= length; i++)
                {
                    free[i] = 1u << (32 - i);
                }
            }
            else
            {
                var from = length;
                while (from > 0 && free[from] == 0)
                {
                    from--;
                }

                if (from == 0)
                {
                    throw OggVorbisDecoder.Damaged();
                }

                code = free[from];
                free[from] = 0;
                for (var i = length; i > from; i--)
                {
                    free[i] = code + (1u << (32 - i));
                }
            }

            Insert(code, length, entry);
        }

        for (var prefix = 0; prefix < _fast.Length; prefix++)
        {
            var (value, length) = (0, 0);
            while (value >= 0 && length < FastBits)
            {
                value = ((prefix >> length++) & 1) != 0 ? _nodes[value].One : _nodes[value].Zero;
            }

            _fast[prefix] = (value, length);
        }
    }

    // The highest bit of the code comes first in the packet.
    private void Insert(uint code, int length, int entry)
    {
        var node = 0;
        for (var i = 0; i < length; i++)
        {
            var one = (code & (0x80000000u >> i)) != 0;
            var next = one ? _nodes[node].One : _nodes[node].Zero;
            var last = i == length - 1;
            if (next < 0 && next != Unassigned || (last && next != Unassigned))
            {
                throw OggVorbisDecoder.Damaged();
            }

            if (next == Unassigned)
            {
                next = last ? -entry - 1 : _nodes.Count;
                _nodes[node] = one ? (_nodes[node].Zero, next) : (next, _nodes[node].One);
                if (!last)
                {
                    _nodes.Add((Unassigned, Unassigned));
                }
            }

            node = next;
        }
    }

    private float[]? ReadVectors(VorbisBits bits)
    {
        var type = bits.Read(4);
        if (type == 0)
        {
            return null;
        }

        if (type > 2)
        {
            throw OggVorbisDecoder.Damaged();
        }

        var minimum = ReadFloat(bits);
        var delta = ReadFloat(bits);
        var width = (int)bits.Read(4) + 1;
        var sequential = bits.ReadFlag();
        var perDimension = type == 1 ? LargestRoot(_entries, Dimensions) : 0;
        var numbers = new uint[type == 1 ? perDimension : checked(_entries * Dimensions)];
        for (var i = 0; i < numbers.Length && !bits.AtEnd; i++)
        {
            numbers[i] = bits.Read(width);
        }

        var vectors = new float[checked(_entries * Dimensions)];
        for (var entry = 0; entry < _entries; entry++)
        {
            var last = 0f;
            var rest = entry;
            for (var d = 0; d < Dimensions; d++)
            {
                var at = (entry * Dimensions) + d;
                var number = type == 1 ? numbers[rest % perDimension] : numbers[at];
                rest = type == 1 ? rest / perDimension : rest;
                vectors[at] = (number * delta) + minimum + last;
                last = sequential ? vectors[at] : 0f;
            }
        }

        return vectors;
    }

    private static float ReadFloat(VorbisBits bits)
    {
        var value = bits.Read(32);
        var mantissa = (double)(value & 0x1FFFFF);
        var exponent = (int)((value >> 21) & 0x3FF) - 788;
        return (float)Math.ScaleB((value & 0x80000000) != 0 ? -mantissa : mantissa, exponent);
    }

    /// <summary>The largest number that, multiplied with itself for every dimension, is not above the number of entries.</summary>
    private static int LargestRoot(int entries, int dimensions)
    {
        var root = 1;
        while (Fits(root + 1))
        {
            root++;
        }

        return root;

        bool Fits(int number)
        {
            long product = 1;
            for (var i = 0; i < dimensions && product <= entries; i++)
            {
                product *= number;
            }

            return product <= entries;
        }
    }
}
