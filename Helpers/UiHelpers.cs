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

public static class UrlHelper
{
    public static string DisplayHost(string url)
    {
        var withScheme = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
        return Uri.TryCreate(withScheme, UriKind.Absolute, out var uri) ? uri.Host : url;
    }

    /// <summary>
    /// True when a saved entry URL belongs to the page's site: same host (ignoring "www."), or the page is
    /// a subdomain of it (login.example.com for example.com). An https entry never matches an http page,
    /// and look-alikes such as example.com.evil.net never match.
    /// </summary>
    public static bool MatchesSite(string entryUrl, Uri page)
    {
        var saved = ToWebUri(entryUrl);
        if (saved is null) return false;
        if (saved.Scheme == Uri.UriSchemeHttps && page.Scheme != Uri.UriSchemeHttps) return false;
        if (!saved.IsDefaultPort && saved.Port != page.Port) return false;

        static string Bare(string host) =>
            host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        var savedHost = Bare(saved.IdnHost).ToLowerInvariant();
        var pageHost = Bare(page.IdnHost).ToLowerInvariant();
        return pageHost == savedHost || pageHost.EndsWith("." + savedHost, StringComparison.Ordinal);
    }

    /// <summary>Returns an http(s) URI for the browser, or null if the text isn't a usable web address.</summary>
    public static Uri? ToWebUri(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var withScheme = url.Contains("://", StringComparison.Ordinal) ? url.Trim() : "https://" + url.Trim();
        if (Uri.TryCreate(withScheme, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri;
        }
        return null;
    }
}

public static class Formatting
{
    public static string LocalTime(DateTimeOffset utc)
    {
        var local = utc.ToLocalTime();
        return local.ToString("D", CultureInfo.CurrentCulture) + " at " + local.ToString("t", CultureInfo.CurrentCulture);
    }
}

public static class PasswordGenerator
{
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Digits = "23456789";
    private const string Symbols = "!@#$%^&*-_=+?";

    /// <summary>Cryptographically random password with at least one of each character class.</summary>
    public static string Generate(int length = 20)
    {
        length = Math.Max(length, 8);
        const string all = Lower + Upper + Digits + Symbols;
        var chars = new char[length];
        chars[0] = Pick(Lower);
        chars[1] = Pick(Upper);
        chars[2] = Pick(Digits);
        chars[3] = Pick(Symbols);
        for (int i = 4; i < length; i++) chars[i] = Pick(all);

        // Fisher-Yates shuffle so the guaranteed characters aren't always first.
        for (int i = length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars);
    }

    private static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
}
