using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

public sealed partial class VaultView
{
    private static MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Sub(string header, params Control[] items)
    {
        var item = new MenuItem { Header = header };
        foreach (var i in items) item.Items.Add(i);
        return item;
    }

    private MenuFlyout BuildMoreMenu()
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(Item("Password health…", () => _ = HealthAsync()));
            menu.Items.Add(Item("Cloud sync…", () => _ = CloudSyncAsync()));
            menu.Items.Add(Item("Join a shared folder…", () => _ = JoinShareAsync()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Sub("Import",
                Item("KeePass database (.kdbx)…", () => _ = ImportAsync("kdbx")),
                Item("CSV file (Chrome, Edge, Firefox, 1Password, LastPass…)…", () => _ = ImportAsync("csv")),
                Item("Bitwarden export (.json)…", () => _ = ImportAsync("bitwarden")),
                Item("VaultKeeper share file (.vkshare)…", () => _ = ImportAsync("vkshare"))));
            menu.Items.Add(Sub("Export",
                Item("KeePass database (.kdbx)…", () => _ = TransferDialogs.ExportAsync(_window, "kdbx")),
                Item("CSV file (not encrypted)…", () => _ = TransferDialogs.ExportAsync(_window, "csv"))));
            menu.Items.Add(Item("Backups…", () => _ = BackupsAsync()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Sub("Browser auto-login",
                Item("Firefox…", () => _ = AutoLoginDialogs.ShowFirefoxAsync(_window)),
                Item("Chrome, Chromium, Brave, Edge…", () => _ = AutoLoginDialogs.ShowChromiumAsync(_window))));
            menu.Items.Add(Sub("Security",
                Item("Change PIN or password…", () => _ = ChangeCredentialAsync()),
                Item("Recovery key…", () => _ = SecurityDialogs.ShowRecoveryKeyAsync(_window)),
                Item("Key file or YubiKey…", () => _ = SecondFactorAsync())));
            menu.Items.Add(Item("Settings…", () => _ = SettingsAsync()));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Empty recycle bin…", () => _ = EmptyRecycleBinAsync(), _trash.Count > 0));
            menu.Items.Add(Item("Open data folder", () => Desktop.Open(_vault.DataFolder)));
            menu.Items.Add(Sub("Help",
                Item("User guide", () => Desktop.Open(AppInfo.RepoUrl + "/blob/main/docs/USER_GUIDE.md")),
                Item("Check for updates…", () => _ = HelpDialogs.ShowUpdatesAsync(_window)),
                Item("Release notes", () => Desktop.Open(AppInfo.ReleasesUrl)),
                Item("Open error logs folder", () => { Directory.CreateDirectory(CrashLog.Folder); Desktop.Open(CrashLog.Folder); }),
                Item("Report a problem", () => Desktop.Open(AppInfo.IssuesUrl)),
                Item("About VaultKeeper", () => _ = HelpDialogs.ShowAboutAsync(_window))));
        };
        menu.Items.Add(new MenuItem { Header = "…" }); // replaced when it opens
        return menu;
    }

    // ---------------------------------------------------------------- menu actions

    private async Task HealthAsync()
    {
        var open = await SecurityDialogs.ShowHealthAsync(_window, _entries);
        if (open is null) return;
        _search.Text = "";
        Reload(FolderNavItem.AllKey, open.Id);
    }

    private async Task ImportAsync(string kind)
    {
        if (await TransferDialogs.ImportAsync(_window, kind)) Reload();
    }

    private async Task BackupsAsync()
    {
        if (await TransferDialogs.BackupsAsync(_window)) Reload();
    }

    private async Task SettingsAsync()
    {
        if (await SettingsDialog.ShowAsync(_window)) ShowToast("Settings saved.");
    }

    private async Task SecondFactorAsync()
    {
        var before = _vault.SecondFactor;
        await SecurityDialogs.ShowSecondFactorAsync(_window);
        var after = _vault.SecondFactor;
        if (before != after)
            ShowToast(after switch
            {
                SecondFactorKind.KeyFile => "Unlocking now also needs your key file.",
                SecondFactorKind.YubiKey => "Unlocking now also needs your YubiKey.",
                _ => "Unlocking needs only your PIN or password again.",
            });
    }

    private async Task ChangeCredentialAsync()
    {
        if (await SecurityDialogs.ShowChangeCredentialAsync(_window)) ShowToast("Your PIN or password was changed.");
    }

    private async Task JoinShareAsync()
    {
        if (await ShareDialogs.ShowJoinAsync(_window) is { } folderId)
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
            if (await ShareDialogs.ShowStatusAsync(_window, config, _window.Shares)) Reload(nav.Key, _selected?.Id);
            return;
        }
        if (await ShareDialogs.ShowShareFolderAsync(_window, folderId, nav.Name) is { } message)
        {
            Reload(nav.Key, _selected?.Id);
            ShowToast(message);
        }
    }

    private async Task SendEntryAsync(VaultEntry entry)
    {
        if (await ShareDialogs.ShowSendAsync(_window, new[] { entry }) is { } message) ShowToast(message);
    }

    private async Task EmptyRecycleBinAsync()
    {
        if (_trash.Count == 0) return;
        if (!await Dialogs.ConfirmAsync(_window, "Empty the recycle bin?",
                $"{_trash.Count} entr{(_trash.Count == 1 ? "y" : "ies")} and their logs will be permanently deleted. This can't be undone.",
                "Empty recycle bin", destructive: true)) return;
        foreach (var e in _trash) _vault.DeleteEntry(e.Id);
        _selected = null;
        Reload();
        ShowToast("Recycle bin emptied.");
    }

    // ---------------------------------------------------------------- folders

    private async Task AddFolderAsync(string? parentId = null)
    {
        var name = await Dialogs.PromptAsync(_window, parentId is null ? "New folder" : "New subfolder", "Folder name", "", "Create");
        if (name is null) return;
        var folder = _vault.AddFolder(name, parentId);
        Reload(FolderNavItem.KeyFor(folder.Id), null);
    }

    private async Task RenameFolderAsync(FolderNavItem nav)
    {
        if (nav.FolderId is not string folderId) return;
        var name = await Dialogs.PromptAsync(_window, "Rename folder", "Folder name", nav.Name, "Rename");
        if (name is null || name == nav.Name) return;
        _vault.RenameFolder(folderId, name);
        Reload(nav.Key, _selected?.Id);
    }

    private async Task DeleteFolderAsync(FolderNavItem nav)
    {
        if (nav.FolderId is not string folderId) return;
        bool hasChildren = _folders.Any(f => f.ParentId == folderId);
        if (!await Dialogs.ConfirmAsync(_window, $"Delete folder \"{nav.Name}\"?",
                hasChildren
                    ? "The folder is removed. Its entries are kept and moved to \"No folder\", and its subfolders move up one level."
                    : "The folder is removed. Its entries are kept and moved to \"No folder\".",
                "Delete folder", destructive: true)) return;
        _vault.DeleteFolder(folderId);
        bool wasCurrent = _currentNav?.Key == nav.Key;
        Reload(wasCurrent ? FolderNavItem.AllKey : null, _selected?.Id);
    }

    private void MoveFolder(FolderNavItem folder, string? parentId)
    {
        if (folder.FolderId is null) return;
        try
        {
            _vault.MoveFolder(folder.FolderId, parentId);
            Reload(folder.Key, _selected?.Id);
        }
        catch (InvalidOperationException ex)
        {
            ShowToast(ex.Message);
        }
    }

    private void FoldersList_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var nav = (e.Source as Control)?.DataContext as FolderNavItem ?? _foldersList.SelectedItem as FolderNavItem;
        var menu = new ContextMenu();
        if (nav is null || nav.Kind != NavKind.Folder)
        {
            if (nav?.Kind == NavKind.Trash) menu.Items.Add(Item("Empty recycle bin…", () => _ = EmptyRecycleBinAsync(), _trash.Count > 0));
            menu.Items.Add(Item("New folder…", () => _ = AddFolderAsync()));
        }
        else
        {
            var descendants = FolderTree.SelfAndDescendants(_folders, nav.FolderId!);
            var move = new MenuItem { Header = "Move to" };
            move.Items.Add(Item("Top level", () => MoveFolder(nav, null), _folders.First(f => f.Id == nav.FolderId).ParentId is not null));
            foreach (var node in FolderTree.Order(_folders).Where(n => !descendants.Contains(n.Folder.Id)))
            {
                var target = node.Folder.Id;
                move.Items.Add(Item(node.Path, () => MoveFolder(nav, target)));
            }
            var shared = _vault.ShareForFolder(nav.FolderId) is not null;
            menu.Items.Add(Item("New subfolder…", () => _ = AddFolderAsync(nav.FolderId)));
            menu.Items.Add(Item("Rename…", () => _ = RenameFolderAsync(nav)));
            menu.Items.Add(move);
            menu.Items.Add(Item(shared ? "Shared folder settings…" : "Share folder…", () => _ = ShareFolderAsync(nav)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Delete folder…", () => _ = DeleteFolderAsync(nav)));
        }
        menu.Open(sender as Control);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- entries

    private void EntriesList_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Control)?.DataContext is not VaultEntry entry) return;
        if (SelectedEntries() is { Count: > 1 } several && several.Any(x => x.Id == entry.Id))
        {
            // Right-click inside a multiple selection: act on all of them.
            var bulk = new ContextMenu();
            foreach (var item in BulkMenuItems(several)) bulk.Items.Add(item);
            bulk.Open(sender as Control);
            e.Handled = true;
            return;
        }
        _entriesList.SelectedItem = entry;
        var menu = new ContextMenu();
        if (entry.IsTrashed)
        {
            menu.Items.Add(Item("Restore", () => RestoreEntry(entry)));
            menu.Items.Add(Item("Delete permanently…", () => _ = DeleteEntryAsync(entry)));
        }
        else
        {
            menu.Items.Add(Item("Copy username", () => _ = CopyAsync(entry.Data.Username, "Username"), entry.Data.Username.Length > 0));
            menu.Items.Add(Item("Copy password", () => _ = CopyPasswordAsync(entry), entry.Data.Password.Length > 0));
            menu.Items.Add(Item("Open website", () => OpenUrl(entry), entry.Data.Url.Length > 0));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Edit", () => BeginEdit(entry, null)));
            menu.Items.Add(Item("Duplicate", () => CloneEntry(entry)));
            var move = new MenuItem { Header = "Move to" };
            move.Items.Add(Item("No folder", () => MoveEntry(entry, null), entry.FolderId is not null));
            foreach (var node in FolderTree.Order(_folders))
            {
                var target = node.Folder.Id;
                move.Items.Add(Item(node.Path, () => MoveEntry(entry, target), entry.FolderId != target));
            }
            menu.Items.Add(move);
            menu.Items.Add(Item("Send securely…", () => _ = SendEntryAsync(entry)));
            menu.Items.Add(Item("Log", () => _ = ShowHistoryAsync(entry)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Delete", () => _ = DeleteEntryAsync(entry)));
        }
        menu.Open(sender as Control);
        e.Handled = true;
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
}
