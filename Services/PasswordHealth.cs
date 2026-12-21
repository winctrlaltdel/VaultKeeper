using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

public enum StrengthRating { VeryWeak, Weak, Fair, Strong, VeryStrong }

public sealed record HealthIssue(VaultEntry Entry, string Detail);

public sealed class HealthReport
{
    public List<HealthIssue> Weak { get; } = new();
    public List<List<VaultEntry>> Reused { get; } = new();
    public List<HealthIssue> Old { get; } = new();
    public List<HealthIssue> Expired { get; } = new();
    public List<HealthIssue> Breached { get; } = new();
    public bool BreachCheckDone { get; set; }
    public string? BreachCheckError { get; set; }
    public int Checked { get; set; }

    /// <summary>0-100: share of checked passwords with no problems.</summary>
    public int Score
    {
        get
        {
            if (Checked == 0) return 100;
            var bad = new HashSet<string>();
            foreach (var i in Weak.Concat(Old).Concat(Expired).Concat(Breached)) bad.Add(i.Entry.Id);
            foreach (var g in Reused) foreach (var e in g) bad.Add(e.Id);
            return (int)Math.Round(100.0 * (Checked - bad.Count) / Checked);
        }
    }
}

/// <summary>Finds weak, reused, old, expired and breached passwords.</summary>
public static class PasswordHealth
{
    public const int OldAfterDays = 365;

    public static HealthReport Analyze(IEnumerable<VaultEntry> entries, DateTimeOffset now)
    {
        var report = new HealthReport();
        var withPasswords = entries.Where(e => !e.IsTrashed && e.Data.Password.Length > 0).ToList();
        report.Checked = withPasswords.Count;

        foreach (var e in withPasswords)
        {
            var (rating, bits, reason) = Estimate(e.Data.Password);
            if (rating <= StrengthRating.Weak)
                report.Weak.Add(new HealthIssue(e, reason ?? $"{Describe(rating)} (about {bits:0} bits)"));

            var setOn = LastPasswordChange(e);
            var age = (now - setOn).TotalDays;
            if (age > OldAfterDays)
                report.Old.Add(new HealthIssue(e, $"Not changed for {AgeText(age)}"));

            if (e.ExpiryState == ExpiryState.Expired)
                report.Expired.Add(new HealthIssue(e, $"Expired on {e.Data.ExpiresOn:D}"));
        }

        foreach (var group in withPasswords.GroupBy(e => e.Data.Password, StringComparer.Ordinal).Where(g => g.Count() > 1))
            report.Reused.Add(group.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
        report.Reused.Sort((a, b) => b.Count.CompareTo(a.Count));
        return report;
    }

    /// <summary>When the current password was set: the newest password-history item, else when the entry was created.</summary>
    public static DateTimeOffset LastPasswordChange(VaultEntry e) =>
        e.Data.PasswordHistory.Count > 0 ? e.Data.PasswordHistory.Max(h => h.ChangedUtc) : e.CreatedUtc;

    private static string AgeText(double days) =>
        days >= 730 ? $"{(int)(days / 365)} years" : days >= 365 ? "over a year" : $"{(int)days} days";

    public static string Describe(StrengthRating r) => r switch
    {
        StrengthRating.VeryWeak => "Very weak",
        StrengthRating.Weak => "Weak",
        StrengthRating.Fair => "Fair",
        StrengthRating.Strong => "Strong",
        _ => "Very strong",
    };

    // ------------------------------------------------------------ strength estimate

    // The most common passwords from breach lists (lower case, leetspeak undone). Anything built
    // around one of these is guessed early.
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "password", "passw0rd", "123456", "12345678", "123456789", "1234567890", "qwerty", "qwertyuiop", "abc123",
        "letmein", "welcome", "monkey", "dragon", "football", "baseball", "iloveyou", "admin", "administrator",
        "login", "master", "sunshine", "princess", "shadow", "superman", "batman", "trustno", "starwars",
        "hello", "freedom", "whatever", "qazwsx", "michael", "jordan", "jennifer", "hunter", "soccer", "hockey",
        "killer", "charlie", "andrew", "thomas", "secret", "summer", "winter", "spring", "autumn", "fall",
        "january", "february", "march", "april", "june", "july", "august", "september", "october", "november",
        "december", "monday", "friday", "cheese", "computer", "internet", "google", "facebook", "pokemon",
        "minecraft", "changeme", "default", "guest", "root", "test", "pass", "love", "lovely", "flower",
        "purple", "orange", "banana", "chocolate", "pepper", "ginger", "maggie", "buster", "tigger", "ashley",
        "nicole", "daniel", "matthew", "robert", "william", "joshua", "access", "mustang", "harley", "ranger",
    };

    public static (StrengthRating Rating, double Bits, string? Reason) Estimate(string password)
    {
        if (password.Length == 0) return (StrengthRating.VeryWeak, 0, "Empty");

        int pool = 0;
        if (password.Any(char.IsAsciiLetterLower)) pool += 26;
        if (password.Any(char.IsAsciiLetterUpper)) pool += 26;
        if (password.Any(char.IsAsciiDigit)) pool += 10;
        if (password.Any(c => !char.IsAsciiLetterOrDigit(c) && c < 128)) pool += 33;
        if (password.Any(c => c >= 128)) pool += 100;

        // Collapse repeats ("aaaa") and runs ("abcd", "4321") before counting length.
        int effective = 1;
        for (int i = 1; i < password.Length; i++)
        {
            int step = password[i] - password[i - 1];
            bool repeat = step == 0;
            bool run = (step == 1 || step == -1) && i >= 2 && password[i - 1] - password[i - 2] == step;
            if (!repeat && !run) effective++;
        }
        double bits = effective * Math.Log2(Math.Max(pool, 2));

        string? reason = null;
        var normalized = Unleet(password.ToLowerInvariant());
        var lettersOnly = new string(normalized.Where(char.IsAsciiLetterLower).ToArray());
        var plainLetters = new string(password.ToLowerInvariant().Where(char.IsAsciiLetterLower).ToArray());
        if (Common.Contains(normalized) || Common.Contains(lettersOnly) || Common.Contains(plainLetters) ||
            Common.Contains(new string(normalized.Where(char.IsAsciiLetterOrDigit).ToArray())))
        {
            bits = Math.Min(bits, 20);
            reason = "A very common password";
        }
        else if (Common.Any(w => w.Length >= 5 && normalized.Contains(w)) && password.Length < 14)
        {
            bits = Math.Min(bits, 35);
            reason = "Built around a common word";
        }
        else if (System.Text.RegularExpressions.Regex.IsMatch(password, @"^[A-Za-z]+[0-9]{1,4}[!@#$%^&*?.]?$") && password.Length < 14)
        {
            // "Summer2024!" pattern: a word, a year or number, maybe one symbol.
            bits = Math.Min(bits, 38);
            reason = "Word + number pattern, which is guessed early";
        }

        if (password.Length < 8) { bits = Math.Min(bits, 30); reason ??= $"Only {password.Length} characters"; }

        var rating = bits switch
        {
            < 28 => StrengthRating.VeryWeak,
            < 45 => StrengthRating.Weak,
            < 60 => StrengthRating.Fair,
            < 80 => StrengthRating.Strong,
            _ => StrengthRating.VeryStrong,
        };
        return (rating, bits, reason);
    }

    private static string Unleet(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(c switch { '0' => 'o', '1' => 'i', '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', '@' => 'a', '$' => 's', '!' => 'i', _ => c });
        }
        // Undo only when it turns the whole thing into letters; "123456" should stay digits.
        var result = sb.ToString();
        return result.All(char.IsAsciiLetterLower) ? result : s;
    }

    // ------------------------------------------------------------ Have I Been Pwned

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VaultKeeper-password-manager");
        // Padding makes every response look the same size, so the network can't tell which prefix matched.
        client.DefaultRequestHeaders.Add("Add-Padding", "true");
        return client;
    }

    /// <summary>
    /// Checks passwords against Have I Been Pwned's list of breached passwords using k-anonymity:
    /// only the first 5 characters of each password's SHA-1 hash ever leave this PC.
    /// </summary>
    public static async Task CheckBreachesAsync(HealthReport report, IEnumerable<VaultEntry> entries,
                                                IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        report.Breached.Clear();
        var byHash = entries.Where(e => !e.IsTrashed && e.Data.Password.Length > 0)
            .GroupBy(e => Sha1Hex(e.Data.Password))
            .ToList();
        var prefixes = byHash.GroupBy(g => g.Key[..5]).ToList();
        int done = 0;
        foreach (var prefixGroup in prefixes)
        {
            ct.ThrowIfCancellationRequested();
            var body = await Http.GetStringAsync("https://api.pwnedpasswords.com/range/" + prefixGroup.Key, ct);
            var counts = ParseRange(body);
            foreach (var hashGroup in prefixGroup)
            {
                if (counts.TryGetValue(hashGroup.Key[5..], out var count) && count > 0)
                {
                    foreach (var e in hashGroup)
                        report.Breached.Add(new HealthIssue(e, $"Seen {count:N0} time{(count == 1 ? "" : "s")} in data breaches"));
                }
            }
            progress?.Report((++done, prefixes.Count));
        }
        report.BreachCheckDone = true;
    }

    public static string Sha1Hex(string password)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        try { return Convert.ToHexString(SHA1.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static Dictionary<string, long> ParseRange(string body)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body.Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (long.TryParse(line[(colon + 1)..].Trim(), out var n)) result[line[..colon].Trim()] = n;
        }
        return result;
    }
}
