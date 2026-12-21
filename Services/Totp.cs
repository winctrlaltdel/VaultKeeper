using System.Security.Cryptography;
using System.Text;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>
/// Time-based one-time passwords (RFC 6238), the 6-digit codes from authenticator apps.
/// The secret lives in a hidden custom field named "TOTP" (or "otp", as KeePassXC calls it), either as a
/// plain Base32 secret or as an otpauth:// link from a QR code.
/// </summary>
public sealed record TotpSettings(byte[] Secret, int Digits, int Period, string Algorithm, string? Issuer, string? Account)
{
    public static readonly string[] FieldNames = { "TOTP", "otp", "TOTP Seed", "One-time password", "2FA" };

    /// <summary>The entry's TOTP field, if it has one.</summary>
    public static CustomField? FieldOf(EntryData data) =>
        data.Fields.FirstOrDefault(f => FieldNames.Any(n => n.Equals(f.Name.Trim(), StringComparison.OrdinalIgnoreCase)) && f.Value.Trim().Length > 0);

    public static TotpSettings? FromEntry(EntryData data) => FieldOf(data) is { } f ? TryParse(f.Value) : null;

    /// <summary>Accepts a Base32 secret (spaces and dashes allowed) or an otpauth://totp/ link.</summary>
    public static TotpSettings? TryParse(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        try
        {
            if (text.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
            {
                var uri = new Uri(text);
                if (!uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;
                var q = ParseQuery(uri.Query);
                var secret = Base32Decode(q.GetValueOrDefault("secret") ?? "");
                if (secret is null || secret.Length == 0) return null;
                int digits = int.TryParse(q.GetValueOrDefault("digits"), out var d) && d is >= 6 and <= 10 ? d : 6;
                int period = int.TryParse(q.GetValueOrDefault("period"), out var p) && p is >= 5 and <= 300 ? p : 30;
                var algorithm = (q.GetValueOrDefault("algorithm") ?? "SHA1").ToUpperInvariant();
                if (algorithm is not ("SHA1" or "SHA256" or "SHA512")) algorithm = "SHA1";
                var label = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
                string? issuer = q.GetValueOrDefault("issuer"), account = label;
                int colon = label.IndexOf(':');
                if (colon >= 0) { issuer ??= label[..colon]; account = label[(colon + 1)..].Trim(); }
                return new TotpSettings(secret, digits, period, algorithm, issuer, account);
            }
            // KeePass 2.47+ style fields ("key=...&size=8") aren't common; plain Base32 is.
            var raw = Base32Decode(text);
            return raw is { Length: >= 5 } ? new TotpSettings(raw, 6, 30, "SHA1", null, null) : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    public string Code(DateTimeOffset now) => Code(now.ToUnixTimeSeconds() / Period);

    public string Code(long counter)
    {
        Span<byte> message = stackalloc byte[8];
        for (int i = 7; i >= 0; i--) { message[i] = (byte)(counter & 0xFF); counter >>= 8; }
        byte[] hash = Algorithm switch
        {
            "SHA256" => HMACSHA256.HashData(Secret, message),
            "SHA512" => HMACSHA512.HashData(Secret, message),
            _ => HMACSHA1.HashData(Secret, message),
        };
        int offset = hash[^1] & 0x0F;
        long binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        long mod = (long)Math.Pow(10, Digits);
        return (binary % mod).ToString().PadLeft(Digits, '0');
    }

    /// <summary>Seconds until the current code changes.</summary>
    public int SecondsLeft(DateTimeOffset now) => Period - (int)(now.ToUnixTimeSeconds() % Period);

    /// <summary>"123 456" for easier reading.</summary>
    public static string Pretty(string code) => code.Length == 6 ? code[..3] + " " + code[3..] : code.Length == 8 ? code[..4] + " " + code[4..] : code;

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            result[Uri.UnescapeDataString(part[..eq])] = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        return result;
    }

    public static byte[]? Base32Decode(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var clean = new StringBuilder();
        foreach (var c in text.ToUpperInvariant())
        {
            if (c is ' ' or '-' or '=') continue;
            if (alphabet.IndexOf(c) < 0) return null;
            clean.Append(c);
        }
        var output = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in clean.ToString())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }
        return output.ToArray();
    }
}
