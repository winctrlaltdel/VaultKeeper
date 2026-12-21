using Avalonia.Threading;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Platform;

/// <summary><see cref="IUiTimer"/> on Avalonia's UI thread.</summary>
public sealed class AvaloniaUiTimer : IUiTimer
{
    private readonly DispatcherTimer _timer = new();

    public AvaloniaUiTimer()
    {
        _timer.Tick += (_, _) =>
        {
            if (!IsRepeating) _timer.Stop();
            Tick?.Invoke(this, EventArgs.Empty);
        };
    }

    public TimeSpan Interval { get => _timer.Interval; set => _timer.Interval = value; }
    public bool IsRepeating { get; set; } = true;
    public bool IsRunning => _timer.IsEnabled;
    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
    public event EventHandler? Tick;
}
