using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
    /// <summary>File name of the Firefox host manifest VaultKeeper writes on Windows.</summary>
    public const string FirefoxManifestFileName = "firefox-native-host.json";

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
/// The browser starts "VaultKeeper.exe &lt;manifest path&gt; &lt;add-on id&gt;" (Linux: "vaultkeeper") and talks
/// to it over stdin/stdout (4-byte length + JSON). This mode never opens the vault: it only relays each message
/// to the running VaultKeeper app over a named pipe (a Unix socket on Linux) that only the current user can open.
/// </summary>
public static class NativeMessagingHost
{
    public static bool IsNativeMessagingLaunch(string[] args) =>
        args.Any(a => a.Equals(BrowserBridge.ExtensionId, StringComparison.OrdinalIgnoreCase) ||
                      a.EndsWith(BrowserBridge.FirefoxManifestFileName, StringComparison.OrdinalIgnoreCase) ||
                      a.EndsWith(BrowserBridge.HostName + ".json", StringComparison.Ordinal) ||
                      a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase));

    /// <param name="beforeEachRelay">Windows: lets the app take focus for the fingerprint prompt.</param>
    public static int Run(Action? beforeEachRelay = null)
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
                beforeEachRelay?.Invoke();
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

/// <summary>
/// Accepts connections from the relay and hands each request to the UI thread. One JSON object per line.
/// </summary>
public sealed partial class BrowserBridgeServer
{
    private readonly Func<Func<Task>, bool> _post;
    private readonly Func<JsonObject, Task<JsonObject>> _handler;
    private CancellationTokenSource? _cts;

    /// <param name="post">Queues work on the UI thread; returns false if the app is closing.</param>
    public BrowserBridgeServer(Func<Func<Task>, bool> post, Func<JsonObject, Task<JsonObject>> handler)
    {
        _post = post;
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
            // The writer is created and disposed inside the try: disposing it flushes, and that throws
            // "Pipe is broken" when the browser has already closed the relay.
            try
            {
                using var reader = new StreamReader(server, utf8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(server, utf8, leaveOpen: true) { AutoFlush = true };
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
        bool queued = _post(async () =>
        {
            try { tcs.SetResult(await work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        if (!queued) tcs.SetResult(BrowserBridge.Fail("not_running", "VaultKeeper is closing."));
        return tcs.Task;
    }
}
