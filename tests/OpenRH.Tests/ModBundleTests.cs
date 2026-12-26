using System.Buffers.Binary;
using System.Text;
using OpenRH.Overlay.Logic;
using Xunit;

namespace OpenRH.Tests;

public sealed class ModBundleTests : IDisposable
{
    private const int VisualEffect = 2083052967;
    private const int VisualEffectAsset = 2058629509;
    private const int VfxRenderer = 73398921;

    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "openrh-bundle-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CountsOnlyLinksThatHitAnotherKindOfObject(bool lz4)
    {
        Write("resources.assets", Objects(26, false, Array.Empty<string>(), (10, VisualEffectAsset, new byte[4]), (11, VfxRenderer, new byte[4])));
        var bundle = Write("mod.bundle", Bundle(lz4, Objects(23, true, new[] { "Library/unity default resources", "resources.assets" },
            (1, VisualEffect, Effect(2, 10)),
            (2, VisualEffect, Effect(2, 11)),
            (3, VisualEffect, Effect(2, 11)),
            (4, VisualEffect, Effect(2, 99)),
            (5, VisualEffect, Effect(0, 7)),
            (6, VisualEffect, Effect(1, 11)),
            (7, VfxRenderer, Effect(2, 11)))));

        Assert.Equal(2, ModBundle.CountWrongEffects(bundle, _root));
    }

    [Fact]
    public void WhatItCannotRead_IsNotCalledBroken()
    {
        Assert.Null(ModBundle.CountWrongEffects(Write("text.bundle", "not a bundle"u8.ToArray()), _root));
        Assert.Null(ModBundle.CountWrongEffects(Write("new.bundle", Bundle(false, Objects(99, false, Array.Empty<string>()))), _root));

        // A game file that is not there, or a path out of the folder, is left alone.
        var bundle = Write("mod.bundle", Bundle(false, Objects(23, false, new[] { "gone.assets", "../resources.assets" }, (1, VisualEffect, Effect(1, 5)), (2, VisualEffect, Effect(2, 5)))));
        Assert.Equal(0, ModBundle.CountWrongEffects(bundle, _root));
    }

    [Fact]
    public void UnpackLz4_CopiesOverlappingParts_AndRejectsDamage()
    {
        // "ab", then 8 bytes from 2 back, then the last literal.
        byte[] packed = { 0x24, (byte)'a', (byte)'b', 2, 0, 0x10, (byte)'!' };
        Assert.Equal("ababababab!", Encoding.ASCII.GetString(UnityFs.UnpackLz4(packed, 11)));
        Assert.Throws<InvalidDataException>(() => UnityFs.UnpackLz4(packed, 12));
        Assert.Throws<InvalidDataException>(() => UnityFs.UnpackLz4(new byte[] { 0x10, 1, 9, 0 }, 5));
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Effect(int file, long number)
    {
        var bytes = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), file);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(20), number);
        return bytes;
    }

    private static byte[] Objects(int version, bool layouts, string[] files, params (long Number, int Class, byte[] Data)[] objects)
    {
        var meta = new MemoryStream();
        var w = new BinaryWriter(meta);
        void Text(string s) => w.Write(Encoding.UTF8.GetBytes(s + "\0"));
        void Align()
        {
            while (meta.Position % 4 != 0)
            {
                w.Write((byte)0);
            }
        }

        Text("6000.7.0f1");
        w.Write(19);
        w.Write(layouts);
        var classes = objects.Select(o => o.Class).Append(114).Distinct().ToList();
        w.Write(classes.Count);
        foreach (var id in classes)
        {
            w.Write(id);
            w.Write(new byte[3 + (id == 114 ? 16 : 0) + 16]);
            if (layouts)
            {
                w.Write(new byte[16]);
                w.Write(1);
                w.Write("mhtt"u8);
                w.Write(version);
                w.Write(2);
                w.Write(5);
                w.Write(new byte[2 * 32 + 5]);
                w.Write(1);
                w.Write(0);
            }
        }

        w.Write(objects.Length);
        long offset = 0;
        foreach (var o in objects)
        {
            Align();
            w.Write(o.Number);
            w.Write(offset);
            w.Write(o.Data.Length);
            w.Write(classes.IndexOf(o.Class));
            offset += o.Data.Length;
        }

        w.Write(1);
        w.Write(0);
        Align();
        w.Write(5L);
        w.Write(files.Length);
        foreach (var file in files)
        {
            Text("");
            w.Write(new byte[20]);
            Text(file);
        }

        var metadata = meta.ToArray();
        var data = (48 + metadata.Length + 15) & ~15;
        var result = new byte[data + offset];
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8), version);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(20), metadata.Length);
        BinaryPrimitives.WriteInt64BigEndian(result.AsSpan(24), result.Length);
        BinaryPrimitives.WriteInt64BigEndian(result.AsSpan(32), data);
        metadata.CopyTo(result, 48);
        objects.SelectMany(o => o.Data).ToArray().CopyTo(result, data);
        return result;
    }

    // In blocks of 100 bytes, so that reads cross from one into the next.
    private static byte[] Bundle(bool lz4, byte[] file)
    {
        var blocks = file.Chunk(100).ToArray();
        var packed = blocks.Select(b => lz4 ? Literals(b) : b).ToArray();
        var table = new List<byte>(new byte[16]);
        void Int(List<byte> to, int value) => to.AddRange(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(value)));
        void Long(List<byte> to, long value) => to.AddRange(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(value)));
        Int(table, blocks.Length);
        for (var i = 0; i < blocks.Length; i++)
        {
            Int(table, blocks[i].Length);
            Int(table, packed[i].Length);
            table.AddRange(new byte[] { 0, (byte)(lz4 ? 3 : 0) });
        }

        Int(table, 1);
        Long(table, 0);
        Long(table, file.Length);
        Int(table, 4);
        table.AddRange("CAB-1\0"u8.ToArray());

        var info = lz4 ? Literals(table.ToArray()) : table.ToArray();
        var result = new List<byte>("UnityFS\0"u8.ToArray());
        Int(result, 8);
        result.AddRange("5.x.x\06000.7.0f1\0"u8.ToArray());
        Long(result, 0);
        Int(result, info.Length);
        Int(result, table.Count);
        Int(result, 0x240 | (lz4 ? 0x83 : 0));
        while (result.Count % 16 != 0)
        {
            result.Add(0);
        }

        if (!lz4)
        {
            result.AddRange(info);
            while (result.Count % 16 != 0)
            {
                result.Add(0);
            }
        }

        result.AddRange(packed.SelectMany(p => p));
        if (lz4)
        {
            result.AddRange(info);
        }

        return result.ToArray();
    }

    private static byte[] Literals(byte[] plain)
    {
        var result = new List<byte>();
        if (plain.Length < 15)
        {
            result.Add((byte)(plain.Length << 4));
        }
        else
        {
            result.Add(0xF0);
            var left = plain.Length - 15;
            for (; left >= 255; left -= 255)
            {
                result.Add(255);
            }

            result.Add((byte)left);
        }

        result.AddRange(plain);
        return result.ToArray();
    }
}
