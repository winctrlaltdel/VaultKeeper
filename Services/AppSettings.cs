using System.Text.Json;

namespace VaultKeeper.Services;

/// <summary>Preferences for this PC (stored unencrypted in the local vault file; never synced).</summary>
public sealed class AppSettings
{
    /// <summary>Lock after this many minutes without activity in VaultKeeper. 0 = never.</summary>
    public int AutoLockMinutes { get; set; } = 5;
    public bool LockOnWindowsLock { get; set; } = true;
    public bool LockOnSleep { get; set; } = true;
    /// <summary>Copied passwords are cleared from the clipboard after this many seconds.</summary>
    public int ClipboardClearSeconds { get; set; } = 30;
    /// <summary>Entries in the recycle bin are deleted for good after this many days. 0 = keep.</summary>
    public int RecycleBinDays { get; set; } = 30;
    /// <summary>Write an encrypted backup when the vault locks, if anything changed.</summary>
    public bool AutoBackup { get; set; }
    /// <summary>Where automatic backups go (null = Documents\VaultKeeper Backups).</summary>
    public string? BackupFolder { get; set; }
    /// <summary>How many automatic backups to keep.</summary>
    public int BackupKeep { get; set; } = 10;
    /// <summary>Global auto-type hotkey label (see AutoTypeHotkey.Choices); empty = off.</summary>
    public string AutoTypeHotkey { get; set; } = "Ctrl+Alt+A";
    /// <summary>Offer to sign in when an app whose window matches an entry comes to the front (Windows).</summary>
    public bool OfferAutoTypeSignIn { get; set; } = true;
    /// <summary>Apps (process names) the user asked never to get a sign-in offer for.</summary>
    public List<string> SignInOfferIgnoredApps { get; set; } = new();

    public AppSettings Copy() => FromJson(ToJson());

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static AppSettings FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AppSettings();
        try { return JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new AppSettings(); }
        catch (JsonException) { return new AppSettings(); }
    }
}

public sealed partial class VaultService
{
    private const string SettingsKey = "settings";
    private AppSettings? _settings;

    public AppSettings Settings => _settings ??= AppSettings.FromJson(_db.GetMetaString(SettingsKey));

    public event EventHandler? SettingsChanged;

    public void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        _db.SetMetaString(SettingsKey, settings.ToJson());
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }
}
