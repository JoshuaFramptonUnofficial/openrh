using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>A Windows desktop that nobody sees: windows on it behave normally and can be photographed.</summary>
internal static class HiddenDesktop
{
    private const uint AllAccess = 0x10000000;
    private static readonly IntPtr Desktop = CreateDesktopW("OpenRH.WaitWindow", IntPtr.Zero, IntPtr.Zero, 0, AllAccess, IntPtr.Zero);

    /// <summary>Moves the calling thread there. It must not have a window yet.</summary>
    public static void Enter()
    {
        if (Desktop == IntPtr.Zero || !SetThreadDesktop(Desktop))
        {
            throw new Win32Exception();
        }
    }

    public static IntPtr FindWaitWindow() => FindWindowW("OpenRH.PleaseWait", null);

    public static void Photograph(IntPtr window, string pngPath)
    {
        // As the window sees itself, or Windows would report its size without the scaling.
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        GetClientRect(window, out var size);
        var (width, height) = (size.Right, size.Bottom);
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var bitmap = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, bitmap);
        try
        {
            const uint clientOnly = 1;
            if (!PrintWindow(window, dc, clientOnly))
            {
                throw new Win32Exception();
            }

            GdiFlush();
            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            WritePng(pngPath, width, height, pixels);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    private static void WritePng(string path, int width, int height, byte[] bgra)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                for (var i = y * width * 4; i < (y + 1) * width * 4; i += 4)
                {
                    zlib.Write(new[] { bgra[i + 2], bgra[i + 1], bgra[i] });
                }
            }
        }

        using var file = File.Create(path);
        file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        const byte bitsPerChannel = 8, rgb = 2;
        WriteChunk(file, "IHDR", BigEndian(width).Concat(BigEndian(height)).Concat(new byte[] { bitsPerChannel, rgb, 0, 0, 0 }).ToArray());
        WriteChunk(file, "IDAT", packed.ToArray());
        WriteChunk(file, "IEND", Array.Empty<byte>());
    }

    private static void WriteChunk(Stream file, string type, byte[] data)
    {
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        file.Write(BigEndian(data.Length));
        file.Write(body);
        file.Write(BigEndian((int)Crc(body)));
    }

    private static byte[] BigEndian(int value) => new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

    private static uint Crc(byte[] data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, ImageSize, XPerMeter, YPerMeter, ColorsUsed, ColorsImportant, Colors;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string className, string? title);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out Rect area);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
}
