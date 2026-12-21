using System.Security.Cryptography;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>A folder of this vault kept in step with a .vkshare file.</summary>
public sealed class ShareConfig
{
    public string ShareId { get; set; } = "";
    public string FolderId { get; set; } = "";
    public string Name { get; set; } = "";
    public string FilePath { get; set; } = "";
    public ShareMode Mode { get; set; }
    public string Password { get; set; } = "";
    public Dictionary<string, ShareLink> Links { get; set; } = new();
    public DateTimeOffset? LastSyncUtc { get; set; }
    public DateTime LastFileWriteUtc { get; set; }
}

public sealed record ShareSyncSummary(int LocalChanges, int Problems);

public sealed record OpenedShareFile(SharePayload Payload, byte[] Salt, byte[] Key);

/// <summary>Shared folders and one-time encrypted sends.</summary>
public sealed partial class VaultService
{
    private const string SharesMeta = "shares";
    private readonly Dictionary<string, (byte[] Salt, byte[] Key)> _shareKeys = new();
    private readonly Dictionary<string, string> _shareErrors = new();

    public List<ShareConfig> GetShares()
    {
        if (!IsUnlocked || _db.GetMeta(SharesMeta) is not { } blob) return new List<ShareConfig>();
        try { return OpenJson<List<ShareConfig>>(blob, SharesMeta); }
        catch (CryptographicException) { return new List<ShareConfig>(); }
    }

    private void SaveShares(List<ShareConfig> shares)
    {
        if (shares.Count == 0) _db.DeleteMeta(SharesMeta);
        else _db.SetMetaMany(new Dictionary<string, byte[]> { [SharesMeta] = SealJson(shares, SharesMeta) });
    }

    private void SaveShare(ShareConfig config)
    {
        var all = GetShares();
        all.RemoveAll(s => s.ShareId == config.ShareId);
        all.Add(config);
        SaveShares(all);
    }

    public bool HasShares => GetShares().Count > 0;

    public ShareConfig? ShareForFolder(string? folderId) =>
        folderId is null ? null : GetShares().FirstOrDefault(s => s.FolderId == folderId);

    public string? ShareError(string shareId) => _shareErrors.TryGetValue(shareId, out var e) ? e : null;

    /// <summary>Why a folder can't be shared (it's inside, or contains, a shared folder), or null if it can.</summary>
    public string? CannotShareReason(string folderId)
    {
        var folders = GetFolders();
        foreach (var s in GetShares())
        {
            if (s.FolderId == folderId) return "This folder is already shared.";
            if (FolderTree.SelfAndDescendants(folders, s.FolderId).Contains(folderId)) return "This folder is inside a shared folder.";
            if (FolderTree.SelfAndDescendants(folders, folderId).Contains(s.FolderId)) return "A folder inside this one is already shared.";
        }
        return null;
    }

    private void ForgetShareKeys()
    {
        foreach (var (_, k) in _shareKeys) CryptographicOperations.ZeroMemory(k.Key);
        _shareKeys.Clear();
        _shareErrors.Clear();
    }

    /// <summary>Reads and decrypts a share file (key derivation runs off the UI thread).</summary>
    public static async Task<(OpenedShareFile? File, ShareFileError Error)> OpenShareFileAsync(string path, string password)
    {
        var bytes = await Task.Run(() => ReadShared(path));
        if (ShareFile.SaltOf(bytes) is not { } salt) return (null, ShareFileError.NotAShareFile);
        var key = await Task.Run(() => ShareFile.DeriveKey(password, salt));
        var payload = ShareFile.Open(bytes, key, out var error);
        if (payload is null) { CryptographicOperations.ZeroMemory(key); return (null, error); }
        return (new OpenedShareFile(payload, salt, key), ShareFileError.None);
    }

    private static byte[] ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static void WriteShared(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        File.WriteAllBytes(temp, bytes);
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            // Some network mounts (e.g. KDE's kio-fuse) can't replace a file by renaming over it.
            File.WriteAllBytes(path, bytes);
            TryDelete(temp);
        }
    }

    /// <summary>Starts sharing a folder: writes a new share file and remembers the link.</summary>
    public async Task<ShareConfig> CreateShareAsync(string folderId, string path, string password, ShareMode mode)
    {
        RequireKey();
        if (CannotShareReason(folderId) is { } reason) throw new InvalidOperationException(reason);
        if (File.Exists(path)) throw new InvalidOperationException("A file with that name already exists. To use an existing share file, choose Join a shared folder.");
        var name = GetFolders().FirstOrDefault(f => f.Id == folderId)?.Name ?? "Shared folder";
        var salt = ShareFile.NewSalt();
        var key = await Task.Run(() => ShareFile.DeriveKey(password, salt));
        var config = new ShareConfig
        {
            ShareId = Guid.NewGuid().ToString("N"), FolderId = folderId, Name = name, FilePath = path, Mode = mode, Password = password,
        };
        var payload = new SharePayload { ShareId = config.ShareId, Name = name, WrittenUtc = DateTimeOffset.UtcNow };
        await Task.Run(() => WriteShared(path, ShareFile.Seal(payload, key, salt)));
        _shareKeys[config.ShareId] = (salt, key);
        SaveShare(config);
        SyncShare(config);
        return config;
    }

    /// <summary>Links a share file to a new folder in this vault and brings its entries in.</summary>
    public async Task<ShareConfig> JoinShareAsync(OpenedShareFile opened, string path, string password, ShareMode mode, string folderName, string? parentId)
    {
        RequireKey();
        if (opened.Payload.OneTime) throw new InvalidOperationException("This file was sent to you once. Use Import → VaultKeeper share file instead.");
        if (GetShares().Any(s => s.ShareId == opened.Payload.ShareId))
            throw new InvalidOperationException("This vault is already linked to that share.");
        if (parentId is not null && GetShares().Any(s => FolderTree.SelfAndDescendants(GetFolders(), s.FolderId).Contains(parentId)))
            throw new InvalidOperationException("A shared folder can't go inside another shared folder.");
        var folder = AddFolder(folderName, parentId);
        var config = new ShareConfig
        {
            ShareId = opened.Payload.ShareId, FolderId = folder.Id, Name = folderName, FilePath = path, Mode = mode, Password = password,
        };
        _shareKeys[config.ShareId] = (opened.Salt, opened.Key.ToArray());
        SaveShare(config);
        await Task.CompletedTask;
        SyncShare(config);
        return config;
    }

    /// <summary>Stops keeping a folder in step. The folder, its entries and the share file are left as they are.</summary>
    public void StopSharing(string shareId)
    {
        var all = GetShares();
        all.RemoveAll(s => s.ShareId == shareId);
        SaveShares(all);
        if (_shareKeys.Remove(shareId, out var k)) CryptographicOperations.ZeroMemory(k.Key);
        _shareErrors.Remove(shareId);
        OnDataChanged();
    }

    public void UpdateShareSettings(string shareId, ShareMode mode, string filePath)
    {
        var all = GetShares();
        var c = all.FirstOrDefault(s => s.ShareId == shareId) ?? throw new InvalidOperationException("Share not found.");
        c.Mode = mode;
        if (!string.Equals(c.FilePath, filePath, StringComparison.OrdinalIgnoreCase)) { c.FilePath = filePath; c.LastFileWriteUtc = default; }
        SaveShares(all);
    }

    /// <summary>True when a share file was written (by anyone) since this vault last synced it.</summary>
    public bool AnyShareFileChanged()
    {
        foreach (var s in GetShares())
        {
            try { if (File.Exists(s.FilePath) && File.GetLastWriteTimeUtc(s.FilePath) != s.LastFileWriteUtc) return true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return false;
    }

    /// <summary>Syncs every shared folder. Key derivation happens off the UI thread; the merge itself is quick.</summary>
    public async Task<ShareSyncSummary> SyncSharesAsync()
    {
        int changes = 0, problems = 0;
        foreach (var config in GetShares())
        {
            if (!IsUnlocked) break;
            try
            {
                if (File.Exists(config.FilePath))
                {
                    var bytes = await Task.Run(() => ReadShared(config.FilePath));
                    if (ShareFile.SaltOf(bytes) is { } salt &&
                        (!_shareKeys.TryGetValue(config.ShareId, out var cached) || !cached.Salt.AsSpan().SequenceEqual(salt)))
                    {
                        var key = await Task.Run(() => ShareFile.DeriveKey(config.Password, salt));
                        if (!IsUnlocked) { CryptographicOperations.ZeroMemory(key); break; }
                        _shareKeys[config.ShareId] = (salt, key);
                    }
                }
                changes += SyncShare(config);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or CryptographicException)
            {
                _shareErrors[config.ShareId] = ex.Message;
            }
            if (_shareErrors.ContainsKey(config.ShareId)) problems++;
        }
        return new ShareSyncSummary(changes, problems);
    }

    /// <summary>
    /// One sync of one shared folder. Returns how many entries of this vault changed.
    /// Only uses a key that's already been derived, so it can also run while locking.
    /// </summary>
    public int SyncShare(ShareConfig config)
    {
        RequireKey();
        _shareErrors.Remove(config.ShareId);
        var folders = GetFolders();
        if (!folders.Any(f => f.Id == config.FolderId))
        {
            StopSharing(config.ShareId); // the folder was deleted
            return 0;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            byte[]? before = File.Exists(config.FilePath) ? ReadShared(config.FilePath) : null;
            SharePayload payload;
            byte[] salt, key;
            if (before is null)
            {
                if (config.Mode != ShareMode.SendOnly)
                    return Fail(config, $"Can't find the share file \"{config.FilePath}\". If it's in OneDrive, Dropbox or a network folder, check that it's available on this PC.");
                if (!_shareKeys.TryGetValue(config.ShareId, out var k))
                {
                    var newSalt = ShareFile.NewSalt();
                    k = (newSalt, ShareFile.DeriveKey(config.Password, newSalt));
                    _shareKeys[config.ShareId] = k;
                }
                (salt, key) = k;
                payload = new SharePayload { ShareId = config.ShareId, Name = config.Name };
            }
            else
            {
                if (ShareFile.SaltOf(before) is not { } fileSalt) return Fail(config, "The share file is damaged or isn't a VaultKeeper share file.");
                if (!_shareKeys.TryGetValue(config.ShareId, out var k) || !k.Salt.AsSpan().SequenceEqual(fileSalt))
                    return Fail(config, "Not synced yet: the share file changed. Try again in a moment.");
                (salt, key) = k;
                var opened = ShareFile.Open(before, key, out var error);
                if (opened is null)
                {
                    return Fail(config, error == ShareFileError.WrongPassword
                        ? "The share password doesn't open the share file any more. Someone may have changed it; stop sharing and join again with the new password."
                        : "The share file is damaged or isn't a VaultKeeper share file.");
                }
                if (opened.ShareId != config.ShareId) return Fail(config, "The file at this location belongs to a different share.");
                payload = opened;
            }

            var local = LocalShareItems(config, folders);
            var plan = ShareMerge.Plan(config.Mode, local, payload.Items, config.Links, DateTimeOffset.UtcNow);

            if (plan.FileChanged)
            {
                // Someone else may have written the file while we were merging: start over with their version.
                byte[]? now = File.Exists(config.FilePath) ? ReadShared(config.FilePath) : null;
                if (!(before is null ? now is null : now is not null && now.AsSpan().SequenceEqual(before))) continue;
                payload.Items = plan.Items;
                payload.Name = config.Name;
                payload.WrittenUtc = DateTimeOffset.UtcNow;
                WriteShared(config.FilePath, ShareFile.Seal(payload, key, salt));
            }

            int changes = ApplyShareActions(config, plan, folders);
            config.Links = plan.Links.Where(l => l.Value.LocalId.Length > 0).ToDictionary(l => l.Key, l => l.Value);
            config.LastSyncUtc = DateTimeOffset.UtcNow;
            config.LastFileWriteUtc = File.Exists(config.FilePath) ? File.GetLastWriteTimeUtc(config.FilePath) : default;
            SaveShare(config);
            return changes;
        }
        return Fail(config, "The share file kept changing while syncing. It will be tried again shortly.");
    }

    private int Fail(ShareConfig config, string message)
    {
        _shareErrors[config.ShareId] = message;
        return 0;
    }

    private List<LocalShareItem> LocalShareItems(ShareConfig config, List<VaultFolder> folders)
    {
        var inShare = FolderTree.SelfAndDescendants(folders, config.FolderId);
        var byId = folders.ToDictionary(f => f.Id);
        List<string> PathOf(string folderId)
        {
            var path = new List<string>();
            var id = folderId;
            for (int guard = 0; id != config.FolderId && guard < 64 && byId.TryGetValue(id, out var f); guard++)
            {
                path.Insert(0, f.Name);
                if (f.ParentId is null) break;
                id = f.ParentId;
            }
            return path;
        }
        return GetEntries()
            .Where(e => !e.IsTrashed && e.FolderId is not null && inShare.Contains(e.FolderId))
            .Select(e => new LocalShareItem(e.Id, PathOf(e.FolderId!), e.Data, e.UpdatedUtc))
            .ToList();
    }

    private string EnsureSharePath(ShareConfig config, IReadOnlyList<string> path, List<VaultFolder> folders)
    {
        var parent = config.FolderId;
        foreach (var raw in path)
        {
            var name = raw.Trim();
            if (name.Length == 0) continue;
            var existing = folders.FirstOrDefault(f => f.ParentId == parent && string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing is null)
            {
                existing = AddFolder(name, parent);
                folders.Add(existing);
            }
            parent = existing.Id;
        }
        return parent;
    }

    private int ApplyShareActions(ShareConfig config, ShareMergeResult plan, List<VaultFolder> folders)
    {
        if (plan.LocalActions.Count == 0) return 0;
        var entries = GetEntries().ToDictionary(e => e.Id);
        int changes = 0;
        foreach (var action in plan.LocalActions)
        {
            switch (action)
            {
                case ShareCreateLocal c:
                {
                    var data = c.Item.Data!.Clone();
                    data.DeletedUtc = null;
                    var created = CreateEntry(data, EnsureSharePath(config, c.Item.Path, folders), $"From shared folder \"{config.Name}\"");
                    plan.Links[c.ShareItemId].LocalId = created.Id;
                    changes++;
                    break;
                }
                case ShareUpdateLocal u when entries.TryGetValue(u.LocalId, out var entry):
                {
                    var data = u.Item.Data!.Clone();
                    data.PasswordHistory = entry.Data.PasswordHistory.Select(h => h with { }).ToList();
                    data.DeletedUtc = null;
                    if (UpdateEntry(entry, data, EnsureSharePath(config, u.Item.Path, folders))) changes++;
                    break;
                }
                case ShareTrashLocal t when entries.TryGetValue(t.LocalId, out var entry):
                    TrashEntry(entry);
                    changes++;
                    break;
            }
        }
        return changes;
    }

    // ================================================================ one-time sends

    /// <summary>Writes the given entries to an encrypted file that opens with the password (Import → VaultKeeper share file).</summary>
    public static async Task SendEntriesAsync(IReadOnlyList<VaultEntry> entries, string path, string password)
    {
        var payload = new SharePayload
        {
            ShareId = Guid.NewGuid().ToString("N"),
            Name = entries.Count == 1 ? entries[0].Title : $"{entries.Count} entries",
            OneTime = true,
            WrittenUtc = DateTimeOffset.UtcNow,
            Items = entries.Select(e => new ShareItem
            {
                Id = Guid.NewGuid().ToString("N"), ModifiedUtc = e.UpdatedUtc, Data = ShareFile.Shareable(e.Data),
            }).ToList(),
        };
        var salt = ShareFile.NewSalt();
        var key = await Task.Run(() => ShareFile.DeriveKey(password, salt));
        try { await Task.Run(() => WriteShared(path, ShareFile.Seal(payload, key, salt))); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static ImportResult ToImportResult(SharePayload payload) => new(
        "VaultKeeper share file",
        payload.Items.Where(i => !i.Deleted && i.Data is not null)
            .Select(i => new ImportedEntry { Data = i.Data!.Clone(), FolderPath = i.Path.ToList() }).ToList(),
        new List<string>());
}
