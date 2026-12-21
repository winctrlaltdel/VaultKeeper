using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>Import, export and backup dialogs.</summary>
public static class TransferDialogs
{
    // ================================================================ import

    /// <summary>Returns true when entries were added.</summary>
    public static async Task<bool> ImportAsync(Window owner, string kind)
    {
        var path = kind switch
        {
            "kdbx" => await Dialogs.OpenFileAsync(owner, "Import a KeePass database", ("KeePass database", new[] { "*.kdbx" })),
            "bitwarden" => await Dialogs.OpenFileAsync(owner, "Import a Bitwarden export", ("Bitwarden JSON", new[] { "*.json" })),
            "vkshare" => await ShareDialogs.PickShareFileAsync(owner),
            _ => await Dialogs.OpenFileAsync(owner, "Import a CSV file", ("CSV file", new[] { "*.csv", "*.txt" })),
        };
        if (path is null) return false;

        ImportResult result;
        try
        {
            if (kind == "vkshare")
            {
                if (await ShareDialogs.OpenForImportAsync(owner, path) is not { } opened) return false;
                result = opened;
            }
            else if (kind == "kdbx")
            {
                ImportResult? opened = null;
                string? error = null;
                while (opened is null)
                {
                    var creds = await AskKeePassCredentialsAsync(owner, $"Open \"{Path.GetFileName(path)}\"",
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
            await Dialogs.MessageAsync(owner, "Couldn't import", ex.Message);
            return false;
        }

        if (result.Entries.Count == 0)
        {
            await Dialogs.MessageAsync(owner, "Nothing to import", "No entries were found in this file." + WarningText(result.Warnings));
            return false;
        }

        int folderCount = result.Entries.Select(e => string.Join("/", e.FolderPath)).Where(p => p.Length > 0).Distinct().Count();
        var intoFolder = new CheckBox { Content = "Put everything in a new folder", IsChecked = true };
        var folderName = Ui.Box(text: $"Imported from {Path.GetFileNameWithoutExtension(path)} ({DateTime.Now.ToString("d", CultureInfo.CurrentCulture)})");
        folderName.MaxLength = 80;
        intoFolder.IsCheckedChanged += (_, _) => folderName.IsEnabled = intoFolder.IsChecked == true;
        var panel = Ui.Stack(12,
            Ui.Para($"Found {Plural(result.Entries.Count, "entry", "entries")}" +
                    (folderCount > 0 ? $" in {Plural(folderCount, "folder", "folders")}" : "") + $" ({result.Format})."),
            intoFolder,
            folderName,
            Ui.Muted("Entries that are already in your vault (same title, username, website and password) are skipped. " +
                     "After importing, delete the file you imported from: it may not be protected."));
        if (await new Dialog("Import entries", panel, primary: "Import").ShowAsync(owner) != DialogResult.Primary) return false;

        var summary = VaultService.Instance.ImportEntries(result.Entries,
            intoFolder.IsChecked == true ? folderName.Text : null, result.Format, result.Warnings);
        await Dialogs.MessageAsync(owner, "Import finished",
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
        Window owner, string title, string intro, bool confirm, string? error)
    {
        var password = Ui.Secret();
        var again = Ui.Secret();
        string? keyFile = null;
        var keyText = Ui.Muted("No key file");
        keyText.VerticalAlignment = VerticalAlignment.Center;
        var clearKey = new Button { Content = "Remove", IsVisible = false };
        var message = Ui.Error();
        Ui.ShowError(message, error);
        Dialog? dialog = null;
        var chooseKey = Ui.Button("Key file…", async () =>
        {
            var picked = await Dialogs.OpenFileAsync(dialog!, "Choose the key file");
            if (picked is null) return;
            keyFile = picked;
            keyText.Text = Path.GetFileName(picked);
            clearKey.IsVisible = true;
        });
        clearKey.Click += (_, _) => { keyFile = null; keyText.Text = "No key file"; clearKey.IsVisible = false; };
        var panel = Ui.Stack(12, Ui.Para(intro), Ui.Labeled("Password", password));
        if (confirm) panel.Children.Add(Ui.Labeled("Confirm password", again));
        panel.Children.Add(Ui.Row(8, chooseKey, clearKey, keyText));
        panel.Children.Add(message);
        dialog = new Dialog(title, panel, primary: confirm ? "Continue" : "Open");
        dialog.OnPrimary = () =>
        {
            string? problem = null;
            var pw = password.Text ?? "";
            if (pw.Length == 0 && keyFile is null) problem = "Enter a password, choose a key file, or both.";
            else if (confirm && pw != (again.Text ?? "")) problem = "The passwords don't match.";
            else if (confirm && keyFile is null && pw.Length < 8) problem = "Use at least 8 characters (longer is better).";
            Ui.ShowError(message, problem);
            return Task.FromResult(problem is null);
        };
        dialog.Opened += (_, _) => password.Focus();
        if (await dialog.ShowAsync(owner) != DialogResult.Primary) return null;
        return (password.Text ?? "", keyFile);
    }

    // ================================================================ export

    public static async Task ExportAsync(Window owner, string kind)
    {
        var vault = VaultService.Instance;
        var folders = vault.GetFolders();
        var entries = vault.GetEntries().Where(e => !e.IsTrashed).ToList();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (kind == "kdbx")
        {
            var creds = await AskKeePassCredentialsAsync(owner, "Export to KeePass",
                "Choose a password for the new KeePass database (KDBX 4, Argon2id). You can add a key file too. " +
                "KeePassXC, KeePass and most other password managers can open it.", confirm: true, null);
            if (creds is null) return;
            var path = await Dialogs.SaveFileAsync(owner, "Export to KeePass", $"VaultKeeper export {stamp}.kdbx", "kdbx", "KeePass database");
            if (path is null) return;
            try
            {
                await Task.Run(() => ImportExport.ExportKdbx(path, creds.Value.Password, creds.Value.KeyFile, folders, entries));
                await Dialogs.MessageAsync(owner, "Export finished", $"Exported {Plural(entries.Count, "entry", "entries")} to {Path.GetFileName(path)}. " +
                    "Entries in the recycle bin were left out.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                await Dialogs.MessageAsync(owner, "Couldn't export", ex.Message);
            }
            return;
        }

        if (!await Dialogs.ConfirmAsync(owner, "Export without encryption?",
                "A CSV file holds every username and password as plain text. Anyone or any app that can read the file can see them, " +
                "including cloud storage it syncs to.\n\nUse it only to move to another app, then delete it (and empty the trash). " +
                "Custom fields other than TOTP, attachments and password history aren't included. For a protected copy, export to KeePass or use Backups.",
                "Export CSV", destructive: true)) return;
        var csvPath = await Dialogs.SaveFileAsync(owner, "Export to CSV", $"VaultKeeper export {stamp}.csv", "csv", "CSV file");
        if (csvPath is null) return;
        try
        {
            await Task.Run(() => ImportExport.ExportCsv(csvPath, folders, entries));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(csvPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            await Dialogs.MessageAsync(owner, "Export finished", $"Exported {Plural(entries.Count, "entry", "entries")} to {Path.GetFileName(csvPath)}. Remember to delete it when you're done.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.MessageAsync(owner, "Couldn't export", ex.Message);
        }
    }

    // ================================================================ backups

    /// <summary>Returns true when a restore added entries.</summary>
    public static async Task<bool> BackupsAsync(Window owner)
    {
        var vault = VaultService.Instance;
        bool changed = false;
        while (true)
        {
            Func<Task>? next = null;
            var settings = vault.Settings;
            bool hasPass = vault.HasBackupPassphrase;
            var status = Ui.Para(!hasPass
                ? "Backups are encrypted with a backup passphrase, so they open on any computer (even if this one is lost). Set one to start."
                : vault.LastBackupUtc is DateTimeOffset last
                    ? $"Last backup: {last.ToLocalTime().ToString("f", CultureInfo.CurrentCulture)}."
                    : "No backups yet.");
            var auto = new CheckBox
            {
                Content = new TextBlock { Text = "Back up automatically when VaultKeeper locks or closes (only if something changed)", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                IsChecked = settings.AutoBackup && hasPass,
                IsEnabled = hasPass,
            };
            var folderText = Ui.Muted(string.IsNullOrWhiteSpace(settings.BackupFolder) ? VaultService.DefaultBackupFolder : settings.BackupFolder);
            var keepChoices = new[] { 5, 10, 20, 50 };
            var keep = new ComboBox { ItemsSource = keepChoices, SelectedItem = keepChoices.Contains(settings.BackupKeep) ? settings.BackupKeep : 10, IsEnabled = hasPass };

            Dialog? dialog = null;
            void Save(Action<AppSettings> change)
            {
                var copy = vault.Settings.Copy();
                change(copy);
                vault.SaveSettings(copy);
            }
            auto.IsCheckedChanged += (_, _) => Save(s => s.AutoBackup = auto.IsChecked == true);
            keep.SelectionChanged += (_, _) => { if (keep.SelectedItem is int k) Save(s => s.BackupKeep = k); };
            var changeFolder = Ui.Button("Change folder…", async () =>
            {
                var folder = await Dialogs.PickFolderAsync(dialog!, "Automatic backup folder");
                if (folder is null) return;
                Save(s => s.BackupFolder = folder);
                folderText.Text = folder;
            });
            changeFolder.IsEnabled = hasPass;
            var setPass = Ui.Button(hasPass ? "Change backup passphrase…" : "Set backup passphrase…", () => { next = () => SetPassphraseAsync(owner, hasPass); dialog!.Close(); });
            var backupNow = Ui.Button("Back up now…", () => { next = () => BackupNowAsync(owner); dialog!.Close(); });
            backupNow.IsEnabled = hasPass;
            var restore = Ui.Button("Restore from a backup…", () => { next = async () => changed |= await RestoreAsync(owner); dialog!.Close(); });

            var panel = Ui.Stack(14,
                status,
                setPass,
                auto,
                Ui.Stack(4, Ui.Text("Automatic backup folder"), folderText, changeFolder),
                Ui.Labeled("Automatic backups to keep", keep),
                Ui.Row(8, backupNow, restore),
                Ui.Muted("Tip: choose a folder that syncs to the cloud, or a USB drive, so a copy lives off this computer. " +
                         "Restoring only adds back entries that are missing; it never overwrites what's in your vault."));
            dialog = new Dialog("Backups", panel, primary: null, close: "Close", width: 520);
            await dialog.ShowAsync(owner);
            if (next is null) return changed;
            await next();
        }
    }

    private static async Task SetPassphraseAsync(Window owner, bool replacing)
    {
        var pass = Ui.Secret();
        var again = Ui.Secret();
        var message = Ui.Error();
        var panel = Ui.Stack(12,
            Ui.Para("Write this passphrase down and keep it somewhere safe. Without it, backups can't be opened, and it can't be recovered." +
                    (replacing ? " Backups you already made keep opening with the old passphrase." : "")),
            Ui.Labeled($"Backup passphrase (at least {VaultService.BackupPassphraseMinLength} characters)", pass),
            Ui.Labeled("Confirm passphrase", again),
            message);
        var dialog = new Dialog(replacing ? "Change backup passphrase" : "Set backup passphrase", panel, primary: "Save");
        dialog.OnPrimary = () =>
        {
            var p = pass.Text ?? "";
            string? problem = p.Length < VaultService.BackupPassphraseMinLength
                ? $"Use at least {VaultService.BackupPassphraseMinLength} characters. A few random words work well."
                : p != (again.Text ?? "") ? "The passphrases don't match." : null;
            Ui.ShowError(message, problem);
            return Task.FromResult(problem is null);
        };
        if (await dialog.ShowAsync(owner) != DialogResult.Primary) return;
        await VaultService.Instance.SetBackupPassphraseAsync(pass.Text!);
    }

    private static async Task BackupNowAsync(Window owner)
    {
        var ext = VaultService.BackupExtension.TrimStart('.');
        var path = await Dialogs.SaveFileAsync(owner, "Back up now",
            $"VaultKeeper backup {DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.{ext}", ext, "VaultKeeper backup");
        if (path is null) return;
        try
        {
            await Task.Run(() => VaultService.Instance.CreateBackup(path));
            await Dialogs.MessageAsync(owner, "Backup saved", $"Saved {Path.GetFileName(path)}. It opens with your backup passphrase.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await Dialogs.MessageAsync(owner, "Couldn't back up", ex.Message);
        }
    }

    private static async Task<bool> RestoreAsync(Window owner)
    {
        var ext = VaultService.BackupExtension.TrimStart('.');
        var path = await Dialogs.OpenFileAsync(owner, "Restore from a backup", ("VaultKeeper backup", new[] { "*." + ext }));
        if (path is null) return false;
        string? error = null;
        while (true)
        {
            var pass = Ui.Secret();
            var message = Ui.Error();
            Ui.ShowError(message, error);
            var dialog = new Dialog($"Restore from \"{Path.GetFileName(path)}\"", Ui.Stack(12,
                Ui.Para("Entries from the backup that aren't in your vault any more are added back. Nothing in your vault is changed or removed."),
                Ui.Labeled("Backup passphrase", pass),
                message), primary: "Restore");
            dialog.Opened += (_, _) => pass.Focus();
            if (await dialog.ShowAsync(owner) != DialogResult.Primary) return false;

            RestoreResult result;
            try { result = await VaultService.Instance.RestoreBackupAsync(path, pass.Text ?? ""); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Dialogs.MessageAsync(owner, "Couldn't restore", ex.Message);
                return false;
            }
            switch (result.Status)
            {
                case RestoreStatus.WrongPassphrase:
                    error = "That passphrase doesn't open this backup.";
                    continue;
                case RestoreStatus.NotABackup:
                    await Dialogs.MessageAsync(owner, "Couldn't restore", "This file isn't a VaultKeeper backup.");
                    return false;
            }
            var s = result.Summary!;
            await Dialogs.MessageAsync(owner, "Restore finished",
                (s.Added == 0 ? "Everything in the backup is already in your vault." : $"Added back {Plural(s.Added, "entry", "entries")}.") +
                (s.Duplicates > 0 && s.Added > 0 ? $" {Plural(s.Duplicates, "entry was", "entries were")} already here." : "") +
                WarningText(s.Warnings));
            return s.Added > 0;
        }
    }
}
