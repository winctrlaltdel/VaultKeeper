using System.Globalization;
using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>Password health, recovery key, second factor, and changing the PIN or password.</summary>
public static class SecurityDialogs
{
    private static VaultService Vault => VaultService.Instance;

    // ================================================================ password health

    public static async Task<VaultEntry?> ShowHealthAsync(Window owner, IReadOnlyList<VaultEntry> entries)
    {
        var report = PasswordHealth.Analyze(entries, DateTimeOffset.UtcNow);
        VaultEntry? chosen = null;
        Dialog? dialog = null;
        var body = new StackPanel { Spacing = 14 };
        var breachStatus = Ui.Muted("");
        var breachButton = new Button { Content = "Check for breached passwords" };
        var progress = new ProgressBar { IsVisible = false };
        var cts = new CancellationTokenSource();

        void Open(VaultEntry e) { chosen = e; dialog?.Close(); }

        void Render()
        {
            body.Children.Clear();
            int score = report.Score;
            var scoreText = new TextBlock
            {
                Text = score.ToString(CultureInfo.CurrentCulture),
                FontSize = 40,
                FontWeight = FontWeight.SemiBold,
                Foreground = score >= 80 ? Ui.SuccessBrush : score >= 50 ? Ui.WarningBrush : Ui.ErrorBrush,
            };
            var scoreInfo = Ui.Stack(2, Ui.Text("Health score (out of 100)", bold: true),
                Ui.Muted($"{report.Checked} password{(report.Checked == 1 ? "" : "s")} checked. The recycle bin isn't included."));
            scoreInfo.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(Ui.Row(12, scoreText, scoreInfo));

            var row = Ui.Row(10, breachButton, breachStatus);
            breachStatus.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(Ui.Stack(6,
                Ui.Muted("The breach check asks Have I Been Pwned whether a password appears in known data breaches. " +
                         "Only the first 5 characters of each password's SHA-1 fingerprint are sent, never the password itself."),
                row, progress));

            if (report.BreachCheckDone)
                Section(body, "Found in data breaches", "Change these first: attackers try breached passwords on every site.", report.Breached, Open, "#C42B1C");
            Section(body, "Weak", "Easy to guess. Use the password generator for a new one.", report.Weak, Open, "#C42B1C");
            if (report.Reused.Count > 0)
            {
                body.Children.Add(Header("Reused", report.Reused.Sum(g => g.Count), "#9D5D00"));
                body.Children.Add(Ui.Muted("If one of these sites is breached, the others are exposed too. Give each a different password."));
                int n = 1;
                foreach (var group in report.Reused)
                {
                    var list = Ui.Stack(2, Ui.Muted($"Group {n++}: the same password on {group.Count} entries"));
                    foreach (var e in group) list.Children.Add(EntryLink(e, null, Open));
                    body.Children.Add(list);
                }
            }
            Section(body, "Old", $"Not changed for over {PasswordHealth.OldAfterDays / 365} year. Worth refreshing, especially for important accounts.", report.Old, Open, "#9D5D00");
            Section(body, "Expired", "Past the expiration date you set.", report.Expired, Open, "#9D5D00");

            bool allGood = report.Weak.Count == 0 && report.Reused.Count == 0 && report.Old.Count == 0 && report.Expired.Count == 0 && report.Breached.Count == 0;
            if (allGood)
                body.Children.Add(Ui.Card(Ui.Stack(2, new TextBlock { Text = "No problems found", FontWeight = FontWeight.SemiBold, Foreground = Ui.SuccessBrush },
                    Ui.Muted(report.BreachCheckDone ? "" : "Run the breach check to also look for passwords exposed in data breaches."))));
        }

        breachButton.Click += async (_, _) =>
        {
            breachButton.IsEnabled = false;
            progress.IsVisible = true;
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
            progress.IsVisible = false;
            var status = breachStatus.Text;
            Render();
            breachStatus.Text = status;
        };

        Render();
        dialog = new Dialog("Password health", body, primary: null, close: "Close", width: 640);
        await dialog.ShowAsync(owner);
        cts.Cancel();
        return chosen;
    }

    private static void Section(StackPanel body, string title, string help, List<HealthIssue> issues, Action<VaultEntry> open, string color)
    {
        if (issues.Count == 0) return;
        body.Children.Add(Header(title, issues.Count, color));
        body.Children.Add(Ui.Muted(help));
        var list = Ui.Stack(2);
        foreach (var i in issues.OrderBy(i => i.Entry.Title, StringComparer.CurrentCultureIgnoreCase)) list.Children.Add(EntryLink(i.Entry, i.Detail, open));
        body.Children.Add(list);
    }

    private static Control Header(string title, int count, string color)
    {
        var row = Ui.Row(8, Ui.Text(title, bold: true), new Border
        {
            Background = Ui.Brush(color),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 0, 7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), Foreground = Brushes.White, FontSize = 12 },
        });
        row.Margin = new Thickness(0, 8, 0, 0);
        return row;
    }

    private static Control EntryLink(VaultEntry e, string? detail, Action<VaultEntry> open)
    {
        var content = Ui.Stack(0, Ui.Text(e.Title + (e.Subtitle.Length > 0 ? "  ·  " + e.Subtitle : ""), wrap: false));
        if (detail is not null) content.Children.Add(Ui.Muted(detail));
        var link = new Button
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        ToolTip.SetTip(link, "Open this entry");
        link.Click += (_, _) => open(e);
        return link;
    }

    // ================================================================ change PIN or password

    public static async Task<bool> ShowChangeCredentialAsync(Window owner)
    {
        bool currentIsPin = Vault.CurrentCredentialType == CredentialType.Pin;
        var current = Ui.Secret();
        var pin = new RadioButton { Content = "PIN (4–8 digits)", GroupName = "newcred", IsChecked = currentIsPin };
        var password = new RadioButton { Content = "Password (8+ characters)", GroupName = "newcred", IsChecked = !currentIsPin };
        var newSecret = Ui.Secret();
        var confirm = Ui.Secret();
        newSecret.MaxLength = confirm.MaxLength = currentIsPin ? CredentialRules.PinMax : 0;
        pin.IsCheckedChanged += (_, _) =>
        {
            newSecret.MaxLength = confirm.MaxLength = pin.IsChecked == true ? CredentialRules.PinMax : 0;
            newSecret.Text = confirm.Text = "";
        };
        var error = Ui.Error();
        var dialog = new Dialog("Change PIN or password", Ui.Stack(12,
            Ui.Labeled(currentIsPin ? "Current PIN" : "Current password", current),
            Ui.Labeled("New unlock method", Ui.Row(16, pin, password)),
            Ui.Labeled("New PIN / password", newSecret),
            Ui.Labeled("Confirm new PIN / password", confirm),
            error), primary: "Change");
        dialog.OnPrimary = async () =>
        {
            var newType = pin.IsChecked == true ? CredentialType.Pin : CredentialType.Password;
            var problem = CredentialRules.Validate(newType, newSecret.Text ?? "", confirm.Text ?? "");
            if (problem is null)
            {
                try
                {
                    bool ok = await Vault.ChangeCredentialAsync(current.Text ?? "", newSecret.Text!, newType);
                    if (!ok) problem = currentIsPin ? "Your current PIN is incorrect." : "Your current password is incorrect.";
                }
                catch (InvalidOperationException ex)
                {
                    problem = ex.Message;
                }
            }
            Ui.ShowError(error, problem);
            return problem is null;
        };
        dialog.Opened += (_, _) => current.Focus();
        return await dialog.ShowAsync(owner) == DialogResult.Primary;
    }

    // ================================================================ recovery key

    public static async Task ShowRecoveryKeyAsync(Window owner)
    {
        var statusTitle = Ui.Text(Vault.HasRecoveryKey ? "You have a recovery key" : "No recovery key yet", bold: true);
        statusTitle.Foreground = Vault.HasRecoveryKey ? Ui.SuccessBrush : Ui.WarningBrush;
        var statusText = Ui.Muted(Vault.HasRecoveryKey
            ? (Vault.RecoveryKeyCreated is DateTimeOffset d ? $"Made {Formatting.LocalTime(d)}." : "")
            : "If you forget your PIN, your vault can't be opened.");
        var panel = Ui.Stack(12,
            Ui.Para("A recovery key is a long code that opens your vault if you forget your PIN or password, or lose your key file or YubiKey. " +
                    "Print it or write it down and keep it somewhere safe, like with important papers. Anyone who has it can open your vault."),
            Ui.Card(Ui.Stack(2, statusTitle, statusText)));
        var dialog = new Dialog("Emergency recovery key", panel,
            primary: Vault.HasRecoveryKey ? "Make a new key" : "Make a recovery key",
            secondary: Vault.HasRecoveryKey ? "Remove recovery key" : null,
            close: "Close");
        var result = await dialog.ShowAsync(owner);
        if (result == DialogResult.Secondary)
        {
            if (await Dialogs.ConfirmAsync(owner, "Remove the recovery key?",
                    "Your printed key will stop working. If you then forget your PIN, your vault can't be opened.", "Remove", destructive: true))
                Vault.RemoveRecoveryKey();
            return;
        }
        if (result != DialogResult.Primary) return;
        var code = Vault.CreateRecoveryKey();
        await ShowNewRecoveryKeyAsync(owner, code);
    }

    private static async Task ShowNewRecoveryKeyAsync(Window owner, string code)
    {
        var note = Ui.Muted("");
        var print = Ui.Button("Print recovery sheet…", () =>
        {
            try
            {
                var path = WriteRecoverySheet(code);
                Desktop.Open(path);
                note.Text = "The recovery sheet opened in your browser. Print it (Ctrl+P). The temporary file is deleted after a few minutes.";
            }
            catch (Exception ex)
            {
                note.Text = "Couldn't open the recovery sheet: " + ex.Message;
            }
        });
        var copy = Ui.Button("Copy", async () =>
        {
            await SecureClipboard.CopySecretAsync(owner, code);
            note.Text = "Copied. It's cleared from the clipboard shortly.";
        });
        var saved = new CheckBox { Content = "I've printed or written down my recovery key" };
        var panel = Ui.Stack(12,
            Ui.Para("This is your recovery key. It's shown only now. Any earlier recovery key no longer works."),
            Ui.Card(new SelectableTextBlock { Text = code, FontFamily = Ui.Mono, FontSize = 20, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center }),
            note,
            Ui.Row(8, print, copy),
            saved);
        var dialog = new Dialog("Your recovery key", panel, primary: "Done", close: null) { MustAnswer = true };
        dialog.PrimaryButton.IsEnabled = false;
        saved.IsCheckedChanged += (_, _) => dialog.PrimaryButton.IsEnabled = saved.IsChecked == true;
        await dialog.ShowAsync(owner);
    }

    /// <summary>A printable page with the key, in a private temp folder; removed after a few minutes.</summary>
    private static string WriteRecoverySheet(string code)
    {
        var dir = Path.Combine(Path.GetTempPath(), "vaultkeeper-" + Environment.UserName);
        Directory.CreateDirectory(dir);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Combine(dir, "VaultKeeper-recovery-" + Guid.NewGuid().ToString("N")[..8] + ".html");
        var created = DateTime.Now.ToString("D", CultureInfo.CurrentCulture);
        var html = $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><title>VaultKeeper recovery key</title>
            <style>
              body{font:15px/1.5 system-ui,sans-serif;color:#111;max-width:640px;margin:40px auto;padding:0 24px}
              h1{font-size:24px;margin-bottom:4px} .key{font:26px/1.6 "DejaVu Sans Mono",monospace;letter-spacing:1px;border:2px solid #111;border-radius:10px;padding:18px;text-align:center;margin:24px 0}
              .muted{color:#555} li{margin:6px 0} @media print{ .noprint{display:none} }
            </style></head><body>
            <h1>VaultKeeper emergency recovery key</h1>
            <div class="muted">Made on {{created}} · Computer: {{WebUtility.HtmlEncode(Environment.MachineName)}} · User: {{WebUtility.HtmlEncode(Environment.UserName)}}</div>
            <div class="key">{{WebUtility.HtmlEncode(code)}}</div>
            <ol>
              <li>Keep this page somewhere safe and private, such as with your passport or in a safe. <b>Anyone with this key can open your vault.</b></li>
              <li>If you forget your PIN or password, or lose your key file or YubiKey: on VaultKeeper's lock screen, click <b>Use recovery key</b>, type this key, then choose a new PIN.</li>
              <li>Making a new recovery key in VaultKeeper makes this one stop working.</li>
            </ol>
            <p class="noprint"><button onclick="window.print()">Print</button> Close this tab after printing.</p>
            </body></html>
            """;
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite };
        using (var writer = new StreamWriter(new FileStream(path, options))) writer.Write(html);
        _ = Task.Delay(TimeSpan.FromMinutes(3)).ContinueWith(_ => { try { File.Delete(path); } catch { } }, TaskScheduler.Default);
        return path;
    }

    // ================================================================ second factor

    public static async Task ShowSecondFactorAsync(Window owner)
    {
        bool isPin = Vault.CurrentCredentialType == CredentialType.Pin;
        var current = Vault.SecondFactor;
        var none = new RadioButton { Content = "Nothing else (PIN or password only)", GroupName = "factor", IsChecked = current == SecondFactorKind.None };
        var keyFile = new RadioButton { Content = "A key file", GroupName = "factor", IsChecked = current == SecondFactorKind.KeyFile };
        var yubi = new RadioButton { Content = "A YubiKey (challenge-response, slot 2)", GroupName = "factor", IsChecked = current == SecondFactorKind.YubiKey };

        var keyFilePath = new TextBox { PlaceholderText = "Pick or create a file", IsReadOnly = true, Text = Vault.LastKeyFilePath ?? "" };
        Dialog? dialog = null;
        var pickFile = Ui.Button("Pick a file…", async () =>
        {
            if (await Dialogs.OpenFileAsync(dialog!, "Choose a key file") is { } p) keyFilePath.Text = p;
        });
        var newFile = Ui.Button("Create a new key file…", async () =>
        {
            if (await Dialogs.SaveFileAsync(dialog!, "Create a key file", "VaultKeeper.vkkey", "vkkey", "VaultKeeper key file") is { } p)
            {
                VaultService.CreateKeyFile(p);
                File.SetUnixFileMode(p, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                keyFilePath.Text = p;
            }
        });
        var keyFilePanel = Ui.Stack(8, Ui.Labeled("Key file", keyFilePath), Ui.Row(8, pickFile, newFile),
            Ui.Muted("Keep the key file on a USB stick or somewhere other than this computer, plus a backup copy. Any change to the file makes it useless, so don't open and save it."));
        var yubiPanel = Ui.Muted("Plug in your YubiKey. Slot 2 must be set up for HMAC-SHA1 challenge-response, which you can do with YubiKey Manager (ykman). " +
                                 "On Linux the YubiKey also needs its udev rules (the libfido2 or yubikey-personalization package). " +
                                 "If you have a spare YubiKey, program it with the same secret so it works as a backup.");
        void UpdateVisibility()
        {
            keyFilePanel.IsVisible = keyFile.IsChecked == true;
            yubiPanel.IsVisible = yubi.IsChecked == true;
        }
        foreach (var rb in new[] { none, keyFile, yubi }) rb.IsCheckedChanged += (_, _) => UpdateVisibility();
        UpdateVisibility();

        var secret = Ui.Secret();
        secret.MaxLength = isPin ? CredentialRules.PinMax : 0;
        var error = Ui.Error();
        var panel = Ui.Stack(12,
            Ui.Para("A second factor means your PIN or password alone can't open the vault. Your recovery key still works without it."));
        if (!Vault.HasRecoveryKey)
            panel.Children.Add(Ui.Card(Ui.Stack(2, new TextBlock { Text = "Make a recovery key first", FontWeight = FontWeight.SemiBold, Foreground = Ui.WarningBrush },
                Ui.Muted("If you lose the key file or YubiKey without one, your vault can't be opened."))));
        panel.Children.Add(Ui.Labeled("Also require", Ui.Stack(6, none, keyFile, yubi)));
        panel.Children.Add(keyFilePanel);
        panel.Children.Add(yubiPanel);
        panel.Children.Add(Ui.Labeled(isPin ? "Your PIN" : "Your password", secret));
        panel.Children.Add(error);
        dialog = new Dialog("Key file or YubiKey", panel, primary: "Save", width: 520);
        dialog.OnPrimary = async () =>
        {
            string? problem = null;
            try
            {
                var kind = keyFile.IsChecked == true ? SecondFactorKind.KeyFile : yubi.IsChecked == true ? SecondFactorKind.YubiKey : SecondFactorKind.None;
                byte[]? material = null, challenge = null;
                var path = keyFilePath.Text ?? "";
                if (kind == SecondFactorKind.KeyFile)
                {
                    if (path.Length == 0 || !File.Exists(path)) problem = "Pick a key file, or create a new one.";
                    else material = VaultService.KeyFileMaterial(path);
                }
                else if (kind == SecondFactorKind.YubiKey)
                {
                    challenge = VaultService.NewYubiKeyChallenge();
                    Ui.ShowError(error, "Touch your YubiKey if it blinks…");
                    var yk = await YubiKeyHelper.ChallengeResponseAsync(challenge);
                    Ui.ShowError(error, null);
                    if (yk.Response is null) problem = yk.Error;
                    else material = yk.Response;
                }
                if (problem is null)
                {
                    if (!await Vault.SetSecondFactorAsync(secret.Text ?? "", kind, material, challenge))
                        problem = isPin ? "Your PIN is incorrect." : "Your password is incorrect.";
                    else if (kind == SecondFactorKind.KeyFile)
                        Vault.RememberKeyFilePath(path);
                }
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            Ui.ShowError(error, problem);
            return problem is null;
        };
        await dialog.ShowAsync(owner);
    }
}
