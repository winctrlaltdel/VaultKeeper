using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

public enum CredentialType { Pin, Password }

public enum UnlockStatus { Success, WrongSecret, LockedOut, WrongWindowsAccount }

public sealed record UnlockResult(UnlockStatus Status, TimeSpan RetryAfter = default);

/// <summary>
/// The vault. Key hierarchy:
///
///   PIN / password ──PBKDF2-SHA256 (600k, random salt)──► KEK (never stored)
///   Vault key (random 256-bit) ──AES-256-GCM with KEK──► wrapped key
///   wrapped key ──Windows DPAPI (current user)──► stored in meta table
///
/// Every entry, folder name and history row is encrypted with the vault key.
/// The PIN/password itself is never stored, not even as a hash.
/// </summary>
public sealed partial class VaultService
{
    private static readonly Lazy<VaultService> LazyInstance = new(() => new VaultService());
    public static VaultService Instance => LazyInstance.Value;

    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("VaultKeeper/DPAPI/v1");
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Brute-force throttling on the lock screen.
    private const int FreeAttempts = 5;
    private static readonly TimeSpan BaseLockout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);

    private static class Meta
    {
        public const string CredentialType = "credential_type";
        public const string Kdf = "kdf";
        public const string Salt = "kdf_salt";
        public const string Iterations = "kdf_iterations";
        public const string WrappedKey = "wrapped_key";
        public const string FailedAttempts = "failed_attempts";
        public const string LockoutUntil = "lockout_until";
    }

    private readonly VaultDatabase _db;
    private byte[]? _vaultKey;

    private VaultService()
    {
        DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VaultKeeper");
        Directory.CreateDirectory(DataFolder);
        _db = new VaultDatabase(Path.Combine(DataFolder, "vault.db"));
    }

    public string DataFolder { get; }
    public string DatabasePath => _db.FilePath;
    public bool IsInitialized => _db.GetMeta(Meta.WrappedKey) is not null;
    public bool IsUnlocked => _vaultKey is not null;

    public CredentialType CurrentCredentialType =>
        _db.GetMetaString(Meta.CredentialType) == "password" ? CredentialType.Password : CredentialType.Pin;

    // ================================================================ setup / unlock

    public async Task CreateAsync(string secret, CredentialType type)
    {
        if (IsInitialized) throw new InvalidOperationException("A vault already exists.");
        var vaultKey = CryptoService.RandomBytes(CryptoService.KeySize);
        var record = await Task.Run(() => WrapKey(vaultKey, secret));
        SaveKeyRecord(record, type);
        _vaultKey = vaultKey;
        RememberFactor(null);
        EnsureSyncIdentity();
    }

    /// <param name="factor">Key-file hash or YubiKey response, when a second factor is set up.</param>
    public async Task<UnlockResult> UnlockAsync(string secret, byte[]? factor = null)
    {
        var remaining = GetLockoutRemaining();
        if (remaining > TimeSpan.Zero) return new UnlockResult(UnlockStatus.LockedOut, remaining);

        var (status, key) = await Task.Run(() => Unwrap(secret, factor));
        switch (status)
        {
            case UnlockStatus.Success:
                _db.DeleteMeta(Meta.FailedAttempts, Meta.LockoutUntil);
                _vaultKey = key;
                RememberFactor(factor);
                if (_db.GetMetaString(Meta.Kdf) != KdfArgon2id)
                {
                    // Vaults from b1.3 and earlier used PBKDF2: re-protect with Argon2id now that we have the PIN.
                    var type = CurrentCredentialType;
                    var upgraded = await Task.Run(() => WrapKey(key!, secret, factor));
                    SaveKeyRecord(upgraded, type);
                }
                return new UnlockResult(UnlockStatus.Success);

            case UnlockStatus.WrongSecret:
                return new UnlockResult(UnlockStatus.WrongSecret, RegisterFailure());

            default:
                return new UnlockResult(status);
        }
    }

    public void Lock()
    {
        lock (_syncLock) // never wipe the key while a background sync is using it
        {
            if (_vaultKey is not null)
            {
                CryptographicOperations.ZeroMemory(_vaultKey);
                _vaultKey = null;
            }
            RememberFactor(null);
            ForgetShareKeys();
        }
    }

    /// <summary>Raised after any local change to entries or folders (cloud sync listens to this).</summary>
    public event EventHandler? DataChanged;

    private void OnDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Re-wraps the same vault key under a new PIN/password. No entries need re-encrypting.</summary>
    public async Task<bool> ChangeCredentialAsync(string currentSecret, string newSecret, CredentialType newType)
    {
        var key = RequireKey();
        var factor = CurrentFactorOrThrow();
        var (status, verified) = await Task.Run(() => Unwrap(currentSecret, factor));
        if (status != UnlockStatus.Success || verified is null) return false;
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(verified, key)) return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(verified);
        }

        var record = await Task.Run(() => WrapKey(key, newSecret, factor));
        SaveKeyRecord(record, newType);
        return true;
    }

    public TimeSpan GetLockoutRemaining()
    {
        var text = _db.GetMetaString(Meta.LockoutUntil);
        if (text is null || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until))
        {
            return TimeSpan.Zero;
        }
        var remaining = until - DateTimeOffset.UtcNow;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private const string KdfArgon2id = "argon2id";

    private sealed record KeyRecord(byte[] Salt, int Iterations, byte[] ProtectedWrappedKey);

    /// <summary>Wraps the vault key under a PIN/password with Argon2id (iterations field = 0).</summary>
    private static KeyRecord WrapKey(byte[] vaultKey, string secret, byte[]? factor = null)
    {
        var salt = CryptoService.RandomBytes(CryptoService.SaltSize);
        const int iterations = 0;
        var kek = CombineFactor(CryptoService.DeriveKeyArgon2id(secret, salt), factor);
        try
        {
            var wrapped = CryptoService.Encrypt(kek, vaultKey, CryptoService.Aad("vault-key"));
            // DPAPI ties the file to this Windows account: a copied vault.db is useless elsewhere,
            // which is what makes a short PIN reasonable against offline guessing.
            var protectedBlob = ProtectedData.Protect(wrapped, DpapiEntropy, DataProtectionScope.CurrentUser);
            CryptographicOperations.ZeroMemory(wrapped);
            return new KeyRecord(salt, iterations, protectedBlob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private void SaveKeyRecord(KeyRecord record, CredentialType type)
    {
        _db.SetMetaMany(new Dictionary<string, byte[]>
        {
            [Meta.CredentialType] = Encoding.UTF8.GetBytes(type == CredentialType.Password ? "password" : "pin"),
            [Meta.Kdf] = Encoding.UTF8.GetBytes(KdfArgon2id),
            [Meta.Salt] = record.Salt,
            [Meta.Iterations] = Encoding.UTF8.GetBytes(record.Iterations.ToString(CultureInfo.InvariantCulture)),
            [Meta.WrappedKey] = record.ProtectedWrappedKey,
        });
    }

    private (UnlockStatus Status, byte[]? Key) Unwrap(string secret, byte[]? factor = null)
    {
        var salt = _db.GetMeta(Meta.Salt) ?? throw new InvalidOperationException("Vault metadata is missing.");
        var protectedKey = _db.GetMeta(Meta.WrappedKey) ?? throw new InvalidOperationException("Vault metadata is missing.");
        var iterations = int.Parse(_db.GetMetaString(Meta.Iterations) ?? "0", CultureInfo.InvariantCulture);

        byte[] wrapped;
        try
        {
            wrapped = ProtectedData.Unprotect(protectedKey, DpapiEntropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return (UnlockStatus.WrongWindowsAccount, null);
        }

        var kek = CombineFactor(_db.GetMetaString(Meta.Kdf) == KdfArgon2id
            ? CryptoService.DeriveKeyArgon2id(secret, salt)
            : CryptoService.DeriveKey(secret, salt, iterations), factor);
        try
        {
            return (UnlockStatus.Success, CryptoService.Decrypt(kek, wrapped, CryptoService.Aad("vault-key")));
        }
        catch (CryptographicException)
        {
            return (UnlockStatus.WrongSecret, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(wrapped);
        }
    }

    private TimeSpan RegisterFailure()
    {
        int failures = (int.TryParse(_db.GetMetaString(Meta.FailedAttempts), out var n) ? n : 0) + 1;
        _db.SetMetaString(Meta.FailedAttempts, failures.ToString(CultureInfo.InvariantCulture));
        if (failures < FreeAttempts) return TimeSpan.Zero;

        int exponent = Math.Min(failures - FreeAttempts, 10);
        var delay = TimeSpan.FromTicks(Math.Min(BaseLockout.Ticks * (1L << exponent), MaxLockout.Ticks));
        _db.SetMetaString(Meta.LockoutUntil, DateTimeOffset.UtcNow.Add(delay).ToString("o", CultureInfo.InvariantCulture));
        return delay;
    }

    // ================================================================ folders

    public List<VaultFolder> GetFolders()
    {
        var list = new List<VaultFolder>();
        foreach (var row in _db.GetFolders())
        {
            try
            {
                var data = OpenJson<FolderData>(row.Data, FolderAad(row.Id));
                list.Add(new VaultFolder(row.Id, data.Name, row.SortOrder, data.ParentId));
            }
            catch (CryptographicException ex)
            {
                Debug.WriteLine($"Skipping unreadable folder {row.Id}: {ex.Message}");
            }
        }
        return list;
    }

    public VaultFolder AddFolder(string name, string? parentId = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var sort = _db.InsertFolder(id, SealJson(new FolderData(name.Trim(), parentId), FolderAad(id)));
        OnDataChanged();
        return new VaultFolder(id, name.Trim(), sort, parentId);
    }

    public void RenameFolder(string folderId, string newName)
    {
        var parent = GetFolders().FirstOrDefault(f => f.Id == folderId)?.ParentId;
        _db.UpdateFolder(folderId, SealJson(new FolderData(newName.Trim(), parent), FolderAad(folderId)));
        OnDataChanged();
    }

    /// <summary>Moves a folder under another folder (or to the top level with null).</summary>
    public void MoveFolder(string folderId, string? newParentId)
    {
        var folders = GetFolders();
        var folder = folders.FirstOrDefault(f => f.Id == folderId) ?? throw new InvalidOperationException("Folder not found.");
        if (newParentId is not null && FolderTree.SelfAndDescendants(folders, folderId).Contains(newParentId))
            throw new InvalidOperationException("A folder can't be moved inside itself.");
        _db.UpdateFolder(folderId, SealJson(new FolderData(folder.Name, newParentId), FolderAad(folderId)));
        OnDataChanged();
    }

    public void DeleteFolder(string folderId)
    {
        // Subfolders move up to the deleted folder's parent.
        var folders = GetFolders();
        var parentId = folders.FirstOrDefault(f => f.Id == folderId)?.ParentId;
        foreach (var child in folders.Where(f => f.ParentId == folderId))
            _db.UpdateFolder(child.Id, SealJson(new FolderData(child.Name, parentId), FolderAad(child.Id)));
        var name = FolderName(folderId);
        var history = _db.GetEntryIdsInFolder(folderId)
            .Select(id => (id, SealJson(new HistoryRecord("Moved", $"Folder \"{name}\" was deleted; moved to \"No folder\""), HistoryAad(id))))
            .ToList();
        _db.DeleteFolder(folderId, history, DateTimeOffset.UtcNow);
        OnDataChanged();
    }

    private string FolderName(string? folderId) =>
        folderId is null ? "No folder" : GetFolders().FirstOrDefault(f => f.Id == folderId)?.Name ?? "No folder";

    // ================================================================ entries

    public List<VaultEntry> GetEntries()
    {
        var list = new List<VaultEntry>();
        foreach (var row in _db.GetEntries())
        {
            try
            {
                var data = OpenJson<EntryData>(row.Data, EntryAad(row.Id));
                list.Add(new VaultEntry(row.Id, row.FolderId, data, row.CreatedUtc, row.UpdatedUtc));
            }
            catch (CryptographicException ex)
            {
                Debug.WriteLine($"Skipping unreadable entry {row.Id}: {ex.Message}");
            }
        }
        return list;
    }

    public VaultEntry CreateEntry(EntryData data, string? folderId, string? note = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var copy = data.Clone();

        var parts = new List<string>();
        if (note is not null) parts.Add(note);
        if (folderId is not null) parts.Add($"In folder \"{FolderName(folderId)}\"");
        var details = parts.Count > 0 ? string.Join("; ", parts) : null;
        var history = new List<byte[]> { SealJson(new HistoryRecord("Created", details), HistoryAad(id)) };
        if (copy.ExpiresEnabled && copy.ExpiresOn is DateOnly d)
        {
            history.Add(SealJson(new HistoryRecord("Expiration set", $"Expires on {d.ToString("D", CultureInfo.CurrentCulture)}"), HistoryAad(id)));
        }

        _db.SaveEntry(id, folderId, SealJson(copy, EntryAad(id)), now, now, isNew: true, history);
        OnDataChanged();
        return new VaultEntry(id, folderId, copy, now, now);
    }

    /// <summary>Saves changes and writes one history row per kind of change. Returns false if nothing changed.</summary>
    public bool UpdateEntry(VaultEntry entry, EntryData updated, string? newFolderId)
    {
        var before = entry.Data;
        var after = updated.Clone();
        const int MaxPasswordHistory = 20;

        var changed = new List<string>();
        if (!Same(before.Title, after.Title)) changed.Add("Name/Title");
        if (!Same(before.Username, after.Username)) changed.Add("Username");
        if (!Same(before.Url, after.Url)) changed.Add("URL");
        if (!before.Tags.SequenceEqual(after.Tags, StringComparer.Ordinal)) changed.Add("Tags");
        if (!Same(before.Notes, after.Notes)) changed.Add("Notes");
        if (!Same(before.IconGlyph, after.IconGlyph) || !Same(before.IconColor, after.IconColor) ||
            !SameBytes(before.CustomIcon, after.CustomIcon))
        {
            changed.Add("Icon");
        }

        var events = new List<HistoryRecord>();
        if (!Same(before.Password, after.Password))
        {
            events.Add(new HistoryRecord("Password changed", "The previous password is kept under Previous passwords in this log."));
            after.PasswordHistory = before.PasswordHistory.Select(h => h with { }).ToList();
            if (before.Password.Length > 0)
            {
                after.PasswordHistory.Insert(0, new PasswordHistoryItem(before.Password, DateTimeOffset.UtcNow));
                if (after.PasswordHistory.Count > MaxPasswordHistory)
                    after.PasswordHistory.RemoveRange(MaxPasswordHistory, after.PasswordHistory.Count - MaxPasswordHistory);
            }
        }
        if (before.ExpiresEnabled != after.ExpiresEnabled || before.ExpiresOn != after.ExpiresOn)
        {
            events.Add(after.ExpiresEnabled && after.ExpiresOn is DateOnly d
                ? new HistoryRecord("Expiration set", $"Expires on {d.ToString("D", CultureInfo.CurrentCulture)}")
                : new HistoryRecord("Expiration removed", null));
        }
        if (!before.Fields.SequenceEqual(after.Fields)) changed.Add("Custom fields");
        if (before.Attachments.Count != after.Attachments.Count ||
            before.Attachments.Zip(after.Attachments).Any(p => p.First.Name != p.Second.Name || !p.First.Data.AsSpan().SequenceEqual(p.Second.Data)))
            changed.Add("Attachments");
        if (before.EntryType != after.EntryType) changed.Add("Type");
        if (before.DeletedUtc is null && after.DeletedUtc is not null) events.Add(new HistoryRecord("Moved to recycle bin", null));
        if (before.DeletedUtc is not null && after.DeletedUtc is null) events.Add(new HistoryRecord("Restored from recycle bin", null));

        if (changed.Count > 0)
        {
            events.Add(new HistoryRecord("Updated", "Changed: " + string.Join(", ", changed)));
        }
        if (entry.FolderId != newFolderId)
        {
            events.Add(new HistoryRecord("Moved", $"From \"{FolderName(entry.FolderId)}\" to \"{FolderName(newFolderId)}\""));
        }

        if (events.Count == 0) return false;

        var history = events.Select(e => SealJson(e, HistoryAad(entry.Id))).ToList();
        _db.SaveEntry(entry.Id, newFolderId, SealJson(after, EntryAad(entry.Id)), entry.CreatedUtc,
                      DateTimeOffset.UtcNow, isNew: false, history);
        OnDataChanged();
        return true;
    }

    public void TrashEntry(VaultEntry entry)
    {
        var data = entry.Data.Clone();
        data.DeletedUtc = DateTimeOffset.UtcNow;
        UpdateEntry(entry, data, entry.FolderId);
    }

    public void RestoreEntry(VaultEntry entry)
    {
        var data = entry.Data.Clone();
        data.DeletedUtc = null;
        UpdateEntry(entry, data, entry.FolderId);
    }

    /// <summary>Deletes recycle-bin entries older than the given number of days (0 = keep). Returns how many.</summary>
    public int PurgeRecycleBin(int olderThanDays)
    {
        if (olderThanDays <= 0 || !IsUnlocked) return 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-olderThanDays);
        var old = GetEntries().Where(e => e.Data.DeletedUtc is DateTimeOffset d && d < cutoff).ToList();
        foreach (var e in old) DeleteEntry(e.Id);
        return old.Count;
    }

    public void DeleteEntry(string entryId)
    {
        _db.DeleteEntry(entryId);
        OnDataChanged();
    }

    public List<HistoryEvent> GetHistory(string entryId)
    {
        var list = new List<HistoryEvent>();
        foreach (var row in _db.GetHistory(entryId))
        {
            try
            {
                var rec = OpenJson<HistoryRecord>(row.Data, HistoryAad(entryId));
                list.Add(new HistoryEvent(row.TimestampUtc, rec.Action, rec.Details));
            }
            catch (CryptographicException)
            {
                list.Add(new HistoryEvent(row.TimestampUtc, "(unreadable record)", null));
            }
        }
        return list;
    }

    // ================================================================ helpers

    private byte[] RequireKey() => _vaultKey ?? throw new InvalidOperationException("The vault is locked.");

    private byte[] SealJson<T>(T value, string context)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        try
        {
            return CryptoService.Encrypt(RequireKey(), json, CryptoService.Aad(context));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    private T OpenJson<T>(byte[] blob, string context)
    {
        var json = CryptoService.Decrypt(RequireKey(), blob, CryptoService.Aad(context));
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                   ?? throw new CryptographicException("Empty record.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    private static string EntryAad(string id) => "entry:" + id;
    private static string FolderAad(string id) => "folder:" + id;
    private static string HistoryAad(string entryId) => "history:" + entryId;

    private static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);

    private static bool SameBytes(byte[]? a, byte[]? b) =>
        (a is null || a.Length == 0) ? (b is null || b.Length == 0) : (b is not null && a.AsSpan().SequenceEqual(b));
}

public static class CredentialRules
{
    public const int PinMin = 4;
    public const int PinMax = 8;
    public const int PasswordMin = 8;

    /// <summary>Returns an error message, or null if the secret is acceptable.</summary>
    public static string? Validate(CredentialType type, string secret, string confirm)
    {
        if (type == CredentialType.Pin)
        {
            if (secret.Length < PinMin || secret.Length > PinMax) return $"Your PIN must be {PinMin} to {PinMax} digits.";
            if (!secret.All(char.IsAsciiDigit)) return "Your PIN can only contain digits (0-9).";
        }
        else if (secret.Length < PasswordMin)
        {
            return $"Your password must be at least {PasswordMin} characters.";
        }

        return secret == confirm ? null : "The two entries don't match.";
    }
}
