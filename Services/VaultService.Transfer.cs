using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

public enum RestoreStatus { Ok, WrongPassphrase, NotABackup }

public sealed record RestoreResult(RestoreStatus Status, ImportSummary? Summary = null);

/// <summary>Importing from other password managers, and encrypted backups.</summary>
public sealed partial class VaultService
{
    private static class BackupMeta
    {
        public const string Format = "backup_format";
        public const string Salt = "backup_salt";
        public const string WrappedKey = "backup_wrapped_key";
        public const string LastHash = "backup_last_hash";
        public const string LastUtc = "backup_last_utc";
    }

    public const string BackupExtension = ".vkbackup";
    public const int BackupPassphraseMinLength = 12;

    // ================================================================ import

    /// <summary>
    /// Adds imported entries, creating folders as needed (folders with the same name and parent are reused).
    /// Entries that match an existing entry (title, username, URL and password) are skipped.
    /// </summary>
    public ImportSummary ImportEntries(IReadOnlyList<ImportedEntry> items, string? intoNewFolder, string sourceLabel,
                                       IReadOnlyList<string>? warnings = null, ISet<string>? skipIds = null)
    {
        var folders = GetFolders();
        int foldersCreated = 0;
        string? baseId = null;
        if (!string.IsNullOrWhiteSpace(intoNewFolder))
        {
            baseId = AddFolder(intoNewFolder.Trim()).Id;
            folders = GetFolders();
            foldersCreated++;
        }

        string? Resolve(List<string> path)
        {
            string? parent = baseId;
            foreach (var raw in path)
            {
                var name = raw.Trim();
                if (name.Length == 0) continue;
                var existing = folders.FirstOrDefault(f => f.ParentId == parent && string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (existing is null)
                {
                    existing = AddFolder(name, parent);
                    folders.Add(existing);
                    foldersCreated++;
                }
                parent = existing.Id;
            }
            return parent;
        }

        static string Key(EntryData d) => string.Join("\u0001",
            d.Title.Trim().ToLowerInvariant(), d.Username.Trim(), d.Url.Trim().TrimEnd('/').ToLowerInvariant(), d.Password);
        var existingKeys = new HashSet<string>(GetEntries().Where(e => !e.IsTrashed).Select(e => Key(e.Data)));

        int added = 0, duplicates = 0;
        foreach (var item in items)
        {
            if (item.SourceId is not null && skipIds is not null && skipIds.Contains(item.SourceId)) { duplicates++; continue; }
            if (!existingKeys.Add(Key(item.Data))) { duplicates++; continue; }
            item.Data.DeletedUtc = null;
            CreateEntry(item.Data, Resolve(item.FolderPath), $"Imported from {sourceLabel}");
            added++;
        }
        return new ImportSummary(added, duplicates, foldersCreated, warnings?.ToList() ?? new List<string>());
    }

    // ================================================================ backups

    public bool HasBackupPassphrase => _db.GetMeta(BackupMeta.WrappedKey) is not null;

    public DateTimeOffset? LastBackupUtc =>
        DateTimeOffset.TryParse(_db.GetMetaString(BackupMeta.LastUtc), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    /// <summary>Wraps the vault key with a backup passphrase (Argon2id) so backups open on any PC.</summary>
    public async Task SetBackupPassphraseAsync(string passphrase)
    {
        var key = RequireKey();
        EnsureSyncIdentity();
        var salt = CryptoService.RandomBytes(CryptoService.SaltSize);
        var kek = await Task.Run(() => CryptoService.DeriveKeyArgon2id(passphrase, salt));
        try
        {
            _db.SetMetaMany(new Dictionary<string, byte[]>
            {
                [BackupMeta.Salt] = salt,
                [BackupMeta.WrappedKey] = CryptoService.Encrypt(kek, key, CryptoService.Aad("backup-key")),
            });
            _db.DeleteMeta(BackupMeta.LastHash); // next automatic backup uses the new passphrase
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Writes an encrypted backup that opens with the backup passphrase.</summary>
    public void CreateBackup(string path)
    {
        RequireKey();
        if (!HasBackupPassphrase) throw new InvalidOperationException("Set a backup passphrase first.");
        lock (_syncLock)
        {
            var temp = Path.Combine(DataFolder, "backup-outgoing.tmp");
            _db.CreatePortableSnapshot(temp, new[] { SyncMeta.VaultId, SyncMeta.KeyCheck, BackupMeta.Salt, BackupMeta.WrappedKey });
            try
            {
                new VaultDatabase(temp).SetMetaString(BackupMeta.Format, "1");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                var writing = path + ".writing";
                File.Copy(temp, writing, overwrite: true);
                File.Move(writing, path, overwrite: true);
            }
            finally
            {
                TryDelete(temp);
            }
            _db.SetMetaString(BackupMeta.LastHash, _db.ContentHash());
            _db.SetMetaString(BackupMeta.LastUtc, DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        }
    }

    public static string DefaultBackupFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VaultKeeper Backups");

    /// <summary>
    /// Automatic backup, called when the vault locks or the app closes: writes a new backup only when
    /// something changed since the last one, and keeps the newest few.
    /// </summary>
    public string? AutoBackupIfDue()
    {
        try
        {
            var s = Settings;
            if (!s.AutoBackup || _vaultKey is null || !HasBackupPassphrase) return null;
            if (_db.GetMetaString(BackupMeta.LastHash) == _db.ContentHash()) return null;
            var folder = string.IsNullOrWhiteSpace(s.BackupFolder) ? DefaultBackupFolder : s.BackupFolder!;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"VaultKeeper-{DateTime.Now:yyyy-MM-dd-HHmmss}{BackupExtension}");
            CreateBackup(path);
            var old = new DirectoryInfo(folder).GetFiles("VaultKeeper-*" + BackupExtension)
                .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Math.Max(1, s.BackupKeep));
            foreach (var f in old) TryDelete(f.FullName);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine("Automatic backup failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Brings back entries from a backup. Entries that still exist here (including in the recycle bin) are
    /// left as they are; anything missing is added back in its folder. Nothing in this vault is overwritten.
    /// </summary>
    public async Task<RestoreResult> RestoreBackupAsync(string path, string passphrase)
    {
        RequireKey();
        var temp = Path.Combine(DataFolder, "backup-incoming.tmp");
        File.Copy(path, temp, overwrite: true);
        try
        {
            Dictionary<string, byte[]> meta;
            try { meta = VaultDatabase.ReadMetaFromFile(temp); }
            catch (Microsoft.Data.Sqlite.SqliteException) { return new RestoreResult(RestoreStatus.NotABackup); }
            if (!meta.TryGetValue(BackupMeta.Salt, out var salt) || !meta.TryGetValue(BackupMeta.WrappedKey, out var wrapped))
                return new RestoreResult(RestoreStatus.NotABackup);

            var kek = await Task.Run(() => CryptoService.DeriveKeyArgon2id(passphrase, salt));
            byte[] backupKey;
            try { backupKey = CryptoService.Decrypt(kek, wrapped, CryptoService.Aad("backup-key")); }
            catch (CryptographicException) { return new RestoreResult(RestoreStatus.WrongPassphrase); }
            finally { CryptographicOperations.ZeroMemory(kek); }

            try
            {
                var db = new VaultDatabase(temp);
                T Open<T>(byte[] blob, string context)
                {
                    var json = CryptoService.Decrypt(backupKey, blob, CryptoService.Aad(context));
                    try { return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new CryptographicException("Empty record."); }
                    finally { CryptographicOperations.ZeroMemory(json); }
                }

                var folders = new List<VaultFolder>();
                foreach (var row in db.GetFolders())
                {
                    try { var f = Open<FolderData>(row.Data, FolderAad(row.Id)); folders.Add(new VaultFolder(row.Id, f.Name, row.SortOrder, f.ParentId)); }
                    catch (CryptographicException) { }
                }
                var paths = FolderTree.Order(folders).ToDictionary(n => n.Folder.Id, n => n.Path.Split(" / ").ToList());

                var items = new List<ImportedEntry>();
                var warnings = new List<string>();
                foreach (var row in db.GetEntries())
                {
                    try
                    {
                        var data = Open<EntryData>(row.Data, EntryAad(row.Id));
                        if (data.DeletedUtc is not null) continue; // it was in the recycle bin when backed up
                        items.Add(new ImportedEntry
                        {
                            SourceId = row.Id,
                            Data = data,
                            FolderPath = row.FolderId is string fid && paths.TryGetValue(fid, out var p) ? p : new List<string>(),
                        });
                    }
                    catch (CryptographicException)
                    {
                        warnings.Add("One entry in the backup couldn't be read and was skipped.");
                    }
                }

                var stillHere = new HashSet<string>(_db.GetEntries().Select(e => e.Id));
                var summary = ImportEntries(items, null, "backup " + Path.GetFileName(path), warnings, stillHere);
                return new RestoreResult(RestoreStatus.Ok, summary);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(backupKey);
            }
        }
        finally
        {
            TryDelete(temp);
        }
    }
}
