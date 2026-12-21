namespace VaultKeeper.Services;

/// <summary>A timer that ticks on the UI thread. Each app wraps its own UI framework's timer.</summary>
public interface IUiTimer
{
    TimeSpan Interval { get; set; }
    bool IsRepeating { get; set; }
    bool IsRunning { get; }
    void Start();
    void Stop();
    event EventHandler? Tick;
}
