using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;

namespace VaultKeeper.Services;

/// <summary>Names shared by the app, the native messaging relay and the Firefox add-on.</summary>
public static class BrowserBridge
{
    public const string HostName = "com.vaultkeeper.bridge";
    public const string ExtensionId = "vaultkeeper@winctrlaltdel";
    /// <summary>Chrome/Edge extension ID, fixed by the "key" in ChromeExtension\manifest.json.</summary>
    public const string ChromiumExtensionId = "fdblnglfcnaigjmdldfdmkeikcofhdik";
    /// <summary>ID the Chrome Web Store gave the published extension (Edge can install it from there too).</summary>
    public const string ChromeWebStoreExtensionId = "clhdbddackaiacioapgppcmfmbihjenn";
    public const string ChromeWebStoreUrl = "https://chromewebstore.google.com/detail/" + ChromeWebStoreExtensionId;
    public static string PipeName => "VaultKeeper.Browser." + Environment.UserName;

    public static JsonObject Ok(JsonObject? extra = null)
    {
        var o = extra ?? new JsonObject();
        o["ok"] = true;
        return o;
    }

    public static JsonObject Fail(string error, string message) =>
        new() { ["ok"] = false, ["error"] = error, ["message"] = message };
}

/// <summary>
/// Firefox starts "VaultKeeper.exe &lt;manifest path&gt; &lt;add-on id&gt;" and talks to it over stdin/stdout
/// (4-byte length + JSON). This mode never opens the vault: it only relays each message to the running
/// VaultKeeper app over a named pipe that only the current Windows user can open.
/// </summary>
public static class NativeMessagingHost
{
    public static bool IsNativeMessagingLaunch(string[] args) =>
        args.Any(a => a.Equals(BrowserBridge.ExtensionId, StringComparison.OrdinalIgnoreCase) ||
                      a.EndsWith(FirefoxRegistration.ManifestFileName, StringComparison.OrdinalIgnoreCase) ||
                      a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase));

    public static int Run()
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        while (true)
        {
            var message = ReadMessage(stdin);
            if (message is null) return 0; // Firefox closed the connection

            string reply;
            try
            {
                var normalized = JsonNode.Parse(message)?.ToJsonString() ?? "{}"; // single line
                reply = Relay(normalized);
            }
            catch (Exception ex)
            {
                reply = BrowserBridge.Fail("bridge_error", ex.Message).ToJsonString();
            }
            WriteMessage(stdout, reply);
        }
    }

    private static string Relay(string json)
    {
        // Firefox started this process, so it may pass focus on: let VaultKeeper raise the fingerprint prompt.
        WindowsHello.AllowFocusHandoff();
        using var pipe = new NamedPipeClientStream(".", BrowserBridge.PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        try
        {
            pipe.Connect(1500);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            return BrowserBridge.Fail("not_running", "VaultKeeper isn't running. Open it and unlock your vault.").ToJsonString();
        }

        var utf8 = new UTF8Encoding(false);
        using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, utf8, false, 4096, leaveOpen: true);
        writer.WriteLine(json);
        return reader.ReadLine() ?? BrowserBridge.Fail("no_reply", "VaultKeeper didn't answer.").ToJsonString();
    }

    private static string? ReadMessage(Stream input)
    {
        var header = new byte[4];
        if (!ReadExactly(input, header)) return null;
        int length = BitConverter.ToInt32(header, 0);
        if (length <= 0 || length > 1024 * 1024) return null;
        var body = new byte[length];
        return ReadExactly(input, body) ? Encoding.UTF8.GetString(body) : null;
    }

    private static bool ReadExactly(Stream input, byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = input.Read(buffer, read, buffer.Length - read);
            if (n <= 0) return false;
            read += n;
        }
        return true;
    }

    private static void WriteMessage(Stream output, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        output.Write(BitConverter.GetBytes(body.Length), 0, 4);
        output.Write(body, 0, body.Length);
        output.Flush();
    }
}

/// <summary>Registers VaultKeeper.exe as a Firefox native messaging host for the current user.</summary>
public static class FirefoxRegistration
{
    public const string ManifestFileName = "firefox-native-host.json";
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

/// <summary>
/// Accepts connections from the relay and hands each request to the UI thread. One JSON object per line.
/// </summary>
public sealed class BrowserBridgeServer
{
    private readonly DispatcherQueue _dispatcher;
    private readonly Func<JsonObject, Task<JsonObject>> _handler;
    private CancellationTokenSource? _cts;

    public BrowserBridgeServer(DispatcherQueue dispatcher, Func<JsonObject, Task<JsonObject>> handler)
    {
        _dispatcher = dispatcher;
        _handler = handler;
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => AcceptLoopAsync(token));
    }

    public void Stop() => _cts?.Cancel();

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(BrowserBridge.PipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch
            {
                await Task.Delay(2000, token).ContinueWith(_ => { });
                continue;
            }

            try
            {
                await server.WaitForConnectionAsync(token);
            }
            catch
            {
                server.Dispose();
                continue;
            }
            _ = Task.Run(() => ServeAsync(server, token));
        }
    }

    private async Task ServeAsync(NamedPipeServerStream server, CancellationToken token)
    {
        using (server)
        {
            var utf8 = new UTF8Encoding(false);
            using var reader = new StreamReader(server, utf8, false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(server, utf8, leaveOpen: true) { AutoFlush = true };
            try
            {
                string? line;
                while ((line = await reader.ReadLineAsync(token)) is not null)
                {
                    JsonObject response;
                    try
                    {
                        var request = JsonNode.Parse(line) as JsonObject
                                      ?? throw new InvalidDataException("Expected a JSON object.");
                        response = await RunOnUiThread(() => _handler(request));
                    }
                    catch (Exception ex)
                    {
                        response = BrowserBridge.Fail("bad_request", ex.Message);
                    }
                    await writer.WriteLineAsync(response.ToJsonString());
                }
            }
            catch
            {
                // relay went away
            }
        }
    }

    private Task<JsonObject> RunOnUiThread(Func<Task<JsonObject>> work)
    {
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = _dispatcher.TryEnqueue(async () =>
        {
            try { tcs.SetResult(await work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        if (!queued) tcs.SetResult(BrowserBridge.Fail("not_running", "VaultKeeper is closing."));
        return tcs.Task;
    }
}
