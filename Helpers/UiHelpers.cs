using System.Globalization;
using System.Security.Cryptography;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media.Imaging;

namespace VaultKeeper.Helpers;

public static class ColorUtil
{
    public static Windows.UI.Color Parse(string? hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
        {
            return ColorHelper.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        return ColorHelper.FromArgb(255, 0x00, 0x67, 0xC0);
    }
}

public static class ImageUtil
{
    public const int MaxCustomIconBytes = 512 * 1024;

    public static BitmapImage? FromBytes(byte[] bytes, int decodePixelWidth)
    {
        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = decodePixelWidth };
            // The stream is intentionally not disposed here: BitmapImage may read it after SetSource returns.
            bitmap.SetSource(new MemoryStream(bytes).AsRandomAccessStream());
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
