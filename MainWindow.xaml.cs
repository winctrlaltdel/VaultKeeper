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

    private static TimeSpan? AutoLockAfter =>
        VaultService.Instance.Settings.AutoLockMinutes is > 0 and var m ? TimeSpan.FromMinutes(m) : null;

    private readonly DispatcherQueueTimer _idleTimer;

    /// <summary>Cloud sync scheduling (sync on unlock, after changes, when another device uploads).</summary>
    public SyncCoordinator Sync { get; }
    public ShareCoordinator Shares { get; }

    private readonly BrowserBridgeServer _browserBridge;
    private DateTime _lastActivityUtc = DateTime.UtcNow;

    public MainWindow()
    {
        InitializeComponent();
        Sync = new SyncCoordinator(DispatcherQueue);
        Shares = new ShareCoordinator(DispatcherQueue);

        // Firefox auto-login: listen for the add-on's relay, and keep its registration pointing at this exe.
        var browserHandler = new BrowserRequestHandler(this);
        _browserBridge = new BrowserBridgeServer(DispatcherQueue, browserHandler.HandleAsync);
        _browserBridge.Start();
        FirefoxRegistration.RefreshIfRegistered();
        ChromiumRegistration.RefreshIfRegistered();
        StartAutoType();
        Views.SecurityDialogs.CleanUpTempFiles(); // leftovers from a crash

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
            if (VaultService.Instance.IsUnlocked && AutoLockAfter is TimeSpan limit && DateTime.UtcNow - _lastActivityUtc > limit)
            {
                LockVault();
            }
        };
        _idleTimer.Start();

        // Lock when Windows locks or the PC goes to sleep (if enabled in Settings).
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _ = ClipboardService.ClearIfOursAsync();
            Shares.OnLocking();
            Sync.OnLocking();
            _browserBridge.Stop();
            VaultService.Instance.AutoBackupIfDue();
            VaultService.Instance.Lock();
            SshAgent.RemoveAll();
            Views.SecurityDialogs.CleanUpTempFiles();
        };

        RootFrame.Navigate(VaultService.Instance.IsInitialized ? typeof(LockPage) : typeof(SetupPage));
    }

    public void MarkActivity() => _lastActivityUtc = DateTime.UtcNow;

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
            or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect && VaultService.Instance.Settings.LockOnWindowsLock)
        {
            DispatcherQueue.TryEnqueue(() => { if (VaultService.Instance.IsUnlocked) LockVault(); });
        }
    }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend && VaultService.Instance.Settings.LockOnSleep)
        {
            DispatcherQueue.TryEnqueue(() => { if (VaultService.Instance.IsUnlocked) LockVault(); });
        }
    }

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
        Shares.OnUnlocked();
        _ = LoadTaggedSshKeysAsync();
    }

    /// <summary>Adds the SSH keys of entries tagged #ssh-agent to Windows' SSH agent.</summary>
    private async Task LoadTaggedSshKeysAsync()
    {
        var tagged = VaultService.Instance.GetEntries()
            .Where(e => !e.IsTrashed && e.Data.Tags.Contains(SshAgent.AutoLoadTag, StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (tagged.Count == 0) return;
        if (!SshAgent.IsAgentRunning)
        {
            NotifyExternalChange("SSH keys weren't loaded. " + SshAgent.AgentMissingMessage);
            return;
        }
        int added = 0;
        foreach (var e in tagged)
        {
            try
            {
                if (SshAgent.FromEntry(e.Data) is { } key && await SshAgent.AddAsync(key, e.Title, TimeSpan.FromHours(12)) is null) added++;
            }
            catch (Exception) { /* reported when the entry is opened */ }
        }
        if (added > 0) NotifyExternalChange($"Added {added} SSH key{(added == 1 ? "" : "s")} to the SSH agent.");
    }

    public void LockVault()
    {
        HideSignInPrompt();
        CloseOpenPopups();
        SshAgent.RemoveAll();
        _ = ClipboardService.ClearIfOursAsync();
        Shares.OnLocking();
        Sync.OnLocking();
        VaultService.Instance.AutoBackupIfDue();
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
