using System.Net.Sockets;
using System.Text;
using Avalonia.Threading;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Platform;

/// <summary>
/// One VaultKeeper per user: a lock file holds the first instance, and a later start sends it "show"
/// over a private socket so it comes to the front.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly FileStream _lock;
    private Socket? _listener;

    private static string RuntimeDir =>
        Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } d && Directory.Exists(d)
            ? Path.Combine(d, "vaultkeeper")
            : Path.Combine(Path.GetTempPath(), "vaultkeeper-" + Environment.UserName);

    private static string LockPath => Path.Combine(RuntimeDir, "instance.lock");
    private static string SocketPath => Path.Combine(RuntimeDir, "activate.sock");

    private SingleInstance(FileStream fileLock) => _lock = fileLock;

    public static SingleInstance? Current { get; set; }

    public static SingleInstance? TryAcquire()
    {
        try
        {
            Directory.CreateDirectory(RuntimeDir);
            File.SetUnixFileMode(RuntimeDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var stream = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SingleInstance(stream);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Listens for later starts; <paramref name="activate"/> runs on the UI thread.</summary>
    public void Listen(Action activate)
    {
        try
        {
            if (File.Exists(SocketPath)) File.Delete(SocketPath);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
            File.SetUnixFileMode(SocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            _listener.Listen(4);
            _ = Task.Run(async () =>
            {
                while (_listener is not null)
                {
                    try
                    {
                        using var client = await _listener.AcceptAsync();
                        var buffer = new byte[16];
                        int n = await client.ReceiveAsync(buffer);
                        if (Encoding.ASCII.GetString(buffer, 0, n).StartsWith("show", StringComparison.Ordinal))
                            Dispatcher.UIThread.Post(activate);
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (SocketException) { return; }
                }
            });
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "single instance", fatal: false);
        }
    }

    public static void SignalOtherInstance()
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(SocketPath));
            socket.Send("show"u8);
        }
        catch
        {
            Console.Error.WriteLine("VaultKeeper is already running.");
        }
    }

    public void Dispose()
    {
        var listener = _listener;
        _listener = null;
        listener?.Dispose();
        try { File.Delete(SocketPath); } catch { }
        _lock.Dispose();
    }
}
