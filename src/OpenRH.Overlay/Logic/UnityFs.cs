using System.Buffers.Binary;
using System.Text;

namespace OpenRH.Overlay.Logic;

/// <summary>Reads parts of an asset bundle without unpacking all of it.</summary>
internal sealed class UnityFs : IDisposable
{
    private const int MaxTable = 64 * 1024 * 1024;

    private readonly record struct Block(long Start, int Size, long Packed, int PackedSize, int Method);

    private readonly FileStream _file;
    private readonly List<Block> _blocks = new();
    private readonly List<long> _serializedFiles = new();
    private byte[] _unpacked = Array.Empty<byte>();
    private int _unpackedIndex = -1;

    private UnityFs(FileStream file) => _file = file;

    /// <summary>Where the files with objects start. The others hold sounds and pictures.</summary>
    public IReadOnlyList<long> SerializedFiles => _serializedFiles;

    /// <summary>Null when it is not a bundle, or packed with LZMA: that only unpacks from start to end.</summary>
    public static UnityFs? Open(string path)
    {
        var bundle = new UnityFs(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        try
        {
            if (bundle.ReadTables())
            {
                return bundle;
            }
        }
        catch
        {
            bundle.Dispose();
            throw;
        }

        bundle.Dispose();
        return null;
    }

    public void Read(long offset, Span<byte> buffer)
    {
        var index = Find(offset);
        while (buffer.Length > 0)
        {
            if (index < 0 || index >= _blocks.Count)
            {
                throw new EndOfStreamException();
            }

            var block = _blocks[index];
            var within = (int)(offset - block.Start);
            var part = buffer[..Math.Min(buffer.Length, block.Size - within)];
            if (block.Method == 0)
            {
                _file.Position = block.Packed + within;
                ModBundle.Fill(_file, part);
            }
            else
            {
                Unpack(index).AsSpan(within, part.Length).CopyTo(part);
            }

            buffer = buffer[part.Length..];
            offset += part.Length;
            index++;
        }
    }

    public void Dispose() => _file.Dispose();

    private bool ReadTables()
    {
        if (Text() != "UnityFS")
        {
            return false;
        }

        var version = BinaryPrimitives.ReadInt32BigEndian(Bytes(4));
        Text();
        Text();
        var sizes = Bytes(20);
        var packed = BinaryPrimitives.ReadInt32BigEndian(sizes.AsSpan(8));
        var plain = BinaryPrimitives.ReadInt32BigEndian(sizes.AsSpan(12));
        var flags = BinaryPrimitives.ReadInt32BigEndian(sizes.AsSpan(16));
        var method = flags & 0x3F;
        if (version < 7 || method is not (0 or 2 or 3) || packed is < 0 or > MaxTable || plain is < 0 or > MaxTable)
        {
            return false;
        }

        AlignFile();
        var data = _file.Position;
        if ((flags & 0x80) != 0)
        {
            _file.Position = _file.Length - packed;
        }
        else
        {
            data += packed;
        }

        var table = Bytes(packed);
        if (method != 0)
        {
            table = UnpackLz4(table, plain);
        }

        if ((flags & 0x200) != 0)
        {
            data = (data + 15) & ~15L;
        }

        return ReadTable(table, data);
    }

    private bool ReadTable(byte[] table, long packed)
    {
        var at = 16;
        long start = 0;
        for (var left = Int(table, ref at); left > 0; left--)
        {
            var size = Int(table, ref at);
            var packedSize = Int(table, ref at);
            var method = BinaryPrimitives.ReadInt16BigEndian(table.AsSpan(at)) & 0x3F;
            at += 2;
            if (method is not (0 or 2 or 3))
            {
                return false;
            }

            _blocks.Add(new Block(start, size, packed, packedSize, method));
            start += size;
            packed += packedSize;
        }

        for (var left = Int(table, ref at); left > 0; left--)
        {
            var offset = BinaryPrimitives.ReadInt64BigEndian(table.AsSpan(at));
            var flags = BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(at + 16));
            at += 20;
            at += table.AsSpan(at).IndexOf((byte)0) + 1;
            if ((flags & 4) != 0)
            {
                _serializedFiles.Add(offset);
            }
        }

        return true;
    }

    private int Find(long offset)
    {
        var (low, high) = (0, _blocks.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (offset < _blocks[middle].Start)
            {
                high = middle - 1;
            }
            else if (offset >= _blocks[middle].Start + _blocks[middle].Size)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    private byte[] Unpack(int index)
    {
        if (index != _unpackedIndex)
        {
            var block = _blocks[index];
            _file.Position = block.Packed;
            _unpacked = UnpackLz4(Bytes(block.PackedSize), block.Size);
            _unpackedIndex = index;
        }

        return _unpacked;
    }

    internal static byte[] UnpackLz4(byte[] source, int size)
    {
        var result = new byte[size];
        var (from, to) = (0, 0);
        while (from < source.Length)
        {
            var token = source[from++];
            var literals = Length(source, token >> 4, ref from);
            source.AsSpan(from, literals).CopyTo(result.AsSpan(to));
            from += literals;
            to += literals;
            if (from >= source.Length)
            {
                break;
            }

            var back = source[from] | (source[from + 1] << 8);
            from += 2;
            var count = Length(source, token & 15, ref from) + 4;
            if (back == 0 || back > to)
            {
                throw new InvalidDataException("Damaged LZ4 data.");
            }

            // Byte by byte: the copy may overlap itself.
            for (; count > 0; count--, to++)
            {
                result[to] = result[to - back];
            }
        }

        return to == size ? result : throw new InvalidDataException("Damaged LZ4 data.");
    }

    private static int Length(byte[] source, int length, ref int from)
    {
        if (length == 15)
        {
            byte more;
            do
            {
                more = source[from++];
                length += more;
            }
            while (more == 255);
        }

        return length;
    }

    private static int Int(byte[] table, ref int at)
    {
        var value = BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(at));
        at += 4;
        return value;
    }

    private byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        ModBundle.Fill(_file, bytes);
        return bytes;
    }

    private string Text()
    {
        var text = new StringBuilder();
        for (int next; (next = _file.ReadByte()) > 0 && text.Length < 64;)
        {
            text.Append((char)next);
        }

        return text.ToString();
    }

    private void AlignFile() => _file.Position = (_file.Position + 15) & ~15L;
}
