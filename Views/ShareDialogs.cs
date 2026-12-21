using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;
using VaultKeeper.Services;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

/// <summary>Sharing a folder, joining a shared folder, its status, and sending entries once.</summary>
public static class ShareDialogs
{
    private static nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!);
    private static Style Caption => (Style)Application.Current.Resources["CaptionTextBlockStyle"];
    private static TextBlock Paragraph(string text, bool small = false)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (small) { t.Style = Caption; t.Opacity = 0.75; }
        return t;
    }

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
        return Path.Combine(root, "VaultKeeper Shares");
    }

    private static async Task<string?> PickSaveAsync(string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add("VaultKeeper share file", new List<string> { ShareFile.Extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    public static async Task<string?> PickShareFileAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(ShareFile.Extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private static string ModeText(ShareMode mode) => mode switch
    {
        ShareMode.TwoWay => "Two-way: everyone with the file and password can add, change and delete",
        ShareMode.SendOnly => "Send only: others get a copy; changes they make aren't brought back here",
        _ => "Receive only: you get the shared entries; your changes to them aren't shared",
    };

    private static Panel PasswordRow(TextBox box, XamlRoot root, bool allowGenerate)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        box.Width = 300;
        row.Children.Add(box);
        if (allowGenerate)
        {
            var gen = new Button { Content = "New" };
            ToolTipService.SetToolTip(gen, "Make a new random share password");
            gen.Click += (_, _) => box.Text = ShareFile.NewPassword();
            row.Children.Add(gen);
        }
        var copy = new Button { Content = "Copy" };
        copy.Click += (_, _) => ClipboardService.CopySecret(box.Text, root.Content.DispatcherQueue);
        row.Children.Add(copy);
        return row;
    }

    // ================================================================ share a folder

    /// <summary>Returns a message for a toast when the folder was shared.</summary>
    public static async Task<string?> ShowShareFolderAsync(XamlRoot root, string folderId, string folderName)
    {
        var vault = VaultService.Instance;
        if (vault.CannotShareReason(folderId) is { } reason)
        {
            await new ContentDialog { Title = "Can't share this folder", Content = Paragraph(reason), CloseButtonText = "OK", XamlRoot = root }.ShowAsync();
            return null;
        }

        string path = Path.Combine(DefaultShareFolder(), SafeFileName(folderName) + ShareFile.Extension);
        var panel = new StackPanel { Spacing = 12, MaxWidth = 540 };
        panel.Children.Add(Paragraph(
            "VaultKeeper keeps this folder in an encrypted share file. Put the file somewhere the other people can reach, " +
            "such as a shared OneDrive, Dropbox or Google Drive folder, or a network drive. They open it in VaultKeeper " +
            "with ⋯ → Join a shared folder, using the share password."));

        panel.Children.Add(new TextBlock { Text = "Share file", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var pathText = new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var choose = new Button { Content = "Choose location…" };
        choose.Click += async (_, _) =>
        {
            if (await PickSaveAsync(SafeFileName(folderName)) is { } picked) { path = picked; pathText.Text = picked; }
        };
        panel.Children.Add(pathText);
        panel.Children.Add(choose);

        var mode = new RadioButtons { Header = "Who can change it" };
        mode.Items.Add(ModeText(ShareMode.TwoWay));
        mode.Items.Add(ModeText(ShareMode.SendOnly));
        mode.SelectedIndex = 0;
        panel.Children.Add(mode);

        panel.Children.Add(new TextBlock { Text = "Share password", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var password = new TextBox { Text = ShareFile.NewPassword(), FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas") };
        panel.Children.Add(PasswordRow(password, root, allowGenerate: true));
        panel.Children.Add(Paragraph(
            $"At least {ShareFile.PasswordMinLength} characters. Send it to the others a different way than the file's location, " +
            "for example by text message. Anyone with the file and this password can read every entry in the folder.", small: true));

        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = $"Share \"{folderName}\"",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = "Share folder",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        ShareConfig? created = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                error.IsOpen = false;
                var pw = password.Text.Trim();
                if (pw.Length < ShareFile.PasswordMinLength)
                {
                    error.Message = $"The share password needs at least {ShareFile.PasswordMinLength} characters.";
                    error.IsOpen = true;
                    args.Cancel = true;
                    return;
                }
                dialog.IsPrimaryButtonEnabled = false;
                created = await vault.CreateShareAsync(folderId, path, pw, mode.SelectedIndex == 1 ? ShareMode.SendOnly : ShareMode.TwoWay);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                error.Message = ex.Message;
                error.IsOpen = true;
                args.Cancel = true;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
        return created is null ? null : $"\"{folderName}\" is shared. Give the others the share file and password.";
    }

    // ================================================================ join

    /// <summary>Returns the new folder's id when joined.</summary>
    public static async Task<string?> ShowJoinAsync(XamlRoot root)
    {
        var path = await PickShareFileAsync();
        if (path is null) return null;
        var vault = VaultService.Instance;

        var panel = new StackPanel { Spacing = 12, MaxWidth = 520 };
        panel.Children.Add(Paragraph($"Join the shared folder in \"{Path.GetFileName(path)}\"."));
        var password = new PasswordBox { Header = "Share password", Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(password);
        var name = new TextBox { Header = "Folder name in your vault", Text = Path.GetFileNameWithoutExtension(path), MaxLength = 80, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(name);
        var mode = new RadioButtons { Header = "Changes" };
        mode.Items.Add(ModeText(ShareMode.TwoWay));
        mode.Items.Add(ModeText(ShareMode.ReceiveOnly));
        mode.SelectedIndex = 0;
        panel.Children.Add(mode);
        panel.Children.Add(Paragraph("The file stays where it is and VaultKeeper keeps the folder in step with it while your vault is unlocked.", small: true));
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = "Join a shared folder",
            Content = panel,
            PrimaryButtonText = "Join",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        string? folderId = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            try
            {
                error.IsOpen = false;
                if (name.Text.Trim().Length == 0) throw new InvalidOperationException("Enter a name for the folder.");
                var (opened, problem) = await VaultService.OpenShareFileAsync(path, password.Password);
                if (opened is null)
                {
                    throw new InvalidOperationException(problem == ShareFileError.WrongPassword
                        ? "That share password is incorrect."
                        : "That isn't a VaultKeeper share file, or it's damaged.");
                }
                try
                {
                    var config = await vault.JoinShareAsync(opened, path, password.Password, mode.SelectedIndex == 1 ? ShareMode.ReceiveOnly : ShareMode.TwoWay,
                                                            name.Text.Trim(), null);
                    folderId = config.FolderId;
                }
                finally
                {
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(opened.Key);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                error.Message = ex.Message;
                error.IsOpen = true;
                args.Cancel = true;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
        return folderId;
    }

    // ================================================================ status

    /// <summary>Returns true when sharing was stopped or settings changed.</summary>
    public static async Task<bool> ShowStatusAsync(XamlRoot root, ShareConfig config, ShareCoordinator coordinator)
    {
        var vault = VaultService.Instance;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 540 };
        var status = new InfoBar { IsClosable = false, IsOpen = true };
        void Refresh()
        {
            var current = vault.GetShares().FirstOrDefault(s => s.ShareId == config.ShareId) ?? config;
            if (vault.ShareError(config.ShareId) is { } err)
            {
                status.Severity = InfoBarSeverity.Warning;
                status.Title = "Not synced";
                status.Message = err;
            }
            else
            {
                status.Severity = InfoBarSeverity.Success;
                status.Title = "In step";
                status.Message = current.LastSyncUtc is DateTimeOffset t
                    ? "Last synced " + t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + $", {current.Links.Count} shared entr{(current.Links.Count == 1 ? "y" : "ies")}."
                    : "Not synced yet.";
            }
        }
        Refresh();
        panel.Children.Add(status);

        panel.Children.Add(new TextBlock { Text = "Share file", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        string path = config.FilePath;
        var pathText = new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        panel.Children.Add(pathText);
        var locate = new Button { Content = "The file moved: choose it again…" };
        locate.Click += async (_, _) => { if (await PickShareFileAsync() is { } p) { path = p; pathText.Text = p; } };
        panel.Children.Add(locate);

        var mode = new ComboBox { Header = "Changes", MinWidth = 420 };
        var modes = new[] { ShareMode.TwoWay, ShareMode.SendOnly, ShareMode.ReceiveOnly };
        foreach (var m in modes) mode.Items.Add(ModeText(m));
        mode.SelectedIndex = Array.IndexOf(modes, config.Mode);
        panel.Children.Add(mode);

        panel.Children.Add(new TextBlock { Text = "Share password", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var pw = new TextBox { Text = new string('•', 16), IsReadOnly = true, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas") };
        var showPw = new Button { Content = "Show" };
        showPw.Click += (_, _) => pw.Text = config.Password;
        var copyPw = new Button { Content = "Copy" };
        copyPw.Click += (_, _) => ClipboardService.CopySecret(config.Password, root.Content.DispatcherQueue);
        var pwRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        pw.Width = 300;
        pwRow.Children.Add(pw);
        pwRow.Children.Add(showPw);
        pwRow.Children.Add(copyPw);
        panel.Children.Add(pwRow);
        panel.Children.Add(Paragraph("Stopping sharing keeps the folder and its entries in your vault and leaves the share file as it is.", small: true));

        var dialog = new ContentDialog
        {
            Title = $"Shared folder \"{config.Name}\"",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = "Sync now",
            SecondaryButtonText = "Stop sharing",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        bool changed = false;
        void SaveSettings()
        {
            var newMode = modes[Math.Max(0, mode.SelectedIndex)];
            if (newMode != config.Mode || path != config.FilePath)
            {
                vault.UpdateShareSettings(config.ShareId, newMode, path);
                config.Mode = newMode;
                config.FilePath = path;
                changed = true;
            }
        }
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            args.Cancel = true; // stay open to show the result
            SaveSettings();
            status.Title = "Syncing…";
            status.Message = "";
            await coordinator.SyncNowAsync();
            Refresh();
            deferral.Complete();
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary)
        {
            var confirm = new ContentDialog
            {
                Title = $"Stop sharing \"{config.Name}\"?",
                Content = Paragraph("This vault stops keeping the folder in step with the share file. Nothing is deleted."),
                PrimaryButtonText = "Stop sharing",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary)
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

    public static async Task<string?> ShowSendAsync(XamlRoot root, IReadOnlyList<VaultEntry> entries)
    {
        if (entries.Count == 0) return null;
        var label = entries.Count == 1 ? $"\"{entries[0].Title}\"" : $"{entries.Count} entries";
        var panel = new StackPanel { Spacing = 12, MaxWidth = 520 };
        panel.Children.Add(Paragraph(
            $"Saves {label} to an encrypted file you can send by email, chat or USB stick. The other person opens it in " +
            "VaultKeeper with ⋯ → Import → VaultKeeper share file and this password. Old passwords and the log aren't included."));
        var password = new TextBox { Text = ShareFile.NewPassword(), FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), Header = "Password for the file" };
        panel.Children.Add(PasswordRow(password, root, allowGenerate: true));
        panel.Children.Add(Paragraph("Send the password a different way than the file, for example the file by email and the password by text message.", small: true));
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = $"Send {label} securely",
            Content = panel,
            PrimaryButtonText = "Save file…",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        string? saved = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                error.IsOpen = false;
                var pw = password.Text.Trim();
                if (pw.Length < ShareFile.PasswordMinLength)
                    throw new InvalidOperationException($"The password needs at least {ShareFile.PasswordMinLength} characters.");
                var suggested = SafeFileName(entries.Count == 1 ? entries[0].Title : "VaultKeeper entries");
                var path = await PickSaveAsync(suggested);
                if (path is null) { args.Cancel = true; return; }
                await VaultService.SendEntriesAsync(entries, path, pw);
                saved = path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                error.Message = ex.Message;
                error.IsOpen = true;
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
        return saved is null ? null : $"Saved {Path.GetFileName(saved)}. Remember to send the password separately.";
    }

    // ================================================================ import

    /// <summary>Asks for the password of a share file until it opens or the user cancels.</summary>
    public static async Task<ImportResult?> OpenForImportAsync(XamlRoot root, string path)
    {
        string? problem = null;
        while (true)
        {
            var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
            panel.Children.Add(Paragraph($"Enter the password for \"{Path.GetFileName(path)}\"."));
            var box = new PasswordBox { Header = "Password" };
            panel.Children.Add(box);
            if (problem is not null) panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Error, IsOpen = true, IsClosable = false, Message = problem });
            var dialog = new ContentDialog
            {
                Title = "Open share file",
                Content = panel,
                PrimaryButtonText = "Open",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root,
            };
            dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
            var (opened, error) = await VaultService.OpenShareFileAsync(path, box.Password);
            if (opened is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(opened.Key);
                return VaultService.ToImportResult(opened.Payload);
            }
            if (error == ShareFileError.NotAShareFile) throw new ImportException("That isn't a VaultKeeper share file, or it's damaged.");
            problem = "That password is incorrect.";
        }
    }
}
