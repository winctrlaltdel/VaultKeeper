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
    };
}
