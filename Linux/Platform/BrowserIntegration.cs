using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Platform;

/// <summary>The native messaging relay: the shared one, with nothing extra to do on Linux.</summary>
public static class BrowserRelay
{
    public static bool IsNativeMessagingLaunch(string[] args) => NativeMessagingHost.IsNativeMessagingLaunch(args);

    public static int Run() => NativeMessagingHost.Run();
}

/// <summary>Listens for the relay while the app runs and answers on the UI thread.</summary>
public sealed class BrowserBridgeHost : IDisposable
{
    private readonly BrowserBridgeServer _server;

    public BrowserBridgeHost(MainWindow window)
    {
        var handler = new BrowserRequestHandler(new LinuxBrowserUi(window));
        _server = new BrowserBridgeServer(work =>
        {
            Dispatcher.UIThread.Post(() => _ = work());
            return true;
        }, handler.HandleAsync);
    }

    public void Start() => _server.Start();

    public void Dispose() => _server.Stop();
}

/// <summary>
/// Linux has no Windows Hello, so each fill asks for an OK in VaultKeeper's own window. The browser add-ons
/// can't see or press it, and only the signed-in user can talk to the app (the socket is private to them).
/// </summary>
public sealed class LinuxBrowserUi : IBrowserUi
{
    private readonly MainWindow _window;
    private bool _asking;

    public LinuxBrowserUi(MainWindow window) => _window = window;

    public string UnavailableMessage => "VaultKeeper couldn't ask for your OK. Check its window.";
    public string CancelledMessage => "It wasn't allowed in VaultKeeper.";

    public async Task<UserCheck> VerifyUserAsync(string reason)
    {
        if (_asking) return UserCheck.Unavailable;
        _asking = true;
        try
        {
            _window.BringToFront();
            var text = reason.StartsWith("VaultKeeper: ", StringComparison.Ordinal) ? reason["VaultKeeper: ".Length..] : reason;
            text = char.ToUpperInvariant(text[0]) + text[1..] + "?";
            var dialog = new Dialog("Allow this?", Ui.Stack(8,
                    Ui.Para(text),
                    Ui.Muted("Your browser asked VaultKeeper. Only allow it if you just started this sign-in yourself.")),
                primary: "Allow", close: "Don't allow");
            return await dialog.ShowAsync(_window) == DialogResult.Primary ? UserCheck.Passed : UserCheck.Cancelled;
        }
        catch
        {
            return UserCheck.Unavailable;
        }
        finally
        {
            _asking = false;
        }
    }

    public void MarkActivity() => _window.MarkActivity();

    public void NotifyExternalChange(string message) => _window.NotifyExternalChange(message);

    public async Task<bool?> ConfirmPairingAsync(string code)
    {
        try
        {
            _window.BringToFront();
            var dialog = new Dialog("Connect a browser to VaultKeeper?", Ui.Stack(10,
                    Ui.Para("The VaultKeeper add-on in your browser (Firefox, Chrome, Chromium, Brave or Edge) wants to fill in your saved logins."),
                    Ui.Para("Check that the browser shows the same code:"),
                    new TextBlock { Text = code, FontFamily = Ui.Mono, FontSize = 22, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                    Ui.Para("Every auto-login still asks for your OK here. Only connect if you just clicked Connect in the browser.")),
                primary: "Connect", close: "Don't connect");
            return await dialog.ShowAsync(_window) == DialogResult.Primary;
        }
        catch
        {
            return null;
        }
    }

    public async Task<VaultEntry?> ChoosePasskeyAsync(string rpId, List<VaultEntry> entries)
    {
        _window.BringToFront();
        var list = new ListBox
        {
            ItemsSource = entries.Select(e => e.Subtitle.Length > 0 ? e.Subtitle : e.Title).ToList(),
            SelectedIndex = 0,
            MaxHeight = 300,
        };
        var dialog = new Dialog($"Choose a passkey for {rpId}", list, primary: "Sign in");
        return await dialog.ShowAsync(_window) == DialogResult.Primary && list.SelectedIndex >= 0 ? entries[list.SelectedIndex] : null;
    }
}

/// <summary>
/// Writes the native messaging host manifests that let Firefox and Chromium-based browsers start the relay.
/// Per user, no root needed. Snap and Flatpak browsers can't start outside programs, so they're left out.
/// </summary>
public static class BrowserRegistration
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Config => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(Home, ".config");

    public static string ManifestName => BrowserBridge.HostName + ".json";

    /// <summary>Firefox-family manifest folders (Firefox, LibreWolf, Waterfox, Floorp).</summary>
    public static IEnumerable<string> FirefoxFolders => new[]
    {
        Path.Combine(Home, ".mozilla", "native-messaging-hosts"),
        Path.Combine(Home, ".librewolf", "native-messaging-hosts"),
        Path.Combine(Home, ".waterfox", "native-messaging-hosts"),
        Path.Combine(Home, ".floorp", "native-messaging-hosts"),
    };

    /// <summary>Chromium-family manifest folders, with the browser's own folder that must exist first.</summary>
    public static IEnumerable<(string Browser, string ProfileFolder)> ChromiumBrowsers => new[]
    {
        ("Google Chrome", Path.Combine(Config, "google-chrome")),
        ("Chromium", Path.Combine(Config, "chromium")),
        ("Brave", Path.Combine(Config, "BraveSoftware", "Brave-Browser")),
        ("Microsoft Edge", Path.Combine(Config, "microsoft-edge")),
        ("Vivaldi", Path.Combine(Config, "vivaldi")),
        ("Opera", Path.Combine(Config, "opera")),
    };

    private static string FirefoxMarker => Path.Combine(FirefoxFolders.First(), ManifestName);

    public static bool IsFirefoxRegistered => File.Exists(FirefoxMarker);

    public static bool IsChromiumRegistered =>
        ChromiumBrowsers.Any(b => File.Exists(Path.Combine(b.ProfileFolder, "NativeMessagingHosts", ManifestName)));

    private static string ExecutablePath => Environment.ProcessPath ?? "/usr/bin/vaultkeeper";

    public static void RegisterFirefox()
    {
        var manifest = new JsonObject
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "VaultKeeper auto-login bridge",
            ["path"] = ExecutablePath,
            ["type"] = "stdio",
            ["allowed_extensions"] = new JsonArray(BrowserBridge.ExtensionId),
        };
        foreach (var folder in FirefoxFolders)
        {
            // Always Firefox; the others only when that browser is installed for this user.
            if (folder != FirefoxFolders.First() && !Directory.Exists(Path.GetDirectoryName(folder))) continue;
            Write(Path.Combine(folder, ManifestName), manifest);
        }
    }

    public static void UnregisterFirefox()
    {
        foreach (var folder in FirefoxFolders) TryDelete(Path.Combine(folder, ManifestName));
    }

    /// <summary>Registers with every Chromium-based browser that's set up for this user. Returns their names.</summary>
    public static List<string> RegisterChromium()
    {
        var manifest = new JsonObject
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "VaultKeeper auto-login bridge",
            ["path"] = ExecutablePath,
            ["type"] = "stdio",
            ["allowed_origins"] = new JsonArray(
                $"chrome-extension://{BrowserBridge.ChromiumExtensionId}/",
                $"chrome-extension://{BrowserBridge.ChromeWebStoreExtensionId}/"),
        };
        var done = new List<string>();
        foreach (var (browser, profile) in ChromiumBrowsers)
        {
            if (!Directory.Exists(profile)) continue;
            Write(Path.Combine(profile, "NativeMessagingHosts", ManifestName), manifest);
            done.Add(browser);
        }
        return done;
    }

    public static void UnregisterChromium()
    {
        foreach (var (_, profile) in ChromiumBrowsers) TryDelete(Path.Combine(profile, "NativeMessagingHosts", ManifestName));
    }

    /// <summary>Keeps the registered program path current if the app moved.</summary>
    public static void RefreshIfRegistered()
    {
        try
        {
            if (IsFirefoxRegistered) RegisterFirefox();
            if (IsChromiumRegistered) RegisterChromium();
        }
        catch { /* not critical */ }
    }

    private static void Write(string path, JsonObject manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* leave it */ }
    }
}
