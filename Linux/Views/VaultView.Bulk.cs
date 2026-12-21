using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using VaultKeeper.Models;

namespace VaultKeeper.Linux.Views;

/// <summary>
/// Several entries at once: Ctrl-click and Shift-click select them, then move, recycle, restore or delete them
/// together, or drag them onto a folder in the sidebar.
/// </summary>
public sealed partial class VaultView
{
    private List<VaultEntry>? _draggedEntries;
    private PointerPressedEventArgs? _dragPress;
    private VaultEntry? _pressedEntry;
    private bool _pressKeptSelection;

    private List<VaultEntry> SelectedEntries() =>
        _entriesList.SelectedItems?.OfType<VaultEntry>().ToList() ?? new List<VaultEntry>();

    private void SetUpMultiSelect()
    {
        _entriesList.SelectionMode = SelectionMode.Multiple;

        // Drag from the entry list. Tunnel handlers run before the list changes the selection, so pressing on an
        // entry that's part of a multiple selection keeps the selection (it's about to be dragged).
        _entriesList.AddHandler(PointerPressedEvent, EntriesList_PointerPressed, RoutingStrategies.Tunnel);
        _entriesList.AddHandler(PointerMovedEvent, EntriesList_PointerMoved, RoutingStrategies.Tunnel);
        _entriesList.AddHandler(PointerReleasedEvent, EntriesList_PointerReleased, RoutingStrategies.Tunnel);

        // Drop onto folders, "No folder" and the recycle bin.
        DragDrop.SetAllowDrop(_foldersList, true);
        _foldersList.AddHandler(DragDrop.DragOverEvent, FoldersList_DragOver);
        _foldersList.AddHandler(DragDrop.DropEvent, FoldersList_Drop);
    }

    private void EntriesList_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragPress = null;
        _pressKeptSelection = false;
        var point = e.GetCurrentPoint(_entriesList);
        if (!point.Properties.IsLeftButtonPressed) return;
        _pressedEntry = EntryAt(e.Source);
        if (_pressedEntry is null) return;
        _dragPress = e;

        bool modifiers = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Meta)) != 0;
        var selected = SelectedEntries();
        if (!modifiers && selected.Count > 1 && selected.Any(x => x.Id == _pressedEntry.Id))
        {
            e.Handled = true; // keep the selection; a click without dragging selects just this entry on release
            _pressKeptSelection = true;
        }
    }

    private void EntriesList_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragPress is null || _pressedEntry is null) return;
        var start = _dragPress.GetPosition(_entriesList);
        var now = e.GetPosition(_entriesList);
        if (Math.Abs(now.X - start.X) < 6 && Math.Abs(now.Y - start.Y) < 6) return;

        var press = _dragPress;
        _dragPress = null;
        _pressKeptSelection = false;
        var selected = SelectedEntries();
        _draggedEntries = selected.Any(x => x.Id == _pressedEntry.Id) ? selected : new List<VaultEntry> { _pressedEntry };
        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.SetText(_draggedEntries.Count == 1 ? _draggedEntries[0].Title : $"{_draggedEntries.Count} entries"); // never a password
        data.Add(item);
        _ = RunDragAsync(press, data);
    }

    private async Task RunDragAsync(PointerPressedEventArgs press, DataTransfer data)
    {
        try
        {
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
        }
        finally
        {
            _draggedEntries = null;
        }
    }

    private void EntriesList_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressKeptSelection && _pressedEntry is not null)
        {
            _entriesList.SelectedItem = _pressedEntry; // plain click inside a multiple selection
        }
        _dragPress = null;
        _pressKeptSelection = false;
    }

    private static VaultEntry? EntryAt(object? source)
    {
        for (var v = source as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is Control { DataContext: VaultEntry entry }) return entry;
            if (v is ListBox) break;
        }
        return null;
    }

    private static FolderNavItem? NavAt(object? source)
    {
        for (var v = source as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is Control { DataContext: FolderNavItem nav }) return nav;
            if (v is ListBox) break;
        }
        return null;
    }

    private bool CanDropOn(FolderNavItem? nav) =>
        _draggedEntries is { Count: > 0 } entries && nav is not null && nav.Kind switch
        {
            NavKind.Folder => entries.Any(e => e.FolderId != nav.FolderId),
            NavKind.Unfiled => entries.Any(e => !IsUnfiled(e) && !e.IsTrashed),
            NavKind.Trash => entries.Any(e => !e.IsTrashed),
            _ => false, // "All items" and "Expiring / expired" aren't places
        };

    private void FoldersList_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = CanDropOn(NavAt(e.Source)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void FoldersList_Drop(object? sender, DragEventArgs e)
    {
        var nav = NavAt(e.Source);
        var entries = _draggedEntries;
        e.Handled = true;
        if (entries is null || nav is null || !CanDropOn(nav)) return;
        _draggedEntries = null;
        var folderId = nav.Kind == NavKind.Folder ? nav.FolderId : null;
        // Let the drag finish before the lists are rebuilt.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (nav.Kind == NavKind.Trash) TrashEntries(entries);
            else MoveEntries(entries, folderId);
        });
    }

    // ---------------------------------------------------------------- the detail pane and menus

    private void ShowMultiDetail(IReadOnlyList<VaultEntry> entries)
    {
        StopTotpTimer();
        _selected = null;
        var panel = Ui.Stack(14);
        panel.Children.Add(Ui.Heading($"{entries.Count} entries selected", 22));
        panel.Children.Add(Ui.Muted("Drag them onto a folder in the sidebar, or use the buttons below. Ctrl-click adds or removes one entry, Shift-click selects a range.", 13));

        var buttons = Ui.Row(8);
        if (entries.All(e => e.IsTrashed))
        {
            buttons.Children.Add(Ui.Button("Restore", () => RestoreEntries(entries), accent: true));
            buttons.Children.Add(Ui.Button("Delete permanently…", () => _ = DeleteEntriesPermanentlyAsync(entries)));
        }
        else
        {
            var move = Ui.Button("Move to folder ▾", () => { });
            var menu = new ContextMenu();
            foreach (var item in MoveMenuItems(entries)) menu.Items.Add(item);
            move.Click += (_, _) => menu.Open(move);
            buttons.Children.Add(move);
            buttons.Children.Add(Ui.Button("Move to recycle bin", () => TrashEntries(entries)));
        }
        panel.Children.Add(buttons);

        const int shown = 30;
        var titles = entries.Take(shown).Select(e => e.Title).ToList();
        if (entries.Count > shown) titles.Add($"and {entries.Count - shown} more");
        panel.Children.Add(Ui.Muted(string.Join("\n", titles), 13));
        _detail.Content = panel;
    }

    private IEnumerable<Control> BulkMenuItems(IReadOnlyList<VaultEntry> entries)
    {
        if (entries.All(e => e.IsTrashed))
        {
            yield return Item($"Restore {entries.Count} entries", () => RestoreEntries(entries));
            yield return Item($"Delete {entries.Count} entries permanently…", () => _ = DeleteEntriesPermanentlyAsync(entries));
            yield break;
        }
        var move = new MenuItem { Header = $"Move {entries.Count} entries to" };
        foreach (var item in MoveMenuItems(entries)) move.Items.Add(item);
        yield return move;
        yield return Item($"Move {entries.Count} entries to the recycle bin", () => TrashEntries(entries));
    }

    private IEnumerable<Control> MoveMenuItems(IReadOnlyList<VaultEntry> entries)
    {
        yield return Item("No folder", () => MoveEntries(entries, null), entries.Any(e => !IsUnfiled(e)));
        foreach (var node in FolderTree.Order(_folders))
        {
            var target = node.Folder.Id;
            yield return Item(node.Path, () => MoveEntries(entries, target), entries.Any(e => e.FolderId != target));
        }
    }

    // ---------------------------------------------------------------- actions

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
        Reload(null, moved == 1 && entries.Count == 1 ? entries[0].Id : null);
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
        if (!await Dialogs.ConfirmAsync(_window, $"Delete {trashed.Count} entries permanently?",
                "These entries and their logs will be permanently deleted. This can't be undone.", "Delete", destructive: true)) return;
        foreach (var entry in trashed) _vault.DeleteEntry(entry.Id);
        _selected = null;
        Reload();
        ShowToast($"{trashed.Count} entries deleted permanently.");
    }
}
