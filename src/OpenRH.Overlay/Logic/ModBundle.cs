using System.Buffers.Binary;
using System.Text;

namespace OpenRH.Overlay.Logic;

/// <summary>
/// Finds links that crash the game. A mod can point at an effect inside the game's own files by its
/// number. A game update hands out new numbers, Unity then loads some other object as an effect and
/// the whole game closes, which nothing can catch. So the numbers are looked up before that.
/// </summary>
internal static class ModBundle
{
    private const int VisualEffect = 2083052967;
    private const int VisualEffectAsset = 2058629509;

    // A VisualEffect starts with its GameObject (file and number, 12 bytes) and "enabled" (4), then its effect.
    private const int EffectLink = 16;

    /// <summary>
    /// How many effects of the mod point at something else in the game's files. Null when the bundle
    /// is in a form this cannot read, which says nothing about the mod.
    /// </summary>
    public static int? CountWrongEffects(string bundlePath, string gameDataDirectory)
    {
        using var bundle = UnityFs.Open(bundlePath);
        if (bundle is null)
        {
            return null;
        }

        var wrong = 0;
        foreach (var start in bundle.SerializedFiles)
        {
            var file = UnityObjects.Read((offset, buffer) => bundle.Read(start + offset, buffer));
            if (file is null)
            {
                return null;
            }

            var wanted = new Dictionary<string, List<long>>();
            var link = new byte[12];
            foreach (var item in file.Objects.Where(o => o.ClassId == VisualEffect && o.Size >= EffectLink + link.Length))
            {
                bundle.Read(start + item.Offset + EffectLink, link);
                var fileIndex = BinaryPrimitives.ReadInt32LittleEndian(link);
                var number = BinaryPrimitives.ReadInt64LittleEndian(link.AsSpan(4));
                if (fileIndex < 1 || fileIndex > file.OtherFiles.Count || number == 0)
                {
                    continue;
                }

                var name = file.OtherFiles[fileIndex - 1];
                if (!wanted.TryGetValue(name, out var numbers))
                {
                    wanted[name] = numbers = new List<long>();
                }

                numbers.Add(number);
            }

            foreach (var (name, numbers) in wanted)
            {
                wrong += CountWrong(name, numbers, gameDataDirectory);
            }
        }

        return wrong;
    }

    // A number that no longer exists is harmless: Unity shows no effect then.
    private static int CountWrong(string name, List<long> numbers, string gameDataDirectory)
    {
        var path = Path.Combine(gameDataDirectory, name);
        if (name != Path.GetFileName(name) || !File.Exists(path))
        {
            return 0;
        }

        using var stream = File.OpenRead(path);
        var file = UnityObjects.Read((offset, buffer) =>
        {
            stream.Position = offset;
            Fill(stream, buffer);
        });
        if (file is null)
        {
            return 0;
        }

        var search = numbers.ToHashSet();
        var others = file.Objects.Where(o => o.ClassId != VisualEffectAsset && search.Contains(o.Number)).Select(o => o.Number).ToHashSet();
        return numbers.Count(others.Contains);
    }

    internal static void Fill(Stream stream, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var read = stream.Read(buffer);
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            buffer = buffer[read..];
        }
    }
}

/// <summary>The list of objects in a Unity file, without their contents.</summary>
internal sealed class UnityObjects
{
    private const int HeaderSize = 48;
    private const int MaxMetadata = 256 * 1024 * 1024;

    public delegate void Reader(long offset, Span<byte> buffer);

    public readonly record struct Item(long Number, long Offset, uint Size, int ClassId);

    public List<Item> Objects { get; } = new();

    /// <summary>The files that links with file number 1, 2, ... point into.</summary>
    public List<string> OtherFiles { get; } = new();

    /// <summary>Null for another layout. Mods of Unity 6000 have version 23, the game itself 26.</summary>
    public static UnityObjects? Read(Reader read)
    {
        var header = new byte[HeaderSize];
        read(0, header);
        var version = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8));
        var size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20));
        var data = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32));
        if (version is < 22 or > 26 || header[16] != 0 || size is <= 0 or > MaxMetadata)
        {
            return null;
        }

        var metadata = new byte[size];
        read(HeaderSize, metadata);
        var cursor = new Cursor(metadata);
        var result = new UnityObjects();
        cursor.Text();
        cursor.Skip(4);
        var hasLayouts = cursor.Byte() != 0;
        var classes = new int[cursor.Count()];
        for (var i = 0; i < classes.Length; i++)
        {
            classes[i] = cursor.Int();
            cursor.Skip(3 + (classes[i] == 114 ? 16 : 0) + 16);
            if (hasLayouts)
            {
                var hasNodes = true;
                if (version >= 23)
                {
                    cursor.Skip(16);
                    hasNodes = cursor.Int() != 0;
                    cursor.Skip(hasNodes ? 8 : 0);
                }

                if (hasNodes)
                {
                    var nodes = cursor.Count();
                    var names = cursor.Count();
                    cursor.Skip(checked(nodes * 32 + names));
                }

                cursor.Skip(checked(cursor.Count() * 4));
            }
        }

        for (var left = cursor.Count(); left > 0; left--)
        {
            cursor.Align();
            var number = cursor.Long();
            var offset = cursor.Long();
            var length = (uint)cursor.Int();
            result.Objects.Add(new Item(number, data + offset, length, classes[cursor.Int()]));
        }

        for (var left = cursor.Count(); left > 0; left--)
        {
            cursor.Skip(4);
            cursor.Align();
            cursor.Skip(8);
        }

        for (var left = cursor.Count(); left > 0; left--)
        {
            cursor.Text();
            cursor.Skip(20);
            result.OtherFiles.Add(cursor.Text());
        }

        return result;
    }

    private sealed class Cursor
    {
        private readonly byte[] _bytes;
        private int _at;

        public Cursor(byte[] bytes) => _bytes = bytes;

        public byte Byte() => _bytes[_at++];

        public int Int()
        {
            var value = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(_at));
            _at += 4;
            return value;
        }

        public long Long()
        {
            var value = BinaryPrimitives.ReadInt64LittleEndian(_bytes.AsSpan(_at));
            _at += 8;
            return value;
        }

        public int Count() => Int() is >= 0 and var count && count <= _bytes.Length ? count : throw new InvalidDataException("Not a Unity object list.");

        public void Skip(int count) => _at += count;

        public void Align() => _at = (_at + 3) & ~3;

        public string Text()
        {
            var length = _bytes.AsSpan(_at).IndexOf((byte)0);
            var text = Encoding.UTF8.GetString(_bytes, _at, length);
            _at += length + 1;
            return text;
        }
    }
}
