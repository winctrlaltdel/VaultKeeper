using System.Diagnostics;
using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Models;
using VaultKeeper.Services;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

/// <summary>Password health report, recovery key and second-factor (key file / YubiKey) dialogs.</summary>
public static class SecurityDialogs
{
    private static readonly VaultService Vault = VaultService.Instance;

    // ================================================================ password health

    /// <summary>Shows the report. Returns the entry the user chose to open, if any.</summary>
    public static async Task<VaultEntry?> ShowHealthAsync(XamlRoot root, IReadOnlyList<VaultEntry> entries)
    {
        var report = PasswordHealth.Analyze(entries, DateTimeOffset.UtcNow);
        VaultEntry? chosen = null;
        ContentDialog? dialog = null;

        var body = new StackPanel { Spacing = 14 };
        var scroller = new ScrollViewer { Content = body, MaxHeight = 520, Padding = new Thickness(0, 0, 14, 0) };
        var breachStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = Caption(), Opacity = 0.8 };
        var breachButton = new Button { Content = "Check for breached passwords" };
        var progress = new ProgressBar { IsIndeterminate = false, Visibility = Visibility.Collapsed };
        var cts = new CancellationTokenSource();

        void Open(VaultEntry e) { chosen = e; dialog?.Hide(); }

        void Render()
        {
            body.Children.Clear();
            int score = report.Score;
            var scoreRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            scoreRow.Children.Add(new TextBlock { Text = score.ToString(System.Globalization.CultureInfo.CurrentCulture), FontSize = 40, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush(score >= 80 ? "#0F7B0F" : score >= 50 ? "#9D5D00" : "#C42B1C") });
            var scoreText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            scoreText.Children.Add(new TextBlock { Text = "Health score (out of 100)", Style = Strong() });
            scoreText.Children.Add(new TextBlock { Text = $"{report.Checked} password{(report.Checked == 1 ? "" : "s")} checked. The recycle bin isn't included.", Style = Caption(), Opacity = 0.8 });
            scoreRow.Children.Add(scoreText);
            body.Children.Add(scoreRow);

            var breachPanel = new StackPanel { Spacing = 6 };
            breachPanel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "The breach check asks Have I Been Pwned whether a password appears in known data breaches. " +
                       "Only the first 5 characters of each password's SHA-1 fingerprint are sent, never the password itself.",
                Style = Caption(),
                Opacity = 0.8,
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(breachButton);
            row.Children.Add(breachStatus);
            breachPanel.Children.Add(row);
            breachPanel.Children.Add(progress);
            body.Children.Add(breachPanel);

            if (report.BreachCheckDone)
                Section(body, "Found in data breaches", "Change these first: attackers try breached passwords on every site.",
                    report.Breached, Open, "#C42B1C");
            Section(body, "Weak", "Easy to guess. Use the password generator for a new one.", report.Weak, Open, "#C42B1C");

            if (report.Reused.Count > 0)
            {
                body.Children.Add(Header("Reused", report.Reused.Sum(g => g.Count), "#9D5D00"));
                body.Children.Add(new TextBlock { Text = "If one of these sites is breached, the others are exposed too. Give each a different password.", Style = Caption(), Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
                int n = 1;
                foreach (var group in report.Reused)
                {
                    var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
                    list.Children.Add(new TextBlock { Text = $"Group {n++}: the same password on {group.Count} entries", Style = Caption() });
                    foreach (var e in group) list.Children.Add(EntryLink(e, null, Open));
                    body.Children.Add(list);
                }
            }
            Section(body, "Old", $"Not changed for over {PasswordHealth.OldAfterDays / 365} year. Worth refreshing, especially for important accounts.", report.Old, Open, "#9D5D00");
            Section(body, "Expired", "Past the expiration date you set.", report.Expired, Open, "#9D5D00");

            bool allGood = report.Weak.Count == 0 && report.Reused.Count == 0 && report.Old.Count == 0 && report.Expired.Count == 0 && report.Breached.Count == 0;
            if (allGood)
                body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Success, Title = "No problems found", Message = report.BreachCheckDone ? "" : "Run the breach check too, for the full picture." });
        }

        breachButton.Click += async (_, _) =>
        {
            breachButton.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            breachStatus.Text = "Checking…";
            try
            {
                await PasswordHealth.CheckBreachesAsync(report, entries,
                    new Progress<(int Done, int Total)>(p => { progress.Maximum = Math.Max(p.Total, 1); progress.Value = p.Done; }), cts.Token);
                breachStatus.Text = report.Breached.Count == 0 ? "None of your passwords were found in known breaches." : "";
                breachButton.Content = "Check again";
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                breachStatus.Text = "The check couldn't reach Have I Been Pwned: " + (ex is HttpRequestException h && h.StatusCode is HttpStatusCode code ? $"error {(int)code}" : ex.Message);
            }
            breachButton.IsEnabled = true;
            progress.Visibility = Visibility.Collapsed;
            var status = breachStatus.Text;
            Render();
            breachStatus.Text = status;
        };

        Render();
        dialog = new ContentDialog
        {
            Title = "Password health",
            Content = scroller,
            CloseButtonText = "Close",
            XamlRoot = root,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        await dialog.ShowAsync();
        cts.Cancel();
        return chosen;
    }

    private static void Section(StackPanel body, string title, string help, List<HealthIssue> issues, Action<VaultEntry> open, string color)
    {
        if (issues.Count == 0) return;
        body.Children.Add(Header(title, issues.Count, color));
        body.Children.Add(new TextBlock { Text = help, Style = Caption(), Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
        var list = new StackPanel { Spacing = 2 };
        foreach (var i in issues.OrderBy(i => i.Entry.Title, StringComparer.CurrentCultureIgnoreCase)) list.Children.Add(EntryLink(i.Entry, i.Detail, open));
        body.Children.Add(list);
    }

    private static UIElement Header(string title, int count, string color)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        row.Children.Add(new Border
        {
            Background = Brush(color),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 0, 7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture), Foreground = Brush("#FFFFFF"), FontSize = 12 },
        });
        return row;
    }

    private static UIElement EntryLink(VaultEntry e, string? detail, Action<VaultEntry> open)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = e.Title + (e.Subtitle.Length > 0 ? "  ·  " + e.Subtitle : ""), TextTrimming = TextTrimming.CharacterEllipsis });
        if (detail is not null) content.Children.Add(new TextBlock { Text = detail, Style = Caption(), Opacity = 0.7 });
        var link = new HyperlinkButton { Content = content, Padding = new Thickness(4, 2, 4, 2), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
        ToolTipService.SetToolTip(link, "Open this entry");
        link.Click += (_, _) => open(e);
        return link;
    }

    // ================================================================ recovery key

    public static async Task ShowRecoveryKeyAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "A recovery key is a long code that opens your vault if you forget your PIN or password, or lose your key file or YubiKey. " +
                   "Print it or write it down and keep it somewhere safe, like with important papers. Anyone who has it can open your vault.",
        });
        var status = new InfoBar { IsOpen = true, IsClosable = false };
        if (Vault.HasRecoveryKey)
        {
            status.Severity = InfoBarSeverity.Success;
            status.Title = "You have a recovery key";
            status.Message = Vault.RecoveryKeyCreated is DateTimeOffset d ? $"Made {Formatting.LocalTime(d)}." : "";
        }
        else
        {
            status.Severity = InfoBarSeverity.Warning;
            status.Title = "No recovery key yet";
            status.Message = "If you forget your PIN, your vault can't be opened.";
        }
        panel.Children.Add(status);

        var dialog = new ContentDialog
        {
            Title = "Emergency recovery key",
            Content = panel,
            PrimaryButtonText = Vault.HasRecoveryKey ? "Make a new key" : "Make a recovery key",
            SecondaryButtonText = Vault.HasRecoveryKey ? "Remove recovery key" : "",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary)
        {
            var confirm = new ContentDialog
            {
                Title = "Remove the recovery key?",
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Your printed key will stop working. If you then forget your PIN, your vault can't be opened." },
                PrimaryButtonText = "Remove",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary) Vault.RemoveRecoveryKey();
            return;
        }
        if (result != ContentDialogResult.Primary) return;

        var code = Vault.CreateRecoveryKey();
        await ShowNewRecoveryKeyAsync(root, code);
    }

    private static async Task ShowNewRecoveryKeyAsync(XamlRoot root, string code)
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 460 };
        panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "This is your recovery key. It's shown only now. Any earlier recovery key no longer works." });
        panel.Children.Add(new Border
        {
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = code, FontFamily = new FontFamily("Consolas"), FontSize = 20, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center },
        });
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = Caption(), Opacity = 0.8 };
        panel.Children.Add(note);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var print = new Button { Content = "Print recovery sheet…" };
        print.Click += (_, _) =>
        {
            try
            {
                var path = WriteRecoverySheet(code);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                note.Text = "The recovery sheet opened in your browser. Print it (Ctrl+P). The temporary file is deleted when VaultKeeper closes.";
            }
            catch (Exception ex)
            {
                note.Text = "Couldn't open the recovery sheet: " + ex.Message;
            }
        };
        var copy = new Button { Content = "Copy" };
        copy.Click += (_, _) => { ClipboardService.CopySecret(code, root.Content.DispatcherQueue); note.Text = "Copied. It's cleared from the clipboard shortly."; };
        buttons.Children.Add(print);
        buttons.Children.Add(copy);
        panel.Children.Add(buttons);
        var saved = new CheckBox { Content = "I've printed or written down my recovery key" };
        panel.Children.Add(saved);

        var dialog = new ContentDialog
        {
            Title = "Your recovery key",
            Content = panel,
            PrimaryButtonText = "Done",
            IsPrimaryButtonEnabled = false,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        saved.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
        saved.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;
        await dialog.ShowAsync();
    }

    private static readonly List<string> TempSheets = new();

    /// <summary>A printable page with the key. Written to the temp folder and removed on exit.</summary>
    private static string WriteRecoverySheet(string code)
    {
        var path = Path.Combine(Path.GetTempPath(), "VaultKeeper-recovery-" + Guid.NewGuid().ToString("N")[..8] + ".html");
        var created = DateTime.Now.ToString("D", System.Globalization.CultureInfo.CurrentCulture);
        var html = $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><title>VaultKeeper recovery key</title>
            <style>
              body{font:15px/1.5 "Segoe UI",system-ui,sans-serif;color:#111;max-width:640px;margin:40px auto;padding:0 24px}
              h1{font-size:24px;margin-bottom:4px} .key{font:26px/1.6 Consolas,monospace;letter-spacing:1px;border:2px solid #111;border-radius:10px;padding:18px;text-align:center;margin:24px 0}
              .muted{color:#555} li{margin:6px 0} @media print{ .noprint{display:none} }
            </style></head><body>
            <h1>VaultKeeper emergency recovery key</h1>
            <div class="muted">Made on {{created}} · PC: {{WebUtility.HtmlEncode(Environment.MachineName)}} · Windows user: {{WebUtility.HtmlEncode(Environment.UserName)}}</div>
            <div class="key">{{WebUtility.HtmlEncode(code)}}</div>
            <ol>
              <li>Keep this page somewhere safe and private, such as with your passport or in a safe. <b>Anyone with this key can open your vault.</b></li>
              <li>If you forget your PIN or password, or lose your key file or YubiKey: on VaultKeeper's lock screen, click <b>Use recovery key</b>, type this key, then choose a new PIN.</li>
              <li>Making a new recovery key in VaultKeeper makes this one stop working.</li>
            </ol>
            <p class="noprint"><button onclick="window.print()">Print</button> Close this tab after printing.</p>
            </body></html>
            """;
        File.WriteAllText(path, html);
        lock (TempSheets) TempSheets.Add(path);
        // The browser has the page loaded long before this; don't leave the key lying in the temp folder.
        _ = Task.Delay(TimeSpan.FromMinutes(3)).ContinueWith(_ => { try { File.Delete(path); } catch { } }, TaskScheduler.Default);
        return path;
    }

    /// <summary>Deletes printable recovery sheets (called on start and exit; also catches ones left by a crash).</summary>
    public static void CleanUpTempFiles()
    {
        lock (TempSheets)
        {
            foreach (var p in TempSheets) { try { File.Delete(p); } catch { } }
            TempSheets.Clear();
        }
        try
        {
            foreach (var p in Directory.GetFiles(Path.GetTempPath(), "VaultKeeper-recovery-*.html")) { try { File.Delete(p); } catch { } }
        }
        catch { }
    }

    // ================================================================ second factor

    public static async Task ShowSecondFactorAsync(XamlRoot root)
    {
        bool isPin = Vault.CurrentCredentialType == CredentialType.Pin;
        var current = Vault.SecondFactor;
        var choice = new RadioButtons
        {
            Header = "Also require",
            Items = { "Nothing else (PIN or password only)", "A key file", "A YubiKey (challenge-response, slot 2)" },
            SelectedIndex = (int)current,
        };
        var keyFilePanel = new StackPanel { Spacing = 8 };
        var keyFilePath = new TextBox { Header = "Key file", PlaceholderText = "Pick or create a file", IsReadOnly = true, Text = Vault.LastKeyFilePath ?? "" };
        var pickFile = new Button { Content = "Pick a file…" };
        var newFile = new Button { Content = "Create a new key file…" };
        var fileButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        fileButtons.Children.Add(pickFile);
        fileButtons.Children.Add(newFile);
        keyFilePanel.Children.Add(keyFilePath);
        keyFilePanel.Children.Add(fileButtons);
        keyFilePanel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Style = Caption(), Opacity = 0.8,
            Text = "Keep the key file on a USB stick or somewhere other than this PC, plus a backup copy. Any change to the file makes it useless, so don't open and save it.",
        });
        var yubiPanel = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Style = Caption(), Opacity = 0.8,
            Text = "Plug in your YubiKey. Slot 2 must be set up for HMAC-SHA1 challenge-response, which you can do with the free YubiKey Manager app. " +
                   "If you have a spare YubiKey, program it with the same secret so it works as a backup.",
        };
        var secret = new PasswordBox { Header = isPin ? "Your PIN" : "Your password", MaxLength = isPin ? CredentialRules.PinMax : 0 };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = Brush("#C42B1C") };

        void UpdateVisibility()
        {
            keyFilePanel.Visibility = choice.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            yubiPanel.Visibility = choice.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
        choice.SelectionChanged += (_, _) => UpdateVisibility();
        UpdateVisibility();

        pickFile.Click += async (_, _) =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            if (await picker.PickSingleFileAsync() is { } file) keyFilePath.Text = file.Path;
        };
        newFile.Click += async (_, _) =>
        {
            var picker = new FileSavePicker { SuggestedFileName = "VaultKeeper", SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeChoices.Add("VaultKeeper key file", new List<string> { ".vkkey" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            if (await picker.PickSaveFileAsync() is { } file)
            {
                VaultService.CreateKeyFile(file.Path);
                keyFilePath.Text = file.Path;
            }
        };

        var panel = new StackPanel { Spacing = 12, MaxWidth = 480 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "A second factor means your PIN or password alone can't open the vault. Badge + fingerprint unlock and your recovery key still work without it.",
        });
        if (!Vault.HasRecoveryKey)
            panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = "Make a recovery key first", Message = "If you lose the key file or YubiKey without one, your vault can't be opened. Use ⋯ → Recovery key." });
        panel.Children.Add(choice);
        panel.Children.Add(keyFilePanel);
        panel.Children.Add(yubiPanel);
        panel.Children.Add(secret);
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = "Key file or YubiKey",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            string? problem = null;
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                var kind = (SecondFactorKind)choice.SelectedIndex;
                byte[]? material = null, challenge = null;
                if (kind == SecondFactorKind.KeyFile)
                {
                    if (keyFilePath.Text.Length == 0 || !File.Exists(keyFilePath.Text)) problem = "Pick a key file, or create a new one.";
                    else material = VaultService.KeyFileMaterial(keyFilePath.Text);
                }
                else if (kind == SecondFactorKind.YubiKey)
                {
                    challenge = VaultService.NewYubiKeyChallenge();
                    error.Text = "Touch your YubiKey if it blinks…";
                    error.Visibility = Visibility.Visible;
                    var yk = await YubiKeyHelper.ChallengeResponseAsync(challenge);
                    error.Visibility = Visibility.Collapsed;
                    if (yk.Response is null) problem = yk.Error;
                    else material = yk.Response;
                }
                if (problem is null)
                {
                    if (!await Vault.SetSecondFactorAsync(secret.Password, kind, material, challenge))
                        problem = isPin ? "Your PIN is incorrect." : "Your password is incorrect.";
                    else if (kind == SecondFactorKind.KeyFile)
                        Vault.RememberKeyFilePath(keyFilePath.Text);
                }
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                if (problem is not null)
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                }
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
    }

    // ================================================================ helpers

    private static Style Caption() => (Style)Application.Current.Resources["CaptionTextBlockStyle"];
    private static Style Strong() => (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
    private static SolidColorBrush Brush(string hex) => new(ColorUtil.Parse(hex));
}
