using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;
using VaultKeeper.Services;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

/// <summary>Import, export and backup dialogs.</summary>
public static class TransferDialogs
{
    private static nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!);

    private static Style Caption => (Style)Application.Current.Resources["CaptionTextBlockStyle"];

    private static async Task<string?> PickOpenAsync(params string[] extensions)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private static async Task<string?> PickSaveAsync(string suggestedName, string label, string extension)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add(label, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    private static Task<ContentDialogResult> MessageAsync(XamlRoot root, string title, string text, string close = "OK") =>
        new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, MaxHeight = 420 },
            CloseButtonText = close,
            XamlRoot = root,
        }.ShowAsync().AsTask();

    // ================================================================ import

    /// <summary>Returns true when entries were added.</summary>
    public static async Task<bool> ImportAsync(XamlRoot root, string kind)
    {
        var path = kind switch
        {
            "kdbx" => await PickOpenAsync(".kdbx"),
            "bitwarden" => await PickOpenAsync(".json"),
            "vkshare" => await ShareDialogs.PickShareFileAsync(),
            _ => await PickOpenAsync(".csv", ".txt"),
        };
        if (path is null) return false;

        ImportResult result;
        try
        {
            if (kind == "vkshare")
            {
                if (await ShareDialogs.OpenForImportAsync(root, path) is not { } opened) return false;
                result = opened;
            }
            else if (kind == "kdbx")
            {
                ImportResult? opened = null;
                string? error = null;
                while (opened is null)
                {
                    var creds = await AskKeePassCredentialsAsync(root, $"Open \"{Path.GetFileName(path)}\"",
                        "Enter the password for this KeePass database. If it also uses a key file, choose it below.", confirm: false, error);
                    if (creds is null) return false;
                    try { opened = await Task.Run(() => ImportExport.ImportKdbx(path, creds.Value.Password, creds.Value.KeyFile)); }
                    catch (ImportException ex) when (ex.Message.StartsWith("The password", StringComparison.Ordinal) || ex.Message.StartsWith("Enter", StringComparison.Ordinal))
                    {
                        error = ex.Message;
                    }
                }
                result = opened;
            }
            else
            {
                result = await Task.Run(() => kind == "bitwarden" ? ImportExport.ImportBitwardenJson(path) : ImportExport.ImportCsv(path));
            }
        }
        catch (ImportException ex)
        {
            await MessageAsync(root, "Couldn't import", ex.Message);
            return false;
        }

        if (result.Entries.Count == 0)
        {
            await MessageAsync(root, "Nothing to import", "No entries were found in this file." + WarningText(result.Warnings));
            return false;
        }

        int folderCount = result.Entries.Select(e => string.Join("/", e.FolderPath)).Where(p => p.Length > 0).Distinct().Count();
        var intoFolder = new CheckBox { Content = "Put everything in a new folder", IsChecked = true };
        var folderName = new TextBox
        {
            Text = $"Imported from {Path.GetFileNameWithoutExtension(path)} ({DateTime.Now.ToString("d", CultureInfo.CurrentCulture)})",
            MaxLength = 80,
        };
        intoFolder.Checked += (_, _) => folderName.IsEnabled = true;
        intoFolder.Unchecked += (_, _) => folderName.IsEnabled = false;
        var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Found {Plural(result.Entries.Count, "entry", "entries")}" +
                   (folderCount > 0 ? $" in {Plural(folderCount, "folder", "folders")}" : "") + $" ({result.Format}).",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(intoFolder);
        panel.Children.Add(folderName);
        panel.Children.Add(new TextBlock
        {
            Text = "Entries that are already in your vault (same title, username, website and password) are skipped. " +
                   "After importing, delete the file you imported from: it may not be protected.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Style = Caption,
        });
        var confirm = new ContentDialog
        {
            Title = "Import entries",
            Content = panel,
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return false;

        var summary = VaultService.Instance.ImportEntries(result.Entries,
            intoFolder.IsChecked == true ? folderName.Text : null, result.Format, result.Warnings);
        await MessageAsync(root, "Import finished",
            $"Added {Plural(summary.Added, "entry", "entries")}." +
            (summary.Duplicates > 0 ? $" Skipped {Plural(summary.Duplicates, "entry", "entries")} you already had." : "") +
            (summary.FoldersCreated > 0 ? $" Created {Plural(summary.FoldersCreated, "folder", "folders")}." : "") +
            WarningText(summary.Warnings));
        return summary.Added > 0;
    }

    private static string WarningText(IReadOnlyList<string> warnings) =>
        warnings.Count == 0 ? "" :
        "\n\n" + string.Join("\n", warnings.Take(10)) + (warnings.Count > 10 ? $"\n…and {warnings.Count - 10} more." : "");

    private static string Plural(int n, string one, string many) =>
        n.ToString(CultureInfo.CurrentCulture) + " " + (n == 1 ? one : many);

    private static async Task<(string Password, string? KeyFile)?> AskKeePassCredentialsAsync(
        XamlRoot root, string title, string intro, bool confirm, string? error)
    {
        var password = new PasswordBox { Header = "Password" };
        var again = new PasswordBox { Header = "Confirm password", Visibility = confirm ? Visibility.Visible : Visibility.Collapsed };
        string? keyFile = null;
        var keyText = new TextBlock { Text = "No key file", Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var chooseKey = new Button { Content = "Key file…" };
        var clearKey = new Button { Content = "Remove", Visibility = Visibility.Collapsed };
        var message = new TextBlock
        {
            Text = error ?? "",
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = error is null ? Visibility.Collapsed : Visibility.Visible,
        };

        var keyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        keyRow.Children.Add(chooseKey);
        keyRow.Children.Add(clearKey);
        keyRow.Children.Add(keyText);
        var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
        panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(password);
        panel.Children.Add(again);
        panel.Children.Add(keyRow);
        panel.Children.Add(message);

        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = confirm ? "Continue" : "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        // A file picker can open over a dialog; a second dialog can't.
        chooseKey.Click += async (_, _) =>
        {
            var picked = await PickOpenAsync("*");
            if (picked is null) return;
            keyFile = picked;
            keyText.Text = Path.GetFileName(picked);
            clearKey.Visibility = Visibility.Visible;
        };
        clearKey.Click += (_, _) => { keyFile = null; keyText.Text = "No key file"; clearKey.Visibility = Visibility.Collapsed; };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            string? problem = null;
            if (password.Password.Length == 0 && keyFile is null) problem = "Enter a password, choose a key file, or both.";
            else if (confirm && password.Password != again.Password) problem = "The passwords don't match.";
            else if (confirm && keyFile is null && password.Password.Length < 8) problem = "Use at least 8 characters (longer is better).";
            if (problem is not null)
            {
                message.Text = problem;
                message.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        return (password.Password, keyFile);
    }

    // ================================================================ export

    public static async Task ExportAsync(XamlRoot root, string kind)
    {
        var vault = VaultService.Instance;
        var folders = vault.GetFolders();
        var entries = vault.GetEntries().Where(e => !e.IsTrashed).ToList();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (kind == "kdbx")
        {
            var creds = await AskKeePassCredentialsAsync(root, "Export to KeePass",
                "Choose a password for the new KeePass database (KDBX 4, Argon2id). You can add a key file too. " +
                "KeePass, KeePassXC and most other password managers can open it.", confirm: true, null);
            if (creds is null) return;
            var path = await PickSaveAsync($"VaultKeeper export {stamp}", "KeePass database", ".kdbx");
            if (path is null) return;
            try
            {
                await Task.Run(() => ImportExport.ExportKdbx(path, creds.Value.Password, creds.Value.KeyFile, folders, entries));
                await MessageAsync(root, "Export finished", $"Exported {Plural(entries.Count, "entry", "entries")} to {Path.GetFileName(path)}. " +
                    "Entries in the recycle bin were left out.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                await MessageAsync(root, "Couldn't export", ex.Message);
            }
            return;
        }

        var warn = new ContentDialog
        {
            Title = "Export without encryption?",
            Content = new TextBlock
            {
                Text = "A CSV file holds every username and password as plain text. Anyone or any app that can read the file can see them, " +
                       "including cloud storage it syncs to.\n\nUse it only to move to another app, then delete it (and empty the Windows recycle bin). " +
                       "Custom fields other than TOTP, attachments and password history aren't included. For a protected copy, export to KeePass or use Backups.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Export CSV",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        if (await warn.ShowAsync() != ContentDialogResult.Primary) return;
        var csvPath = await PickSaveAsync($"VaultKeeper export {stamp}", "CSV file", ".csv");
        if (csvPath is null) return;
        try
        {
            await Task.Run(() => ImportExport.ExportCsv(csvPath, folders, entries));
            await MessageAsync(root, "Export finished", $"Exported {Plural(entries.Count, "entry", "entries")} to {Path.GetFileName(csvPath)}. Remember to delete it when you're done.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageAsync(root, "Couldn't export", ex.Message);
        }
    }

    // ================================================================ backups

    /// <summary>Returns true when a restore added entries.</summary>
    public static async Task<bool> BackupsAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;
        bool changed = false;
        while (true)
        {
            Func<Task>? next = null;
            var settings = vault.Settings;
            bool hasPass = vault.HasBackupPassphrase;

            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            status.Text = !hasPass
                ? "Backups are encrypted with a backup passphrase, so they open on any PC (even if this one is lost). Set one to start."
                : vault.LastBackupUtc is DateTimeOffset last
                    ? $"Last backup: {last.ToLocalTime().ToString("f", CultureInfo.CurrentCulture)}."
                    : "No backups yet.";

            var setPass = new Button { Content = hasPass ? "Change backup passphrase…" : "Set backup passphrase…" };
            var auto = new ToggleSwitch
            {
                Header = "Back up automatically when VaultKeeper locks or closes (only if something changed)",
                IsOn = settings.AutoBackup && hasPass,
                IsEnabled = hasPass,
            };
            var folderText = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(settings.BackupFolder) ? VaultService.DefaultBackupFolder : settings.BackupFolder,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
                Style = Caption,
            };
            var changeFolder = new Button { Content = "Change folder…", IsEnabled = hasPass };
            var keepChoices = new[] { 5, 10, 20, 50 };
            var keep = new ComboBox
            {
                Header = "Automatic backups to keep",
                ItemsSource = keepChoices,
                SelectedItem = keepChoices.Contains(settings.BackupKeep) ? settings.BackupKeep : 10,
                IsEnabled = hasPass,
            };
            var backupNow = new Button { Content = "Back up now…", IsEnabled = hasPass };
            var restore = new Button { Content = "Restore from a backup…" };

            var panel = new StackPanel { Spacing = 14, MinWidth = 460 };
            panel.Children.Add(status);
            panel.Children.Add(setPass);
            panel.Children.Add(auto);
            var folderPanel = new StackPanel { Spacing = 4 };
            folderPanel.Children.Add(new TextBlock { Text = "Automatic backup folder" });
            folderPanel.Children.Add(folderText);
            folderPanel.Children.Add(changeFolder);
            panel.Children.Add(folderPanel);
            panel.Children.Add(keep);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actions.Children.Add(backupNow);
            actions.Children.Add(restore);
            panel.Children.Add(actions);
            panel.Children.Add(new TextBlock
            {
                Text = "Tip: choose a folder in OneDrive, Google Drive or a USB drive so a copy lives off this PC. " +
                       "Restoring only adds back entries that are missing; it never overwrites what's in your vault.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                Style = Caption,
            });

            var dialog = new ContentDialog
            {
                Title = "Backups",
                Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
                CloseButtonText = "Close",
                XamlRoot = root,
            };

            void Save(Action<AppSettings> change)
            {
                var copy = vault.Settings.Copy();
                change(copy);
                vault.SaveSettings(copy);
            }
            auto.Toggled += (_, _) => Save(s => s.AutoBackup = auto.IsOn);
            keep.SelectionChanged += (_, _) => { if (keep.SelectedItem is int k) Save(s => s.BackupKeep = k); };
            changeFolder.Click += async (_, _) =>
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
                var folder = await picker.PickSingleFolderAsync();
                if (folder is null) return;
                Save(s => s.BackupFolder = folder.Path);
                folderText.Text = folder.Path;
            };
            setPass.Click += (_, _) => { next = () => SetPassphraseAsync(root, hasPass); dialog.Hide(); };
            backupNow.Click += (_, _) => { next = () => BackupNowAsync(root); dialog.Hide(); };
            restore.Click += (_, _) => { next = async () => changed |= await RestoreAsync(root); dialog.Hide(); };

            await dialog.ShowAsync();
            if (next is null) return changed;
            await next();
        }
    }

    private static async Task SetPassphraseAsync(XamlRoot root, bool replacing)
    {
        var pass = new PasswordBox { Header = $"Backup passphrase (at least {VaultService.BackupPassphraseMinLength} characters)" };
        var again = new PasswordBox { Header = "Confirm passphrase" };
        var message = new TextBlock
        {
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
        panel.Children.Add(new TextBlock
        {
            Text = "Write this passphrase down and keep it somewhere safe. Without it, backups can't be opened, and it can't be recovered." +
                   (replacing ? " Backups you already made keep opening with the old passphrase." : ""),
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(pass);
        panel.Children.Add(again);
        panel.Children.Add(message);
        var dialog = new ContentDialog
        {
            Title = replacing ? "Change backup passphrase" : "Set backup passphrase",
            Content = panel,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            string? problem = pass.Password.Length < VaultService.BackupPassphraseMinLength
                ? $"Use at least {VaultService.BackupPassphraseMinLength} characters. A few random words work well."
                : pass.Password != again.Password ? "The passphrases don't match." : null;
            if (problem is null) return;
            message.Text = problem;
            message.Visibility = Visibility.Visible;
            args.Cancel = true;
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await VaultService.Instance.SetBackupPassphraseAsync(pass.Password);
    }

    private static async Task BackupNowAsync(XamlRoot root)
    {
        var path = await PickSaveAsync($"VaultKeeper backup {DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
            "VaultKeeper backup", VaultService.BackupExtension);
        if (path is null) return;
        try
        {
            await Task.Run(() => VaultService.Instance.CreateBackup(path));
            await MessageAsync(root, "Backup saved", $"Saved {Path.GetFileName(path)}. It opens with your backup passphrase.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await MessageAsync(root, "Couldn't back up", ex.Message);
        }
    }

    private static async Task<bool> RestoreAsync(XamlRoot root)
    {
        var path = await PickOpenAsync(VaultService.BackupExtension);
        if (path is null) return false;
        string? error = null;
        while (true)
        {
            var pass = new PasswordBox { Header = "Backup passphrase" };
            var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
            panel.Children.Add(new TextBlock
            {
                Text = "Entries from the backup that aren't in your vault any more are added back. Nothing in your vault is changed or removed.",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(pass);
            if (error is not null)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = error,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            var dialog = new ContentDialog
            {
                Title = $"Restore from \"{Path.GetFileName(path)}\"",
                Content = panel,
                PrimaryButtonText = "Restore",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;

            RestoreResult result;
            try { result = await VaultService.Instance.RestoreBackupAsync(path, pass.Password); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await MessageAsync(root, "Couldn't restore", ex.Message);
                return false;
            }
            switch (result.Status)
            {
                case RestoreStatus.WrongPassphrase:
                    error = "That passphrase doesn't open this backup.";
                    continue;
                case RestoreStatus.NotABackup:
                    await MessageAsync(root, "Couldn't restore", "This file isn't a VaultKeeper backup.");
                    return false;
            }
            var s = result.Summary!;
            await MessageAsync(root, "Restore finished",
                (s.Added == 0 ? "Everything in the backup is already in your vault." : $"Added back {Plural(s.Added, "entry", "entries")}.") +
                (s.Duplicates > 0 && s.Added > 0 ? $" {Plural(s.Duplicates, "entry was", "entries were")} already here." : "") +
                WarningText(s.Warnings));
            return s.Added > 0;
        }
    }
}
