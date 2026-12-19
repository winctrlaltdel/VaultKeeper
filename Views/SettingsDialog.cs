using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Services;

namespace VaultKeeper.Views;

/// <summary>Settings for this PC: locking, clipboard and recycle bin.</summary>
public static class SettingsDialog
{
    private sealed record Choice(int Value, string Label)
    {
        public override string ToString() => Label;
    }

    public static async Task<bool> ShowAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;
        var current = vault.Settings;

        var lockAfter = Combo("Lock VaultKeeper after no activity for", current.AutoLockMinutes,
            new Choice(1, "1 minute"), new Choice(2, "2 minutes"), new Choice(5, "5 minutes"), new Choice(10, "10 minutes"),
            new Choice(15, "15 minutes"), new Choice(30, "30 minutes"), new Choice(60, "1 hour"), new Choice(0, "Never"));
        var onWindowsLock = new ToggleSwitch { Header = "Lock when Windows locks (Win+L) or you switch user", IsOn = current.LockOnWindowsLock };
        var onSleep = new ToggleSwitch { Header = "Lock when the PC goes to sleep", IsOn = current.LockOnSleep };
        var clipboard = Combo("Clear copied passwords from the clipboard after", current.ClipboardClearSeconds,
            new Choice(10, "10 seconds"), new Choice(20, "20 seconds"), new Choice(30, "30 seconds"),
            new Choice(60, "1 minute"), new Choice(120, "2 minutes"));
        var recycle = Combo("Delete entries in the recycle bin for good after", current.RecycleBinDays,
            new Choice(7, "7 days"), new Choice(30, "30 days"), new Choice(90, "90 days"), new Choice(0, "Never (empty it yourself)"));

        var panel = new StackPanel { Spacing = 16, MinWidth = 420 };
        panel.Children.Add(Heading("Locking"));
        panel.Children.Add(lockAfter);
        panel.Children.Add(onWindowsLock);
        panel.Children.Add(onSleep);
        panel.Children.Add(Heading("Clipboard"));
        panel.Children.Add(clipboard);
        panel.Children.Add(Heading("Recycle bin"));
        panel.Children.Add(recycle);
        panel.Children.Add(new TextBlock
        {
            Text = "These settings apply to this PC only.",
            Opacity = 0.7,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        });

        var dialog = new ContentDialog
        {
            Title = "Settings",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;

        var updated = current.Copy();
        updated.AutoLockMinutes = Selected(lockAfter, current.AutoLockMinutes);
        updated.LockOnWindowsLock = onWindowsLock.IsOn;
        updated.LockOnSleep = onSleep.IsOn;
        updated.ClipboardClearSeconds = Selected(clipboard, current.ClipboardClearSeconds);
        updated.RecycleBinDays = Selected(recycle, current.RecycleBinDays);
        vault.SaveSettings(updated);
        return true;
    }

    private static ComboBox Combo(string header, int value, params Choice[] choices)
    {
        var list = choices.ToList();
        if (list.All(c => c.Value != value)) list.Add(new Choice(value, value.ToString(System.Globalization.CultureInfo.CurrentCulture)));
        return new ComboBox
        {
            Header = header,
            ItemsSource = list,
            SelectedItem = list.First(c => c.Value == value),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    private static int Selected(ComboBox combo, int fallback) => (combo.SelectedItem as Choice)?.Value ?? fallback;

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
    };
}
