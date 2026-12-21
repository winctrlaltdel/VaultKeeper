using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Linux.Views;
using VaultKeeper.Services;

namespace VaultKeeper.Linux;

public sealed class MainWindow : Window
{
    private readonly DispatcherTimer _idleTimer;
    private readonly SessionWatcher _session = new();
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private BrowserBridgeHost? _browser;

    public SyncCoordinator Sync { get; }
    public ShareCoordinator Shares { get; }

    /// <summary>Raised when something outside the main screen (a browser, the SSH agent) has news for the user.</summary>
    public event EventHandler<string>? ExternalChange;

    public void NotifyExternalChange(string message) => ExternalChange?.Invoke(this, message);

    public MainWindow()
    {
        Title = "VaultKeeper";
        Width = 1240;
        Height = 800;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            using var icon = AssetLoader.Open(new Uri("avares://vaultkeeper/Assets/icon-128.png"));
            Icon = new WindowIcon(new Bitmap(icon));
        }
        catch { /* no icon */ }

        Sync = new SyncCoordinator(() => new AvaloniaUiTimer());
        Shares = new ShareCoordinator(() => new AvaloniaUiTimer());

        AddHandler(PointerMovedEvent, (_, _) => MarkActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => MarkActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => MarkActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);

        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _idleTimer.Tick += (_, _) =>
        {
            var minutes = VaultService.Instance.Settings.AutoLockMinutes;
            if (VaultService.Instance.IsUnlocked && minutes > 0 && DateTime.UtcNow - _lastActivityUtc > TimeSpan.FromMinutes(minutes))
                LockVault();
        };
        _idleTimer.Start();

        _session.Locking += (_, reason) =>
        {
            if (!VaultService.Instance.IsUnlocked) return;
            var s = VaultService.Instance.Settings;
            if ((reason == "sleep" && s.LockOnSleep) || (reason != "sleep" && s.LockOnWindowsLock)) LockVault();
        };
        _session.Start();

        Closing += (_, _) =>
        {
            if (VaultService.Instance.IsUnlocked) LockVault(showLockScreen: false);
            _session.Dispose();
            _browser?.Dispose();
        };

        Opened += async (_, _) =>
        {
            ShowStart();
            try
            {
                _browser = new BrowserBridgeHost(this);
                _browser.Start();
                BrowserRegistration.RefreshIfRegistered();
            }
            catch (Exception ex) { CrashLog.Write(ex, "browser bridge", fatal: false); }
            await HelpDialogs.ShowPreviousCrashAsync(this);
        };
    }

    public void MarkActivity() => _lastActivityUtc = DateTime.UtcNow;

    /// <summary>Brings the window to the front (another start of the app asked for it).</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private void ShowStart()
    {
        Content = VaultService.Instance.IsInitialized ? new LockView(this) : new SetupView(this);
    }

    /// <summary>Called by the setup and lock screens once the vault key is in memory.</summary>
    public void OnUnlocked()
    {
        MarkActivity();
        Content = new VaultView(this);
        Sync.OnUnlocked();
        Shares.OnUnlocked();
        _ = LoadTaggedSshKeysAsync();
    }

    public void LockVault(bool showLockScreen = true)
    {
        foreach (var window in OwnedWindows.ToList()) window.Close();
        SshAgent.RemoveAll();
        _ = SecureClipboard.ClearIfOursAsync();
        Shares.OnLocking();
        Sync.OnLocking();
        try { VaultService.Instance.AutoBackupIfDue(); } catch (Exception ex) { CrashLog.Write(ex, "auto backup", fatal: false); }
        VaultService.Instance.Lock();
        if (showLockScreen) Content = new LockView(this);
    }

    /// <summary>Adds the SSH keys of entries tagged #ssh-agent to the running SSH agent.</summary>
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
            catch { /* reported when the entry is opened */ }
        }
        if (added > 0) NotifyExternalChange($"Added {added} SSH key{(added == 1 ? "" : "s")} to the SSH agent.");
    }
}
