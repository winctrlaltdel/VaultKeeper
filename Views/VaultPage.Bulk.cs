using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;

namespace VaultKeeper.Views;

/// <summary>Several entries selected at once (Ctrl/Shift-click): move, recycle, restore or delete them together.</summary>
public sealed partial class VaultPage
{
    private List<VaultEntry> SelectedEntries() => EntriesList.SelectedItems.OfType<VaultEntry>().ToList();

    private void ShowMultiDetail(IReadOnlyList<VaultEntry> entries)
    {
        StopTotpTimer();
        _selected = null;
        EmptyDetail.Visibility = Visibility.Collapsed;
        ViewPanel.Visibility = Visibility.Collapsed;
        EditPanel.Visibility = Visibility.Collapsed;
        MultiPanel.Visibility = Visibility.Visible;

        MultiTitle.Text = $"{entries.Count} entries selected";
        const int shown = 30;
        var titles = entries.Take(shown).Select(e => e.Title).ToList();
        if (entries.Count > shown) titles.Add($"and {entries.Count - shown} more");
        MultiList.Text = string.Join("\n", titles);

        MultiButtons.Children.Clear();
        if (entries.All(e => e.IsTrashed))
        {
            MultiButtons.Children.Add(BulkButton("Restore", "\uE777", () => RestoreEntries(entries)));
            MultiButtons.Children.Add(BulkButton("Delete permanently", "\uE74D", () => _ = DeleteEntriesPermanentlyAsync(entries)));
            return;
        }

        var flyout = new MenuFlyout();
        foreach (var item in MoveMenuItems(entries)) flyout.Items.Add(item);
        MultiButtons.Children.Add(new DropDownButton
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new FontIcon { Glyph = "\uE8DE", FontSize = 14 }, new TextBlock { Text = "Move to folder" } },
            },
            Flyout = flyout,
        });
        MultiButtons.Children.Add(BulkButton("Move to recycle bin", "\uE74D", () => TrashEntries(entries)));
    }

    private static Button BulkButton(string text, string glyph, Action action)
    {
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text } },
            },
        };
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>The context menu for a right-click inside a multiple selection.</summary>
    private IEnumerable<MenuFlyoutItemBase> BulkMenuItems(IReadOnlyList<VaultEntry> entries)
    {
        if (entries.All(e => e.IsTrashed))
        {
            yield return MenuItem($"Restore {entries.Count} entries", "\uE777", () => RestoreEntries(entries));
            yield return MenuItem($"Delete {entries.Count} entries permanently", "\uE74D", () => _ = DeleteEntriesPermanentlyAsync(entries));
            yield break;
        }
        var move = new MenuFlyoutSubItem { Text = $"Move {entries.Count} entries to folder", Icon = new FontIcon { Glyph = "\uE8DE" } };
        foreach (var item in MoveMenuItems(entries)) move.Items.Add(item);
        yield return move;
        yield return MenuItem($"Move {entries.Count} entries to recycle bin", "\uE74D", () => TrashEntries(entries));
    }

    private IEnumerable<MenuFlyoutItemBase> MoveMenuItems(IReadOnlyList<VaultEntry> entries)
    {
        yield return MenuItem("No folder", "\uE8A5", () => MoveEntries(entries, null), enabled: entries.Any(e => !IsUnfiled(e)));
        if (_folders.Count > 0) yield return new MenuFlyoutSeparator();
        foreach (var n in FolderTree.Order(_folders))
        {
            var folderId = n.Folder.Id;
            yield return MenuItem(n.Path, "\uE8B7", () => MoveEntries(entries, folderId), enabled: entries.Any(e => e.FolderId != folderId));
        }
    }

    private void MoveEntries(IReadOnlyList<VaultEntry> entries, string? folderId)
    {
        int moved = 0;
        foreach (var entry in entries)
        {
            if (entry.FolderId == folderId || (folderId is null && entry.IsTrashed)) continue;
            _vault.UpdateEntry(entry, entry.Data, folderId);
            if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
            moved++;
        }
        if (moved == 0) return;
        Reload();
        ShowToast(moved == 1 ? $"Moved to \"{FolderName(folderId)}\"." : $"Moved {moved} entries to \"{FolderName(folderId)}\".");
    }

    private void TrashEntries(IReadOnlyList<VaultEntry> entries)
    {
        int count = 0;
        foreach (var entry in entries.Where(e => !e.IsTrashed))
        {
            _vault.TrashEntry(entry);
            if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
            count++;
        }
        if (count == 0) return;
        Reload();
        ShowToast(count == 1 ? "1 entry moved to the recycle bin." : $"{count} entries moved to the recycle bin.");
    }

    private void RestoreEntries(IReadOnlyList<VaultEntry> entries)
    {
        int count = 0;
        foreach (var entry in entries.Where(e => e.IsTrashed))
        {
            _vault.RestoreEntry(entry);
            count++;
        }
        if (count == 0) return;
        Reload();
        ShowToast(count == 1 ? "1 entry restored." : $"{count} entries restored.");
    }

    private async Task DeleteEntriesPermanentlyAsync(IReadOnlyList<VaultEntry> entries)
    {
        var trashed = entries.Where(e => e.IsTrashed).ToList();
        if (trashed.Count == 0) return;
        var dialog = new ContentDialog
        {
            Title = $"Delete {trashed.Count} entries permanently?",
            Content = "These entries and their logs will be permanently deleted. This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        foreach (var entry in trashed) _vault.DeleteEntry(entry.Id);
        _selected = null;
        Reload();
        ShowToast($"{trashed.Count} entries deleted permanently.");
    }
}
