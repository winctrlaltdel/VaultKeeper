using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Services;
using VaultKeeper.Views;

namespace VaultKeeper;

public sealed partial class MainWindow : Window
{
    /// <summary>The vault locks itself after this long without mouse or keyboard activity.</summary>
    /// <summary>Release label from the project file (InformationalVersion), e.g. "b1.0".</summary>
    public static string AppVersion { get; } =
        typeof(MainWindow).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "";

    public static readonly TimeSpan AutoLockAfter = TimeSpan.FromMinutes(5);

    private readonly DispatcherQueueTimer _idleTimer;

    /// <summary>Cloud sync scheduling (sync on unlock, after changes, when another device uploads).</summary>
    public SyncCoordinator Sync { get; }

    private readonly BrowserBridgeServer _browserBridge;
    private DateTime _lastActivityUtc = DateTime.UtcNow;

    public MainWindow()
    {
        InitializeComponent();
        Sync = new SyncCoordinator(DispatcherQueue);

        // Firefox auto-login: listen for the add-on's relay, and keep its registration pointing at this exe.
        var browserHandler = new BrowserRequestHandler(this);
        _browserBridge = new BrowserBridgeServer(DispatcherQueue, browserHandler.HandleAsync);
        _browserBridge.Start();
        FirefoxRegistration.RefreshIfRegistered();

        Title = $"VaultKeeper {AppVersion}";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 840));
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "VaultKeeper.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);

        // Track activity anywhere in the window (handledEventsToo = true).
        RootFrame.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, _) => MarkActivity()), true);
        RootFrame.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => MarkActivity()), true);
        RootFrame.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => MarkActivity()), true);

        _idleTimer = DispatcherQueue.CreateTimer();
        _idleTimer.Interval = TimeSpan.FromSeconds(15);
        _idleTimer.Tick += (_, _) =>
        {
            if (VaultService.Instance.IsUnlocked && DateTime.UtcNow - _lastActivityUtc > AutoLockAfter)
            {
                LockVault();
            }
        };
        _idleTimer.Start();

        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            _ = ClipboardService.ClearIfOursAsync();
            Sync.OnLocking();
            _browserBridge.Stop();
            VaultService.Instance.Lock();
        };

        RootFrame.Navigate(VaultService.Instance.IsInitialized ? typeof(LockPage) : typeof(SetupPage));
    }

    public void MarkActivity() => _lastActivityUtc = DateTime.UtcNow;

    /// <summary>Raised when something outside the main screen (e.g. Firefox) changed the vault.</summary>
    public event EventHandler<string>? ExternalChange;

    public void NotifyExternalChange(string message) => ExternalChange?.Invoke(this, message);

    /// <summary>Called by the setup and lock pages once the vault key is in memory.</summary>
    public void OnUnlocked()
    {
        MarkActivity();
        RootFrame.Navigate(typeof(VaultPage));
        RootFrame.BackStack.Clear();
        Sync.OnUnlocked();
    }

    public void LockVault()
    {
        CloseOpenPopups();
        _ = ClipboardService.ClearIfOursAsync();
        Sync.OnLocking();
        VaultService.Instance.Lock();
        RootFrame.Navigate(typeof(LockPage));
        RootFrame.BackStack.Clear();
    }

    /// <summary>Make sure no dialog (history, edit prompts...) stays on screen over the lock page.</summary>
    private void CloseOpenPopups()
    {
        if (RootFrame.XamlRoot is null) return;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(RootFrame.XamlRoot))
        {
            if (popup.Child is ContentDialog dialog) dialog.Hide();
            else popup.IsOpen = false;
        }
    }
}
