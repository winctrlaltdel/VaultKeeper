using Microsoft.UI.Dispatching;

namespace VaultKeeper.Services;

// Windows (WinUI) constructors for the shared sync coordinators.

public sealed partial class SyncCoordinator
{
    public SyncCoordinator(DispatcherQueue dispatcher) : this(() => new DispatcherQueueUiTimer(dispatcher)) { }
}

public sealed partial class ShareCoordinator
{
    public ShareCoordinator(DispatcherQueue dispatcher) : this(() => new DispatcherQueueUiTimer(dispatcher)) { }
}

/// <summary><see cref="IUiTimer"/> on a WinUI dispatcher queue.</summary>
public sealed class DispatcherQueueUiTimer : IUiTimer
{
    private readonly DispatcherQueueTimer _timer;

    public DispatcherQueueUiTimer(DispatcherQueue dispatcher)
    {
        _timer = dispatcher.CreateTimer();
        _timer.Tick += (_, _) => Tick?.Invoke(this, EventArgs.Empty);
    }

    public TimeSpan Interval { get => _timer.Interval; set => _timer.Interval = value; }
    public bool IsRepeating { get => _timer.IsRepeating; set => _timer.IsRepeating = value; }
    public bool IsRunning => _timer.IsRunning;
    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
    public event EventHandler? Tick;
}
