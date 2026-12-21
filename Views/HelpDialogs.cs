using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VaultKeeper.Helpers;
using VaultKeeper.Services;

namespace VaultKeeper.Views;

/// <summary>About and Check for updates.</summary>
public static class HelpDialogs
{
    public static async Task ShowAboutAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 14, MinWidth = 420, MaxWidth = 500 };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "icon-128.png");
        if (File.Exists(iconPath))
        {
            header.Children.Add(new Image { Source = new BitmapImage(new Uri(iconPath)), Width = 64, Height = 64 });
        }
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titles.Children.Add(new TextBlock { Text = "VaultKeeper", Style = Res("TitleTextBlockStyle") });
        titles.Children.Add(new TextBlock { Text = $"Version {AppInfo.Label}  ({AppInfo.FileVersion})", Opacity = 0.8 });
        header.Children.Add(titles);
        panel.Children.Add(header);

        panel.Children.Add(Paragraph("A local password manager for Windows: an encrypted vault on your PC, with optional cloud sync, " +
                                     "shared folders, badge + fingerprint unlock, auto-type, and auto-login, 2FA codes and passkeys " +
                                     "in Firefox, Chrome and Edge."));
        panel.Children.Add(Paragraph("Free and open source under the GNU GPL v3. Written in C# with WinUI 3 (Windows App SDK); " +
                                     "KeePass import and export use KeePassLib."));

        var details = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Style = Res("CaptionTextBlockStyle"),
            IsTextSelectionEnabled = true,
            Text = $".NET {Environment.Version}  ·  Windows {Environment.OSVersion.Version}  ·  {(Environment.Is64BitProcess ? "x64" : "x86")}\n" +
                   $"Vault folder: {VaultService.Instance.DataFolder}\n" +
                   $"App folder: {AppContext.BaseDirectory}",
        };
        panel.Children.Add(details);
        panel.Children.Add(new HyperlinkButton { Content = "VaultKeeper on GitHub", NavigateUri = new Uri(AppInfo.RepoUrl), Padding = new Thickness(0) });
        panel.Children.Add(new TextBlock { Text = "© 2026 WinCtrlAltDel", Opacity = 0.7, Style = Res("CaptionTextBlockStyle") });

        var dialog = new ContentDialog
        {
            Title = "About VaultKeeper",
            Content = panel,
            PrimaryButtonText = "Check for updates",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ShowUpdatesAsync(root);
        }
    }

    public static async Task ShowUpdatesAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 440, MaxWidth = 520 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Checking GitHub for a newer version…" };
        var ring = new ProgressRing { IsActive = true, Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
        var notes = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Opacity = 0.85 };
        var notesScroller = new ScrollViewer { Content = notes, MaxHeight = 260, Visibility = Visibility.Collapsed, Padding = new Thickness(0, 0, 12, 0) };
        var link = new HyperlinkButton { Content = "Open the release on GitHub", Padding = new Thickness(0), Visibility = Visibility.Collapsed };
        panel.Children.Add(status);
        panel.Children.Add(ring);
        panel.Children.Add(bar);
        panel.Children.Add(notesScroller);
        panel.Children.Add(link);
        panel.Children.Add(new TextBlock
        {
            Text = $"You have VaultKeeper {AppInfo.Label}.",
            Opacity = 0.7,
            Style = Res("CaptionTextBlockStyle"),
        });

        var dialog = new ContentDialog
        {
            Title = "Check for updates",
            Content = panel,
            PrimaryButtonText = "Download and install",
            IsPrimaryButtonEnabled = false,
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };

        using var cts = new CancellationTokenSource();
        ReleaseInfo? release = null;
        bool installing = false;

        dialog.Opened += async (_, _) =>
        {
            try
            {
                release = await UpdateService.GetLatestReleaseAsync(cts.Token);
                ring.IsActive = false;
                ring.Visibility = Visibility.Collapsed;
                if (release is null)
                {
                    status.Text = "No VaultKeeper releases with an installer were found on GitHub yet.";
                    return;
                }
                link.NavigateUri = new Uri(release.PageUrl);
                link.Visibility = Visibility.Visible;
                if (!UpdateService.IsNewerThanRunning(release))
                {
                    status.Text = $"You're up to date. The newest release on GitHub is {release.Tag}.";
                    return;
                }
                status.Text = $"{release.Name} is available{(release.Prerelease ? " (beta)" : "")}. " +
                              "Download and install it now? VaultKeeper locks, closes, updates and reopens. Your vault isn't touched.";
                notes.Text = string.IsNullOrWhiteSpace(release.Notes) ? "(No release notes.)" : release.Notes.Trim();
                notesScroller.Visibility = Visibility.Visible;
                dialog.IsPrimaryButtonEnabled = true;
            }
            catch (OperationCanceledException)
            {
                // dialog closed
            }
            catch (Exception ex)
            {
                ring.IsActive = false;
                ring.Visibility = Visibility.Collapsed;
                status.Text = ex is UpdateException ? ex.Message : "Couldn't check for updates: " + ex.Message;
            }
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (release is null) return;
            var deferral = args.GetDeferral();
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                status.Text = $"Downloading {release.InstallerName}…";
                bar.Value = 0;
                bar.Visibility = Visibility.Visible;
                notesScroller.Visibility = Visibility.Collapsed;
                var progress = new Progress<double>(v => bar.Value = v);
                var installer = await UpdateService.DownloadInstallerAsync(release, progress, cts.Token);

                status.Text = "Installing… VaultKeeper will close and reopen in a moment.";
                installing = true;
                UpdateService.StartInstaller(installer);
            }
            catch (OperationCanceledException)
            {
                args.Cancel = true;
            }
            catch (Exception ex)
            {
                status.Text = ex is UpdateException ? ex.Message : "The update failed: " + ex.Message;
                bar.Visibility = Visibility.Collapsed;
                dialog.IsPrimaryButtonEnabled = true;
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
        cts.Cancel();

        if (installing)
        {
            // Lock the vault and close; the installer reopens the new version.
            App.MainWindow!.Close();
        }
    }

    // ================================================================ errors

    /// <summary>Shown when something failed while the app is open. The app keeps running.</summary>
    public static async Task ShowErrorAsync(Window window, string? logPath)
    {
        if (window.Content?.XamlRoot is not XamlRoot root) return;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 480 };
        panel.Children.Add(Paragraph("Something went wrong, but your vault is safe: changes you already saved are kept. " +
                                     "If what you were doing didn't finish, try it again."));
        panel.Children.Add(Paragraph(logPath is null
            ? "VaultKeeper couldn't write a log of the problem."
            : "The details were saved to a log file. It contains the error and where it happened in VaultKeeper's code, " +
              "not your passwords or entries. Attaching it to a problem report helps get it fixed."));
        var dialog = new ContentDialog
        {
            Title = "Something went wrong",
            Content = panel,
            PrimaryButtonText = logPath is null ? "" : "Show log file",
            SecondaryButtonText = "Report a problem",
            CloseButtonText = "Continue",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        var result = await dialog.ShowAsync();
        await HandleReportChoiceAsync(result, logPath);
    }

    /// <summary>After starting: tells the user once if VaultKeeper closed because of a crash last time.</summary>
    public static async Task ShowPreviousCrashAsync(XamlRoot root)
    {
        var crashes = CrashLog.UnseenCrashes();
        if (crashes.Count == 0) return;
        var newest = crashes[^1];
        CrashLog.MarkSeen(newest);
        var dialog = new ContentDialog
        {
            Title = "VaultKeeper closed unexpectedly",
            Content = Paragraph("Last time, VaultKeeper closed because of an error. Your vault is safe. A log of the error " +
                                "(no passwords or entries in it) was saved; attaching it to a problem report helps get it fixed."),
            PrimaryButtonText = "Show log file",
            SecondaryButtonText = "Report a problem",
            CloseButtonText = "Not now",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        await HandleReportChoiceAsync(await dialog.ShowAsync(), newest);
    }

    private static async Task HandleReportChoiceAsync(ContentDialogResult result, string? logPath)
    {
        if (result == ContentDialogResult.Primary && logPath is not null) ShowInExplorer(logPath);
        else if (result == ContentDialogResult.Secondary)
        {
            if (logPath is not null) ShowInExplorer(logPath);
            var title = Uri.EscapeDataString($"Error in VaultKeeper {AppInfo.Label}");
            await Windows.System.Launcher.LaunchUriAsync(new Uri($"{AppInfo.IssuesUrl}/new?title={title}"));
        }
    }

    public static void ShowInExplorer(string path)
    {
        try
        {
            var args = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch { }
    }

    private static Style Res(string key) => (Style)Application.Current.Resources[key];

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
