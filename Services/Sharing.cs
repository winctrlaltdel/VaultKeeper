using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>How a shared folder and its share file stay in step.</summary>
public enum ShareMode
{
    /// <summary>Changes go both ways; everyone who has the file and password can edit.</summary>
    TwoWay,
    /// <summary>This vault writes the file; changes in the file are ignored (and overwritten).</summary>
    SendOnly,
    /// <summary>This vault only reads the file; local edits are replaced by the file's version.</summary>
    ReceiveOnly,
}

/// <summary>What a share file holds once decrypted.</summary>
public sealed class SharePayload
{
    public int Version { get; set; } = 1;
    public string ShareId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>True for a one-time "send" file: it is imported, not kept in step.</summary>
    public bool OneTime { get; set; }
    public DateTimeOffset WrittenUtc { get; set; }
    public List<ShareItem> Items { get; set; } = new();
}

public sealed class ShareItem
{
    public string Id { get; set; } = "";
    /// <summary>Subfolder names below the shared folder (empty = directly in it).</summary>
    public List<string> Path { get; set; } = new();
    public DateTimeOffset ModifiedUtc { get; set; }
    /// <summary>A tombstone: the entry was removed from the share at ModifiedUtc.</summary>
    public bool Deleted { get; set; }
    public EntryData? Data { get; set; }
}

/// <summary>Which local entry a share item belongs to, and how both looked after the last sync.</summary>
public sealed class ShareLink
{
    public string LocalId { get; set; } = "";
    public string Hash { get; set; } = "";
}

/// <summary>An entry in the shared folder (or one of its subfolders) of this vault.</summary>
public sealed record LocalShareItem(string LocalId, List<string> Path, EntryData Data, DateTimeOffset ModifiedUtc);

public enum ShareFileError { None, NotAShareFile, WrongPassword }

/// <summary>
/// The .vkshare format: "VKSHARE1", a 16-byte Argon2id salt, then the payload JSON sealed with AES-256-GCM.
/// Anyone with the file and the share password can read it; nothing else is needed.
/// </summary>
public static class ShareFile
{
    public const string Extension = ".vkshare";
    public const int PasswordMinLength = 12;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("VKSHARE1");

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static byte[] NewSalt() => CryptoService.RandomBytes(CryptoService.SaltSize);

    public static byte[] DeriveKey(string password, byte[] salt) => CryptoService.DeriveKeyArgon2id(password, salt);

    public static byte[] Seal(SharePayload payload, byte[] key, byte[] salt)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        try
        {
            var blob = CryptoService.Encrypt(key, json, CryptoService.Aad("share-file"));
            var output = new byte[Magic.Length + salt.Length + blob.Length];
            Magic.CopyTo(output, 0);
            salt.CopyTo(output, Magic.Length);
            blob.CopyTo(output, Magic.Length + salt.Length);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>The salt stored in a share file, or null if the bytes aren't a share file.</summary>
    public static byte[]? SaltOf(byte[] file) =>
        file.Length > Magic.Length + CryptoService.SaltSize && file.AsSpan(0, Magic.Length).SequenceEqual(Magic)
            ? file.AsSpan(Magic.Length, CryptoService.SaltSize).ToArray()
            : null;

    /// <summary>Decrypts a share file with a key made from its salt. Null with an error if it can't.</summary>
    public static SharePayload? Open(byte[] file, byte[] key, out ShareFileError error)
    {
        error = ShareFileError.None;
        if (SaltOf(file) is null) { error = ShareFileError.NotAShareFile; return null; }
        var blob = file.AsSpan(Magic.Length + CryptoService.SaltSize).ToArray();
        byte[] json;
        try { json = CryptoService.Decrypt(key, blob, CryptoService.Aad("share-file")); }
        catch (CryptographicException) { error = ShareFileError.WrongPassword; return null; }
        try
        {
            var payload = JsonSerializer.Deserialize<SharePayload>(json, Json);
            if (payload is null || payload.Version != 1 || payload.ShareId.Length == 0) { error = ShareFileError.NotAShareFile; return null; }
            payload.Items.RemoveAll(i => i.Id.Length == 0 || (!i.Deleted && i.Data is null));
            return payload;
        }
        catch (JsonException)
        {
            error = ShareFileError.NotAShareFile;
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>What is shared of an entry: everything except old passwords and recycle-bin state.</summary>
    public static EntryData Shareable(EntryData data)
    {
        var copy = data.Clone();
        copy.PasswordHistory = new List<PasswordHistoryItem>();
        copy.DeletedUtc = null;
        return copy;
    }

    /// <summary>Fingerprint of an entry's shared content and place, used to notice changes on either side.</summary>
    public static string Hash(EntryData data, IReadOnlyList<string> path)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Shareable(data), Json);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(json);
        sha.AppendData(Encoding.UTF8.GetBytes("\u0000" + string.Join("\u0001", path)));
        CryptographicOperations.ZeroMemory(json);
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>A random share password from an easy-to-read alphabet, in groups of 4 (e.g. "K7QM-2XPA-...").</summary>
    public static string NewPassword(int groups = 5)
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var sb = new StringBuilder();
        for (int g = 0; g < groups; g++)
        {
            if (g > 0) sb.Append('-');
            for (int i = 0; i < 4; i++) sb.Append(alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]);
        }
        return sb.ToString();
    }
}

/// <summary>What one sync of a shared folder does to this vault.</summary>
public abstract record ShareLocalAction(string ShareItemId);
public sealed record ShareCreateLocal(string ShareItemId, ShareItem Item) : ShareLocalAction(ShareItemId);
public sealed record ShareUpdateLocal(string ShareItemId, string LocalId, ShareItem Item) : ShareLocalAction(ShareItemId);
public sealed record ShareTrashLocal(string ShareItemId, string LocalId) : ShareLocalAction(ShareItemId);

public sealed record ShareMergeResult(
    List<ShareItem> Items,
    bool FileChanged,
    List<ShareLocalAction> LocalActions,
    Dictionary<string, ShareLink> Links);

/// <summary>
/// Three-way merge between this vault's shared folder, the share file and what both looked like after the
/// last sync (the links). Pure, so it can be tested without a vault.
/// </summary>
public static class ShareMerge
{
    public static readonly TimeSpan TombstoneLifetime = TimeSpan.FromDays(90);

    public static ShareMergeResult Plan(ShareMode mode, IReadOnlyList<LocalShareItem> local, IReadOnlyList<ShareItem> file,
                                        IReadOnlyDictionary<string, ShareLink> links, DateTimeOffset now)
    {
        var localById = local.GroupBy(l => l.LocalId).ToDictionary(g => g.Key, g => g.First());
        var fileById = file.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var newItems = new Dictionary<string, ShareItem>(fileById);
        var newLinks = new Dictionary<string, ShareLink>();
        var actions = new List<ShareLocalAction>();
        var linkedLocal = new HashSet<string>();
        bool changed = false;

        ShareItem FromLocal(string id, LocalShareItem l) => new()
        {
            Id = id, Path = l.Path.ToList(), ModifiedUtc = l.ModifiedUtc, Data = ShareFile.Shareable(l.Data),
        };
        ShareItem Tombstone(string id) => new() { Id = id, Deleted = true, ModifiedUtc = now };

        foreach (var id in fileById.Keys.Union(links.Keys).ToList())
        {
            fileById.TryGetValue(id, out var item);
            links.TryGetValue(id, out var link);
            LocalShareItem? mine = link is not null && localById.TryGetValue(link.LocalId, out var l) ? l : null;
            if (mine is not null) linkedLocal.Add(mine.LocalId);
            bool fileLive = item is { Deleted: false, Data: not null };
            string? fileHash = fileLive ? ShareFile.Hash(item!.Data!, item.Path) : null;
            string? localHash = mine is not null ? ShareFile.Hash(mine.Data, mine.Path) : null;

            if (mode == ShareMode.SendOnly)
            {
                if (mine is not null)
                {
                    if (fileHash != localHash) { newItems[id] = FromLocal(id, mine); changed = true; }
                    newLinks[id] = new ShareLink { LocalId = mine.LocalId, Hash = localHash! };
                }
                else if (link is not null || fileLive)
                {
                    if (item is not { Deleted: true }) { newItems[id] = Tombstone(id); changed = true; }
                }
                continue;
            }

            if (link is null)
            {
                // Something new in the file (or a tombstone for something this vault never had).
                if (fileLive)
                {
                    actions.Add(new ShareCreateLocal(id, item!));
                    newLinks[id] = new ShareLink { LocalId = "", Hash = fileHash! }; // LocalId filled in once created
                }
                continue;
            }

            bool remoteChanged = fileHash != link.Hash;
            bool localChanged = localHash != link.Hash;
            if (!remoteChanged && !localChanged)
            {
                newLinks[id] = link;
                continue;
            }

            bool remoteWins;
            if (mode == ShareMode.ReceiveOnly) remoteWins = true;
            else if (remoteChanged && localChanged)
            {
                // Both sides changed: an edit beats a deletion, otherwise the newer change wins.
                if (!fileLive) remoteWins = mine is null;
                else if (mine is null) remoteWins = true;
                else remoteWins = item!.ModifiedUtc >= mine.ModifiedUtc;
            }
            else remoteWins = remoteChanged;

            if (remoteWins)
            {
                if (fileLive)
                {
                    actions.Add(mine is not null ? new ShareUpdateLocal(id, mine.LocalId, item!) : new ShareCreateLocal(id, item!));
                    newLinks[id] = new ShareLink { LocalId = mine?.LocalId ?? "", Hash = fileHash! };
                }
                else if (mine is not null)
                {
                    actions.Add(new ShareTrashLocal(id, mine.LocalId));
                }
            }
            else
            {
                if (mine is not null)
                {
                    newItems[id] = FromLocal(id, mine);
                    newLinks[id] = new ShareLink { LocalId = mine.LocalId, Hash = localHash! };
                }
                else
                {
                    newItems[id] = Tombstone(id);
                }
                changed = true;
            }
        }

        // Entries added to the shared folder in this vault since the last sync.
        if (mode != ShareMode.ReceiveOnly)
        {
            foreach (var mine in local.Where(l => !linkedLocal.Contains(l.LocalId)))
            {
                var id = Guid.NewGuid().ToString("N");
                newItems[id] = FromLocal(id, mine);
                newLinks[id] = new ShareLink { LocalId = mine.LocalId, Hash = ShareFile.Hash(mine.Data, mine.Path) };
                changed = true;
            }
        }

        // Old tombstones only need to live long enough for everyone to have synced.
        foreach (var old in newItems.Values.Where(i => i.Deleted && now - i.ModifiedUtc > TombstoneLifetime).ToList())
        {
            newItems.Remove(old.Id);
            changed = true;
        }

        return new ShareMergeResult(newItems.Values.OrderBy(i => i.Id, StringComparer.Ordinal).ToList(),
                                    changed && mode != ShareMode.ReceiveOnly, actions, newLinks);
    }
}
