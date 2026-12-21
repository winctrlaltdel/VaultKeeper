using Microsoft.UI.Xaml;

namespace VaultKeeper;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    private bool _reporting;

    /// <summary>
    /// A UI error: write a log, keep the app open and tell the user once. If the same thing keeps failing,
    /// the next one is let through so the app closes rather than looping.
    /// </summary>
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        var path = Services.CrashLog.Write(e.Exception, "app: UI", fatal: _reporting);
        if (_reporting) return; // second failure while the first is shown: let it close
        e.Handled = true;
        _reporting = true;
        MainWindow?.DispatcherQueue.TryEnqueue(async () =>
        {
            try { await Views.HelpDialogs.ShowErrorAsync(MainWindow, path); }
            catch { }
            finally { _reporting = false; }
        });
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new MainWindow();
        MainWindow.Activate();
        if (MainWindow.Content is FrameworkElement content)
        {
            content.Loaded += async (_, _) =>
            {
                try { if (content.XamlRoot is { } root) await Views.HelpDialogs.ShowPreviousCrashAsync(root); }
                catch { /* another dialog was already open; it's shown next time */ }
            };
        }
    }
}
