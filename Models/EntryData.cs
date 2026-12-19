namespace VaultKeeper.Models;

/// <summary>
/// Everything about an entry that gets encrypted. The whole object is serialized to JSON
/// and sealed with AES-256-GCM before it touches the database.
/// </summary>
public sealed class EntryData
{
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Url { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public string Notes { get; set; } = "";

    public bool ExpiresEnabled { get; set; }
    public DateOnly? ExpiresOn { get; set; }

    public string IconGlyph { get; set; } = IconCatalog.DefaultGlyph;
    public string IconColor { get; set; } = IconCatalog.DefaultColor;
    /// <summary>Optional user-supplied image (PNG/JPG/ICO bytes). Overrides the glyph when set.</summary>
    public byte[]? CustomIcon { get; set; }

    /// <summary>login, card, wifi, license, note or ssh (see EntryTemplates).</summary>
    public string EntryType { get; set; } = "login";

    /// <summary>Extra fields: security questions, PINs, recovery codes, card numbers...</summary>
    public List<CustomField> Fields { get; set; } = new();

    /// <summary>Small encrypted files (license keys, recovery PDFs...).</summary>
    public List<EntryAttachment> Attachments { get; set; } = new();

    /// <summary>Earlier passwords, newest first (kept encrypted with the entry).</summary>
    public List<PasswordHistoryItem> PasswordHistory { get; set; } = new();

    /// <summary>Set while the entry is in the recycle bin.</summary>
    public DateTimeOffset? DeletedUtc { get; set; }

    public EntryData Clone() => new()
    {
        Title = Title,
        Username = Username,
        Password = Password,
        Url = Url,
        Tags = new List<string>(Tags),
        Notes = Notes,
        ExpiresEnabled = ExpiresEnabled,
        ExpiresOn = ExpiresOn,
        IconGlyph = IconGlyph,
        IconColor = IconColor,
        CustomIcon = CustomIcon?.ToArray(),
        EntryType = EntryType,
        Fields = Fields.Select(f => f with { }).ToList(),
        Attachments = Attachments.Select(a => a with { Data = a.Data.ToArray() }).ToList(),
        PasswordHistory = PasswordHistory.Select(h => h with { }).ToList(),
        DeletedUtc = DeletedUtc,
    };
}

public sealed record CustomField(string Name, string Value, bool Protected);

public sealed record EntryAttachment(string Name, byte[] Data, DateTimeOffset AddedUtc);

public sealed record PasswordHistoryItem(string Password, DateTimeOffset ChangedUtc);
