namespace OpenRH.Overlay.Logic;

/// <summary>Reads the size of a PNG or JPEG without decoding it, so oversized files can be refused.</summary>
internal static class ImageHeader
{
    public static bool TryReadSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = height = 0;
        if (data.Length >= 24 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G')
        {
            width = BigEndian(data, 16, 4);
            height = BigEndian(data, 20, 4);
        }
        else if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            ReadJpeg(data, ref width, ref height);
        }

        return width > 0 && height > 0;
    }

    private static void ReadJpeg(ReadOnlySpan<byte> data, ref int width, ref int height)
    {
        var at = 2;
        while (at + 9 < data.Length)
        {
            if (data[at] != 0xFF)
            {
                return;
            }

            var marker = data[at + 1];
            if (marker == 0xFF)
            {
                at++;
                continue;
            }

            // Start of frame, except the three markers in that range that mean something else.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                height = BigEndian(data, at + 5, 2);
                width = BigEndian(data, at + 7, 2);
                return;
            }

            at += 2 + BigEndian(data, at + 2, 2);
        }
    }

    private static int BigEndian(ReadOnlySpan<byte> data, int offset, int count)
    {
        var value = 0;
        for (var i = 0; i < count; i++)
        {
            value = (value << 8) | data[offset + i];
        }

        return value;
    }
}
