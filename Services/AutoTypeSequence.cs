using System.Globalization;
using System.Text;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>One step of an auto-type sequence.</summary>
public abstract record AutoTypeStep;
public sealed record TypeText(string Text) : AutoTypeStep;
public sealed record PressKey(ushort VirtualKey, string Name) : AutoTypeStep;
public sealed record Pause(int Milliseconds) : AutoTypeStep;

/// <summary>
/// KeePass-style auto-type sequences, e.g. "{USERNAME}{TAB}{PASSWORD}{ENTER}". An entry can set its own in a
/// custom field named "Auto-Type". Supported: {USERNAME} {PASSWORD} {TOTP} {URL} {TITLE} {TAB} {ENTER}
/// {SPACE} {BACKSPACE} {ESC} {UP} {DOWN} {LEFT} {RIGHT} {HOME} {END} {DELAY n} {{} {}}, and plain text.
/// </summary>
public static class AutoTypeSequence
{
    public const string FieldName = "Auto-Type";
    public const string WindowFieldName = "Auto-Type Window";

    public static string DefaultFor(EntryData data) =>
        data.Username.Length > 0 ? "{USERNAME}{TAB}{PASSWORD}{ENTER}" : "{PASSWORD}{ENTER}";

    public static string SequenceFor(EntryData data) =>
        data.Fields.FirstOrDefault(f => f.Name.Trim().Equals(FieldName, StringComparison.OrdinalIgnoreCase) && f.Value.Trim().Length > 0)?.Value.Trim()
        ?? DefaultFor(data);

    private static readonly Dictionary<string, (ushort Vk, string Name)> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TAB"] = (0x09, "Tab"), ["ENTER"] = (0x0D, "Enter"), ["SPACE"] = (0x20, "Space"), ["BACKSPACE"] = (0x08, "Backspace"),
        ["BS"] = (0x08, "Backspace"), ["ESC"] = (0x1B, "Esc"), ["UP"] = (0x26, "Up"), ["DOWN"] = (0x28, "Down"),
        ["LEFT"] = (0x25, "Left"), ["RIGHT"] = (0x27, "Right"), ["HOME"] = (0x24, "Home"), ["END"] = (0x23, "End"),
        ["DELETE"] = (0x2E, "Delete"), ["DEL"] = (0x2E, "Delete"),
    };

    /// <summary>Turns a sequence into steps. Throws FormatException for unknown placeholders.</summary>
    public static List<AutoTypeStep> Parse(string sequence, EntryData data, Func<string?>? totp = null)
    {
        var steps = new List<AutoTypeStep>();
        var text = new StringBuilder();
        void Flush() { if (text.Length > 0) { steps.Add(new TypeText(text.ToString())); text.Clear(); } }

        for (int i = 0; i < sequence.Length; i++)
        {
            char c = sequence[i];
            if (c != '{') { text.Append(c); continue; }
            // "{{}" and "{}}" are literal braces.
            if (i + 2 < sequence.Length && sequence[i + 2] == '}' && (sequence[i + 1] == '{' || sequence[i + 1] == '}'))
            {
                text.Append(sequence[i + 1]);
                i += 2;
                continue;
            }
            int end = sequence.IndexOf('}', i + 1);
            if (end < 0) throw new FormatException("A { has no matching }.");
            var token = sequence[(i + 1)..end].Trim();
            i = end;

            var parts = token.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var name = parts.Length > 0 ? parts[0].ToUpperInvariant() : "";
            switch (name)
            {
                case "USERNAME": text.Append(data.Username); break;
                case "PASSWORD": text.Append(data.Password); break;
                case "URL": text.Append(data.Url); break;
                case "TITLE": text.Append(data.Title); break;
                case "TOTP":
                    var code = totp?.Invoke() ?? throw new FormatException("This entry has no 2FA code for {TOTP}.");
                    text.Append(code);
                    break;
                case "DELAY":
                    Flush();
                    if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
                        throw new FormatException("{DELAY} needs a number of milliseconds, e.g. {DELAY 500}.");
                    steps.Add(new Pause(Math.Clamp(ms, 0, 10_000)));
                    break;
                default:
                    if (!Keys.TryGetValue(name, out var key)) throw new FormatException($"Unknown placeholder {{{token}}}.");
                    Flush();
                    int repeat = parts.Length > 1 && int.TryParse(parts[1], out var r) ? Math.Clamp(r, 1, 50) : 1;
                    for (int k = 0; k < repeat; k++) steps.Add(new PressKey(key.Vk, key.Name));
                    break;
            }
        }
        Flush();
        return steps;
    }

    /// <summary>
    /// Does this entry belong to the window with this title? Matches an "Auto-Type Window" field (with * wildcards),
    /// the entry's title, or the site name from its URL (e.g. "github" for https://github.com).
    /// </summary>
    public static bool MatchesWindow(EntryData data, string windowTitle)
    {
        if (windowTitle.Length == 0) return false;
        var pattern = data.Fields.FirstOrDefault(f => f.Name.Trim().Equals(WindowFieldName, StringComparison.OrdinalIgnoreCase))?.Value.Trim();
        if (!string.IsNullOrEmpty(pattern)) return Wildcard(pattern, windowTitle);

        if (data.Title.Trim().Length >= 3 && windowTitle.Contains(data.Title.Trim(), StringComparison.CurrentCultureIgnoreCase)) return true;
        var site = SiteName(data.Url);
        return site is { Length: >= 4 } && windowTitle.Contains(site, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"https://login.github.com/x" → "github".</summary>
    public static string? SiteName(string url)
    {
        if (!Uri.TryCreate(url.Contains("://") ? url : "https://" + url, UriKind.Absolute, out var uri)) return null;
        var labels = uri.Host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length == 0) return null;
        if (labels.Length == 1) return labels[0];
        bool shortSecond = labels.Length >= 3 && labels[^2].Length <= 3 && labels[^1].Length == 2; // co.uk
        return shortSecond ? labels[^3] : labels[^2];
    }

    private static bool Wildcard(string pattern, string text)
    {
        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(text, regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
