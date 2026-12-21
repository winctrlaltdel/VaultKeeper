using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static VaultKeeper.Services.BrowserBridge;

namespace VaultKeeper.Services;

/// <summary>
/// Answers the Firefox add-on (runs on the UI thread). Requests:
///   status | pair | find {url} | get {url, entryId} | totp {url, entryId} | check / save / update {url, username, password}
/// Every request except status/pair needs a paired add-on and an unlocked vault, and "get" (which returns
/// the password) needs a Windows Hello fingerprint check each time.
/// </summary>
public sealed class BrowserRequestHandler
{
    private readonly MainWindow _window;
    private readonly VaultService _vault = VaultService.Instance;
    private bool _pairDialogOpen;
    // Entries whose login was just filled after a fingerprint check: their 2FA code can follow without a second check.
    private readonly Dictionary<string, DateTimeOffset> _recentFills = new();
    private static readonly TimeSpan TotpGrace = TimeSpan.FromMinutes(5);

    public BrowserRequestHandler(MainWindow window) => _window = window;

    public async Task<JsonObject> HandleAsync(JsonObject request)
    {
        var action = request["action"]?.GetValue<string>();
        var clientKey = request["clientKey"]?.GetValue<string>();

        switch (action)
        {
            case "status":
                return Ok(new JsonObject
                {
                    ["unlocked"] = _vault.IsUnlocked,
                    ["paired"] = _vault.IsBrowserClientPaired(clientKey),
                });
            case "pair":
                return await PairAsync(clientKey);
        }

        if (!_vault.IsBrowserClientPaired(clientKey))
            return Fail("not_paired", "This Firefox add-on isn't connected yet. Click the VaultKeeper button in Firefox's toolbar and choose Connect.");
        if (!_vault.IsUnlocked)
            return Fail("locked", "VaultKeeper is locked. Unlock it to sign in automatically.");

        var url = request["url"]?.GetValue<string>();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var page) ||
            (page.Scheme != Uri.UriSchemeHttps && page.Scheme != Uri.UriSchemeHttp))
            return Fail("bad_request", "Auto-login only works on http and https pages.");

        switch (action)
        {
            case "find":
            {
                var matches = new JsonArray();
                foreach (var e in _vault.FindEntriesForUrl(page))
                {
                    matches.Add(new JsonObject
                    {
                        ["id"] = e.Id,
                        ["title"] = e.Title,
                        ["username"] = e.Data.Username,
                        ["hasTotp"] = TotpSettings.FromEntry(e.Data) is not null,
                    });
                }
                return Ok(new JsonObject { ["matches"] = matches });
            }
            case "get":
            {
                var entryId = request["entryId"]?.GetValue<string>();
                var entry = _vault.FindEntriesForUrl(page).FirstOrDefault(e => e.Id == entryId);
                if (entry is null) return Fail("no_match", "No saved login matches this site.");

                if (!await WindowsHello.IsAvailableAsync())
                    return Fail("hello_unavailable", "Windows Hello (fingerprint) isn't available on this PC.");
                var who = string.IsNullOrEmpty(entry.Data.Username) ? entry.Title : entry.Data.Username;
                if (!await WindowsHello.VerifyAsync(_window, $"VaultKeeper: sign in to {page.Host} as {who}"))
                    return Fail("verify_failed", "The fingerprint check was cancelled.");
                if (!_vault.IsUnlocked) return Fail("locked", "VaultKeeper locked while waiting.");

                _window.MarkActivity();
                _recentFills[entry.Id] = DateTimeOffset.UtcNow;
                return Ok(new JsonObject
                {
                    ["username"] = entry.Data.Username,
                    ["password"] = entry.Data.Password,
                    ["hasTotp"] = TotpSettings.FromEntry(entry.Data) is not null,
                });
            }
            case "totp":
            {
                var entryId = request["entryId"]?.GetValue<string>();
                var entry = _vault.FindEntriesForUrl(page).FirstOrDefault(e => e.Id == entryId);
                if (entry is null) return Fail("no_match", "No saved login matches this site.");
                var totp = TotpSettings.FromEntry(entry.Data);
                if (totp is null) return Fail("no_totp", "This login has no 2FA code saved in VaultKeeper.");

                bool recent = _recentFills.TryGetValue(entry.Id, out var when) && DateTimeOffset.UtcNow - when < TotpGrace;
                if (!recent)
                {
                    if (!await WindowsHello.IsAvailableAsync())
                        return Fail("hello_unavailable", "Windows Hello (fingerprint) isn't available on this PC.");
                    if (!await WindowsHello.VerifyAsync(_window, $"VaultKeeper: 2FA code for {page.Host}"))
                        return Fail("verify_failed", "The fingerprint check was cancelled.");
                    if (!_vault.IsUnlocked) return Fail("locked", "VaultKeeper locked while waiting.");
                }
                _recentFills.Remove(entry.Id); // one code per fingerprint
                _window.MarkActivity();
                return Ok(new JsonObject { ["code"] = totp.Code(DateTimeOffset.UtcNow) });
            }
            case "check":
            {
                var (username, password) = ReadLogin(request);
                if (password.Length == 0) return Fail("bad_request", "No password.");
                var (status, existing) = _vault.CheckLogin(page, username, password);
                var reply = new JsonObject
                {
                    ["status"] = status switch
                    {
                        VaultService.SavedLoginStatus.Saved => "saved",
                        VaultService.SavedLoginStatus.Update => "update",
                        _ => "new",
                    },
                };
                if (existing is not null)
                {
                    reply["entryId"] = existing.Id;
                    reply["title"] = existing.Title;
                }
                return Ok(reply);
            }
            case "save":
            {
                var (username, password) = ReadLogin(request);
                if (password.Length == 0) return Fail("bad_request", "No password.");
                var (status, _) = _vault.CheckLogin(page, username, password);
                if (status == VaultService.SavedLoginStatus.Saved) return Ok(new JsonObject { ["message"] = "This login is already saved." });
                var created = _vault.SaveBrowserLogin(page, username, password);
                _window.NotifyExternalChange($"Saved a new login for {created.Title} from Firefox.");
                return Ok(new JsonObject { ["message"] = $"Saved to VaultKeeper as \"{created.Title}\"." });
            }
            case "update":
            {
                var (username, password) = ReadLogin(request);
                var entryId = request["entryId"]?.GetValue<string>();
                var entry = _vault.FindEntriesForUrl(page).FirstOrDefault(e => e.Id == entryId);
                if (entry is null || password.Length == 0) return Fail("no_match", "That saved login wasn't found.");
                if (!await WindowsHello.IsAvailableAsync())
                    return Fail("hello_unavailable", "Windows Hello (fingerprint) isn't available on this PC.");
                if (!await WindowsHello.VerifyAsync(_window, $"VaultKeeper: update the saved password for {entry.Title}"))
                    return Fail("verify_failed", "The fingerprint check was cancelled, so nothing was changed.");
                if (!_vault.IsUnlocked) return Fail("locked", "VaultKeeper locked while waiting.");
                _vault.UpdateBrowserLogin(entry, username, password);
                _window.NotifyExternalChange($"Updated the password for {entry.Title} from Firefox.");
                return Ok(new JsonObject { ["message"] = $"Updated the password for \"{entry.Title}\"." });
            }
            default:
                return Fail("bad_request", "Unknown request.");
        }
    }

    private static (string Username, string Password) ReadLogin(JsonObject request)
    {
        var username = request["username"]?.GetValue<string>() ?? "";
        var password = request["password"]?.GetValue<string>() ?? "";
        if (username.Length > 256) username = username[..256];
        if (password.Length > 1024) password = "";
        return (username, password);
    }

    private async Task<JsonObject> PairAsync(string? clientKey)
    {
        if (!VaultService.IsValidClientKey(clientKey)) return Fail("bad_request", "Invalid add-on key.");
        if (_vault.IsBrowserClientPaired(clientKey)) return Ok(new JsonObject { ["paired"] = true });
        if (_pairDialogOpen || _window.Content?.XamlRoot is not XamlRoot root)
            return Fail("busy", "VaultKeeper is already asking about a connection. Check its window.");

        _pairDialogOpen = true;
        try
        {
            _window.Activate();
            var dialog = new ContentDialog
            {
                Title = "Connect Firefox to VaultKeeper?",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "The VaultKeeper add-on in Firefox wants to fill in your saved logins.\n\n" +
                           $"Check that Firefox shows the same code:   {VaultService.PairingCode(clientKey!)}\n\n" +
                           "Every auto-login still asks for your fingerprint. Only connect if you just clicked Connect in Firefox.",
                },
                PrimaryButtonText = "Connect",
                CloseButtonText = "Don't connect",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return Fail("denied", "The connection wasn't approved in VaultKeeper.");
            _vault.PairBrowserClient(clientKey!);
            return Ok(new JsonObject { ["paired"] = true });
        }
        catch (Exception)
        {
            return Fail("busy", "Close the open dialog in VaultKeeper, then click Connect again.");
        }
        finally
        {
            _pairDialogOpen = false;
        }
    }
}
