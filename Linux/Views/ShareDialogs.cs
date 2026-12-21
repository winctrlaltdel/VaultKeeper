using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>Sharing a folder, joining a shared folder, its status, and sending entries once.</summary>
public static class ShareDialogs
{
    private static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length == 0 ? "Shared" : clean;
    }

    /// <summary>Where a new share file goes by default: a "VaultKeeper Shares" folder in the first cloud folder found.</summary>
    private static string DefaultShareFolder()
    {
        var cloud = CloudProviders.Detect().FirstOrDefault();
        var root = cloud?.FolderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(root, "VaultKeeper Shares");
    }

    private static string Ext => ShareFile.Extension.TrimStart('.');

    private static Task<string?> PickSaveAsync(Window owner, string suggestedName) =>
        Dialogs.SaveFileAsync(owner, "Save share file", suggestedName + ShareFile.Extension, Ext, "VaultKeeper share file");

    public static Task<string?> PickShareFileAsync(Window owner) =>
        Dialogs.OpenFileAsync(owner, "Choose a share file", ("VaultKeeper share file", new[] { "*" + ShareFile.Extension }));

    private static string ModeText(ShareMode mode) => mode switch
    {
        ShareMode.TwoWay => "Two-way: everyone with the file and password can add, change and delete",
        ShareMode.SendOnly => "Send only: others get a copy; changes they make aren't brought back here",
        _ => "Receive only: you get the shared entries; your changes to them aren't shared",
    };

    private static Control PasswordRow(TextBox box, Window owner, bool allowGenerate)
    {
        box.FontFamily = Ui.Mono;
        var row = new DockPanel();
        var buttons = Ui.Row(6);
        if (allowGenerate)
        {
            var gen = Ui.Button("New", () => box.Text = ShareFile.NewPassword());
            ToolTip.SetTip(gen, "Make a new random share password");
            buttons.Children.Add(gen);
        }
        buttons.Children.Add(Ui.Button("Copy", () => SecureClipboard.CopySecretAsync(owner, box.Text ?? "")));
        buttons.Margin = new Avalonia.Thickness(6, 0, 0, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(box);
        return row;
    }

    private static Control ModeChoice(ShareMode[] modes, ShareMode selected, string group, out Func<ShareMode> read)
    {
        var panel = Ui.Stack(6);
        var buttons = new List<RadioButton>();
        foreach (var m in modes)
        {
            var rb = new RadioButton { GroupName = group, IsChecked = m == selected, Content = new TextBlock { Text = ModeText(m), TextWrapping = Avalonia.Media.TextWrapping.Wrap } };
            buttons.Add(rb);
            panel.Children.Add(rb);
        }
        read = () => modes[Math.Max(0, buttons.FindIndex(b => b.IsChecked == true))];
        return panel;
    }

    // ================================================================ share a folder

    /// <summary>Returns a message for a toast when the folder was shared.</summary>
    public static async Task<string?> ShowShareFolderAsync(Window owner, string folderId, string folderName)
    {
        var vault = VaultService.Instance;
        if (vault.CannotShareReason(folderId) is { } reason)
        {
            await Dialogs.MessageAsync(owner, "Can't share this folder", reason);
            return null;
        }

        string path = Path.Combine(DefaultShareFolder(), SafeFileName(folderName) + ShareFile.Extension);
        var pathText = new SelectableTextBlock { Text = path, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Dialog? dialog = null;
        var choose = Ui.Button("Choose location…", async () =>
        {
            if (await PickSaveAsync(dialog!, SafeFileName(folderName)) is { } picked) { path = picked; pathText.Text = picked; }
        });
        var modeControl = ModeChoice(new[] { ShareMode.TwoWay, ShareMode.SendOnly }, ShareMode.TwoWay, "sharemode", out var readMode);
        var password = Ui.Box(text: ShareFile.NewPassword());
        var error = Ui.Error();
        var panel = Ui.Stack(12,
            Ui.Para("VaultKeeper keeps this folder in an encrypted share file. Put the file somewhere the other people can reach, " +
                    "such as a shared Nextcloud, Dropbox or OneDrive folder, or a network drive. They open it in VaultKeeper " +
                    "(on Linux or Windows) with ⋯ → Join a shared folder, using the share password."),
            Ui.Text("Share file", bold: true),
            pathText,
            choose,
            Ui.Labeled("Who can change it", modeControl),
            Ui.Text("Share password", bold: true),
            PasswordRow(password, owner, allowGenerate: true),
            Ui.Muted($"At least {ShareFile.PasswordMinLength} characters. Send it to the others a different way than the file's location, " +
                     "for example by text message. Anyone with the file and this password can read every entry in the folder."),
            error);
        dialog = new Dialog($"Share \"{folderName}\"", panel, primary: "Share folder", width: 560);
        ShareConfig? created = null;
        dialog.OnPrimary = async () =>
        {
            Ui.ShowError(error, null);
            var pw = (password.Text ?? "").Trim();
            if (pw.Length < ShareFile.PasswordMinLength)
            {
                Ui.ShowError(error, $"The share password needs at least {ShareFile.PasswordMinLength} characters.");
                return false;
            }
            try
            {
                created = await vault.CreateShareAsync(folderId, path, pw, readMode());
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Ui.ShowError(error, ex.Message);
                return false;
            }
        };
        await dialog.ShowAsync(owner);
        return created is null ? null : $"\"{folderName}\" is shared. Give the others the share file and password.";
    }

    // ================================================================ join

    /// <summary>Returns the new folder's id when joined.</summary>
    public static async Task<string?> ShowJoinAsync(Window owner)
    {
        var path = await PickShareFileAsync(owner);
        if (path is null) return null;
        var vault = VaultService.Instance;

        var password = Ui.Secret();
        var name = Ui.Box(text: Path.GetFileNameWithoutExtension(path));
        name.MaxLength = 80;
        var modeControl = ModeChoice(new[] { ShareMode.TwoWay, ShareMode.ReceiveOnly }, ShareMode.TwoWay, "joinmode", out var readMode);
        var error = Ui.Error();
        var panel = Ui.Stack(12,
            Ui.Para($"Join the shared folder in \"{Path.GetFileName(path)}\"."),
            Ui.Labeled("Share password", password),
            Ui.Labeled("Folder name in your vault", name),
            Ui.Labeled("Changes", modeControl),
            Ui.Muted("The file stays where it is and VaultKeeper keeps the folder in step with it while your vault is unlocked."),
            error);
        var dialog = new Dialog("Join a shared folder", panel, primary: "Join", width: 540);
        string? folderId = null;
        dialog.OnPrimary = async () =>
        {
            try
            {
                Ui.ShowError(error, null);
                if ((name.Text ?? "").Trim().Length == 0) throw new InvalidOperationException("Enter a name for the folder.");
                var (opened, problem) = await VaultService.OpenShareFileAsync(path, password.Text ?? "");
                if (opened is null)
                {
                    throw new InvalidOperationException(problem == ShareFileError.WrongPassword
                        ? "That share password is incorrect."
                        : "That isn't a VaultKeeper share file, or it's damaged.");
                }
                try
                {
                    var config = await vault.JoinShareAsync(opened, path, password.Text!, readMode(), name.Text!.Trim(), null);
                    folderId = config.FolderId;
                }
                finally
                {
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(opened.Key);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Ui.ShowError(error, ex.Message);
                return false;
            }
        };
        dialog.Opened += (_, _) => password.Focus();
        await dialog.ShowAsync(owner);
        return folderId;
    }

    // ================================================================ status

    /// <summary>Returns true when sharing was stopped or settings changed.</summary>
    public static async Task<bool> ShowStatusAsync(Window owner, ShareConfig config, ShareCoordinator coordinator)
    {
        var vault = VaultService.Instance;
        var statusTitle = Ui.Text("", bold: true);
        var statusText = Ui.Para("");
        void Refresh()
        {
            var current = vault.GetShares().FirstOrDefault(s => s.ShareId == config.ShareId) ?? config;
            if (vault.ShareError(config.ShareId) is { } err)
            {
                statusTitle.Text = "Not synced";
                statusTitle.Foreground = Ui.WarningBrush;
                statusText.Text = err;
            }
            else
            {
                statusTitle.Text = "In step";
                statusTitle.Foreground = Ui.SuccessBrush;
                statusText.Text = current.LastSyncUtc is DateTimeOffset t
                    ? "Last synced " + t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + $", {current.Links.Count} shared entr{(current.Links.Count == 1 ? "y" : "ies")}."
                    : "Not synced yet.";
            }
        }
        Refresh();

        string path = config.FilePath;
        var pathText = new SelectableTextBlock { Text = path, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Dialog? dialog = null;
        var locate = Ui.Button("The file moved: choose it again…", async () =>
        {
            if (await PickShareFileAsync(dialog!) is { } p) { path = p; pathText.Text = p; }
        });
        var modes = new[] { ShareMode.TwoWay, ShareMode.SendOnly, ShareMode.ReceiveOnly };
        var modeControl = ModeChoice(modes, config.Mode, "statusmode", out var readMode);
        var pw = new TextBox { Text = new string('•', 16), IsReadOnly = true, FontFamily = Ui.Mono };
        var pwButtons = Ui.Row(6,
            Ui.Button("Show", () => pw.Text = config.Password),
            Ui.Button("Copy", () => SecureClipboard.CopySecretAsync(owner, config.Password)));
        pwButtons.Margin = new Avalonia.Thickness(6, 0, 0, 0);
        var pwRow = new DockPanel();
        DockPanel.SetDock(pwButtons, Dock.Right);
        pwRow.Children.Add(pwButtons);
        pwRow.Children.Add(pw);

        var panel = Ui.Stack(12,
            Ui.Card(Ui.Stack(2, statusTitle, statusText)),
            Ui.Text("Share file", bold: true),
            pathText,
            locate,
            Ui.Labeled("Changes", modeControl),
            Ui.Text("Share password", bold: true),
            pwRow,
            Ui.Muted("Stopping sharing keeps the folder and its entries in your vault and leaves the share file as it is."));
        dialog = new Dialog($"Shared folder \"{config.Name}\"", panel, primary: "Sync now", secondary: "Stop sharing", close: "Close", width: 560);

        bool changed = false;
        void SaveSettings()
        {
            var newMode = readMode();
            if (newMode != config.Mode || path != config.FilePath)
            {
                vault.UpdateShareSettings(config.ShareId, newMode, path);
                config.Mode = newMode;
                config.FilePath = path;
                changed = true;
            }
        }
        dialog.OnPrimary = async () =>
        {
            SaveSettings();
            statusTitle.Text = "Syncing…";
            statusText.Text = "";
            await coordinator.SyncNowAsync();
            Refresh();
            return false; // stay open to show the result
        };
        var result = await dialog.ShowAsync(owner);
        if (result == DialogResult.Secondary)
        {
            if (await Dialogs.ConfirmAsync(owner, $"Stop sharing \"{config.Name}\"?",
                    "This vault stops keeping the folder in step with the share file. Nothing is deleted.", "Stop sharing"))
            {
                vault.StopSharing(config.ShareId);
                return true;
            }
            return changed;
        }
        SaveSettings();
        return changed;
    }

    // ================================================================ send once

    public static async Task<string?> ShowSendAsync(Window owner, IReadOnlyList<VaultEntry> entries)
    {
        if (entries.Count == 0) return null;
        var label = entries.Count == 1 ? $"\"{entries[0].Title}\"" : $"{entries.Count} entries";
        var password = Ui.Box(text: ShareFile.NewPassword());
        var error = Ui.Error();
        var panel = Ui.Stack(12,
            Ui.Para($"Saves {label} to an encrypted file you can send by email, chat or USB stick. The other person opens it in " +
                    "VaultKeeper with ⋯ → Import → VaultKeeper share file and this password. Old passwords and the log aren't included."),
            Ui.Labeled("Password for the file", PasswordRow(password, owner, allowGenerate: true)),
            Ui.Muted("Send the password a different way than the file, for example the file by email and the password by text message."),
            error);
        Dialog? dialog = null;
        dialog = new Dialog($"Send {label} securely", panel, primary: "Save file…", width: 540);
        string? saved = null;
        dialog.OnPrimary = async () =>
        {
            try
            {
                Ui.ShowError(error, null);
                var pw = (password.Text ?? "").Trim();
                if (pw.Length < ShareFile.PasswordMinLength)
                    throw new InvalidOperationException($"The password needs at least {ShareFile.PasswordMinLength} characters.");
                var suggested = SafeFileName(entries.Count == 1 ? entries[0].Title : "VaultKeeper entries");
                var path = await PickSaveAsync(dialog!, suggested);
                if (path is null) return false;
                await VaultService.SendEntriesAsync(entries, path, pw);
                saved = path;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Ui.ShowError(error, ex.Message);
                return false;
            }
        };
        await dialog.ShowAsync(owner);
        return saved is null ? null : $"Saved {Path.GetFileName(saved)}. Remember to send the password separately.";
    }

    // ================================================================ import

    /// <summary>Asks for the password of a share file until it opens or the user cancels.</summary>
    public static async Task<ImportResult?> OpenForImportAsync(Window owner, string path)
    {
        string? problem = null;
        while (true)
        {
            var box = Ui.Secret();
            var error = Ui.Error();
            Ui.ShowError(error, problem);
            var dialog = new Dialog("Open share file", Ui.Stack(12,
                Ui.Para($"Enter the password for \"{Path.GetFileName(path)}\"."),
                Ui.Labeled("Password", box),
                error), primary: "Open");
            dialog.Opened += (_, _) => box.Focus();
            if (await dialog.ShowAsync(owner) != DialogResult.Primary) return null;
            var (opened, openError) = await VaultService.OpenShareFileAsync(path, box.Text ?? "");
            if (opened is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(opened.Key);
                return VaultService.ToImportResult(opened.Payload);
            }
            if (openError == ShareFileError.NotAShareFile) throw new ImportException("That isn't a VaultKeeper share file, or it's damaged.");
            problem = "That password is incorrect.";
        }
    }
}
