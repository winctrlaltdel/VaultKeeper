using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VaultKeeper.Services;

public enum SyncSetupStatus { Ok, WrongPassphrase, DifferentVault, NotAVault, FolderUnavailable }

public sealed record SyncResult(bool PulledChanges, bool Pushed, DateTimeOffset WhenUtc);

/// <summary>
/// Cloud sync through the desktop app of a cloud storage provider (Google Drive, OneDrive, Dropbox,
/// iCloud Drive, Box...). VaultKeeper keeps its working database local and writes an encrypted copy,
/// "vault.vkvault", into a VaultKeeper folder inside the provider's synced folder.
///
/// The cloud copy can't use this PC's Windows DPAPI protection (another PC must open it), so its vault
/// key is wrapped with a separate sync passphrase (PBKDF2-SHA256 + AES-256-GCM). Entry data in the
/// copy is the same AES-256-GCM ciphertext as on disk here.
/// </summary>
public sealed partial class VaultService
{
    public const string CloudSubfolder = "VaultKeeper";
    public const string CloudFileName = "vault.vkvault";
    public const int SyncPassphraseMinLength = 12;

    private static class SyncMeta
    {
        public const string VaultId = "vault_id";
        public const string KeyCheck = "key_check";
        public const string PortableSalt = "portable_salt";
        public const string PortableIterations = "portable_iterations";
        public const string PortableKey = "portable_wrapped_key";
        public const string Folder = "sync_folder";
        public const string Provider = "sync_provider";
        public const string WarningAck = "sync_warning_ack";
        public const string LastSync = "sync_last_utc";
    }

    /// <summary>The only meta values that go into the cloud copy.</summary>
    private static readonly string[] PortableMetaKeys =
    {
        SyncMeta.VaultId, SyncMeta.KeyCheck, SyncMeta.PortableSalt, SyncMeta.PortableIterations, SyncMeta.PortableKey, "kdf",
    };

    private static readonly byte[] KeyCheckPlaintext = Encoding.UTF8.GetBytes("VaultKeeper key check v1");
    private readonly object _syncLock = new();

    public bool IsSyncEnabled => !string.IsNullOrEmpty(_db.GetMetaString(SyncMeta.Folder));
    public string? SyncFolder => _db.GetMetaString(SyncMeta.Folder);
    public string? SyncProvider => _db.GetMetaString(SyncMeta.Provider);
    public string? CurrentCloudFilePath => SyncFolder is { Length: > 0 } f ? CloudFilePath(f) : null;

    /// <summary>Last cloud file timestamp this PC has seen; used to notice uploads from other devices.</summary>
    public string? LastSeenCloudStamp { get; private set; }

    public bool SyncWarningAcknowledged
    {
        get => _db.GetMetaString(SyncMeta.WarningAck) == "1";
        set { if (value) _db.SetMetaString(SyncMeta.WarningAck, "1"); else _db.DeleteMeta(SyncMeta.WarningAck); }
    }

    public DateTimeOffset? LastSyncUtc =>
        DateTimeOffset.TryParse(_db.GetMetaString(SyncMeta.LastSync), CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out var t) ? t : null;

    public static string CloudFilePath(string folder) => Path.Combine(folder, CloudSubfolder, CloudFileName);

    public string? GetCloudStamp()
    {
        var path = CurrentCloudFilePath;
        if (path is null) return null;
        var info = new FileInfo(path);
        return info.Exists ? $"{info.LastWriteTimeUtc.Ticks}:{info.Length}" : "missing";
    }

    // ================================================================ setup

    /// <summary>Turns on sync for this (unlocked) vault, creating or re-linking the cloud copy.</summary>
    public async Task<SyncSetupStatus> EnableSyncAsync(string folder, string providerName, string passphrase)
    {
        var key = RequireKey();
        EnsureSyncIdentity();
        if (!Directory.Exists(folder)) return SyncSetupStatus.FolderUnavailable;

        var cloudFile = CloudFilePath(folder);
        if (File.Exists(cloudFile))
        {
            // Already synced from another PC: it must be this same vault, with the same passphrase.
            var temp = CopyToTemp(cloudFile, "inspect");
            try
            {
                var meta = VaultDatabase.ReadMetaFromFile(temp);
                if (!meta.TryGetValue(SyncMeta.VaultId, out var vid) || !meta.ContainsKey(SyncMeta.PortableKey))
                    return SyncSetupStatus.NotAVault;
                if (Encoding.UTF8.GetString(vid) != _db.GetMetaString(SyncMeta.VaultId))
                    return SyncSetupStatus.DifferentVault;

                var other = await Task.Run(() => UnwrapPortable(meta, passphrase));
                if (other is null) return SyncSetupStatus.WrongPassphrase;
                try
                {
                    if (!CryptographicOperations.FixedTimeEquals(other, key)) return SyncSetupStatus.DifferentVault;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(other);
                }
                _db.SetMetaMany(new Dictionary<string, byte[]>
                {
                    [SyncMeta.PortableSalt] = meta[SyncMeta.PortableSalt],
                    [SyncMeta.PortableIterations] = meta[SyncMeta.PortableIterations],
                    [SyncMeta.PortableKey] = meta[SyncMeta.PortableKey],
                });
            }
            finally
            {
                TryDelete(temp);
            }
        }
        else
        {
            await Task.Run(() => SavePortableWrap(key, passphrase));
        }

        _db.SetMetaMany(new Dictionary<string, byte[]>
        {
            [SyncMeta.Folder] = Encoding.UTF8.GetBytes(folder),
            [SyncMeta.Provider] = Encoding.UTF8.GetBytes(providerName),
        });
        LastSeenCloudStamp = null;
        return SyncSetupStatus.Ok;
    }

    /// <summary>Stops syncing on this PC. The cloud copy is left where it is.</summary>
    public void DisableSync()
    {
        _db.DeleteMeta(SyncMeta.Folder, SyncMeta.Provider, SyncMeta.LastSync);
        LastSeenCloudStamp = null;
    }

    /// <summary>Checks that a cloud folder holds a VaultKeeper vault and the passphrase opens it.</summary>
    public async Task<SyncSetupStatus> InspectCloudVaultAsync(string folder, string passphrase)
    {
        if (!Directory.Exists(folder)) return SyncSetupStatus.FolderUnavailable;
        var cloudFile = CloudFilePath(folder);
        if (!File.Exists(cloudFile)) return SyncSetupStatus.NotAVault;

        var temp = CopyToTemp(cloudFile, "inspect");
        try
        {
            var meta = VaultDatabase.ReadMetaFromFile(temp);
            if (!meta.ContainsKey(SyncMeta.VaultId) || !meta.ContainsKey(SyncMeta.PortableKey)) return SyncSetupStatus.NotAVault;
            var key = await Task.Run(() => UnwrapPortable(meta, passphrase));
            if (key is null) return SyncSetupStatus.WrongPassphrase;
            CryptographicOperations.ZeroMemory(key);
            return SyncSetupStatus.Ok;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return SyncSetupStatus.NotAVault;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>
    /// First run on a new PC: opens the synced vault with its sync passphrase, then protects it on this PC
    /// with a new local PIN/password (Windows-bound, like any local vault) and turns sync on.
    /// </summary>
    public async Task<SyncSetupStatus> JoinFromCloudAsync(string folder, string providerName, string passphrase,
                                                          string localSecret, CredentialType localType)
    {
        if (IsInitialized) throw new InvalidOperationException("A vault already exists on this PC.");
        if (!Directory.Exists(folder)) return SyncSetupStatus.FolderUnavailable;
        var cloudFile = CloudFilePath(folder);
        if (!File.Exists(cloudFile)) return SyncSetupStatus.NotAVault;

        var temp = CopyToTemp(cloudFile, "join");
        try
        {
            var meta = VaultDatabase.ReadMetaFromFile(temp);
            if (!meta.ContainsKey(SyncMeta.VaultId) || !meta.ContainsKey(SyncMeta.PortableKey)) return SyncSetupStatus.NotAVault;

            var key = await Task.Run(() => UnwrapPortable(meta, passphrase));
            if (key is null) return SyncSetupStatus.WrongPassphrase;
            if (meta.TryGetValue(SyncMeta.KeyCheck, out var check) && !KeyMatchesCheck(key, check))
            {
                CryptographicOperations.ZeroMemory(key);
                return SyncSetupStatus.WrongPassphrase;
            }

            var record = await Task.Run(() => WrapKey(key, localSecret));
            SaveKeyRecord(record, localType);
            var settings = new Dictionary<string, byte[]>
            {
                [SyncMeta.Folder] = Encoding.UTF8.GetBytes(folder),
                [SyncMeta.Provider] = Encoding.UTF8.GetBytes(providerName),
            };
            foreach (var k in PortableMetaKeys)
            {
                if (meta.TryGetValue(k, out var v)) settings[k] = v;
            }
            _db.SetMetaMany(settings);
            _vaultKey = key;
            EnsureSyncIdentity();

            _db.MergeFrom(temp);
            _db.SetMetaString(SyncMeta.LastSync, DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            LastSeenCloudStamp = GetCloudStamp();
            return SyncSetupStatus.Ok;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return SyncSetupStatus.NotAVault;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ================================================================ sync

    /// <summary>
    /// Pull, merge, push. Safe to call from a background thread; calls are serialized.
    /// Pushes only when this PC has something the cloud copy doesn't, so two PCs never ping-pong.
    /// </summary>
    public SyncResult SyncNow()
    {
        lock (_syncLock)
        {
            var key = RequireKey();
            var folder = SyncFolder ?? throw new InvalidOperationException("Cloud sync is turned off.");
            if (!Directory.Exists(folder))
            {
                throw new IOException($"The sync folder \"{folder}\" isn't available. Make sure your cloud storage app is running and signed in.");
            }

            var cloudFile = CloudFilePath(folder);
            bool pulled = false;
            string? remoteHash = null;

            if (File.Exists(cloudFile))
            {
                var temp = CopyToTemp(cloudFile, "incoming");
                try
                {
                    var meta = VaultDatabase.ReadMetaFromFile(temp);
                    if (!meta.TryGetValue(SyncMeta.VaultId, out var vid) ||
                        Encoding.UTF8.GetString(vid) != _db.GetMetaString(SyncMeta.VaultId) ||
                        (meta.TryGetValue(SyncMeta.KeyCheck, out var check) && !KeyMatchesCheck(key, check)))
                    {
                        throw new InvalidOperationException(
                            "The cloud folder contains a different VaultKeeper vault. Sync was stopped to protect your data.");
                    }
                    pulled = _db.MergeFrom(temp);
                    remoteHash = VaultDatabase.ContentHashOfFile(temp);
                }
                finally
                {
                    TryDelete(temp);
                }
            }

            bool pushed = false;
            if (remoteHash is null || remoteHash != _db.ContentHash())
            {
                PushSnapshot(cloudFile);
                pushed = true;
            }

            var now = DateTimeOffset.UtcNow;
            _db.SetMetaString(SyncMeta.LastSync, now.ToString("o", CultureInfo.InvariantCulture));
            LastSeenCloudStamp = GetCloudStamp();
            return new SyncResult(pulled, pushed, now);
        }
    }

    private void PushSnapshot(string cloudFile)
    {
        var snapshot = Path.Combine(DataFolder, "sync-outgoing.tmp");
        _db.CreatePortableSnapshot(snapshot, PortableMetaKeys);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cloudFile)!);
            // Write next to the target, then swap in one step, so the provider never uploads half a file.
            var uploading = cloudFile + ".uploading";
            CopyFilePortable(snapshot, uploading);
            try
            {
                File.Move(uploading, cloudFile, overwrite: true);
            }
            catch (IOException)
            {
                // Some network mounts (e.g. KDE's kio-fuse) can't replace a file by renaming over it.
                CopyFilePortable(uploading, cloudFile);
                TryDelete(uploading);
            }
        }
        finally
        {
            TryDelete(snapshot);
        }
    }

    // ================================================================ helpers

    private void EnsureSyncIdentity()
    {
        if (_db.GetMeta(SyncMeta.VaultId) is null)
        {
            _db.SetMetaString(SyncMeta.VaultId, Guid.NewGuid().ToString("N"));
        }
        if (_db.GetMeta(SyncMeta.KeyCheck) is null)
        {
            _db.SetMetaMany(new Dictionary<string, byte[]>
            {
                [SyncMeta.KeyCheck] = CryptoService.Encrypt(RequireKey(), KeyCheckPlaintext, CryptoService.Aad("key-check")),
            });
        }
    }

    private static bool KeyMatchesCheck(byte[] key, byte[] check)
    {
        try
        {
            var plain = CryptoService.Decrypt(key, check, CryptoService.Aad("key-check"));
            return plain.AsSpan().SequenceEqual(KeyCheckPlaintext);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private void SavePortableWrap(byte[] key, string passphrase)
    {
        var salt = CryptoService.RandomBytes(CryptoService.SaltSize);
        var kek = CryptoService.DeriveKey(passphrase, salt, CryptoService.DefaultIterations);
        try
        {
            _db.SetMetaMany(new Dictionary<string, byte[]>
            {
                [SyncMeta.PortableSalt] = salt,
                [SyncMeta.PortableIterations] = Encoding.UTF8.GetBytes(CryptoService.DefaultIterations.ToString(CultureInfo.InvariantCulture)),
                [SyncMeta.PortableKey] = CryptoService.Encrypt(kek, key, CryptoService.Aad("portable-key")),
            });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[]? UnwrapPortable(IReadOnlyDictionary<string, byte[]> meta, string passphrase)
    {
        if (!meta.TryGetValue(SyncMeta.PortableSalt, out var salt) ||
            !meta.TryGetValue(SyncMeta.PortableIterations, out var iterBytes) ||
            !meta.TryGetValue(SyncMeta.PortableKey, out var wrapped) ||
            !int.TryParse(Encoding.UTF8.GetString(iterBytes), NumberStyles.Integer, CultureInfo.InvariantCulture, out var iterations))
        {
            return null;
        }
        var kek = CryptoService.DeriveKey(passphrase, salt, iterations);
        try
        {
            return CryptoService.Decrypt(kek, wrapped, CryptoService.Aad("portable-key"));
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private string CopyToTemp(string source, string tag)
    {
        var path = Path.Combine(DataFolder, $"sync-{tag}.tmp");
        CopyFilePortable(source, path);
        return path;
    }

    /// <summary>
    /// File.Copy, falling back to a plain read-and-write copy. On Linux, File.Copy tries a clone ioctl first, and
    /// FUSE mounts such as KDE's kio-fuse (smb:// folders opened in Dolphin) answer it with "Inappropriate ioctl for
    /// device" instead of an error .NET falls back from.
    /// </summary>
    internal static void CopyFilePortable(string source, string destination)
    {
        try
        {
            File.Copy(source, destination, overwrite: true);
            return;
        }
        catch (IOException) when (!OperatingSystem.IsWindows())
        {
        }
        catch (UnauthorizedAccessException) when (!OperatingSystem.IsWindows())
        {
        }

        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920))
        using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
        {
            input.CopyTo(output);
            output.Flush();
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }
}
