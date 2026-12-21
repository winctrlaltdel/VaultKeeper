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
    }

    private void ApplyAutoTypeHotkey()
    {
        _autoTypeHotkey?.Apply(VaultService.Instance.Settings.AutoTypeHotkey);
        if (_autoTypeHotkey?.Problem is { } problem) NotifyExternalChange(problem);
    }

    private async Task OnAutoTypeHotkeyAsync()
    {
        if (_autoTypeBusy) return;
        var target = KeyboardTyper.ForegroundWindow;
        if (target == IntPtr.Zero || KeyboardTyper.ProcessId(target) == (uint)Environment.ProcessId) return;
        var windowTitle = KeyboardTyper.WindowTitle(target);

        var vault = VaultService.Instance;
        if (!vault.IsUnlocked)
        {
            Activate();
            return; // unlock first, then press the hotkey again
        }

        _autoTypeBusy = true;
        try
        {
            var candidates = vault.GetEntries()
                .Where(e => !e.IsTrashed && (e.Data.Password.Length > 0 || e.Data.Username.Length > 0))
                .ToList();
            var matches = candidates.Where(e => AutoTypeSequence.MatchesWindow(e.Data, windowTitle)).ToList();

            VaultEntry? entry = matches.Count == 1 ? matches[0] : null;
            if (entry is null)
            {
                Activate();
                entry = await ChooseAutoTypeEntryAsync(windowTitle, matches.Count > 0 ? matches : candidates, matches.Count > 0);
                if (entry is null) return;
            }

            List<AutoTypeStep> steps;
            try
            {
                steps = AutoTypeSequence.Parse(AutoTypeSequence.SequenceFor(entry.Data), entry.Data,
                    () => TotpSettings.FromEntry(entry.Data)?.Code(DateTimeOffset.UtcNow));
            }
            catch (FormatException ex)
            {
                Activate();
                NotifyExternalChange($"Auto-type for \"{entry.Title}\": {ex.Message}");
                return;
            }

            if (await WindowsHello.IsAvailableAsync())
            {
                var shortTitle = windowTitle.Length > 60 ? windowTitle[..57] + "…" : windowTitle;
                if (!await WindowsHello.VerifyAsync(this, $"VaultKeeper: type the login for {entry.Title} into \"{shortTitle}\""))
                    return;
            }
            if (!vault.IsUnlocked) return;

            if (!await KeyboardTyper.ActivateAsync(target))
            {
                NotifyExternalChange($"Couldn't switch back to \"{windowTitle}\", so nothing was typed.");
                return;
            }
            await KeyboardTyper.WaitForModifiersReleasedAsync();
            await Task.Delay(150);
            if (!await KeyboardTyper.TypeAsync(steps, target))
                NotifyExternalChange("Auto-type stopped because a different window came to the front.");
            MarkActivity();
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
