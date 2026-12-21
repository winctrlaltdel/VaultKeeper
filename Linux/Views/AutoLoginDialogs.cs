using Avalonia.Controls;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>Setting up browser auto-login (the native messaging bridge and the add-ons).</summary>
public static class AutoLoginDialogs
{
    private static string ExtensionFolder(string name) => Path.Combine(AppContext.BaseDirectory, name);

    private static Control Status(bool ok, string title, string text)
    {
        var heading = Ui.Text(title, bold: true);
        heading.Foreground = ok ? Ui.SuccessBrush : null;
        return Ui.Card(Ui.Stack(2, heading, Ui.Muted(text, 13)));
    }

    public static async Task ShowFirefoxAsync(Window owner)
    {
        var vault = VaultService.Instance;
        var status = new ContentControl();
        var connect = new Button();
        void Refresh()
        {
            bool registered = BrowserRegistration.IsFirefoxRegistered;
            status.Content = Status(registered,
                registered ? "Firefox can reach VaultKeeper" : "Step 1: let Firefox reach VaultKeeper",
                registered ? $"Connected add-ons: {vault.PairedBrowserCount}."
                           : "Click \"Connect Firefox\". This registers VaultKeeper with Firefox (and LibreWolf, Waterfox or Floorp if you use them) for your user account.");
            connect.Content = registered ? "Disconnect Firefox" : "Connect Firefox";
        }
        connect.Click += (_, _) =>
        {
            try
            {
                if (BrowserRegistration.IsFirefoxRegistered)
                {
                    BrowserRegistration.UnregisterFirefox();
                    vault.UnpairAllBrowserClients();
                }
                else
                {
                    BrowserRegistration.RegisterFirefox();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _ = Dialogs.MessageAsync(owner, "Couldn't connect Firefox", ex.Message);
            }
            Refresh();
        };
        Refresh();

        var manifest = Path.Combine(ExtensionFolder("FirefoxExtension"), "manifest.json");
        var panel = Ui.Stack(12,
            Ui.Para("When you open the login page of a site you've saved, Firefox asks VaultKeeper, which asks for your OK, then fills in your " +
                    "username or email and password and signs you in. It only fills a site whose address matches the entry's URL."),
            status,
            connect,
            Ui.Text("Step 2: add the VaultKeeper add-on to Firefox", bold: true),
            Ui.Para("Download VaultKeeper-Firefox.xpi from the releases page and open it in Firefox (or drag it into a Firefox window)."),
            Ui.Link("Open the releases page", () => Desktop.Open(AppInfo.ReleasesUrl)),
            Ui.Muted("For testing, about:debugging → This Firefox → Load Temporary Add-on… → " + manifest),
            Ui.Muted("Firefox installed as a Snap or Flatpak can't start other programs, so auto-login needs the regular Firefox package (pacman -S firefox on Arch)."),
            Ui.Text("Step 3: connect the add-on", bold: true),
            Ui.Para("Click the VaultKeeper button in Firefox's toolbar, then \"Connect\". VaultKeeper asks you to approve it here; " +
                    "check that both show the same code."));
        await new Dialog("Firefox auto-login", panel, primary: null, close: "Close", width: 560).ShowAsync(owner);
    }

    public static async Task ShowChromiumAsync(Window owner)
    {
        var vault = VaultService.Instance;
        var status = new ContentControl();
        var connect = new Button();
        void Refresh()
        {
            bool registered = BrowserRegistration.IsChromiumRegistered;
            status.Content = Status(registered,
                registered ? "Chromium browsers can reach VaultKeeper" : "Step 1: let your browser reach VaultKeeper",
                registered ? $"Connected browser add-ons (all browsers): {vault.PairedBrowserCount}."
                           : "Click \"Connect browsers\". This registers VaultKeeper with Google Chrome, Chromium, Brave, Microsoft Edge, Vivaldi and Opera, " +
                             "whichever you've started at least once.");
            connect.Content = registered ? "Disconnect browsers" : "Connect browsers";
        }
        connect.Click += (_, _) =>
        {
            try
            {
                if (BrowserRegistration.IsChromiumRegistered)
                {
                    BrowserRegistration.UnregisterChromium();
                }
                else
                {
                    var done = BrowserRegistration.RegisterChromium();
                    if (done.Count == 0)
                        _ = Dialogs.MessageAsync(owner, "No browser found",
                            "None of Chrome, Chromium, Brave, Edge, Vivaldi or Opera has a profile for your user yet. Start your browser once, then try again.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _ = Dialogs.MessageAsync(owner, "Couldn't connect", ex.Message);
            }
            Refresh();
        };
        Refresh();

        var panel = Ui.Stack(12,
            Ui.Para("The same auto-login, 2FA code fill, save prompt and passkeys as in Firefox, for Chromium-based browsers."),
            status,
            connect,
            Ui.Text("Step 2: install the extension", bold: true),
            Ui.Link("Open VaultKeeper Auto-Login in the Chrome Web Store", () => Desktop.Open(BrowserBridge.ChromeWebStoreUrl)),
            Ui.Muted("Or load the copy that comes with VaultKeeper: open chrome://extensions, turn on Developer mode, click \"Load unpacked\" and choose " +
                     ExtensionFolder("ChromeExtension") + ". Use one or the other, not both."),
            Ui.Muted("Browsers installed as a Snap or Flatpak can't start other programs, so auto-login needs the regular package."),
            Ui.Text("Step 3: connect the extension", bold: true),
            Ui.Para("Click the VaultKeeper button in the browser's toolbar (pin it from the puzzle-piece menu), then \"Connect\", and approve it " +
                    "here after checking that both show the same code."));
        await new Dialog("Chrome, Chromium, Brave and Edge auto-login", panel, primary: null, close: "Close", width: 560).ShowAsync(owner);
    }
}
