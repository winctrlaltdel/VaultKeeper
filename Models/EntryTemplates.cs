namespace VaultKeeper.Models;

/// <summary>Starting points for new entries: they set the icon and add the usual extra fields.</summary>
public sealed record EntryTemplate(string Type, string Name, string Glyph, string Color, (string Name, bool Protected)[] Fields)
{
    public EntryData Create() => new()
    {
        EntryType = Type,
        IconGlyph = Glyph,
        IconColor = Color,
        Fields = Fields.Select(f => new CustomField(f.Name, "", f.Protected)).ToList(),
    };
}

public static class EntryTemplates
{
    public static IReadOnlyList<EntryTemplate> All { get; } = new List<EntryTemplate>
    {
        new("login", "Login", "\uE8D7", "#0067C0", Array.Empty<(string, bool)>()),
        new("card", "Credit card", "\uE8C7", "#107C10",
            new[] { ("Cardholder name", false), ("Card number", true), ("Expiry (MM/YY)", false), ("Security code (CVV)", true), ("PIN", true) }),
        new("wifi", "Wi-Fi network", "\uE701", "#038387",
            new[] { ("Network name (SSID)", false), ("Security type", false) }),
        new("license", "Software license", "\uE8A5", "#5C2E91",
            new[] { ("License key", true), ("Licensed to", false), ("Version", false), ("Purchase date", false) }),
        new("note", "Secure note", "\uE70B", "#9D5D00", Array.Empty<(string, bool)>()),
        new("ssh", "SSH key", "\uE943", "#2D2D2D",
            new[] { ("Private key", true), ("Public key", false), ("Key passphrase", true), ("Host", false) }),
    };

    public static EntryTemplate For(string? type) => All.FirstOrDefault(t => t.Type == type) ?? All[0];
}
