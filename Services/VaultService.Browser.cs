using System.Security.Cryptography;
using System.Text;
using VaultKeeper.Helpers;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>Pairing with the Firefox add-on and finding the login for a web page.</summary>
public sealed partial class VaultService
{
    private const string BrowserClientsKey = "browser_clients";

    /// <summary>Short code shown both in Firefox and in VaultKeeper so the user can compare them.</summary>
    public static string PairingCode(string clientKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientKey)))[..6];

    public bool IsBrowserClientPaired(string? clientKey) =>
        IsValidClientKey(clientKey) && BrowserClients().Contains(ClientHash(clientKey!));

    public void PairBrowserClient(string clientKey)
    {
        if (!IsValidClientKey(clientKey)) throw new ArgumentException("Invalid add-on key.");
        var clients = BrowserClients();
        clients.Add(ClientHash(clientKey));
        _db.SetMetaString(BrowserClientsKey, string.Join("\n", clients));
    }

    public int PairedBrowserCount => BrowserClients().Count;

    public void UnpairAllBrowserClients() => _db.DeleteMeta(BrowserClientsKey);

    /// <summary>Entries whose URL belongs to the page's site (same host, or a subdomain of it).</summary>
    public List<VaultEntry> FindEntriesForUrl(Uri page) =>
        GetEntries()
            .Where(e => !e.IsTrashed && UrlHelper.MatchesSite(e.Data.Url, page))
            .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public enum SavedLoginStatus { Saved, Update, New }

    /// <summary>Is this username/password already in the vault for the page's site?</summary>
    public (SavedLoginStatus Status, VaultEntry? Entry) CheckLogin(Uri page, string username, string password)
    {
        var matches = FindEntriesForUrl(page);
        bool SameUser(VaultEntry e) =>
            string.Equals(e.Data.Username.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase);

        if (matches.Any(e => e.Data.Password == password && (SameUser(e) || username.Length == 0 || e.Data.Username.Length == 0)))
            return (SavedLoginStatus.Saved, null);
        var sameUser = matches.FirstOrDefault(e => username.Length > 0 && SameUser(e));
        if (sameUser is not null) return (SavedLoginStatus.Update, sameUser);
        return (SavedLoginStatus.New, null);
    }

    /// <summary>Creates an entry for a login captured in the browser.</summary>
    public VaultEntry SaveBrowserLogin(Uri page, string username, string password)
    {
        var host = page.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? page.Host[4..] : page.Host;
        var data = new EntryData
        {
            Title = host,
            Username = username.Trim(),
            Password = password,
            Url = page.GetLeftPart(UriPartial.Authority),
            Tags = new List<string> { "browser" },
            IconGlyph = "\uE774", // website
        };
        return CreateEntry(data, null, "Saved from your browser");
    }

    /// <summary>Replaces the password of an existing entry with one captured in the browser.</summary>
    public void UpdateBrowserLogin(VaultEntry entry, string username, string password)
    {
        var data = entry.Data.Clone();
        data.Password = password;
        if (data.Username.Length == 0 && username.Length > 0) data.Username = username.Trim();
        UpdateEntry(entry, data, entry.FolderId);
    }

    public static bool IsValidClientKey(string? key) =>
        key is { Length: >= 32 and <= 128 } && key.All(Uri.IsHexDigit);

    private static string ClientHash(string clientKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("VaultKeeper/browser-client/" + clientKey)));

    private HashSet<string> BrowserClients() =>
        (_db.GetMetaString(BrowserClientsKey) ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
}
