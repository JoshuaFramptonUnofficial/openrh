namespace OpenRH.Overlay.Logic.Audio;

/// <summary>Reads a Vorbis packet bit by bit, lowest bit first. Past the end it returns zeros and sets <see cref="AtEnd"/>.</summary>
internal sealed class VorbisBits
{
    private readonly byte[] _data;
    private int _next;
    private ulong _buffer;
    private int _count;

    public VorbisBits(byte[] data, int start) => (_data, _next) = (data, start);

    public bool AtEnd { get; private set; }

    /// <summary>The number of bits needed to write the value: 0 for 0, 3 for 7, 4 for 8.</summary>
    public static int WidthOf(int value)
    {
        var width = 0;
        for (; value > 0; value >>= 1)
        {
            width++;
        }

        return width;
    }

    public uint Read(int width)
    {
        var value = Peek(width);
        Consume(width);
        return value;
    }

    public bool ReadFlag() => Read(1) != 0;

    public void Skip(int width)
    {
        for (; width > 0; width -= 32)
        {
            Read(Math.Min(width, 32));
        }
    }

    public uint Peek(int width)
    {
        while (_count < width && _next < _data.Length)
        {
            _buffer |= (ulong)_data[_next++] << _count;
            _count += 8;
        }

        return (uint)(_buffer & ((1UL << width) - 1));
    }

    public void Consume(int width)
    {
        if (width > _count)
        {
            AtEnd = true;
            (_buffer, _count) = (0, 0);
            return;
        }

        _buffer >>= width;
        _count -= width;
    }
}
