namespace OpenRH.Overlay.Logic.Audio;

/// <summary>The fine detail of a block's spectrum.</summary>
internal sealed class VorbisResidue
{
    private const int Passes = 8;

    private readonly int _type;
    private readonly int _begin;
    private readonly int _end;
    private readonly int _partitionSize;
    private readonly VorbisCodebook _classBook;
    private readonly VorbisCodebook?[][] _books;

    public VorbisResidue(VorbisBits bits, VorbisCodebook[] codebooks)
    {
        _type = (int)bits.Read(16);
        _begin = (int)bits.Read(24);
        _end = (int)bits.Read(24);
        _partitionSize = (int)bits.Read(24) + 1;
        var classes = (int)bits.Read(6) + 1;
        _classBook = codebooks[OggVorbisDecoder.Check((int)bits.Read(8), codebooks.Length)];
        var cascades = new uint[classes];
        for (var i = 0; i < classes; i++)
        {
            cascades[i] = bits.Read(3);
            cascades[i] |= bits.ReadFlag() ? bits.Read(5) << 3 : 0;
        }

        _books = new VorbisCodebook?[classes][];
        for (var i = 0; i < classes; i++)
        {
            _books[i] = new VorbisCodebook?[Passes];
            for (var pass = 0; pass < Passes; pass++)
            {
                if ((cascades[i] & (1u << pass)) == 0)
                {
                    continue;
                }

                var book = codebooks[OggVorbisDecoder.Check((int)bits.Read(8), codebooks.Length)];
                _books[i][pass] = book.Vectors is not null && _partitionSize % book.Dimensions == 0
                    ? book
                    : throw OggVorbisDecoder.Damaged();
            }
        }

        if (_type > 2 || _end < _begin)
        {
            throw OggVorbisDecoder.Damaged();
        }
    }

    public void Read(VorbisBits bits, float[][] channels, bool[] silent, int count)
    {
        if (silent.All(s => s))
        {
            return;
        }

        if (_type != 2)
        {
            ReadParts(bits, channels, silent, count);
            return;
        }

        // Type 2 holds all channels as one, woven together.
        var woven = new float[count * channels.Length];
        ReadParts(bits, new[] { woven }, new[] { false }, woven.Length);
        for (var i = 0; i < woven.Length; i++)
        {
            channels[i % channels.Length][i / channels.Length] = woven[i];
        }
    }

    private void ReadParts(VorbisBits bits, float[][] channels, bool[] silent, int count)
    {
        var begin = Math.Min(_begin, count);
        var parts = (Math.Min(_end, count) - begin) / _partitionSize;
        var perWord = _classBook.Dimensions;
        var classOf = channels.Select(_ => new int[parts + perWord]).ToArray();
        for (var pass = 0; pass < Passes; pass++)
        {
            for (var part = 0; part < parts; part++)
            {
                if (pass == 0 && part % perWord == 0 && !ReadClasses(bits, classOf, silent, part))
                {
                    return;
                }

                for (var channel = 0; channel < channels.Length; channel++)
                {
                    var book = silent[channel] ? null : _books[classOf[channel][part]][pass];
                    if (book is not null && !AddPart(bits, book, channels[channel], begin + (part * _partitionSize)))
                    {
                        return;
                    }
                }
            }
        }
    }

    private bool ReadClasses(VorbisBits bits, int[][] classOf, bool[] silent, int part)
    {
        for (var channel = 0; channel < classOf.Length; channel++)
        {
            if (silent[channel])
            {
                continue;
            }

            var word = _classBook.Decode(bits);
            if (word < 0)
            {
                return false;
            }

            for (var i = _classBook.Dimensions - 1; i >= 0; i--)
            {
                classOf[channel][part + i] = word % _books.Length;
                word /= _books.Length;
            }
        }

        return true;
    }

    private bool AddPart(VorbisBits bits, VorbisCodebook book, float[] target, int start)
    {
        var dimensions = book.Dimensions;
        var vectors = book.Vectors!;
        var words = _partitionSize / dimensions;
        for (var word = 0; word < words; word++)
        {
            var entry = book.Decode(bits);
            if (entry < 0)
            {
                return false;
            }

            var (at, step) = _type == 0 ? (start + word, words) : (start + (word * dimensions), 1);
            for (var i = 0; i < dimensions; i++)
            {
                target[at + (i * step)] += vectors[(entry * dimensions) + i];
            }
        }

        return true;
    }
}
