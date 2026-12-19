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

    /// <summary>Random password from the chosen character sets (at least one of each chosen set).</summary>
    public static string Generate(int length, bool lower, bool upper, bool digits, bool symbols, bool avoidAmbiguous)
    {
        var sets = new List<string>();
        string Strip(string set) => avoidAmbiguous ? new string(set.Where(c => "Il1O0o5S2Z|`'\"".IndexOf(c) < 0).ToArray()) : set;
        if (lower) sets.Add(Strip(avoidAmbiguous ? Lower : "abcdefghijklmnopqrstuvwxyz"));
        if (upper) sets.Add(Strip(avoidAmbiguous ? Upper : "ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
        if (digits) sets.Add(Strip(avoidAmbiguous ? Digits : "0123456789"));
        if (symbols) sets.Add(Strip(Symbols + (avoidAmbiguous ? "" : "()[]{}<>.,:;~")));
        if (sets.Count == 0) sets.Add(Lower);
        length = Math.Clamp(length, Math.Max(4, sets.Count), 128);

        var all = string.Concat(sets);
        var chars = new char[length];
        for (int i = 0; i < sets.Count; i++) chars[i] = Pick(sets[i]);
        for (int i = sets.Count; i < length; i++) chars[i] = Pick(all);
        for (int i = length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars);
    }

    /// <summary>Estimated strength in bits for a random password from these sets.</summary>
    public static double RandomEntropyBits(int length, bool lower, bool upper, bool digits, bool symbols) =>
        length * Math.Log2(Math.Max(2, (lower ? 26 : 0) + (upper ? 26 : 0) + (digits ? 10 : 0) + (symbols ? 26 : 0)));

    private static string[]? _words;

    /// <summary>EFF large word list (7,776 words, CC BY 3.0 US), loaded from Assets.</summary>
    public static IReadOnlyList<string> Words => _words ??= LoadWords();

    private static string[] LoadWords()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "eff_large_wordlist.txt");
        if (!File.Exists(path)) return Array.Empty<string>();
        return File.ReadAllLines(path)
            .Select(l => l.Split('\t', ' ').LastOrDefault()?.Trim() ?? "")
            .Where(w => w.Length > 0)
            .ToArray();
    }

    /// <summary>Diceware-style passphrase, e.g. "Cobalt-Tumble-Orbit-Velvet7".</summary>
    public static string GeneratePassphrase(int wordCount, string separator, bool capitalize, bool addNumber)
    {
        var words = Words;
        if (words.Count == 0) return Generate(24);
        var picked = new List<string>();
        for (int i = 0; i < Math.Clamp(wordCount, 3, 12); i++)
        {
            var w = words[RandomNumberGenerator.GetInt32(words.Count)];
            picked.Add(capitalize ? char.ToUpperInvariant(w[0]) + w[1..] : w);
        }
        if (addNumber)
        {
            int at = RandomNumberGenerator.GetInt32(picked.Count);
            picked[at] += RandomNumberGenerator.GetInt32(10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return string.Join(separator, picked);
    }

    public static double PassphraseEntropyBits(int wordCount, bool addNumber) =>
        wordCount * Math.Log2(Math.Max(2, Words.Count)) + (addNumber ? Math.Log2(10 * wordCount) : 0);
}
