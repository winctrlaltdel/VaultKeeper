using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper;

/// <summary>Global auto-type: hotkey → find the entry for the window in front → fingerprint → type.</summary>
public sealed partial class MainWindow
{
    private AutoTypeHotkey? _autoTypeHotkey;
    private bool _autoTypeBusy;

    private void StartAutoType()
    {
        _autoTypeHotkey = new AutoTypeHotkey(DispatcherQueue, () => _ = OnAutoTypeHotkeyAsync());
        ApplyAutoTypeHotkey();
        VaultService.Instance.SettingsChanged += (_, _) => ApplyAutoTypeHotkey();
        Closed += (_, _) => _autoTypeHotkey?.Dispose();
        StartSignInOffers();
    }

    private void ApplyAutoTypeHotkey()
    {
        _autoTypeHotkey?.Apply(VaultService.Instance.Settings.AutoTypeHotkey);
        if (_autoTypeHotkey?.Problem is { } problem) NotifyExternalChange(problem);
    }

    private Task OnAutoTypeHotkeyAsync() => RunAutoTypeAsync(KeyboardTyper.ForegroundWindow, null, null);

    /// <summary>Entries that can be typed (they have a username or password).</summary>
    private static List<VaultEntry> AutoTypeCandidates() =>
        VaultService.Instance.GetEntries()
            .Where(e => !e.IsTrashed && (e.Data.Password.Length > 0 || e.Data.Username.Length > 0))
            .ToList();

    /// <summary>
    /// The entries that belong to this window. Entries trained for the window's program (in Training) win over
    /// ones that only match by name.
    /// </summary>
    private static List<VaultEntry> AutoTypeMatches(IEnumerable<VaultEntry> candidates, string windowTitle, string processName)
    {
        var matches = candidates.Where(e => AutoTypeSequence.MatchesWindow(e.Data, windowTitle, processName)).ToList();
        var trained = matches.Where(e => AutoTypeSequence.TrainedApp(e.Data) is not null).ToList();
        return trained.Count > 0 ? trained : matches;
    }

    /// <summary>
    /// Types a login into the target window after a fingerprint check. With no entry given, picks the one that matches
    /// the window or asks. <paramref name="sequence"/> overrides the entry's own keys (used by Training's test).
    /// Returns true if everything was typed.
    /// </summary>
    internal async Task<bool> RunAutoTypeAsync(IntPtr target, VaultEntry? entry, string? sequence)
    {
        if (_autoTypeBusy) return false;
        if (target == IntPtr.Zero || KeyboardTyper.ProcessId(target) == (uint)Environment.ProcessId) return false;
        var windowTitle = KeyboardTyper.WindowTitle(target);

        var vault = VaultService.Instance;
        if (!vault.IsUnlocked)
        {
            Activate();
            return false; // unlock first, then press the hotkey again
        }

        _autoTypeBusy = true;
        try
        {
            if (entry is null)
            {
                var candidates = AutoTypeCandidates();
                var matches = AutoTypeMatches(candidates, windowTitle, KeyboardTyper.ProcessName(target));
                entry = matches.Count == 1 ? matches[0] : null;
                if (entry is null)
                {
                    Activate();
                    entry = await ChooseAutoTypeEntryAsync(windowTitle, matches.Count > 0 ? matches : candidates, matches.Count > 0);
                    if (entry is null) return false;
                }
            }
            var chosen = entry;

            List<AutoTypeStep> steps;
            try
            {
                steps = AutoTypeSequence.Parse(sequence ?? AutoTypeSequence.SequenceFor(chosen.Data), chosen.Data,
                    () => TotpSettings.FromEntry(chosen.Data)?.Code(DateTimeOffset.UtcNow));
            }
            catch (FormatException ex)
            {
                Activate();
                NotifyExternalChange($"Auto-type for \"{chosen.Title}\": {ex.Message}");
                return false;
            }

            if (await WindowsHello.IsAvailableAsync())
            {
                var shortTitle = windowTitle.Length > 60 ? windowTitle[..57] + "…" : windowTitle;
                if (!await WindowsHello.VerifyAsync(this, $"VaultKeeper: type the login for {chosen.Title} into \"{shortTitle}\""))
                    return false;
            }
            if (!vault.IsUnlocked) return false;

            if (!await KeyboardTyper.ActivateAsync(target))
            {
                NotifyExternalChange($"Couldn't switch back to \"{windowTitle}\", so nothing was typed.");
                return false;
            }
            await KeyboardTyper.WaitForModifiersReleasedAsync();
            await Task.Delay(150);
            _signInOfferHandled.Add(target); // don't offer again for a window we just signed in to
            if (!await KeyboardTyper.TypeAsync(steps, target))
            {
                NotifyExternalChange("Auto-type stopped because a different window came to the front.");
                return false;
            }
            MarkActivity();
            return true;
        }
        finally
        {
            _autoTypeBusy = false;
        }
    }

    private async Task<VaultEntry?> ChooseAutoTypeEntryAsync(string windowTitle, List<VaultEntry> list, bool areMatches)
    {
        if (Content?.XamlRoot is not XamlRoot root) return null;
        var search = new AutoSuggestBox { PlaceholderText = "Search", QueryIcon = new SymbolIcon(Symbol.Find) };
        var view = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320, DisplayMemberPath = nameof(VaultEntry.Title) };
        void Fill(string q)
        {
            var items = (q.Length == 0 ? list : VaultService.Instance.GetEntries().Where(e => !e.IsTrashed && e.Matches(q)))
                .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            view.ItemsSource = items;
            if (items.Count > 0) view.SelectedIndex = 0;
        }
        Fill("");
        search.TextChanged += (_, _) => Fill(search.Text.Trim());

        var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = (areMatches ? "More than one entry matches " : "No entry matched ") + $"\"{windowTitle}\". Choose the login to type:",
        });
        panel.Children.Add(search);
        panel.Children.Add(view);
        var dialog = new ContentDialog
        {
            Title = "Auto-type",
            Content = panel,
            PrimaryButtonText = "Type it",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        view.DoubleTapped += (_, _) => dialog.Hide();
        bool picked = false;
        dialog.PrimaryButtonClick += (_, _) => picked = true;
        view.DoubleTapped += (_, _) => picked = true;
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            return null; // another dialog is open
        }
        return picked ? view.SelectedItem as VaultEntry : null;
    }
}
