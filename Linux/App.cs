using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using VaultKeeper.Services;

namespace VaultKeeper.Linux;

public sealed class App : Application
{
    public static MainWindow? MainWindow { get; private set; }

    public override void Initialize()
    {
        Name = "VaultKeeper";
        RequestedThemeVariant = ThemeVariant.Default; // follow the desktop's light/dark setting
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.UnhandledException += OnUnhandledException;
            MainWindow = new MainWindow();
            desktop.MainWindow = MainWindow;
            Platform.SingleInstance.Current?.Listen(MainWindow.BringToFront);
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        base.OnFrameworkInitializationCompleted();
    }

    private bool _reporting;

    /// <summary>A UI error: write a log, keep the app open and tell the user once.</summary>
    private void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var path = CrashLog.Write(e.Exception, "app: UI", fatal: _reporting);
        if (_reporting) return;
        e.Handled = true;
        _reporting = true;
        Dispatcher.UIThread.Post(async () =>
        {
            try { if (MainWindow is not null) await Views.HelpDialogs.ShowErrorAsync(MainWindow, path); }
            catch { }
            finally { _reporting = false; }
        });
    }
}
