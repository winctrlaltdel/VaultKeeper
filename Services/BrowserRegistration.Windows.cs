using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;

namespace VaultKeeper.Services;

// Windows-only parts of the browser bridge: registry registration and the WinUI dispatcher.

public sealed partial class BrowserBridgeServer
{
    public BrowserBridgeServer(DispatcherQueue dispatcher, Func<JsonObject, Task<JsonObject>> handler)
        : this(work => dispatcher.TryEnqueue(() => { _ = work(); }), handler)
    {
    }
}

/// <summary>Registers VaultKeeper.exe as a Firefox native messaging host for the current user.</summary>
public static class FirefoxRegistration
{
    public const string ManifestFileName = BrowserBridge.FirefoxManifestFileName;
    private const string RegistryPath = @"Software\Mozilla\NativeMessagingHosts\" + BrowserBridge.HostName;

    public static string ManifestPath => Path.Combine(VaultService.Instance.DataFolder, ManifestFileName);

    /// <summary>Where the add-on files are copied next to the app (load manifest.json from here).</summary>
    public static string ExtensionFolder => Path.Combine(AppContext.BaseDirectory, "FirefoxExtension");

    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            return key?.GetValue("") is string path && File.Exists(path);
        }
    }

    public static void Register()
    {
        var manifest = new JsonObject
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "VaultKeeper auto-login bridge",
            ["path"] = Environment.ProcessPath,
            ["type"] = "stdio",
            ["allowed_extensions"] = new JsonArray(BrowserBridge.ExtensionId),
        };
        File.WriteAllText(ManifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue("", ManifestPath);
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, throwOnMissingSubKey: false);
        try { File.Delete(ManifestPath); } catch { /* already gone */ }
    }

    /// <summary>Keeps the registered exe path current if the app was moved or rebuilt elsewhere.</summary>
    public static void RefreshIfRegistered()
    {
        try
        {
            if (IsRegistered) Register();
        }
        catch { /* not critical */ }
    }
}

/// <summary>Registers VaultKeeper.exe as a native messaging host for Chrome and Edge (current user).</summary>
public static class ChromiumRegistration
{
    public const string ManifestFileName = "chromium-native-host.json";
    private static readonly string[] RegistryPaths =
    {
        @"Software\Google\Chrome\NativeMessagingHosts\" + BrowserBridge.HostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + BrowserBridge.HostName,
    };

    public static string ManifestPath => Path.Combine(VaultService.Instance.DataFolder, ManifestFileName);

    /// <summary>The unpacked extension next to the app (Load unpacked → this folder).</summary>
    public static string ExtensionFolder => Path.Combine(AppContext.BaseDirectory, "ChromeExtension");

    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPaths[0]);
            return key?.GetValue("") is string path && File.Exists(path);
        }
    }

    public static void Register()
    {
        var manifest = new JsonObject
        {
            ["name"] = BrowserBridge.HostName,
            ["description"] = "VaultKeeper auto-login bridge",
            ["path"] = Environment.ProcessPath,
            ["type"] = "stdio",
            ["allowed_origins"] = new JsonArray(
                $"chrome-extension://{BrowserBridge.ChromiumExtensionId}/",
                $"chrome-extension://{BrowserBridge.ChromeWebStoreExtensionId}/"),
        };
        File.WriteAllText(ManifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        foreach (var path in RegistryPaths)
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue("", ManifestPath);
        }
    }

    public static void Unregister()
    {
        foreach (var path in RegistryPaths) Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        try { File.Delete(ManifestPath); } catch { /* already gone */ }
    }

    public static void RefreshIfRegistered()
    {
        try
        {
            if (IsRegistered) Register();
        }
        catch { /* not critical */ }
    }
}
