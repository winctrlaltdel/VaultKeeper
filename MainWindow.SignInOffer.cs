using Microsoft.UI.Dispatching;
using VaultKeeper.Models;
using VaultKeeper.Services;
using VaultKeeper.Views;

namespace VaultKeeper;

/// <summary>
/// Sign-in offers: when another app's window that matches an entry comes to the front, a small VaultKeeper notice
/// offers to type the login. Browsers are left to the browser extensions.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly HashSet<string> SignInOfferSkippedApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox", "chrome", "msedge", "brave", "opera", "opera_gx", "vivaldi", "librewolf", "waterfox", "floorp",
        "iexplore", "arc", "zen", "explorer", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
        "textinputhost", "lockapp", "applicationframehost", "taskmgr", "credentialuibroker", "consent",
    };

    private ForegroundWatcher? _foregroundWatcher;
    private DispatcherQueueTimer? _signInOfferTimer;
    private IntPtr _signInOfferPending;
    private readonly HashSet<IntPtr> _signInOfferHandled = new();
    private readonly Dictionary<uint, string> _processNames = new();
    private SignInPromptWindow? _signInPrompt;

    private void StartSignInOffers()
    {
        _signInOfferTimer = DispatcherQueue.CreateTimer();
        _signInOfferTimer.Interval = TimeSpan.FromMilliseconds(500);
        _signInOfferTimer.IsRepeating = false;
        _signInOfferTimer.Tick += (_, _) => CheckSignInOffer(_signInOfferPending);
        try
        {
            _foregroundWatcher = new ForegroundWatcher();
            _foregroundWatcher.Changed += OnForegroundChanged;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "sign-in offers", fatal: false);
        }
        Closed += (_, _) =>
        {
            _foregroundWatcher?.Dispose();
            HideSignInPrompt();
        };
    }

    private void OnForegroundChanged(IntPtr hwnd)
    {
        // Another window came to the front: the offer was for a different one.
        if (_signInPrompt is { } prompt && prompt.Target != hwnd) HideSignInPrompt();
        _signInOfferPending = hwnd;
        _signInOfferTimer?.Stop();
        _signInOfferTimer?.Start(); // wait for the window to settle (titles change while apps start)
    }

    private string ProcessNameCached(IntPtr hwnd)
    {
        var pid = KeyboardTyper.ProcessId(hwnd);
        if (!_processNames.TryGetValue(pid, out var name))
        {
            if (_processNames.Count > 200) _processNames.Clear();
            _processNames[pid] = name = KeyboardTyper.ProcessName(hwnd);
        }
        return name;
    }

    private void CheckSignInOffer(IntPtr hwnd)
    {
        try
        {
            var vault = VaultService.Instance;
            if (hwnd == IntPtr.Zero || _autoTypeBusy || !vault.IsUnlocked || !vault.Settings.OfferAutoTypeSignIn) return;
            if (hwnd != KeyboardTyper.ForegroundWindow || _signInOfferHandled.Contains(hwnd)) return;
            if (_signInPrompt?.Target == hwnd) return;
            if (KeyboardTyper.ProcessId(hwnd) == (uint)Environment.ProcessId) return;

            var process = ProcessNameCached(hwnd);
            var appKey = AutoTypeSequence.AppKey(process);
            if (appKey.Length == 0 || SignInOfferSkippedApps.Contains(appKey)) return;
            if (vault.Settings.SignInOfferIgnoredApps.Any(a => AutoTypeSequence.AppKey(a) == appKey)) return;

            var title = KeyboardTyper.WindowTitle(hwnd);
            var matches = AutoTypeMatches(AutoTypeCandidates(), title, process);
            if (matches.Count == 0) return;

            HideSignInPrompt();
            _signInPrompt = new SignInPromptWindow(hwnd, process, matches);
            _signInPrompt.SignIn += OnSignInPromptSignIn;
            _signInPrompt.NotNow += () =>
            {
                _signInOfferHandled.Add(hwnd);
                HideSignInPrompt();
            };
            _signInPrompt.Never += () =>
            {
                var updated = vault.Settings.Copy();
                if (!updated.SignInOfferIgnoredApps.Any(a => AutoTypeSequence.AppKey(a) == appKey))
                    updated.SignInOfferIgnoredApps.Add(process);
                vault.SaveSettings(updated);
                HideSignInPrompt();
                NotifyExternalChange($"VaultKeeper won't offer to sign in to {process} again. You can undo this in Training.");
            };
            _signInPrompt.Show();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "sign-in offer", fatal: false);
        }
    }

    private async void OnSignInPromptSignIn(IntPtr target, VaultEntry? entry)
    {
        HideSignInPrompt();
        _signInOfferHandled.Add(target);
        try
        {
            await RunAutoTypeAsync(target, entry, null);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "sign-in offer typing", fatal: false);
        }
    }

    private void HideSignInPrompt()
    {
        var prompt = _signInPrompt;
        _signInPrompt = null;
        try { prompt?.Close(); }
        catch (Exception) { /* already closed */ }
    }

    /// <summary>Lets Training forget "Never for this app" choices and windows that were dismissed.</summary>
    internal void ResetSignInOffers() => _signInOfferHandled.Clear();
}
