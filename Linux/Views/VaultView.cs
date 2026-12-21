using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>A heading row in the entry list.</summary>
public sealed record ListHeader(string Text);

/// <summary>The main screen: folders on the left, entries in the middle, the selected entry on the right.</summary>
public sealed partial class VaultView : UserControl
{
    private readonly MainWindow _window;
    private readonly VaultService _vault = VaultService.Instance;

    private List<VaultFolder> _folders = new();
    private List<VaultEntry> _entries = new(); // everything except the recycle bin
    private List<VaultEntry> _trash = new();
    private List<FolderNavItem> _navItems = new();
    private FolderNavItem? _currentNav;
    private VaultEntry? _selected;
    private bool _suppressSelection;
    private bool _isEditing;

    private readonly ListBox _foldersList = new();
    private readonly ListBox _entriesList = new();
    private readonly TextBox _search = new() { PlaceholderText = "Search  (Ctrl+F)   #tag finds tags", MinWidth = 260 };
    private readonly TextBlock _listHeader = Ui.Text("All items", 16, bold: true, wrap: false);
    private readonly TextBlock _listCount = Ui.Muted("");
    private readonly TextBlock _emptyList = Ui.Muted("");
    private readonly ContentControl _detail = new();
    private readonly ScrollViewer _detailScroller = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Button _syncButton = new();
    private readonly Border _toast = new() { IsVisible = false };
    private readonly TextBlock _toastText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public VaultView(MainWindow window)
    {
        _window = window;
        Content = BuildLayout();

        AttachedToVisualTree += (_, _) =>
        {
            int purged = _vault.PurgeRecycleBin(_vault.Settings.RecycleBinDays);
            Reload(FolderNavItem.AllKey, null);
            if (purged > 0) ShowToast($"Emptied {purged} old entr{(purged == 1 ? "y" : "ies")} from the recycle bin.");
            _window.Sync.StatusChanged += Sync_StatusChanged;
            _window.Sync.RemoteChangesApplied += Sync_RemoteChangesApplied;
            _window.Shares.RemoteChangesApplied += Shares_RemoteChangesApplied;
            _window.ExternalChange += Window_ExternalChange;
            UpdateSyncIndicator();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _window.Sync.StatusChanged -= Sync_StatusChanged;
            _window.Sync.RemoteChangesApplied -= Sync_RemoteChangesApplied;
            _window.Shares.RemoteChangesApplied -= Shares_RemoteChangesApplied;
            _window.ExternalChange -= Window_ExternalChange;
            StopTotpTimer();
        };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.IsVisible = false; };

        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) { _search.Focus(); _search.SelectAll(); e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N) { BeginEdit(null, null); e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.L) { _window.LockVault(); e.Handled = true; }
        };
    }

    // =====================================================================
    // Layout
    // =====================================================================

    private Control BuildLayout()
    {
        // ---- top bar
        var newButton = new SplitButton { Content = "+ New entry" };
        newButton.Classes.Add("accent");
        newButton.Click += (_, _) => BeginEdit(null, null);
        var templates = new MenuFlyout();
        foreach (var t in EntryTemplates.All)
        {
            var template = t;
            var item = new MenuItem { Header = template.Name };
            item.Click += (_, _) => BeginEdit(null, template);
            templates.Items.Add(item);
        }
        newButton.Flyout = templates;

        _search.TextChanged += (_, _) => RefreshEntries(_isEditing ? null : _selected?.Id);
        _search.KeyDown += (_, e) => { if (e.Key == Key.Escape) { _search.Text = ""; e.Handled = true; } };

        _syncButton.Click += async (_, _) => await CloudSyncAsync();

        var more = new Button { Content = "⋯", FontSize = 16, Padding = new Thickness(12, 2) };
        more.Flyout = BuildMoreMenu();
        ToolTip.SetTip(more, "More");

        var lockButton = Ui.Button("Lock", () => _window.LockVault());
        ToolTip.SetTip(lockButton, "Lock now (Ctrl+L)");

        var title = Ui.Text("VaultKeeper", 18, bold: true, wrap: false);
        title.VerticalAlignment = VerticalAlignment.Center;
        var right = Ui.Row(8, _syncButton, more, lockButton);
        var topBar = new DockPanel { Margin = new Thickness(16, 10), LastChildFill = true };
        DockPanel.SetDock(title, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        title.Margin = new Thickness(0, 0, 20, 0);
        var middle = Ui.Row(8, _search, newButton);
        middle.VerticalAlignment = VerticalAlignment.Center;
        topBar.Children.Add(title);
        topBar.Children.Add(right);
        topBar.Children.Add(middle);

        // ---- folders
        _foldersList.ItemTemplate = new FuncDataTemplate<FolderNavItem>((nav, _) => nav is null ? new TextBlock() : NavItemView(nav), supportsRecycling: false);
        _foldersList.SelectionChanged += (_, _) => FoldersList_SelectionChanged();
        _foldersList.ContextRequested += FoldersList_ContextRequested;
        _foldersList.Background = Brushes.Transparent;
        var addFolder = Ui.Button("+ Folder", () => _ = AddFolderAsync());
        addFolder.HorizontalAlignment = HorizontalAlignment.Stretch;
        addFolder.Margin = new Thickness(8);
        var foldersPane = new DockPanel();
        DockPanel.SetDock(addFolder, Dock.Bottom);
        foldersPane.Children.Add(addFolder);
        foldersPane.Children.Add(_foldersList);

        // ---- entries
        _entriesList.ItemTemplate = new FuncDataTemplate<object>((item, _) => item switch
        {
            ListHeader h => new TextBlock { Text = h.Text, FontWeight = FontWeight.SemiBold, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) },
            VaultEntry e => EntryItemView(e),
            _ => new TextBlock(),
        }, supportsRecycling: false);
        _entriesList.SelectionChanged += (_, _) => EntriesList_SelectionChanged();
        _entriesList.ContextRequested += EntriesList_ContextRequested;
        _entriesList.Background = Brushes.Transparent;
        _entriesList.DoubleTapped += (_, _) => { if (_selected is { IsTrashed: false } e) _ = CopyPasswordAsync(e); };
        SetUpMultiSelect();
        var listTop = Ui.Stack(2, _listHeader, _listCount);
        listTop.Margin = new Thickness(14, 10, 14, 6);
        _emptyList.Margin = new Thickness(14, 20);
        _emptyList.TextWrapping = TextWrapping.Wrap;
        var entriesPane = new DockPanel();
        DockPanel.SetDock(listTop, Dock.Top);
        entriesPane.Children.Add(listTop);
        entriesPane.Children.Add(new Panel { Children = { _entriesList, _emptyList } });

        // ---- detail
        _detailScroller.Content = new Border { Child = _detail, Padding = new Thickness(28, 20), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

        var separator1 = new GridSplitter { Width = 1, Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), ResizeDirection = GridResizeDirection.Columns };
        var separator2 = new GridSplitter { Width = 1, Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), ResizeDirection = GridResizeDirection.Columns };
        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("230,Auto,340,Auto,*") };
        foldersPane.Background = new SolidColorBrush(Color.FromArgb(10, 128, 128, 128));
        Grid.SetColumn(foldersPane, 0);
        Grid.SetColumn(separator1, 1);
        Grid.SetColumn(entriesPane, 2);
        Grid.SetColumn(separator2, 3);
        Grid.SetColumn(_detailScroller, 4);
        main.Children.Add(foldersPane);
        main.Children.Add(separator1);
        main.Children.Add(entriesPane);
        main.Children.Add(separator2);
        main.Children.Add(_detailScroller);

        // ---- toast
        _toast.Child = _toastText;
        _toast.Background = new SolidColorBrush(Color.FromArgb(235, 32, 32, 32));
        _toast.CornerRadius = new CornerRadius(8);
        _toast.Padding = new Thickness(16, 10);
        _toast.Margin = new Thickness(20);
        _toast.MaxWidth = 560;
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Bottom;
        _toast.PointerPressed += (_, _) => { _toast.IsVisible = false; };

        var root = new DockPanel();
        var topBorder = new Border { Child = topBar, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)) };
        DockPanel.SetDock(topBorder, Dock.Top);
        root.Children.Add(topBorder);
        root.Children.Add(main);
        return new Panel { Children = { root, _toast } };
    }

    private static Control NavItemView(FolderNavItem nav)
    {
        var name = Ui.Text((nav.Kind == NavKind.Folder ? (nav.Glyph == SharedGlyph ? "⇄  " : "") : "") + nav.Name, 14, wrap: false);
        var count = Ui.Muted(nav.CountText);
        count.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel { Margin = new Thickness(nav.Depth * 14, 0, 0, 0) };
        DockPanel.SetDock(count, Dock.Right);
        dock.Children.Add(count);
        dock.Children.Add(name);
        if (nav.Kind == NavKind.Folder) ToolTip.SetTip(dock, nav.Path);
        return dock;
    }

    private static Control EntryItemView(VaultEntry e)
    {
        var icon = Ui.EntryIcon(e.Data, e.Title, 34);
        var title = Ui.Text(e.Title, 14, bold: true, wrap: false);
        var subtitle = Ui.Muted(e.Subtitle, 12);
        subtitle.TextWrapping = TextWrapping.NoWrap;
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = Ui.Stack(1, title, subtitle);
        text.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel { LastChildFill = true };
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        if (e.ShowExpiryBadge)
        {
            var badge = new Border
            {
                Background = Ui.Brush(e.BadgeColor),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = e.ExpiryBadgeText, FontSize = 11, Foreground = Brushes.White },
            };
            DockPanel.SetDock(badge, Dock.Right);
            dock.Children.Add(badge);
        }
        dock.Children.Add(text);
        return dock;
    }

    private const string SharedGlyph = "\uE716";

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
            new() { Kind = NavKind.All, Name = "All items", Count = _entries.Count },
            new() { Kind = NavKind.Attention, Name = "Expiring / expired", Count = _entries.Count(e => e.NeedsAttention) },
            new() { Kind = NavKind.Unfiled, Name = "No folder", Count = _entries.Count(IsUnfiled) },
            new() { Kind = NavKind.Trash, Name = "Recycle bin", Count = _trash.Count },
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
                Glyph = sharedFolders.Contains(node.Folder.Id) ? SharedGlyph : "",
                Count = _entries.Count(e => e.FolderId is not null && ids.Contains(e.FolderId)),
            });
        }

        _suppressSelection = true;
        _foldersList.ItemsSource = _navItems;
        _currentNav = _navItems.FirstOrDefault(n => n.Key == selectKey) ?? _navItems[0];
        _foldersList.SelectedItem = _currentNav;
        _suppressSelection = false;
    }

    private void RefreshEntries(string? selectEntryId)
    {
        var query = _search.Text?.Trim() ?? "";
        var nav = _currentNav ?? _navItems[0];
        List<EntryGroup> groups;

        if (query.Length > 0)
        {
            _listHeader.Text = "Search results";
            groups = GroupByFolder(_entries.Where(e => e.Matches(query)));
        }
        else
        {
            _listHeader.Text = nav.Path ?? nav.Name;
            groups = nav.Kind switch
            {
                NavKind.All => GroupByFolder(_entries),
                NavKind.Attention => new List<EntryGroup>
                {
                    new("Expired", Sorted(_entries.Where(e => e.ExpiryState == ExpiryState.Expired))),
                    new($"Expiring within {VaultEntry.ExpiringSoonDays} days", Sorted(_entries.Where(e => e.ExpiryState == ExpiryState.Soon))),
                },
                NavKind.Unfiled => new List<EntryGroup> { new("No folder", Sorted(_entries.Where(IsUnfiled))) },
                NavKind.Trash => new List<EntryGroup> { new("Recycle bin", _trash.OrderByDescending(e => e.Data.DeletedUtc)) },
                _ => GroupByFolder(_entries.Where(e => e.FolderId is not null
                        && FolderTree.SelfAndDescendants(_folders, nav.FolderId!).Contains(e.FolderId))),
            };
            groups.RemoveAll(g => g.Count == 0);
        }

        int total = groups.Sum(g => g.Count);
        _listCount.Text = total == 1 ? "1 entry" : $"{total} entries";
        _emptyList.IsVisible = total == 0;
        _emptyList.Text = query.Length > 0
            ? "No entries match your search."
            : nav.Kind == NavKind.Trash ? "The recycle bin is empty." : "Nothing here yet. Select \"+ New entry\" to add one.";

        var items = new List<object>();
        foreach (var g in groups)
        {
            items.Add(new ListHeader(g.Key));
            items.AddRange(g);
        }
        var selected = selectEntryId is null ? null : groups.SelectMany(g => g).FirstOrDefault(e => e.Id == selectEntryId);

        _suppressSelection = true;
        _entriesList.ItemsSource = items;
        _entriesList.SelectedItem = selected;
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
    // Selection
    // =====================================================================

    private void FoldersList_SelectionChanged()
    {
        if (_suppressSelection || _foldersList.SelectedItem is not FolderNavItem nav) return;
        _currentNav = nav;
        if (!string.IsNullOrEmpty(_search.Text))
        {
            _suppressSelection = true;
            _search.Text = "";
            _suppressSelection = false;
        }
        RefreshEntries(_isEditing ? null : _selected?.Id);
    }

    private void EntriesList_SelectionChanged()
    {
        if (_suppressSelection) return;
        var headers = _entriesList.SelectedItems?.OfType<ListHeader>().ToList() ?? new();
        if (headers.Count > 0)
        {
            // Folder headings in the list can't be selected (a Shift-click range can include them).
            _suppressSelection = true;
            foreach (var h in headers) _entriesList.SelectedItems!.Remove(h);
            if (_entriesList.SelectedItems!.Count == 0 && _selected is not null) _entriesList.SelectedItem = _selected;
            _suppressSelection = false;
        }
        var picked = SelectedEntries();
        if (picked.Count == 0) return;
        _isEditing = false; // picking another entry abandons an unsaved edit
        if (picked.Count == 1) ShowEntry(picked[0]);
        else ShowMultiDetail(picked);
    }

    private void ShowEmptyDetail()
    {
        StopTotpTimer();
        _selected = null;
        var hint = Ui.Muted(_entries.Count == 0
            ? "Your vault is empty. Select \"+ New entry\" to add your first login, or import from another password manager (⋯ → Import)."
            : "Select an entry to see it here.", 14);
        hint.Margin = new Thickness(0, 40);
        _detail.Content = hint;
    }

    // =====================================================================
    // Sync, shares, notifications
    // =====================================================================

    private void Window_ExternalChange(object? sender, string message)
    {
        if (!_isEditing) Reload(null, _selected?.Id);
        ShowToast(message);
    }

    private void Sync_StatusChanged(object? sender, EventArgs e) => UpdateSyncIndicator();

    private void Sync_RemoteChangesApplied(object? sender, EventArgs e)
    {
        if (_isEditing) return; // don't throw away an unsaved edit; the list refreshes after it
        Reload(null, _selected?.Id);
        ShowToast("Changes from your other devices were synced.");
    }

    private void Shares_RemoteChangesApplied(object? sender, int count)
    {
        if (_isEditing) return;
        Reload(null, _selected?.Id);
        ShowToast(count == 1 ? "1 change from a shared folder was applied." : $"{count} changes from shared folders were applied.");
    }

    private void UpdateSyncIndicator()
    {
        var sync = _window.Sync;
        var symbol = !_vault.IsSyncEnabled ? "☁" : sync.IsSyncing ? "⟳" : sync.LastError is not null ? "⚠" : "✓";
        _syncButton.Content = symbol + "  " + sync.StatusText;
        ToolTip.SetTip(_syncButton, sync.LastError ?? (_vault.IsSyncEnabled
            ? $"Syncing with {_vault.SyncProvider}"
            : "Cloud sync is off. Click to set it up."));
    }

    private async Task CloudSyncAsync()
    {
        var sync = _window.Sync;
        if (_vault.IsSyncEnabled)
        {
            await SyncDialogs.ShowStatusAsync(_window, sync, () => ShowToast("Cloud sync is off on this computer."));
            UpdateSyncIndicator();
            return;
        }
        if (!await SyncDialogs.ShowFirstTimeWarningAsync(_window)) return;
        var input = await SyncDialogs.ShowSetupAsync(_window, joining: false, async candidate =>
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
        ShowToast(result is not null
            ? $"Cloud sync is on. Your vault is saved to {input.Location.Provider}."
            : "Cloud sync is on, but the first sync failed: " + (sync.LastError ?? "unknown error"));
    }

    public void ShowToast(string message)
    {
        _toastText.Text = message;
        _toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(message.Length / 12.0, 4, 10));
        _toastTimer.Start();
    }
}
