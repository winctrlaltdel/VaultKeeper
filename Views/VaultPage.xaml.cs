using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using VaultKeeper.Helpers;
using VaultKeeper.Models;
using VaultKeeper.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

public sealed partial class VaultPage : Page
{
    private const string HiddenPassword = "••••••••••";

    private readonly VaultService _vault = VaultService.Instance;

    private List<VaultFolder> _folders = new();
    private List<VaultEntry> _entries = new(); // everything except the recycle bin
    private List<VaultEntry> _trash = new();
    private List<FolderNavItem> _navItems = new();
    private FolderNavItem? _currentNav;

    private VaultEntry? _selected;       // entry shown in the read-only view
    private VaultEntry? _editingEntry;   // entry being edited (null = creating a new one)
    private EntryData _draft = new();    // working copy for the edit form
    private bool _isEditing;

    private bool _suppressSelection;
    private bool _suppressSearch;
    private DispatcherQueueTimer? _toastTimer;

    public VaultPage()
    {
        InitializeComponent();
        GlyphGrid.ItemsSource = IconCatalog.Glyphs;
        BuildTemplatesMenu();
        ColorGrid.ItemsSource = IconCatalog.Colors;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        int purged = _vault.PurgeRecycleBin(_vault.Settings.RecycleBinDays);
        Reload(FolderNavItem.AllKey, null);
        if (purged > 0) ShowToast($"Emptied {purged} old entr{(purged == 1 ? "y" : "ies")} from the recycle bin.", InfoBarSeverity.Informational);
        var sync = App.MainWindow!.Sync;
        sync.StatusChanged += Sync_StatusChanged;
        sync.RemoteChangesApplied += Sync_RemoteChangesApplied;
        App.MainWindow!.Shares.RemoteChangesApplied += Shares_RemoteChangesApplied;
        App.MainWindow!.ExternalChange += Window_ExternalChange;
        UpdateSyncIndicator();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        var sync = App.MainWindow!.Sync;
        sync.StatusChanged -= Sync_StatusChanged;
        sync.RemoteChangesApplied -= Sync_RemoteChangesApplied;
        App.MainWindow!.Shares.RemoteChangesApplied -= Shares_RemoteChangesApplied;
        App.MainWindow!.ExternalChange -= Window_ExternalChange;
        StopTotpTimer();
    }

    private void Window_ExternalChange(object? sender, string message)
    {
        Reload();
        ShowToast(message, InfoBarSeverity.Informational);
    }

    // =====================================================================
    // Cloud sync
    // =====================================================================

    private void Sync_StatusChanged(object? sender, EventArgs e) => UpdateSyncIndicator();

    private void Sync_RemoteChangesApplied(object? sender, EventArgs e)
    {
        Reload();
        ShowToast("Synced changes from your other devices.", InfoBarSeverity.Informational);
    }

    private void Shares_RemoteChangesApplied(object? sender, int count)
    {
        Reload();
        ShowToast($"Updated {count} entr{(count == 1 ? "y" : "ies")} from shared folders.", InfoBarSeverity.Informational);
    }

    private async void JoinShare_Click(object sender, RoutedEventArgs e)
    {
        if (await ShareDialogs.ShowJoinAsync(XamlRoot) is { } folderId)
        {
            Reload(FolderNavItem.KeyFor(folderId), null);
            ShowToast("Joined the shared folder.");
        }
    }

    private async Task ShareFolderAsync(FolderNavItem nav)
    {
        if (nav.FolderId is not string folderId) return;
        if (_vault.ShareForFolder(folderId) is { } config)
        {
            if (await ShareDialogs.ShowStatusAsync(XamlRoot, config, App.MainWindow!.Shares)) Reload(nav.Key, _selected?.Id);
            return;
        }
        if (await ShareDialogs.ShowShareFolderAsync(XamlRoot, folderId, nav.Name) is { } message)
        {
            Reload(nav.Key, _selected?.Id);
            ShowToast(message);
        }
    }

    private async Task SendEntryAsync(VaultEntry entry)
    {
        if (await ShareDialogs.ShowSendAsync(XamlRoot, new[] { entry }) is { } message) ShowToast(message);
    }

    private void UpdateSyncIndicator()
    {
        var sync = App.MainWindow!.Sync;
        SyncText.Text = sync.StatusText;
        SyncGlyph.Glyph = !_vault.IsSyncEnabled ? "\uE753"   // cloud
                        : sync.IsSyncing ? "\uE895"           // sync arrows
                        : sync.LastError is not null ? "\uE7BA" // warning
                        : "\uE930";                           // completed
        ToolTipService.SetToolTip(SyncButton, sync.LastError ?? (_vault.IsSyncEnabled
            ? $"Syncing with {_vault.SyncProvider}"
            : "Cloud sync is off. Click to set it up."));
    }

    // ---- Help menu ----

    private async void About_Click(object sender, RoutedEventArgs e) => await HelpDialogs.ShowAboutAsync(XamlRoot);

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await HelpDialogs.ShowUpdatesAsync(XamlRoot);

    private async void ReleaseNotes_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.ReleasesUrl));

    private async void GitHub_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.RepoUrl));

    private async void UserGuide_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.RepoUrl + "/blob/main/docs/USER_GUIDE.md"));

    private void ErrorLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(CrashLog.Folder);
        HelpDialogs.ShowInExplorer(CrashLog.Folder);
    }

    private async void ReportProblem_Click(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppInfo.IssuesUrl));

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (await TransferDialogs.ImportAsync(XamlRoot, (sender as FrameworkElement)?.Tag as string ?? "csv")) Reload();
    }

    private async void Export_Click(object sender, RoutedEventArgs e) =>
        await TransferDialogs.ExportAsync(XamlRoot, (sender as FrameworkElement)?.Tag as string ?? "csv");

    private async void Backups_Click(object sender, RoutedEventArgs e)
    {
        if (await TransferDialogs.BackupsAsync(XamlRoot)) Reload();
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (await SettingsDialog.ShowAsync(XamlRoot)) ShowToast("Settings saved.");
    }

    private async void Training_Click(object sender, RoutedEventArgs e)
    {
        if (await TrainingDialog.ShowAsync(XamlRoot) is { } message) ShowToast(message, InfoBarSeverity.Informational);
    }

    private async void Biometric_Click(object sender, RoutedEventArgs e)
    {
        var message = await AutoLoginDialogs.ShowBiometricSetupAsync(XamlRoot);
        if (message is not null) ShowToast(message);
    }

    private async void Firefox_Click(object sender, RoutedEventArgs e) => await AutoLoginDialogs.ShowFirefoxAsync(XamlRoot);

    private async void Chromium_Click(object sender, RoutedEventArgs e) => await AutoLoginDialogs.ShowChromiumAsync(XamlRoot);

    private async void Health_Click(object sender, RoutedEventArgs e)
    {
        var open = await SecurityDialogs.ShowHealthAsync(XamlRoot, _entries);
        if (open is null) return;
        _suppressSearch = true;
        SearchBox.Text = "";
        _suppressSearch = false;
        Reload(FolderNavItem.AllKey, open.Id);
    }

    private async void RecoveryKey_Click(object sender, RoutedEventArgs e) => await SecurityDialogs.ShowRecoveryKeyAsync(XamlRoot);

    private async void SecondFactor_Click(object sender, RoutedEventArgs e)
    {
        var before = _vault.SecondFactor;
        await SecurityDialogs.ShowSecondFactorAsync(XamlRoot);
        var after = _vault.SecondFactor;
        if (before != after)
            ShowToast(after switch
            {
                SecondFactorKind.KeyFile => "Unlocking now also needs your key file.",
                SecondFactorKind.YubiKey => "Unlocking now also needs your YubiKey.",
                _ => "Unlocking needs only your PIN or password again.",
            });
    }

    private async void CloudSync_Click(object sender, RoutedEventArgs e)
    {
        var sync = App.MainWindow!.Sync;
        if (_vault.IsSyncEnabled)
        {
            await SyncDialogs.ShowStatusAsync(XamlRoot, sync, () => ShowToast("Cloud sync is off on this PC."));
            UpdateSyncIndicator();
            return;
        }

        if (!await SyncDialogs.ShowFirstTimeWarningAsync(XamlRoot)) return;

        var input = await SyncDialogs.ShowSetupAsync(XamlRoot, joining: false, async candidate =>
        {
            try
            {
                var status = await _vault.EnableSyncAsync(candidate.Location.FolderPath, candidate.Location.Provider, candidate.Passphrase);
                return SyncDialogs.Describe(status, joining: false);
            }
            catch (Exception ex)
            {
                return "Couldn't turn on sync: " + ex.Message;
            }
        });
        if (input is null) return;

        sync.OnSyncSettingsChanged();
        var result = await sync.SyncNowAsync();
        if (result is not null)
        {
            ShowToast($"Cloud sync is on. Your vault is saved to {input.Location.Provider}.");
        }
        else
        {
            ShowToast("Cloud sync is on, but the first sync failed: " + (sync.LastError ?? "unknown error"), InfoBarSeverity.Warning);
        }
    }

    // =====================================================================
    // Loading and list building
    // =====================================================================

    private void Reload(string? navKey = null, string? selectEntryId = null)
    {
        _folders = _vault.GetFolders();
        var all = _vault.GetEntries();
        _entries = all.Where(e => !e.IsTrashed).ToList();
        _trash = all.Where(e => e.IsTrashed).ToList();
        BuildNav(navKey ?? _currentNav?.Key ?? FolderNavItem.AllKey);
        RefreshEntries(selectEntryId ?? _selected?.Id);
    }

    private bool IsUnfiled(VaultEntry e) => e.FolderId is null || _folders.All(f => f.Id != e.FolderId);

    private void BuildNav(string selectKey)
    {
        _navItems = new List<FolderNavItem>
        {
            new() { Kind = NavKind.All, Name = "All items", Glyph = "\uE71D", Count = _entries.Count },
            new() { Kind = NavKind.Attention, Name = "Expiring / expired", Glyph = "\uE823", Count = _entries.Count(e => e.NeedsAttention) },
            new() { Kind = NavKind.Unfiled, Name = "No folder", Glyph = "\uE8A5", Count = _entries.Count(IsUnfiled) },
            new() { Kind = NavKind.Trash, Name = "Recycle bin", Glyph = "\uE74D", Count = _trash.Count },
        };
        var sharedFolders = _vault.GetShares().Select(sh => sh.FolderId).ToHashSet();
        foreach (var node in FolderTree.Order(_folders))
        {
            var ids = FolderTree.SelfAndDescendants(_folders, node.Folder.Id);
            _navItems.Add(new FolderNavItem
            {
                Kind = NavKind.Folder,
                FolderId = node.Folder.Id,
                Name = node.Folder.Name,
                Path = node.Path,
                Depth = node.Depth,
                Glyph = sharedFolders.Contains(node.Folder.Id) ? "\uE716" : "\uE8B7",
                Count = _entries.Count(e => e.FolderId is not null && ids.Contains(e.FolderId)),
            });
        }

        _suppressSelection = true;
        FoldersList.ItemsSource = _navItems;
        _currentNav = _navItems.FirstOrDefault(n => n.Key == selectKey) ?? _navItems[0];
        FoldersList.SelectedItem = _currentNav;
        _suppressSelection = false;

        bool isFolder = _currentNav.Kind == NavKind.Folder;
        RenameFolderButton.IsEnabled = isFolder;
        DeleteFolderButton.IsEnabled = isFolder;
    }

    private void RefreshEntries(string? selectEntryId)
    {
        var query = SearchBox.Text?.Trim() ?? "";
        var nav = _currentNav ?? _navItems[0];
        List<EntryGroup> groups;

        if (query.Length > 0)
        {
            ListHeader.Text = "Search results";
            groups = GroupByFolder(_entries.Where(e => e.Matches(query)));
        }
        else
        {
            ListHeader.Text = nav.Path ?? nav.Name;
            groups = nav.Kind switch
            {
                NavKind.All => GroupByFolder(_entries),
                NavKind.Attention => new List<EntryGroup>
                {
                    new("Expired", Sorted(_entries.Where(e => e.ExpiryState == ExpiryState.Expired))),
                    new($"Expiring within {VaultEntry.ExpiringSoonDays} days", Sorted(_entries.Where(e => e.ExpiryState == ExpiryState.Soon))),
                },
                NavKind.Unfiled => new List<EntryGroup> { new("No folder", Sorted(_entries.Where(IsUnfiled))) },
                NavKind.Trash => new List<EntryGroup>
                {
                    new("Recycle bin", _trash.OrderByDescending(e => e.Data.DeletedUtc)),
                },
                _ => GroupByFolder(_entries.Where(e => e.FolderId is not null
                        && FolderTree.SelfAndDescendants(_folders, nav.FolderId!).Contains(e.FolderId))),
            };
            groups.RemoveAll(g => g.Count == 0);
        }

        int total = groups.Sum(g => g.Count);
        ListCount.Text = total == 1 ? "1 entry" : $"{total} entries";
        EmptyListText.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyListText.Text = query.Length > 0
            ? "No entries match your search."
            : nav.Kind == NavKind.Trash
                ? "The recycle bin is empty."
                : "Nothing here yet. Select \"New entry\" to add one.";

        var selected = selectEntryId is null ? null : groups.SelectMany(g => g).FirstOrDefault(e => e.Id == selectEntryId);

        _suppressSelection = true;
        var source = new CollectionViewSource { IsSourceGrouped = true, Source = groups };
        EntriesList.ItemsSource = source.View;
        EntriesList.SelectedItem = selected;
        _suppressSelection = false;

        if (!_isEditing)
        {
            if (selected is not null) ShowEntry(selected);
            else ShowEmptyDetail();
        }
    }

    private List<EntryGroup> GroupByFolder(IEnumerable<VaultEntry> entries)
    {
        var groups = new List<EntryGroup>();
        var list = entries.ToList();
        foreach (var node in FolderTree.Order(_folders))
        {
            var inFolder = list.Where(e => e.FolderId == node.Folder.Id).ToList();
            if (inFolder.Count > 0) groups.Add(new EntryGroup(node.Path, Sorted(inFolder)));
        }
        var unfiled = list.Where(IsUnfiled).ToList();
        if (unfiled.Count > 0) groups.Add(new EntryGroup("No folder", Sorted(unfiled)));
        return groups;
    }

    private static IEnumerable<VaultEntry> Sorted(IEnumerable<VaultEntry> entries) =>
        entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase);

    private string FolderName(string? folderId) =>
        folderId is null ? "No folder" : FolderTree.Order(_folders).FirstOrDefault(n => n.Folder.Id == folderId)?.Path ?? "No folder";

    // =====================================================================
    // List / folder / search events
    // =====================================================================

    private void FoldersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || FoldersList.SelectedItem is not FolderNavItem nav) return;
        _currentNav = nav;
        RenameFolderButton.IsEnabled = DeleteFolderButton.IsEnabled = nav.Kind == NavKind.Folder;

        if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            _suppressSearch = true;
            SearchBox.Text = "";
            _suppressSearch = false;
        }
        RefreshEntries(_isEditing ? null : _selected?.Id);
    }

    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        var picked = SelectedEntries();
        if (picked.Count == 0) return;
        _isEditing = false; // picking another entry abandons an unsaved edit
        if (picked.Count == 1) ShowEntry(picked[0]);
        else ShowMultiDetail(picked);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_suppressSearch) return;
        RefreshEntries(_isEditing ? null : _selected?.Id);
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    // =====================================================================
    // Read-only view
    // =====================================================================

    private void ShowEmptyDetail()
    {
        StopTotpTimer();
        _selected = null;
        EmptyDetail.Visibility = Visibility.Visible;
        MultiPanel.Visibility = Visibility.Collapsed;
        ViewPanel.Visibility = Visibility.Collapsed;
        EditPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowEntry(VaultEntry entry)
    {
        RestoreButton.Visibility = Vis(entry.IsTrashed);
        EditButton.Visibility = Vis(!entry.IsTrashed);
        DeleteButtonText.Text = entry.IsTrashed ? "Delete permanently" : "Delete";
        _selected = entry;
        var d = entry.Data;

        EmptyDetail.Visibility = Visibility.Collapsed;
        MultiPanel.Visibility = Visibility.Collapsed;
        EditPanel.Visibility = Visibility.Collapsed;
        ViewPanel.Visibility = Visibility.Visible;

        SetIcon(ViewIconBackground, ViewIconGlyph, ViewIconImage, d);
        ViewTitle.Text = entry.Title;
        ViewFolder.Text = FolderName(entry.FolderId);

        UsernameRow.Visibility = Vis(d.Username.Length > 0);
        ViewUsername.Text = d.Username;

        PasswordRow.Visibility = Vis(d.Password.Length > 0);
        RevealToggle.IsChecked = false;
        UpdatePasswordView();

        UrlRow.Visibility = Vis(d.Url.Length > 0);
        ViewUrl.Content = d.Url;

        TagsRow.Visibility = Vis(d.Tags.Count > 0);
        ViewTags.Text = string.Join("    ", d.Tags.Select(t => "#" + t));

        NotesRow.Visibility = Vis(d.Notes.Length > 0);
        ViewNotes.Text = d.Notes;
        BuildFieldsView(d);
        BuildAttachmentsView(d);

        switch (entry.IsTrashed ? ExpiryState.None : entry.ExpiryState)
        {
            case ExpiryState.Expired:
                ViewExpiryBar.Severity = InfoBarSeverity.Error;
                ViewExpiryBar.Title = "Password expired";
                ViewExpiryBar.Message = $"This password expired on {d.ExpiresOn:D}. Time to change it.";
                ViewExpiryBar.IsOpen = true;
                break;
            case ExpiryState.Soon:
                var days = d.ExpiresOn!.Value.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
                ViewExpiryBar.Severity = InfoBarSeverity.Warning;
                ViewExpiryBar.Title = "Expires soon";
                ViewExpiryBar.Message = $"Expires on {d.ExpiresOn:D} ({days} day{(days == 1 ? "" : "s")} from now).";
                ViewExpiryBar.IsOpen = true;
                break;
            case ExpiryState.Ok:
                ViewExpiryBar.Severity = InfoBarSeverity.Informational;
                ViewExpiryBar.Title = "Expiration";
                ViewExpiryBar.Message = $"Expires on {d.ExpiresOn:D}.";
                ViewExpiryBar.IsOpen = true;
                break;
            default:
                ViewExpiryBar.IsOpen = false;
                break;
        }
        if (entry.IsTrashed)
        {
            ViewExpiryBar.Severity = InfoBarSeverity.Warning;
            ViewExpiryBar.Title = "In the recycle bin";
            ViewExpiryBar.Message = $"Moved here {Formatting.LocalTime(entry.Data.DeletedUtc!.Value)}. Restore it to edit or use it." +
                (_vault.Settings.RecycleBinDays > 0 ? $" It's deleted for good after {_vault.Settings.RecycleBinDays} days." : "");
            ViewExpiryBar.IsOpen = true;
        }

        ViewMeta.Text = $"Created {Formatting.LocalTime(entry.CreatedUtc)}  ·  Last modified {Formatting.LocalTime(entry.UpdatedUtc)}";
    }

    private void UpdatePasswordView()
    {
        bool reveal = RevealToggle.IsChecked == true;
        var password = _selected?.Data.Password ?? "";
        ViewPassword.Text = reveal ? password : HiddenPassword;
        ViewPassword.FontFamily = reveal ? new FontFamily("Consolas") : FontFamily.XamlAutoFontFamily;
        ViewPassword.IsTextSelectionEnabled = reveal;
        RevealGlyph.Glyph = reveal ? "\uED1A" : "\uE7B3";
    }

    private void RevealToggle_Changed(object sender, RoutedEventArgs e) => UpdatePasswordView();

    private void CopyUsername_Click(object sender, RoutedEventArgs e) => CopyUsername(_selected);
    private void CopyPassword_Click(object sender, RoutedEventArgs e) => CopyPassword(_selected);
    private void CopyUrl_Click(object sender, RoutedEventArgs e) => CopyUrl(_selected);
    private void OpenUrl_Click(object sender, RoutedEventArgs e) => _ = OpenUrlAsync(_selected);
    private void History_Click(object sender, RoutedEventArgs e) => _ = ShowHistoryAsync(_selected);
    private void DeleteEntry_Click(object sender, RoutedEventArgs e) => _ = DeleteEntryAsync(_selected);

    private void Restore_Click(object sender, RoutedEventArgs e) => RestoreEntry(_selected);

    private void RestoreEntry(VaultEntry? entry)
    {
        if (entry is null || !entry.IsTrashed) return;
        _vault.RestoreEntry(entry);
        Reload(FolderNavItem.KeyFor(IsUnfiled(entry) ? null : entry.FolderId), entry.Id);
        ShowToast($"\"{entry.Title}\" restored.");
    }

    private async Task EmptyRecycleBinAsync()
    {
        if (_trash.Count == 0) return;
        var dialog = new ContentDialog
        {
            Title = "Empty the recycle bin?",
            Content = $"{_trash.Count} entr{(_trash.Count == 1 ? "y" : "ies")} and their logs will be permanently deleted. This can't be undone.",
            PrimaryButtonText = "Empty recycle bin",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        foreach (var e in _trash) _vault.DeleteEntry(e.Id);
        _selected = null;
        Reload();
        ShowToast("Recycle bin emptied.");
    }

    private void CopyUsername(VaultEntry? entry)
    {
        if (entry is null) return;
        ClipboardService.Copy(entry.Data.Username);
        ShowToast("Username copied.");
    }

    private void CopyPassword(VaultEntry? entry)
    {
        if (entry is null) return;
        ClipboardService.CopySecret(entry.Data.Password, DispatcherQueue);
        ShowToast($"Password copied. The clipboard clears in {ClipboardService.SecretLifetime.TotalSeconds:0} seconds.");
    }

    private void CopyUrl(VaultEntry? entry)
    {
        if (entry is null) return;
        ClipboardService.Copy(entry.Data.Url);
        ShowToast("URL copied.");
    }

    private async Task OpenUrlAsync(VaultEntry? entry)
    {
        var uri = UrlHelper.ToWebUri(entry?.Data.Url ?? "");
        if (uri is null)
        {
            ShowToast("That doesn't look like a web address, so it can't be opened.", InfoBarSeverity.Warning);
            return;
        }
        await Windows.System.Launcher.LaunchUriAsync(uri);
    }

    private async Task ShowHistoryAsync(VaultEntry? entry)
    {
        if (entry is null) return;
        var events = _vault.GetHistory(entry.Id);

        var panel = new StackPanel { Spacing = 14 };
        foreach (var ev in events)
        {
            var item = new StackPanel { Spacing = 2 };
            item.Children.Add(new TextBlock
            {
                Text = ev.Action,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            });
            if (!string.IsNullOrEmpty(ev.Details))
            {
                item.Children.Add(new TextBlock { Text = ev.Details, TextWrapping = TextWrapping.Wrap });
            }
            item.Children.Add(new TextBlock
            {
                Text = Formatting.LocalTime(ev.TimestampUtc),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Opacity = 0.7,
            });
            panel.Children.Add(item);
        }
        if (events.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No history recorded." });
        }

        if (entry.Data.PasswordHistory.Count > 0)
        {
            panel.Children.Insert(0, new TextBlock
            {
                Text = "Previous passwords",
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
            });
            int at = 1;
            foreach (var old in entry.Data.PasswordHistory)
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { Spacing = 2 };
                var value = new TextBlock { Text = HiddenPassword, FontFamily = new FontFamily("Consolas"), IsTextSelectionEnabled = true };
                text.Children.Add(value);
                text.Children.Add(new TextBlock
                {
                    Text = "Replaced " + Formatting.LocalTime(old.ChangedUtc),
                    Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                    Opacity = 0.7,
                });
                var show = new ToggleButton { Content = new FontIcon { Glyph = "\uE7B3", FontSize = 14 } };
                ToolTipService.SetToolTip(show, "Show / hide");
                show.Checked += (_, _) => value.Text = old.Password;
                show.Unchecked += (_, _) => value.Text = HiddenPassword;
                var copy = new Button { Content = new FontIcon { Glyph = "\uE8C8", FontSize = 14 } };
                ToolTipService.SetToolTip(copy, "Copy (clears after a while)");
                var secret = old.Password;
                copy.Click += (_, _) => { ClipboardService.CopySecret(secret, DispatcherQueue); ShowToast("Previous password copied."); };
                Grid.SetColumn(show, 1);
                Grid.SetColumn(copy, 2);
                row.Children.Add(text);
                row.Children.Add(show);
                row.Children.Add(copy);
                panel.Children.Insert(at++, row);
            }
            panel.Children.Insert(at, new TextBlock
            {
                Text = "Changes",
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
                Margin = new Thickness(0, 8, 0, 0),
            });
        }

        var dialog = new ContentDialog
        {
            Title = $"Log: {entry.Title}",
            Content = new ScrollViewer { Content = panel, MaxHeight = 440, Padding = new Thickness(0, 0, 16, 0) },
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async Task DeleteEntryAsync(VaultEntry? entry)
    {
        if (entry is null) return;
        if (!entry.IsTrashed)
        {
            _vault.TrashEntry(entry);
            if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
            Reload();
            ShowToast($"\"{entry.Title}\" moved to the recycle bin.");
            return;
        }
        var dialog = new ContentDialog
        {
            Title = "Delete this entry permanently?",
            Content = $"\"{entry.Title}\" and its log will be permanently deleted. This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        _vault.DeleteEntry(entry.Id);
        if (_selected?.Id == entry.Id) _selected = null;
        if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
        Reload();
        ShowToast("Entry deleted permanently.");
    }

    // =====================================================================
    // Create / edit
    // =====================================================================

    private void NewEntry_Click(object sender, RoutedEventArgs e) => BeginEdit(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not null) BeginEdit(_selected);
    }

    private void BeginEdit(VaultEntry? entry) => BeginEdit(entry, null);

    private void BeginEdit(VaultEntry? entry, EntryTemplate? template)
    {
        _isEditing = true;
        _editingEntry = entry;
        _draft = entry?.Data.Clone() ?? template?.Create() ?? new EntryData();

        EditHeader.Text = entry is null ? "New entry" : "Edit entry";
        TitleBox.Text = _draft.Title;
        UsernameBox.Text = _draft.Username;
        PasswordField.Password = _draft.Password;
        EditRevealToggle.IsChecked = false;
        PasswordField.PasswordRevealMode = PasswordRevealMode.Hidden;
        UrlBox.Text = _draft.Url;
        TagsBox.Text = string.Join(", ", _draft.Tags);
        NotesBox.Text = _draft.Notes;
        BuildFieldsEditor();
        BuildAttachmentsEditor();

        // Set the date before the toggle so the Toggled handler doesn't overwrite it.
        ExpiresPicker.Date = _draft.ExpiresOn is DateOnly d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue)) : null;
        ExpiresToggle.IsOn = _draft.ExpiresEnabled;
        ExpiresPicker.IsEnabled = _draft.ExpiresEnabled;

        var choices = new List<FolderChoice> { new(null, "No folder") };
        choices.AddRange(FolderTree.Order(_folders).Select(n => new FolderChoice(n.Folder.Id, n.Path)));
        FolderCombo.ItemsSource = choices;
        var folderId = entry is not null
            ? entry.FolderId
            : (_currentNav?.Kind == NavKind.Folder ? _currentNav.FolderId : null);
        FolderCombo.SelectedItem = choices.FirstOrDefault(c => c.Id == folderId) ?? choices[0];

        ValidationText.Visibility = Visibility.Collapsed;
        UpdateEditIcon();

        EmptyDetail.Visibility = Visibility.Collapsed;
        ViewPanel.Visibility = Visibility.Collapsed;
        MultiPanel.Visibility = Visibility.Collapsed;
        EditPanel.Visibility = Visibility.Visible;
        DetailScroller.ChangeView(null, 0, null, true);
        TitleBox.Focus(FocusState.Programmatic);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            ShowValidation("Please enter a name/title.");
            TitleBox.Focus(FocusState.Programmatic);
            return;
        }

        DateOnly? expiresOn = ExpiresPicker.Date is DateTimeOffset picked ? DateOnly.FromDateTime(picked.Date) : null;
        if (ExpiresToggle.IsOn && expiresOn is null)
        {
            ShowValidation("Pick an expiration date, or turn expiration off.");
            return;
        }

        _draft.Title = title;
        _draft.Username = UsernameBox.Text.Trim();
        _draft.Password = PasswordField.Password;
        _draft.Url = UrlBox.Text.Trim();
        _draft.Tags = ParseTags(TagsBox.Text);
        _draft.Notes = NotesBox.Text.TrimEnd();
        _draft.Fields = ReadFieldsEditor();
        if (TotpSettings.FieldOf(_draft) is { } totpField && TotpSettings.TryParse(totpField.Value) is null)
        {
            ShowValidation($"The \"{totpField.Name}\" field isn't a valid 2FA setup key. Fix it or remove the field.");
            return;
        }
        _draft.ExpiresEnabled = ExpiresToggle.IsOn;
        _draft.ExpiresOn = ExpiresToggle.IsOn ? expiresOn : null;
        var folderId = (FolderCombo.SelectedItem as FolderChoice)?.Id;

        string id;
        try
        {
            if (_editingEntry is null)
            {
                id = _vault.CreateEntry(_draft, folderId).Id;
                ShowToast("Entry created.");
            }
            else
            {
                id = _editingEntry.Id;
                ShowToast(_vault.UpdateEntry(_editingEntry, _draft, folderId) ? "Changes saved." : "No changes to save.");
            }
        }
        catch (Exception ex)
        {
            ShowValidation("Couldn't save: " + ex.Message);
            return;
        }

        _isEditing = false;
        _editingEntry = null;
        Reload(null, id);

        // If the saved entry isn't visible in the current folder/search, jump to "All items".
        if (EntriesList.SelectedItem is not VaultEntry shown || shown.Id != id)
        {
            _suppressSearch = true;
            SearchBox.Text = "";
            _suppressSearch = false;
            Reload(FolderNavItem.AllKey, id);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _isEditing = false;
        var back = _editingEntry ?? _selected;
        _editingEntry = null;
        if (back is not null) ShowEntry(back);
        else ShowEmptyDetail();
    }

    private static List<string> ParseTags(string text) =>
        text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private void ShowValidation(string message)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
    }

    private void EditRevealToggle_Changed(object sender, RoutedEventArgs e) =>
        PasswordField.PasswordRevealMode = EditRevealToggle.IsChecked == true ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        var generated = await GeneratorDialog.ShowAsync(XamlRoot);
        if (generated is null) return;
        PasswordField.Password = generated;
        EditRevealToggle.IsChecked = true; // show what was generated
    }

    private void ExpiresToggle_Toggled(object sender, RoutedEventArgs e)
    {
        ExpiresPicker.IsEnabled = ExpiresToggle.IsOn;
        if (ExpiresToggle.IsOn && ExpiresPicker.Date is null)
        {
            ExpiresPicker.Date = DateTimeOffset.Now.Date.AddDays(90);
        }
    }

    // ---- icon picker ----

    private void GlyphGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not IconOption option) return;
        _draft.IconGlyph = option.Glyph;
        _draft.CustomIcon = null;
        UpdateEditIcon();
    }

    private void ColorGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ColorOption option) return;
        _draft.IconColor = option.Hex;
        UpdateEditIcon();
    }

    private async void PickImage_Click(object sender, RoutedEventArgs e)
    {
        IconFlyout.Hide();

        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
        };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico" })
        {
            picker.FileTypeFilter.Add(ext);
        }
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var bytes = await File.ReadAllBytesAsync(file.Path);
        if (bytes.Length > ImageUtil.MaxCustomIconBytes)
        {
            ShowToast("That image is larger than 512 KB. Please choose a smaller one.", InfoBarSeverity.Warning);
            return;
        }
        if (ImageUtil.FromBytes(bytes, 64) is null)
        {
            ShowToast("That file couldn't be read as an image.", InfoBarSeverity.Warning);
            return;
        }

        _draft.CustomIcon = bytes;
        UpdateEditIcon();
    }

    private void RemoveImage_Click(object sender, RoutedEventArgs e)
    {
        _draft.CustomIcon = null;
        UpdateEditIcon();
    }

    private void UpdateEditIcon()
    {
        SetIcon(EditIconBackground, EditIconGlyph, EditIconImage, _draft);
        RemoveImageButton.IsEnabled = _draft.CustomIcon is { Length: > 0 };
    }

    private static void SetIcon(Border background, FontIcon glyph, Image image, EntryData data)
    {
        background.Background = new SolidColorBrush(ColorUtil.Parse(data.IconColor));
        glyph.Glyph = data.IconGlyph;
        if (data.CustomIcon is { Length: > 0 } bytes)
        {
            image.Source = ImageUtil.FromBytes(bytes, 128);
            image.Visibility = Visibility.Visible;
            background.Visibility = Visibility.Collapsed;
        }
        else
        {
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            background.Visibility = Visibility.Visible;
        }
    }

    // =====================================================================
    // Folders
    // =====================================================================

    private void AddFolder_Click(object sender, RoutedEventArgs e) => _ = AddFolderAsync();

    private void RenameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_currentNav is { Kind: NavKind.Folder } nav) _ = RenameFolderAsync(nav);
    }

    private void DeleteFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_currentNav is { Kind: NavKind.Folder } nav) _ = DeleteFolderAsync(nav);
    }

    private async Task AddFolderAsync(string? parentId = null)
    {
        var name = await PromptAsync(parentId is null ? "New folder" : $"New folder in \"{FolderName(parentId)}\"", "", "Create");
        if (name is null) return;
        var folder = _vault.AddFolder(name, parentId);
        Reload(FolderNavItem.KeyFor(folder.Id), null);
    }

    private async Task RenameFolderAsync(FolderNavItem nav)
    {
        if (nav.FolderId is not string folderId) return;
        var name = await PromptAsync("Rename folder", nav.Name, "Rename");
        if (name is null) return;
        _vault.RenameFolder(folderId, name);
        Reload(nav.Key, null);
    }

    private async Task DeleteFolderAsync(FolderNavItem nav)
    {
        if (nav.FolderId is not string folderId) return;
        var dialog = new ContentDialog
        {
            Title = $"Delete folder \"{nav.Name}\"?",
            Content = _folders.Any(f => f.ParentId == folderId)
                ? "The folder is removed. Its entries are kept and moved to \"No folder\", and its subfolders move up one level."
                : "The folder is removed. Its entries are kept and moved to \"No folder\".",
            PrimaryButtonText = "Delete folder",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _vault.DeleteFolder(folderId);
        bool wasCurrent = _currentNav?.Key == nav.Key;
        Reload(wasCurrent ? FolderNavItem.AllKey : null, _selected?.Id);
    }

    private async Task<string?> PromptAsync(string title, string initial, string primaryText)
    {
        var box = new TextBox { Text = initial, PlaceholderText = "Folder name", MaxLength = 80 };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = primaryText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = initial.Trim().Length > 0,
            XamlRoot = XamlRoot,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        dialog.Opened += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    // =====================================================================
    // Top bar actions
    // =====================================================================

    private void Lock_Click(object sender, RoutedEventArgs e) => App.MainWindow!.LockVault();

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_vault.DataFolder}\"") { UseShellExecute = true });
    }

    private async void ChangeCredential_Click(object sender, RoutedEventArgs e)
    {
        bool currentIsPin = _vault.CurrentCredentialType == CredentialType.Pin;

        var current = new PasswordBox { Header = currentIsPin ? "Current PIN" : "Current password" };
        var type = new RadioButtons
        {
            Header = "New unlock method",
            Items = { "PIN (4–8 digits)", "Password (8+ characters)" },
            SelectedIndex = currentIsPin ? 0 : 1,
        };
        var newSecret = new PasswordBox { Header = "New PIN / password", MaxLength = currentIsPin ? CredentialRules.PinMax : 0 };
        var confirm = new PasswordBox { Header = "Confirm new PIN / password", MaxLength = newSecret.MaxLength };
        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(ColorUtil.Parse("#C42B1C")),
        };
        type.SelectionChanged += (_, _) =>
        {
            newSecret.MaxLength = confirm.MaxLength = type.SelectedIndex == 0 ? CredentialRules.PinMax : 0;
            newSecret.Password = confirm.Password = "";
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
        panel.Children.Add(current);
        panel.Children.Add(type);
        panel.Children.Add(newSecret);
        panel.Children.Add(confirm);
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = "Change PIN or password",
            Content = panel,
            PrimaryButtonText = "Change",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var newType = type.SelectedIndex == 0 ? CredentialType.Pin : CredentialType.Password;
                var problem = CredentialRules.Validate(newType, newSecret.Password, confirm.Password);
                if (problem is null)
                {
                    dialog.IsPrimaryButtonEnabled = false;
                    try
                    {
                        bool ok = await _vault.ChangeCredentialAsync(current.Password, newSecret.Password, newType);
                        if (!ok) problem = currentIsPin ? "Your current PIN is incorrect." : "Your current password is incorrect.";
                    }
                    catch (InvalidOperationException ex)
                    {
                        problem = ex.Message;
                    }
                    dialog.IsPrimaryButtonEnabled = true;
                }
                if (problem is not null)
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ShowToast("Unlock method updated.");
        }
    }

    // =====================================================================
    // Right-click / context menus (also Shift+F10 and the keyboard Menu key)
    // =====================================================================

    private void FoldersList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var nav = ItemFromSource<FolderNavItem>(args.OriginalSource);
        if (nav is not null && !ReferenceEquals(FoldersList.SelectedItem, nav))
        {
            FoldersList.SelectedItem = nav;
        }

        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("New folder", "\uE8F4", () => _ = AddFolderAsync()));

        if (nav is not null)
        {
            var target = nav;
            menu.Items.Add(MenuItem(
                target.Kind == NavKind.Folder ? $"New entry in \"{target.Name}\"" : "New entry",
                "\uE710",
                () => { _currentNav = target; BeginEdit(null); }));
        }

        if (nav is { Kind: NavKind.Trash })
        {
            menu.Items.Clear();
            menu.Items.Add(MenuItem("Empty recycle bin", "\uE74D", () => _ = EmptyRecycleBinAsync(), enabled: _trash.Count > 0));
        }

        if (nav is { Kind: NavKind.Folder } folder)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem("New subfolder", "\uE8F4", () => _ = AddFolderAsync(folder.FolderId)));
            menu.Items.Add(MenuItem("Rename folder", "\uE8AC", () => _ = RenameFolderAsync(folder)));
            menu.Items.Add(BuildMoveFolderMenu(folder));
            menu.Items.Add(MenuItem("Delete folder", "\uE74D", () => _ = DeleteFolderAsync(folder)));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(_vault.ShareForFolder(folder.FolderId) is null
                ? MenuItem("Share folder…", "\uE72D", () => _ = ShareFolderAsync(folder))
                : MenuItem("Shared folder settings…", "\uE716", () => _ = ShareFolderAsync(folder)));
        }

        ShowContextMenu(menu, sender, args);
    }

    private void EntriesList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("New entry", "\uE710", () => BeginEdit(null)));

        if (ItemFromSource<VaultEntry>(args.OriginalSource) is VaultEntry clicked && SelectedEntries() is { Count: > 1 } several
            && several.Any(e => e.Id == clicked.Id))
        {
            // Right-click inside a multiple selection: act on all of them.
            menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var item in BulkMenuItems(several)) menu.Items.Add(item);
            ShowContextMenu(menu, sender, args);
            return;
        }

        if (ItemFromSource<VaultEntry>(args.OriginalSource) is VaultEntry entry)
        {
            if (EntriesList.SelectedItems.Count != 1 || !ReferenceEquals(EntriesList.SelectedItem, entry))
            {
                EntriesList.SelectedItem = entry; // shows it in the detail pane
            }

            var d = entry.Data;
            menu.Items.Add(new MenuFlyoutSeparator());
            if (entry.IsTrashed)
            {
                menu.Items.Add(MenuItem("Restore", "\uE777", () => RestoreEntry(entry)));
                menu.Items.Add(MenuItem("View log", "\uE81C", () => _ = ShowHistoryAsync(entry)));
                menu.Items.Add(MenuItem("Delete permanently", "\uE74D", () => _ = DeleteEntryAsync(entry)));
                ShowContextMenu(menu, sender, args);
                return;
            }
            menu.Items.Add(MenuItem("Edit", "\uE70F", () => BeginEdit(entry)));
            menu.Items.Add(MenuItem("Clone", "\uE8C8", () => CloneEntry(entry)));
            menu.Items.Add(MenuItem("Send securely…", "\uE72D", () => _ = SendEntryAsync(entry)));

            var move = new MenuFlyoutSubItem { Text = "Move to folder", Icon = new FontIcon { Glyph = "\uE8DE" } };
            var unfiled = MenuItem("No folder", "\uE8A5", () => MoveEntry(entry, null), enabled: !IsUnfiled(entry));
            move.Items.Add(unfiled);
            if (_folders.Count > 0) move.Items.Add(new MenuFlyoutSeparator());
            foreach (var n in FolderTree.Order(_folders))
            {
                var folderId = n.Folder.Id;
                move.Items.Add(MenuItem(n.Path, "\uE8B7", () => MoveEntry(entry, folderId), enabled: entry.FolderId != folderId));
            }
            menu.Items.Add(move);

            if (d.Username.Length > 0 || d.Password.Length > 0 || d.Url.Length > 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                if (d.Username.Length > 0) menu.Items.Add(MenuItem("Copy username", "\uE77B", () => CopyUsername(entry)));
                if (d.Password.Length > 0) menu.Items.Add(MenuItem("Copy password", "\uE8D7", () => CopyPassword(entry)));
                if (d.Url.Length > 0)
                {
                    menu.Items.Add(MenuItem("Copy URL", "\uE71B", () => CopyUrl(entry)));
                    menu.Items.Add(MenuItem("Open website", "\uE774", () => _ = OpenUrlAsync(entry)));
                }
            }

            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem("View log", "\uE81C", () => _ = ShowHistoryAsync(entry)));
            menu.Items.Add(MenuItem("Move to recycle bin", "\uE74D", () => _ = DeleteEntryAsync(entry)));
        }

        ShowContextMenu(menu, sender, args);
    }

    // =====================================================================
    // Drag an entry onto a folder (or "No folder") to move it
    // =====================================================================

    private List<VaultEntry>? _draggedEntries;

    private void EntriesList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        // Dragging a selected entry takes all selected entries along.
        var dragged = e.Items.OfType<VaultEntry>().ToList();
        if (dragged.Count == 0)
        {
            e.Cancel = true;
            return;
        }
        _draggedEntries = dragged;
        _draggedFolder = null;
        e.Data.SetText(dragged.Count == 1 ? dragged[0].Title : $"{dragged.Count} entries"); // never a password
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private void EntriesList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => _draggedEntries = null;

    private bool CanDropOn(FolderNavItem? nav) =>
        _draggedFolder is not null ? CanDropFolderOn(nav) :
        _draggedEntries is { Count: > 0 } entries && nav is not null && nav.Kind switch
        {
            NavKind.Folder => entries.Any(e => e.FolderId != nav.FolderId),
            NavKind.Unfiled => entries.Any(e => !IsUnfiled(e) && !e.IsTrashed),
            NavKind.Trash => entries.Any(e => !e.IsTrashed),
            _ => false, // "All items" and "Expiring / expired" aren't places
        };

    private void Folder_DragOver(object sender, DragEventArgs e)
    {
        var nav = (sender as FrameworkElement)?.DataContext as FolderNavItem;
        if (CanDropOn(nav))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = _draggedFolder is not null
                ? (nav!.Kind == NavKind.Folder ? $"Move into {nav.Name}" : "Move to top level")
                : nav!.Kind switch
            {
                NavKind.Unfiled => "Remove from folder",
                NavKind.Trash => "Move to recycle bin",
                _ => $"Move to {nav.Name}",
            };
            e.DragUIOverride.IsGlyphVisible = false;
            SetDropHighlight(sender, true);
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void Folder_DragLeave(object sender, DragEventArgs e) => SetDropHighlight(sender, false);

    private void Folder_Drop(object sender, DragEventArgs e)
    {
        SetDropHighlight(sender, false);
        var nav = (sender as FrameworkElement)?.DataContext as FolderNavItem;
        if (_draggedFolder is FolderNavItem dragged)
        {
            _draggedFolder = null;
            if (nav is null || !CanDropFolderOn(nav, dragged)) return;
            var parent = nav.Kind == NavKind.Folder ? nav.FolderId : null;
            DispatcherQueue.TryEnqueue(() => MoveFolder(dragged, parent));
            return;
        }
        var entries = _draggedEntries;
        if (entries is null || nav is null || !CanDropOn(nav)) return;
        _draggedEntries = null;
        var folderId = nav.Kind == NavKind.Folder ? nav.FolderId : null;
        // Let the drag finish before the lists are rebuilt.
        if (entries.Count == 1)
        {
            var entry = entries[0];
            if (nav.Kind == NavKind.Trash) DispatcherQueue.TryEnqueue(() => _ = DeleteEntryAsync(entry));
            else DispatcherQueue.TryEnqueue(() => MoveEntry(entry, folderId));
        }
        else if (nav.Kind == NavKind.Trash) DispatcherQueue.TryEnqueue(() => TrashEntries(entries));
        else DispatcherQueue.TryEnqueue(() => MoveEntries(entries, folderId));
    }

    private static void SetDropHighlight(object target, bool on)
    {
        if (target is Panel panel)
        {
            panel.Background = new SolidColorBrush(on
                ? Microsoft.UI.ColorHelper.FromArgb(0x55, 0x00, 0x67, 0xC0)
                : Microsoft.UI.Colors.Transparent);
        }
    }

    private void CloneEntry(VaultEntry entry)
    {
        var copy = entry.Data.Clone();
        copy.Title = entry.Title + " (copy)";
        var created = _vault.CreateEntry(copy, entry.FolderId, $"Cloned from \"{entry.Title}\"");
        _isEditing = false;
        Reload(null, created.Id);
        ShowToast($"Created \"{copy.Title}\".");
    }

    private void MoveEntry(VaultEntry entry, string? folderId)
    {
        if (entry.FolderId == folderId) return;
        _vault.UpdateEntry(entry, entry.Data, folderId);
        if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
        Reload(null, entry.Id);
        ShowToast($"Moved to \"{FolderName(folderId)}\".");
    }

    private static MenuFlyoutItem MenuItem(string text, string glyph, Action action, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private static T? ItemFromSource<T>(object? source) where T : class =>
        (source as FrameworkElement)?.DataContext as T;

    private static void ShowContextMenu(MenuFlyout menu, UIElement target, ContextRequestedEventArgs args)
    {
        if (args.TryGetPosition(target, out var point))
        {
            menu.ShowAt(target, point);
        }
        else if (args.OriginalSource is FrameworkElement source)
        {
            menu.ShowAt(source); // opened from the keyboard: anchor to the focused item
        }
        else if (target is FrameworkElement element)
        {
            menu.ShowAt(element);
        }
        args.Handled = true;
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ShowToast(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        Toast.Message = message;
        Toast.Severity = severity;
        Toast.IsOpen = true;

        if (_toastTimer is null)
        {
            _toastTimer = DispatcherQueue.CreateTimer();
            _toastTimer.Interval = TimeSpan.FromSeconds(3.5);
            _toastTimer.IsRepeating = false;
            _toastTimer.Tick += (_, _) => Toast.IsOpen = false;
        }
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
