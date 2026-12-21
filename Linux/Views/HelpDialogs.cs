using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Helpers;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

public static class HelpDialogs
{
    public static async Task ShowAboutAsync(Window owner)
    {
        var panel = Ui.Stack(10);
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://vaultkeeper/Assets/icon-128.png"));
            panel.Children.Add(new Image { Source = new Bitmap(stream), Width = 64, Height = 64, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left });
        }
        catch { /* no icon */ }
        panel.Children.Add(Ui.Text("VaultKeeper " + AppInfo.Label + " for Linux", 16, bold: true));
        panel.Children.Add(Ui.Para("A password manager that keeps your vault on your own computer, encrypted with AES-256. " +
                                   "Vaults, cloud sync and shared folders work the same on Windows and Linux."));
        panel.Children.Add(Ui.Muted("Free software under the GNU GPL (version 2 or later). Uses KeePassLib (GPL), Avalonia (MIT), " +
                                    "SQLite (public domain), the Yubico .NET SDK (Apache-2.0) and the EFF word list (CC BY 3.0 US)."));
        panel.Children.Add(Ui.Link("Website and source code", () => Desktop.Open(AppInfo.RepoUrl)));
        panel.Children.Add(Ui.Link("User guide", () => Desktop.Open(AppInfo.RepoUrl + "/blob/main/docs/USER_GUIDE.md")));
        panel.Children.Add(Ui.Link("Release notes", () => Desktop.Open(AppInfo.ReleasesUrl)));
        await new Dialog("About VaultKeeper", panel, primary: null, close: "Close").ShowAsync(owner);
    }

    public static async Task ShowUpdatesAsync(Window owner)
    {
        var status = Ui.Para("Checking for updates…");
        var dialog = new Dialog("Check for updates", status, primary: "Open releases page", close: "Close");
        dialog.PrimaryButton.IsVisible = false;
        dialog.OnPrimary = () => { Desktop.Open(AppInfo.ReleasesUrl); return Task.FromResult(true); };
        dialog.Opened += async (_, _) =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var latest = await UpdateService.GetLatestReleaseAsync(cts.Token);
                if (latest is null)
                {
                    status.Text = "Couldn't find any releases.";
                }
                else if (UpdateService.IsNewerThanRunning(latest))
                {
                    status.Text = $"VaultKeeper {latest.Tag} is available (you have {AppInfo.Label}). On Arch, update the " +
                                  "vaultkeeper package (for example with your AUR helper), or download it from the releases page.";
                    dialog.PrimaryButton.IsVisible = true;
                }
                else
                {
                    status.Text = $"You have the latest version ({AppInfo.Label}).";
                }
            }
            catch (Exception ex)
            {
                status.Text = "Couldn't check for updates: " + ex.Message;
                dialog.PrimaryButton.IsVisible = true;
            }
        };
        await dialog.ShowAsync(owner);
    }

    public static async Task ShowErrorAsync(Window owner, string? logPath)
    {
        var panel = Ui.Stack(12,
            Ui.Para("Something went wrong, but your vault is safe: changes you already saved are kept. If what you were doing didn't finish, try it again."),
            Ui.Para(logPath is null
                ? "VaultKeeper couldn't write a log of the problem."
                : "The details were saved to a log file. It contains the error and where it happened in VaultKeeper's code, " +
                  "not your passwords or entries. Attaching it to a problem report helps get it fixed."));
        var dialog = new Dialog("Something went wrong", panel, primary: logPath is null ? null : "Show log file",
                                secondary: "Report a problem", close: "Continue");
        await HandleReportChoiceAsync(await dialog.ShowAsync(owner), logPath);
    }

    /// <summary>After starting: tells the user once if VaultKeeper closed because of a crash last time.</summary>
    public static async Task ShowPreviousCrashAsync(Window owner)
    {
        var crashes = CrashLog.UnseenCrashes();
        if (crashes.Count == 0) return;
        var newest = crashes[^1];
        CrashLog.MarkSeen(newest);
        var dialog = new Dialog("VaultKeeper closed unexpectedly",
            Ui.Para("Last time, VaultKeeper closed because of an error. Your vault is safe. A log of the error " +
                    "(no passwords or entries in it) was saved; attaching it to a problem report helps get it fixed."),
            primary: "Show log file", secondary: "Report a problem", close: "Not now");
        await HandleReportChoiceAsync(await dialog.ShowAsync(owner), newest);
    }

    private static Task HandleReportChoiceAsync(DialogResult result, string? logPath)
    {
        if (result == DialogResult.Primary && logPath is not null) Desktop.Open(Path.GetDirectoryName(logPath)!);
        else if (result == DialogResult.Secondary)
        {
            if (logPath is not null) Desktop.Open(Path.GetDirectoryName(logPath)!);
            var title = Uri.EscapeDataString($"Error in VaultKeeper {AppInfo.Label} (Linux)");
            Desktop.Open($"{AppInfo.IssuesUrl}/new?title={title}");
        }
        return Task.CompletedTask;
    }
}
