using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Services;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

public sealed record SyncSetupInput(CloudLocation Location, string Passphrase);

/// <summary>The dialogs for cloud sync: first-time warning, setup/join, and status.</summary>
public static class SyncDialogs
{
    private static readonly CloudLocation ChooseFolderItem = new("Choose another folder…", "");

    /// <summary>
    /// Shown before the first connection to cloud storage on this PC. Returns true once the user has
    /// read it and ticked the box; it isn't shown again after that.
    /// </summary>
    public static async Task<bool> ShowFirstTimeWarningAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;
        if (vault.SyncWarningAcknowledged) return true;

        var panel = new StackPanel { Spacing = 12, MaxWidth = 520 };
        panel.Children.Add(Paragraph(
            "Cloud sync keeps an encrypted copy of your vault in your cloud storage (Google Drive, OneDrive, Dropbox, " +
            "iCloud Drive or Box) so you can use it on more than one PC."));
        panel.Children.Add(new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Warning,
            Title = "Turn on two-step verification (2FA) first",
            Message = "Anyone who can sign in to your cloud account can download the vault file and try to guess your " +
                      "sync passphrase offline. Two-step verification on that account is your best protection, so we " +
                      "strongly recommend turning it on before you continue.",
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Set up 2FA for your account:",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        foreach (var (name, url) in CloudProviders.TwoFactorPages)
        {
            panel.Children.Add(new HyperlinkButton { Content = name, NavigateUri = new Uri(url), Padding = new Thickness(0) });
        }
        panel.Children.Add(Paragraph("For Box or another provider, look for two-step or two-factor verification in your account's security settings."));
        panel.Children.Add(Paragraph(
            "Also keep in mind:\n" +
            "•  The cloud copy is locked with a sync passphrase instead of your Windows account. Use a long one " +
            $"({VaultService.SyncPassphraseMinLength}+ characters) that you don't use anywhere else.\n" +
            "•  If you forget the sync passphrase, the cloud copy can't be opened on a new PC.\n" +
            "•  If two PCs change the same entry before they sync, the most recent change is kept."));

        var check = new CheckBox
        {
            Content = new TextBlock
            {
                Text = "I understand the risks, and I've secured my cloud storage account (2FA recommended).",
                TextWrapping = TextWrapping.Wrap,
            },
        };
        panel.Children.Add(check);

        var dialog = new ContentDialog
        {
            Title = "Before you connect cloud storage",
            Content = new ScrollViewer { Content = panel, MaxHeight = 540, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
            XamlRoot = root,
        };
        check.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
        check.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        vault.SyncWarningAcknowledged = true;
        return true;
    }

    /// <summary>
    /// Pick a cloud folder and enter the sync passphrase. <paramref name="validate"/> runs when the user
    /// presses the main button and returns an error message, or null to close the dialog.
    /// </summary>
    public static async Task<SyncSetupInput?> ShowSetupAsync(XamlRoot root, bool joining,
                                                             Func<SyncSetupInput, Task<string?>> validate)
    {
        var locations = CloudProviders.Detect();
        var items = new List<CloudLocation>(locations) { ChooseFolderItem };

        var panel = new StackPanel { Spacing = 12, MinWidth = 440, MaxWidth = 520 };
        panel.Children.Add(Paragraph(joining
            ? "Choose the cloud storage where your vault is synced, then enter the sync passphrase you chose on your other PC."
            : "Choose where to keep the synced copy. Your cloud storage app (Google Drive for desktop, OneDrive, Dropbox, " +
              "iCloud for Windows or Box Drive) must be installed and signed in on this PC."));

        if (locations.Count == 0)
        {
            panel.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Informational,
                Title = "No cloud storage apps found",
                Message = "Install and sign in to Google Drive for desktop, OneDrive, Dropbox, iCloud for Windows or Box Drive, " +
                          "or choose a synced folder yourself.",
            });
        }

        var combo = new ComboBox { Header = "Cloud storage", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = items };
        var pathText = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };
        var passBox = new PasswordBox { Header = joining ? "Sync passphrase" : $"Sync passphrase ({VaultService.SyncPassphraseMinLength}+ characters)" };
        var confirmBox = new PasswordBox { Header = "Confirm sync passphrase", Visibility = joining ? Visibility.Collapsed : Visibility.Visible };
        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(ColorUtil.Parse("#C42B1C")),
        };
        panel.Children.Add(combo);
        panel.Children.Add(pathText);
        panel.Children.Add(passBox);
        panel.Children.Add(confirmBox);
        if (!joining)
        {
            panel.Children.Add(Paragraph(
                "You'll enter this passphrase once on each other PC you connect. It isn't your PIN, and it can't be recovered."));
        }
        panel.Children.Add(error);

        CloudLocation? selected = null;
        var dialog = new ContentDialog
        {
            Title = joining ? "Open your synced vault" : "Turn on cloud sync",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = joining ? "Continue" : "Turn on sync",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = root,
        };

        void UpdateState()
        {
            pathText.Text = selected is null ? "" : "Vault file: " + VaultService.CloudFilePath(selected.FolderPath);
            dialog.IsPrimaryButtonEnabled = selected is not null && passBox.Password.Length > 0;
        }

        bool picking = false;
        combo.SelectionChanged += async (_, _) =>
        {
            if (picking) return;
            if (ReferenceEquals(combo.SelectedItem, ChooseFolderItem))
            {
                picking = true;
                var folder = await PickFolderAsync();
                if (folder is not null)
                {
                    var custom = new CloudLocation("Folder", folder);
                    items.Insert(items.Count - 1, custom);
                    combo.ItemsSource = null;
                    combo.ItemsSource = items;
                    combo.SelectedItem = custom;
                    selected = custom;
                }
                else
                {
                    combo.SelectedItem = selected;
                }
                picking = false;
            }
            else
            {
                selected = combo.SelectedItem as CloudLocation;
            }
            UpdateState();
        };
        passBox.PasswordChanged += (_, _) => UpdateState();
        if (locations.Count > 0) combo.SelectedIndex = 0;

        SyncSetupInput? accepted = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                string? problem = null;
                if (selected is null) problem = "Choose a cloud storage folder.";
                else if (!joining && passBox.Password.Length < VaultService.SyncPassphraseMinLength)
                    problem = $"Use at least {VaultService.SyncPassphraseMinLength} characters for the sync passphrase.";
                else if (!joining && passBox.Password != confirmBox.Password)
                    problem = "The two passphrases don't match.";

                if (problem is null)
                {
                    var input = new SyncSetupInput(selected!, passBox.Password);
                    dialog.IsPrimaryButtonEnabled = false;
                    error.Text = "Checking…";
                    error.Visibility = Visibility.Visible;
                    problem = await validate(input);
                    dialog.IsPrimaryButtonEnabled = true;
                    if (problem is null) accepted = input;
                }

                if (problem is not null)
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? accepted : null;
    }

    /// <summary>Status for a vault that already syncs: sync now, or turn sync off.</summary>
    public static async Task ShowStatusAsync(XamlRoot root, SyncCoordinator sync, Action onSyncTurnedOff)
    {
        var vault = VaultService.Instance;
        var panel = new StackPanel { Spacing = 10, MinWidth = 420, MaxWidth = 520 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var problem = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error, Title = "Last sync failed" };

        void Refresh()
        {
            var last = vault.LastSyncUtc is DateTimeOffset t ? Formatting.LocalTime(t) : "never";
            status.Text = $"Provider: {vault.SyncProvider}\nFile: {vault.CurrentCloudFilePath}\nLast synced: {last}";
            problem.Message = sync.LastError ?? "";
            problem.IsOpen = sync.LastError is not null;
        }

        panel.Children.Add(status);
        panel.Children.Add(problem);
        panel.Children.Add(Paragraph(
            "VaultKeeper syncs when you unlock, a few seconds after each change, when another device uploads changes, and when it locks."));
        Refresh();

        var dialog = new ContentDialog
        {
            Title = "Cloud sync",
            Content = panel,
            PrimaryButtonText = "Sync now",
            SecondaryButtonText = "Turn off sync",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = true; // keep the dialog open to show the result
                dialog.IsPrimaryButtonEnabled = false;
                status.Text = "Syncing…";
                await sync.SyncNowAsync();
                dialog.IsPrimaryButtonEnabled = true;
                Refresh();
            }
            finally
            {
                deferral.Complete();
            }
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Secondary)
        {
            var confirm = new ContentDialog
            {
                Title = "Turn off cloud sync on this PC?",
                Content = "Your vault stays on this PC and keeps working. The copy in cloud storage is left in place; your other " +
                          "PCs can keep using it. You can delete it from your cloud storage yourself if you no longer need it.",
                PrimaryButtonText = "Turn off",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary)
            {
                vault.DisableSync();
                sync.OnSyncSettingsChanged();
                onSyncTurnedOff();
            }
        }
    }

    public static string? Describe(SyncSetupStatus status, bool joining) => status switch
    {
        SyncSetupStatus.Ok => null,
        SyncSetupStatus.WrongPassphrase => joining
            ? "That sync passphrase is incorrect."
            : "This vault is already synced there with a different passphrase. Enter the sync passphrase you chose before.",
        SyncSetupStatus.DifferentVault =>
            "That folder already holds a different VaultKeeper vault. Choose another folder, or remove the old vault file first.",
        SyncSetupStatus.NotAVault => joining
            ? "No synced vault was found there. On your other PC, turn on cloud sync first (⋯ → Cloud sync) and let it finish uploading."
            : "There's a file in that folder that isn't a VaultKeeper vault. Choose another folder.",
        SyncSetupStatus.FolderUnavailable =>
            "That folder isn't available. Make sure your cloud storage app is running and signed in.",
        _ => "Something went wrong.",
    };

    private static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
