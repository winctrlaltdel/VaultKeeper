using System.Globalization;
using System.Reflection;

namespace VaultKeeper.Helpers;

/// <summary>Version information and the GitHub project the app comes from.</summary>
public static class AppInfo
{
    public const string GitHubOwner = "winctrlaltdel";
    public const string GitHubRepo = "VaultKeeper";
    public static string RepoUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}";
    public static string ReleasesUrl => RepoUrl + "/releases";
    public static string IssuesUrl => RepoUrl + "/issues";

    // The app's own assembly (VaultKeeper.exe on Windows, vaultkeeper on Linux). On Linux this class lives in the
    // shared core library, whose version isn't the app's.
    private static Assembly AppAssembly => Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly;

    /// <summary>Release label, e.g. "b1.2" (InformationalVersion in the project file).</summary>
    public static string Label { get; } =
        AppAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    /// <summary>Four-part file version, e.g. 1.2.0.0.</summary>
    public static Version FileVersion { get; } = AppAssembly.GetName().Version ?? new Version(0, 0);

    /// <summary>
    /// Parses "b1.2", "v1.3.0", "1.3" or "1.3.0-beta". Returns null if it isn't a version. The "b1.x" betas
    /// sort before v1.0 (as 0.1.x).
    /// </summary>
    public static ParsedVersion? Parse(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        bool beta = false, betaSeries = false;
        if (text.StartsWith('b') || text.StartsWith('B')) { beta = true; betaSeries = true; text = text[1..]; }
        int dash = text.IndexOf('-');
        if (dash >= 0)
        {
            beta |= text[(dash + 1)..].Contains("beta", StringComparison.OrdinalIgnoreCase);
            text = text[..dash];
        }
        var parts = text.Split('.');
        var numbers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
        }
        if (numbers.Length == 0) return null;
        // The "b1.x" betas came before v1.0, so they sort as 0.1.x.
        if (betaSeries) numbers = new[] { 0 }.Concat(numbers).ToArray();
        return new ParsedVersion(numbers, beta);
    }
}

/// <summary>A version number; a full release sorts after a beta with the same number.</summary>
public sealed record ParsedVersion(int[] Numbers, bool Beta) : IComparable<ParsedVersion>
{
    public int CompareTo(ParsedVersion? other)
    {
        if (other is null) return 1;
        int length = Math.Max(Numbers.Length, other.Numbers.Length);
        for (int i = 0; i < length; i++)
        {
            int a = i < Numbers.Length ? Numbers[i] : 0;
            int b = i < other.Numbers.Length ? other.Numbers[i] : 0;
            if (a != b) return a.CompareTo(b);
        }
        return Beta == other.Beta ? 0 : (Beta ? -1 : 1);
    }
}
