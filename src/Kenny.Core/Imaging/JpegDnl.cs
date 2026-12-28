namespace Kenny.Core.Imaging;

/// <summary>Normalizes JPEGs that use a DNL marker to define a zero-height frame.</summary>
internal static class JpegDnl
{
    public static byte[] Normalize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 4 || data[0] != 0xff || data[1] != 0xd8 || data[2] != 0xff)
            return data;

        var frameHeight = -1;
        var lineCount = -1;
        for (var position = 2; position + 1 < data.Length;)
        {
            position = Array.IndexOf(data, (byte)0xff, position);
            if (position < 0)
                break;
            while (position < data.Length && data[position] == 0xff)
                position++;
            if (position >= data.Length)
                break;

            var marker = data[position++];
            if (marker == 0x00 || marker is >= 0xd0 and <= 0xd8)
                continue;
            if (marker == 0xd9)
                break;
            if (position + 2 > data.Length)
                break;
            var length = (data[position] << 8) | data[position + 1];
            if (length < 2 || position + length > data.Length)
                break;
            if (marker is 0xc0 or 0xc1 or 0xc2 or 0xc3 or 0xc5 or 0xc6 or 0xc7
                or 0xc9 or 0xca or 0xcb or 0xcd or 0xce or 0xcf && length >= 8)
            {
                frameHeight = position + 3;
            }
            else if (marker == 0xdc && length == 4)
            {
                lineCount = (data[position + 2] << 8) | data[position + 3];
            }
            position += length;
        }

        if (frameHeight < 0 || lineCount <= 0 || data[frameHeight] != 0 || data[frameHeight + 1] != 0)
            return data;
        data[frameHeight] = (byte)(lineCount >> 8);
        data[frameHeight + 1] = (byte)lineCount;
        return data;
    }
}
