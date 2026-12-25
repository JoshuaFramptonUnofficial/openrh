namespace OpenRH.Overlay.Logic.Audio;

/// <summary>The rough loudness curve of a block (floor type 1; type 0 was only written by encoders before 2002).</summary>
internal sealed class VorbisFloor
{
    private static readonly float[] Loudness = Enumerable.Range(0, 256)
        .Select(i => (float)Math.Pow(10, (((i + 1) * 0.546875) - 140) / 20)).ToArray();

    private readonly PartitionClass[] _partitions;
    private readonly int _multiplier;
    private readonly int[] _x;
    private readonly int[] _sorted;
    private readonly int[] _low;
    private readonly int[] _high;

    private sealed record PartitionClass(int Dimensions, int SubclassBits, VorbisCodebook? Master, VorbisCodebook?[] Books);

    public VorbisFloor(VorbisBits bits, VorbisCodebook[] codebooks)
    {
        if (bits.Read(16) != 1)
        {
            throw new InvalidDataException("it was made with a very old Vorbis encoder; save it again as WAV or OGG");
        }

        var classOf = new int[bits.Read(5)];
        for (var i = 0; i < classOf.Length; i++)
        {
            classOf[i] = (int)bits.Read(4);
        }

        var classes = new PartitionClass[classOf.Length == 0 ? 0 : classOf.Max() + 1];
        for (var i = 0; i < classes.Length; i++)
        {
            var dimensions = (int)bits.Read(3) + 1;
            var subclassBits = (int)bits.Read(2);
            var master = subclassBits > 0 ? Book(bits.Read(8)) : null;
            var books = new VorbisCodebook?[1 << subclassBits];
            for (var j = 0; j < books.Length; j++)
            {
                var number = bits.Read(8);
                books[j] = number == 0 ? null : Book(number - 1);
            }

            classes[i] = new PartitionClass(dimensions, subclassBits, master, books);
        }

        _partitions = classOf.Select(c => classes[c]).ToArray();
        _multiplier = (int)bits.Read(2) + 1;
        var width = (int)bits.Read(4);
        var x = new List<int> { 0, 1 << width };
        for (var i = _partitions.Sum(p => p.Dimensions); i > 0; i--)
        {
            x.Add((int)bits.Read(width));
        }

        _x = x.ToArray();
        if (_x.Distinct().Count() != _x.Length)
        {
            throw OggVorbisDecoder.Damaged();
        }

        _sorted = Enumerable.Range(0, _x.Length).OrderBy(i => _x[i]).ToArray();
        _low = new int[_x.Length];
        _high = new int[_x.Length];
        for (var i = 2; i < _x.Length; i++)
        {
            var before = Enumerable.Range(0, i);
            _low[i] = before.Where(j => _x[j] < _x[i]).MaxBy(j => _x[j]);
            _high[i] = before.Where(j => _x[j] > _x[i]).DefaultIfEmpty(1).MinBy(j => _x[j]);
        }

        VorbisCodebook Book(uint number) => codebooks[OggVorbisDecoder.Check((int)number, codebooks.Length)];
    }

    /// <summary>Reads the heights of the curve's points. Null means silence in this block.</summary>
    public int[]? Read(VorbisBits bits)
    {
        if (!bits.ReadFlag())
        {
            return null;
        }

        var width = VorbisBits.WidthOf(Range - 1);
        var y = new int[_x.Length];
        y[0] = (int)bits.Read(width);
        y[1] = (int)bits.Read(width);
        var at = 2;
        foreach (var partition in _partitions)
        {
            var choice = partition.Master?.Decode(bits) ?? 0;
            for (var i = 0; i < partition.Dimensions; i++)
            {
                var book = partition.Books[choice & (partition.Books.Length - 1)];
                choice >>= partition.SubclassBits;
                y[at++] = book?.Decode(bits) ?? 0;
            }
        }

        return bits.AtEnd ? null : y;
    }

    private int Range => _multiplier switch { 1 => 256, 2 => 128, 3 => 86, _ => 64 };

    /// <summary>Multiplies the spectrum by the curve.</summary>
    public void Apply(int[] y, float[] spectrum, int count)
    {
        var heights = new int[y.Length];
        var used = new bool[y.Length];
        (heights[0], heights[1], used[0], used[1]) = (y[0], y[1], true, true);
        for (var i = 2; i < y.Length; i++)
        {
            var (low, high) = (_low[i], _high[i]);
            var expected = Between(_x[low], heights[low], _x[high], heights[high], _x[i]);
            heights[i] = expected;
            if (y[i] == 0)
            {
                continue;
            }

            used[low] = used[high] = used[i] = true;
            var above = Range - expected;
            var room = Math.Min(above, expected) * 2;
            if (y[i] >= room)
            {
                heights[i] = above > expected ? y[i] : expected - y[i] + above - 1;
            }
            else
            {
                heights[i] = (y[i] & 1) != 0 ? expected - ((y[i] + 1) / 2) : expected + (y[i] / 2);
            }
        }

        var (fromX, fromY) = (0, heights[0] * _multiplier);
        for (var i = 1; i < _sorted.Length; i++)
        {
            var point = _sorted[i];
            if (used[point])
            {
                var (toX, toY) = (_x[point], heights[point] * _multiplier);
                Line(spectrum, count, fromX, fromY, toX, toY);
                (fromX, fromY) = (toX, toY);
            }
        }

        for (var x = fromX; x < count; x++)
        {
            spectrum[x] *= At(fromY);
        }
    }

    private static int Between(int x0, int y0, int x1, int y1, int x)
    {
        var offset = Math.Abs(y1 - y0) * (x - x0) / (x1 - x0);
        return y1 < y0 ? y0 - offset : y0 + offset;
    }

    // Whole number steps, exactly as the specification has them: the encoder counted on the same rounding.
    private static void Line(float[] spectrum, int count, int x0, int y0, int x1, int y1)
    {
        var width = x1 - x0;
        var slope = (y1 - y0) / width;
        var rest = Math.Abs(y1 - y0) - (Math.Abs(slope) * width);
        var step = y1 < y0 ? -1 : 1;
        var (y, error) = (y0, 0);
        for (var x = x0; x < x1 && x < count; x++)
        {
            spectrum[x] *= At(y);
            y += slope;
            error += rest;
            if (error >= width)
            {
                error -= width;
                y += step;
            }
        }
    }

    private static float At(int height) => Loudness[Math.Clamp(height, 0, 255)];
}
