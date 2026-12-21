using Avalonia.Controls;
using Avalonia.Layout;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>Settings for this computer: locking, clipboard and recycle bin.</summary>
public static class SettingsDialog
{
    private sealed record Choice(int Value, string Label)
    {
        public override string ToString() => Label;
    }

    public static async Task<bool> ShowAsync(Window owner)
    {
        var vault = VaultService.Instance;
        var current = vault.Settings;

        var lockAfter = Combo(current.AutoLockMinutes,
            new Choice(1, "1 minute"), new Choice(2, "2 minutes"), new Choice(5, "5 minutes"), new Choice(10, "10 minutes"),
            new Choice(15, "15 minutes"), new Choice(30, "30 minutes"), new Choice(60, "1 hour"), new Choice(0, "Never"));
        var onScreenLock = new CheckBox { Content = "Lock when the screen locks", IsChecked = current.LockOnWindowsLock };
        var onSleep = new CheckBox { Content = "Lock when the computer goes to sleep", IsChecked = current.LockOnSleep };
        var clipboard = Combo(current.ClipboardClearSeconds,
            new Choice(10, "10 seconds"), new Choice(20, "20 seconds"), new Choice(30, "30 seconds"),
            new Choice(60, "1 minute"), new Choice(120, "2 minutes"));
        var recycle = Combo(current.RecycleBinDays,
            new Choice(7, "7 days"), new Choice(30, "30 days"), new Choice(90, "90 days"), new Choice(0, "Never (empty it yourself)"));

        var panel = Ui.Stack(14,
            Ui.Text("Locking", bold: true),
            Ui.Labeled("Lock VaultKeeper after no activity for", lockAfter),
            onScreenLock,
            onSleep,
            Ui.Text("Clipboard", bold: true),
            Ui.Labeled("Clear copied passwords from the clipboard after", clipboard),
            Ui.Muted("Copied passwords are marked so clipboard managers that respect it (such as KDE's Klipper) keep them out of their history."),
            Ui.Text("Recycle bin", bold: true),
            Ui.Labeled("Delete entries in the recycle bin for good after", recycle),
            Ui.Muted("These settings apply to this computer only."));

        var dialog = new Dialog("Settings", panel, primary: "Save", width: 500);
        if (await dialog.ShowAsync(owner) != DialogResult.Primary) return false;

        var updated = current.Copy();
        updated.AutoLockMinutes = Selected(lockAfter, current.AutoLockMinutes);
        updated.LockOnWindowsLock = onScreenLock.IsChecked == true;
        updated.LockOnSleep = onSleep.IsChecked == true;
        updated.ClipboardClearSeconds = Selected(clipboard, current.ClipboardClearSeconds);
        updated.RecycleBinDays = Selected(recycle, current.RecycleBinDays);
        vault.SaveSettings(updated);
        return true;
    }

    private static ComboBox Combo(int value, params Choice[] choices)
    {
        var list = choices.ToList();
        if (list.All(c => c.Value != value)) list.Add(new Choice(value, value.ToString(System.Globalization.CultureInfo.CurrentCulture)));
        return new ComboBox { ItemsSource = list, SelectedItem = list.First(c => c.Value == value), HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    private static int Selected(ComboBox combo, int fallback) => (combo.SelectedItem as Choice)?.Value ?? fallback;
}
