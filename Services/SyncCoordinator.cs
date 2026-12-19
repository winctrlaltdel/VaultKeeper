using System.Globalization;
using Microsoft.UI.Dispatching;

namespace VaultKeeper.Services;

/// <summary>
/// Decides when to sync: right after unlocking, a few seconds after any local change, whenever another
/// device uploads a newer cloud copy (checked every minute), and one last push when locking.
/// </summary>
public sealed class SyncCoordinator
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);

    private readonly VaultService _vault = VaultService.Instance;
    private readonly DispatcherQueueTimer _debounceTimer;
    private readonly DispatcherQueueTimer _pollTimer;
    private bool _running;
    private bool _rerunRequested;

    public SyncCoordinator(DispatcherQueue dispatcher)
    {
        _debounceTimer = dispatcher.CreateTimer();
        _debounceTimer.Interval = Debounce;
        _debounceTimer.IsRepeating = false;
        _debounceTimer.Tick += async (_, _) => await SyncNowAsync();

        _pollTimer = dispatcher.CreateTimer();
        _pollTimer.Interval = PollInterval;
        _pollTimer.Tick += async (_, _) =>
        {
            if (CloudCopyChanged()) await SyncNowAsync();
            else StatusChanged?.Invoke(this, EventArgs.Empty); // refresh "Synced x min ago"
        };

        _vault.DataChanged += (_, _) =>
        {
            if (_vault.IsSyncEnabled && _vault.IsUnlocked)
            {
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
        };
    }

    /// <summary>Another device's changes were merged in; pages should reload.</summary>
    public event EventHandler? RemoteChangesApplied;

    public event EventHandler? StatusChanged;

    public string? LastError { get; private set; }
    public bool IsSyncing => _running;

    public void OnUnlocked()
    {
        LastError = null;
        if (_vault.IsSyncEnabled)
        {
            _pollTimer.Start();
            _ = SyncNowAsync();
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public void OnSyncSettingsChanged()
    {
        LastError = null;
        if (_vault.IsSyncEnabled && _vault.IsUnlocked)
        {
            _pollTimer.Start();
        }
        else
        {
            _pollTimer.Stop();
            _debounceTimer.Stop();
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called right before the vault locks: pushes any change still waiting for its debounce.</summary>
    public void OnLocking()
    {
        _pollTimer.Stop();
        bool pending = _debounceTimer.IsRunning || _rerunRequested;
        _debounceTimer.Stop();
        _rerunRequested = false;
        if (pending && _vault.IsSyncEnabled && _vault.IsUnlocked)
        {
            try { _vault.SyncNow(); } catch { /* next unlock will retry */ }
        }
    }

    public async Task<SyncResult?> SyncNowAsync()
    {
        if (!_vault.IsSyncEnabled || !_vault.IsUnlocked) return null;
        if (_running)
        {
            _rerunRequested = true;
            return null;
        }

        _running = true;
        StatusChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            var result = await Task.Run(() => _vault.SyncNow());
            LastError = null;
            if (result.PulledChanges) RemoteChangesApplied?.Invoke(this, EventArgs.Empty);
            return result;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
        finally
        {
            _running = false;
            StatusChanged?.Invoke(this, EventArgs.Empty);
            if (_rerunRequested)
            {
                _rerunRequested = false;
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
        }
    }

    public string StatusText
    {
        get
        {
            if (!_vault.IsSyncEnabled) return "Sync off";
            if (_running) return "Syncing…";
            if (LastError is not null) return "Sync problem";
            return _vault.LastSyncUtc is DateTimeOffset t ? "Synced " + Relative(t) : "Not synced yet";
        }
    }

    private bool CloudCopyChanged()
    {
        try
        {
            return _vault.GetCloudStamp() != _vault.LastSeenCloudStamp;
        }
        catch
        {
            return false;
        }
    }

    private static string Relative(DateTimeOffset utc)
    {
        var ago = DateTimeOffset.UtcNow - utc;
        if (ago < TimeSpan.FromMinutes(1)) return "just now";
        if (ago < TimeSpan.FromHours(1)) return $"{(int)ago.TotalMinutes} min ago";
        if (ago < TimeSpan.FromDays(1)) return $"{(int)ago.TotalHours} h ago";
        return utc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }
}
