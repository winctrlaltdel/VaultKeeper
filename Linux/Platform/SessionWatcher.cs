using System.Diagnostics;
using Avalonia.Threading;

namespace VaultKeeper.Linux.Platform;

/// <summary>
/// Raises <see cref="Locking"/> when the desktop locks its screen or the computer is about to sleep, by
/// watching D-Bus signals with gdbus (part of glib2, present on every desktop install):
///  - org.freedesktop.ScreenSaver ActiveChanged(true) on the session bus (KDE, GNOME, Xfce, Cinnamon, MATE...),
///  - org.freedesktop.login1 Session Lock and Manager PrepareForSleep(true) on the system bus.
/// </summary>
public sealed class SessionWatcher : IDisposable
{
    private readonly List<Process> _monitors = new();

    public event EventHandler<string>? Locking;

    public void Start()
    {
        Watch("--session", "--dest", "org.freedesktop.ScreenSaver");
        Watch("--system", "--dest", "org.freedesktop.login1");
    }

    private void Watch(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("gdbus")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("monitor");
            foreach (var a in args) psi.ArgumentList.Add(a);
            var process = Process.Start(psi);
            if (process is null) return;
            _monitors.Add(process);
            process.OutputDataReceived += (_, e) =>
            {
                var line = e.Data;
                if (line is null) return;
                string? reason = null;
                if (line.Contains("ActiveChanged (true", StringComparison.Ordinal)) reason = "screen locked";
                else if (line.Contains("PrepareForSleep (true", StringComparison.Ordinal)) reason = "sleep";
                else if (line.Contains("org.freedesktop.login1.Session.Lock", StringComparison.Ordinal)) reason = "screen locked";
                if (reason is not null) Dispatcher.UIThread.Post(() => Locking?.Invoke(this, reason));
            };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            // gdbus missing: auto-lock on idle still works.
        }
    }

    public void Dispose()
    {
        foreach (var p in _monitors)
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
            p.Dispose();
        }
        _monitors.Clear();
    }
}
