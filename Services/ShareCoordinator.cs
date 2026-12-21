using Microsoft.UI.Dispatching;

namespace VaultKeeper.Services;

/// <summary>
/// Keeps shared folders in step: right after unlocking, a few seconds after a local change, whenever a share
/// file is written by someone else (checked every 30 seconds), and once more when locking.
/// </summary>
public sealed class ShareCoordinator
{
    private readonly VaultService _vault = VaultService.Instance;
    private readonly DispatcherQueueTimer _debounceTimer;
    private readonly DispatcherQueueTimer _pollTimer;
    private bool _running;
    private bool _rerunRequested;

    public ShareCoordinator(DispatcherQueue dispatcher)
    {
        _debounceTimer = dispatcher.CreateTimer();
        _debounceTimer.Interval = TimeSpan.FromSeconds(3);
        _debounceTimer.IsRepeating = false;
        _debounceTimer.Tick += async (_, _) => await SyncNowAsync();

        _pollTimer = dispatcher.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(30);
        _pollTimer.Tick += async (_, _) =>
        {
            if (_vault.IsUnlocked && _vault.AnyShareFileChanged()) await SyncNowAsync();
        };

        _vault.DataChanged += (_, _) =>
        {
            if (_running || !_vault.IsUnlocked || !_vault.HasShares) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        };
    }

    /// <summary>Entries changed because of someone else's edits; pages should reload. The argument is how many.</summary>
    public event EventHandler<int>? RemoteChangesApplied;

    /// <summary>A sync finished (successfully or not); share status shown anywhere should refresh.</summary>
    public event EventHandler? StatusChanged;

    public void OnUnlocked()
    {
        _pollTimer.Start();
        _ = SyncNowAsync();
    }

    public void OnLocking()
    {
        _pollTimer.Stop();
        bool pending = _debounceTimer.IsRunning || _rerunRequested;
        _debounceTimer.Stop();
        _rerunRequested = false;
        if (!pending || !_vault.IsUnlocked) return;
        foreach (var share in _vault.GetShares())
        {
            try { _vault.SyncShare(share); } catch { /* tried again at the next unlock */ }
        }
    }

    public async Task<ShareSyncSummary?> SyncNowAsync()
    {
        if (!_vault.IsUnlocked || !_vault.HasShares) return null;
        if (_running) { _rerunRequested = true; return null; }
        _running = true;
        try
        {
            var summary = await _vault.SyncSharesAsync();
            if (summary.LocalChanges > 0) RemoteChangesApplied?.Invoke(this, summary.LocalChanges);
            return summary;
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
}
