using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;
using static VaultKeeper.Services.BrowserBridge;

namespace VaultKeeper.Services;

/// <summary>
/// Answers the browser add-ons (runs on the UI thread). Requests:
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
            return Fail("not_paired", "This browser add-on isn't connected yet. Click the VaultKeeper button in the browser's toolbar and choose Connect.");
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
                _window.NotifyExternalChange($"Saved a new login for {created.Title} from your browser.");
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
                _window.NotifyExternalChange($"Updated the password for {entry.Title} from your browser.");
                return Ok(new JsonObject { ["message"] = $"Updated the password for \"{entry.Title}\"." });
            }
            case "passkey-create":
                return await PasskeyCreateAsync(page, request);
            case "passkey-get":
                return await PasskeyGetAsync(page, request);
            default:
                return Fail("bad_request", "Unknown request.");
        }
    }

    // ------------------------------------------------------------------ passkeys

    // "fallback" tells the add-on to hand the request to the browser's own passkey support instead.
    private static JsonObject Fallback() => Ok(new JsonObject { ["fallback"] = true });

    private static JsonObject DomError(string name, string message) => Ok(new JsonObject { ["error"] = name, ["message"] = message });

    private static string Str(JsonObject o, string key) => o[key]?.GetValue<string>() ?? "";

    private async Task<JsonObject> PasskeyCreateAsync(Uri page, JsonObject request)
    {
        var rpId = Str(request, "rpId");
        var challenge = Str(request, "challenge");
        var userHandle = Str(request, "userId");
        var username = Str(request, "userName");
        if (!Passkeys.IsValidRpId(page, rpId) || challenge.Length == 0 || userHandle.Length == 0) return Fallback();

        var exclude = (request["exclude"] as JsonArray)?.Select(n => n?.GetValue<string>()).ToHashSet() ?? new HashSet<string?>();
        var all = _vault.GetEntries().Where(e => !e.IsTrashed).ToList();
        if (all.Any(e => Passkeys.Of(e.Data) is { } p && exclude.Contains(p.CredentialId)))
            return DomError("InvalidStateError", "A passkey for this account is already saved in VaultKeeper.");

        if (!await WindowsHello.IsAvailableAsync()) return Fallback();
        if (!await WindowsHello.VerifyAsync(_window, $"VaultKeeper: save a passkey for {rpId}" + (username.Length > 0 ? $" ({username})" : "")))
            return Fallback(); // cancelled: let the browser offer its own options
        if (!_vault.IsUnlocked) return Fallback();

        var created = Passkeys.Create(page, rpId, userHandle, username, challenge);
        // Add it to the saved login for this site and user, if there is one without a passkey.
        var existing = _vault.FindEntriesForUrl(page).FirstOrDefault(e =>
            Passkeys.Of(e.Data) is null && e.Data.Username.Trim().Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
        string title;
        if (existing is not null)
        {
            var data = existing.Data.Clone();
            Passkeys.Store(data, created.Passkey);
            _vault.UpdateEntry(existing, data, existing.FolderId);
            title = existing.Title;
        }
        else
        {
            var data = new EntryData
            {
                Title = rpId,
                Username = username,
                Url = Passkeys.Origin(page),
                Tags = new List<string> { "passkey" },
                IconGlyph = "\uE8D7",
            };
            Passkeys.Store(data, created.Passkey);
            title = _vault.CreateEntry(data, null, "Passkey saved from the browser").Title;
        }
        _window.NotifyExternalChange($"Saved a passkey for {title}.");
        _window.MarkActivity();
        return Ok(new JsonObject
        {
            ["credentialId"] = created.Passkey.CredentialId,
            ["clientDataJSON"] = Passkeys.B64Url(created.ClientData),
            ["attestationObject"] = Passkeys.B64Url(created.AttestationObject),
            ["authenticatorData"] = Passkeys.B64Url(created.AuthenticatorData),
            ["publicKey"] = Passkeys.B64Url(created.PublicKeySpki),
        });
    }

    private async Task<JsonObject> PasskeyGetAsync(Uri page, JsonObject request)
    {
        var rpId = Str(request, "rpId");
        var challenge = Str(request, "challenge");
        if (!Passkeys.IsValidRpId(page, rpId) || challenge.Length == 0) return Fallback();
        var allow = (request["allow"] as JsonArray)?.Select(n => n?.GetValue<string>()).Where(x => !string.IsNullOrEmpty(x)).ToHashSet()
                    ?? new HashSet<string?>();

        var matches = _vault.GetEntries()
            .Where(e => !e.IsTrashed)
            .Select(e => (Entry: e, Key: Passkeys.Of(e.Data)))
            .Where(x => x.Key is not null && x.Key.RpId.Equals(rpId, StringComparison.OrdinalIgnoreCase)
                        && (allow.Count == 0 || allow.Contains(x.Key.CredentialId)))
            .ToList();
        if (matches.Count == 0) return Fallback();

        var chosen = matches[0];
        if (matches.Count > 1)
        {
            var pick = await ChoosePasskeyAsync(rpId, matches.Select(m => m.Entry).ToList());
            if (pick is null) return DomError("NotAllowedError", "The sign-in was cancelled.");
            chosen = matches.First(m => m.Entry.Id == pick.Id);
        }

        if (!await WindowsHello.IsAvailableAsync()) return Fallback();
        var who = chosen.Key!.Username.Length > 0 ? chosen.Key.Username : chosen.Entry.Title;
        if (!await WindowsHello.VerifyAsync(_window, $"VaultKeeper: sign in to {rpId} as {who} with a passkey"))
            return DomError("NotAllowedError", "The fingerprint check was cancelled.");
        if (!_vault.IsUnlocked) return DomError("NotAllowedError", "VaultKeeper locked while waiting.");

        var assertion = Passkeys.Sign(chosen.Key, page, challenge);
        _window.MarkActivity();
        return Ok(new JsonObject
        {
            ["credentialId"] = chosen.Key.CredentialId,
            ["clientDataJSON"] = Passkeys.B64Url(assertion.ClientData),
            ["authenticatorData"] = Passkeys.B64Url(assertion.AuthenticatorData),
            ["signature"] = Passkeys.B64Url(assertion.Signature),
            ["userHandle"] = chosen.Key.UserHandle,
        });
    }

    private async Task<VaultEntry?> ChoosePasskeyAsync(string rpId, List<VaultEntry> entries)
    {
        if (_window.Content?.XamlRoot is not XamlRoot root) return null;
        _window.Activate();
        var list = new ListView { ItemsSource = entries, SelectedIndex = 0, SelectionMode = ListViewSelectionMode.Single };
        list.DisplayMemberPath = nameof(VaultEntry.Subtitle);
        var dialog = new ContentDialog
        {
            Title = $"Choose a passkey for {rpId}",
            Content = list,
            PrimaryButtonText = "Sign in",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? list.SelectedItem as VaultEntry : null;
        }
        catch (Exception)
        {
            return null;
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
                Title = "Connect a browser to VaultKeeper?",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "The VaultKeeper add-on in your browser (Firefox, Chrome or Edge) wants to fill in your saved logins.\n\n" +
                           $"Check that the browser shows the same code:   {VaultService.PairingCode(clientKey!)}\n\n" +
                           "Every auto-login still asks for your fingerprint. Only connect if you just clicked Connect in the browser.",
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
