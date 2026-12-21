using Avalonia.Controls;
using Avalonia.Layout;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

public sealed record SyncSetupInput(CloudLocation Location, string Passphrase);

/// <summary>Cloud sync: first-time warning, setup/join, and status.</summary>
public static class SyncDialogs
{
    private static readonly CloudLocation ChooseFolderItem = new("Choose another folder…", "");

    /// <summary>Shown before the first connection to cloud storage on this computer.</summary>
    public static async Task<bool> ShowFirstTimeWarningAsync(Window owner)
    {
        var vault = VaultService.Instance;
        if (vault.SyncWarningAcknowledged) return true;

        var panel = Ui.Stack(12,
            Ui.Para("Cloud sync keeps an encrypted copy of your vault in a folder that your cloud storage app syncs " +
                    "(Dropbox, Nextcloud, OneDrive, Google Drive through Insync or rclone, Syncthing...), so you can use it on more than one computer, " +
                    "including Windows PCs."),
            Ui.Card(Ui.Stack(4,
                Ui.Text("Turn on two-step verification (2FA) first", bold: true),
                Ui.Para("Anyone who can sign in to your cloud account can download the vault file and try to guess your " +
                        "sync passphrase offline. Two-step verification on that account is your best protection."))),
            Ui.Text("Set up 2FA for your account:", bold: true));
        foreach (var (name, url) in CloudProviders.TwoFactorPages)
            panel.Children.Add(Ui.Link(name, () => Desktop.Open(url)));
        panel.Children.Add(Ui.Para(
            "Also keep in mind:\n" +
            "•  The cloud copy is locked with a sync passphrase. Use a long one " +
            $"({VaultService.SyncPassphraseMinLength}+ characters) that you don't use anywhere else.\n" +
            "•  If you forget the sync passphrase, the cloud copy can't be opened on a new computer.\n" +
            "•  If two computers change the same entry before they sync, the most recent change is kept."));
        var check = new CheckBox { Content = new TextBlock { Text = "I understand the risks, and I've secured my cloud storage account (2FA recommended).", TextWrapping = Avalonia.Media.TextWrapping.Wrap } };
        panel.Children.Add(check);

        var dialog = new Dialog("Before you connect cloud storage", panel, primary: "Continue", width: 540);
        dialog.PrimaryButton.IsEnabled = false;
        check.IsCheckedChanged += (_, _) => dialog.PrimaryButton.IsEnabled = check.IsChecked == true;
        if (await dialog.ShowAsync(owner) != DialogResult.Primary) return false;
        vault.SyncWarningAcknowledged = true;
        return true;
    }

    /// <summary>Pick a cloud folder and enter the sync passphrase.</summary>
    public static async Task<SyncSetupInput?> ShowSetupAsync(Window owner, bool joining, Func<SyncSetupInput, Task<string?>> validate)
    {
        var locations = CloudProviders.Detect();
        var items = new List<CloudLocation>(locations) { ChooseFolderItem };
        var combo = new ComboBox { ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
        var pathText = Ui.Muted("");
        var pass = Ui.Secret();
        var confirm = Ui.Secret();
        var error = Ui.Error();

        var panel = Ui.Stack(12,
            Ui.Para(joining
                ? "Choose the folder where your vault is synced, then enter the sync passphrase you chose on your other computer."
                : "Choose where to keep the synced copy: a folder that your cloud storage app keeps in sync."));
        if (locations.Count == 0)
            panel.Children.Add(Ui.Muted("No cloud storage folders were found in your home folder. Choose the synced folder yourself."));
        panel.Children.Add(Ui.Labeled("Cloud storage", combo));
        panel.Children.Add(pathText);
        panel.Children.Add(Ui.Labeled(joining ? "Sync passphrase" : $"Sync passphrase ({VaultService.SyncPassphraseMinLength}+ characters)", pass));
        if (!joining)
        {
            panel.Children.Add(Ui.Labeled("Confirm sync passphrase", confirm));
            panel.Children.Add(Ui.Muted("You'll enter this passphrase once on each other computer you connect. It isn't your PIN, and it can't be recovered."));
        }
        panel.Children.Add(error);

        var dialog = new Dialog(joining ? "Open your synced vault" : "Turn on cloud sync", panel,
                                primary: joining ? "Continue" : "Turn on sync", width: 540);
        CloudLocation? selected = null;
        void UpdateState()
        {
            pathText.Text = selected is null ? "" : "Vault file: " + VaultService.CloudFilePath(selected.FolderPath);
            dialog.PrimaryButton.IsEnabled = selected is not null && (pass.Text ?? "").Length > 0;
        }

        bool picking = false;
        combo.SelectionChanged += async (_, _) =>
        {
            if (picking) return;
            if (ReferenceEquals(combo.SelectedItem, ChooseFolderItem))
            {
                picking = true;
                var folder = await Dialogs.PickFolderAsync(dialog, "Choose the synced folder");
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
        pass.TextChanged += (_, _) => UpdateState();
        if (locations.Count > 0) combo.SelectedIndex = 0;
        UpdateState();

        SyncSetupInput? accepted = null;
        dialog.OnPrimary = async () =>
        {
            string? problem = null;
            var passphrase = pass.Text ?? "";
            if (selected is null) problem = "Choose a cloud storage folder.";
            else if (!joining && passphrase.Length < VaultService.SyncPassphraseMinLength)
                problem = $"Use at least {VaultService.SyncPassphraseMinLength} characters for the sync passphrase.";
            else if (!joining && passphrase != confirm.Text)
                problem = "The two passphrases don't match.";
            if (problem is null)
            {
                var input = new SyncSetupInput(selected!, passphrase);
                Ui.ShowError(error, "Checking…");
                problem = await validate(input);
                if (problem is null) accepted = input;
            }
            Ui.ShowError(error, problem);
            return problem is null;
        };
        return await dialog.ShowAsync(owner) == DialogResult.Primary ? accepted : null;
    }

    /// <summary>Status for a vault that already syncs: sync now, or turn sync off.</summary>
    public static async Task ShowStatusAsync(Window owner, SyncCoordinator sync, Action onSyncTurnedOff)
    {
        var vault = VaultService.Instance;
        var status = Ui.Para("");
        var problem = Ui.Error();
        void Refresh()
        {
            var last = vault.LastSyncUtc is DateTimeOffset t ? Formatting.LocalTime(t) : "never";
            status.Text = $"Provider: {vault.SyncProvider}\nFile: {vault.CurrentCloudFilePath}\nLast synced: {last}";
            Ui.ShowError(problem, sync.LastError is null ? null : "Last sync failed: " + sync.LastError);
        }
        Refresh();
        var panel = Ui.Stack(10, status, problem,
            Ui.Muted("VaultKeeper syncs when you unlock, a few seconds after each change, when another device uploads changes, and when it locks."));
        var dialog = new Dialog("Cloud sync", panel, primary: "Sync now", secondary: "Turn off sync", close: "Close", width: 540);
        dialog.OnPrimary = async () =>
        {
            status.Text = "Syncing…";
            await sync.SyncNowAsync();
            Refresh();
            return false; // stay open to show the result
        };
        if (await dialog.ShowAsync(owner) == DialogResult.Secondary)
        {
            if (await Dialogs.ConfirmAsync(owner, "Turn off cloud sync on this computer?",
                    "Your vault stays on this computer and keeps working. The copy in cloud storage is left in place; your other " +
                    "computers can keep using it. You can delete it from your cloud storage yourself if you no longer need it.",
                    "Turn off"))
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
            ? "No synced vault was found there. On your other computer, turn on cloud sync first (⋯ → Cloud sync) and let it finish uploading."
            : "There's a file in that folder that isn't a VaultKeeper vault. Choose another folder.",
        SyncSetupStatus.FolderUnavailable =>
            "That folder isn't available. Make sure your cloud storage app is running and signed in.",
        _ => "Something went wrong.",
    };
}
