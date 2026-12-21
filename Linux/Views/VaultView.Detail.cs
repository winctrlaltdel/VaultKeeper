using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VaultKeeper.Helpers;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

public sealed partial class VaultView
{
    private const string HiddenPassword = "••••••••••••";
    private DispatcherTimer? _totpTimer;

    private void StopTotpTimer() => _totpTimer?.Stop();

    private void ShowEntry(VaultEntry entry)
    {
        StopTotpTimer();
        _selected = entry;
        var d = entry.Data;
        var panel = new StackPanel { Spacing = 14 };

        // ---- header
        var icon = Ui.EntryIcon(d, entry.Title, 52);
        var title = Ui.Heading(entry.Title, 22);
        var folder = Ui.Muted(FolderName(entry.FolderId), 13);
        var head = new DockPanel();
        icon.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var headText = Ui.Stack(2, title, folder);
        headText.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(headText);
        panel.Children.Add(head);

        // ---- actions
        var actions = Ui.Row(8);
        if (entry.IsTrashed)
        {
            actions.Children.Add(Ui.Button("Restore", () => RestoreEntry(entry), accent: true));
            actions.Children.Add(Ui.Button("Delete permanently", () => DeleteEntryAsync(entry)));
        }
        else
        {
            actions.Children.Add(Ui.Button("Edit", () => BeginEdit(entry, null), accent: true));
            actions.Children.Add(Ui.Button("Log", () => ShowHistoryAsync(entry)));
            actions.Children.Add(Ui.Button("Send securely…", () => SendEntryAsync(entry)));
            actions.Children.Add(Ui.Button("Delete", () => DeleteEntryAsync(entry)));
        }
        panel.Children.Add(actions);

        // ---- notices
        if (entry.IsTrashed)
        {
            panel.Children.Add(Notice(Ui.WarningBrush, "In the recycle bin",
                $"Moved here {Formatting.LocalTime(entry.Data.DeletedUtc!.Value)}. Restore it to edit or use it." +
                (_vault.Settings.RecycleBinDays > 0 ? $" It's deleted for good after {_vault.Settings.RecycleBinDays} days." : "")));
        }
        else
        {
            switch (entry.ExpiryState)
            {
                case ExpiryState.Expired:
                    panel.Children.Add(Notice(Ui.ErrorBrush, "Password expired", $"This password expired on {d.ExpiresOn:D}. Time to change it."));
                    break;
                case ExpiryState.Soon:
                    var days = d.ExpiresOn!.Value.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
                    panel.Children.Add(Notice(Ui.WarningBrush, "Expires soon", $"Expires on {d.ExpiresOn:D} ({days} day{(days == 1 ? "" : "s")} from now)."));
                    break;
                case ExpiryState.Ok:
                    panel.Children.Add(Notice(Ui.Brush("#0067C0"), "Expiration", $"Expires on {d.ExpiresOn:D}."));
                    break;
            }
        }

        // ---- main fields
        var fields = new StackPanel { Spacing = 14 };
        if (d.Username.Length > 0)
            fields.Children.Add(FieldRow("Username", d.Username, false, () => CopyAsync(d.Username, "Username")));
        if (d.Password.Length > 0)
        {
            var row = FieldRow("Password", d.Password, true, () => CopyPasswordAsync(entry));
            fields.Children.Add(row);
            var (rating, _, _) = PasswordHealth.Estimate(d.Password);
            var strength = Ui.Muted("Strength: " + PasswordHealth.Describe(rating), 12);
            strength.Margin = new Thickness(0, -10, 0, 0);
            fields.Children.Add(strength);
        }
        if (d.Url.Length > 0)
        {
            var url = FieldRow("Website", d.Url, false, () => CopyAsync(d.Url, "URL"));
            var open = Ui.Button("Open", () => OpenUrl(entry));
            ((DockPanel)url).Children.Insert(0, open);
            DockPanel.SetDock(open, Dock.Right);
            open.Margin = new Thickness(6, 0, 0, 0);
            fields.Children.Add(url);
        }
        if (fields.Children.Count > 0) panel.Children.Add(Ui.Card(fields));

        if (SshAgent.HasKey(d)) panel.Children.Add(BuildSshRow(d));

        // ---- custom fields and 2FA
        if (d.Fields.Count > 0)
        {
            var custom = new StackPanel { Spacing = 14 };
            if (TotpSettings.FieldOf(d) is { } totpField && TotpSettings.TryParse(totpField.Value) is { } totp)
                custom.Children.Add(BuildTotpRow(totp));
            foreach (var f in d.Fields)
            {
                var field = f;
                custom.Children.Add(FieldRow(field.Name, field.Value, field.Protected,
                    () => field.Protected ? CopySecretAsync(field.Value, field.Name) : CopyAsync(field.Value, field.Name)));
            }
            panel.Children.Add(Ui.Muted("Custom fields"));
            panel.Children.Add(Ui.Card(custom));
        }

        if (d.Tags.Count > 0)
        {
            panel.Children.Add(Ui.Labeled("Tags", Ui.Text(string.Join("    ", d.Tags.Select(t => "#" + t)))));
        }
        if (d.Notes.Length > 0)
        {
            var notes = new SelectableTextBlock { Text = d.Notes, TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(Ui.Labeled("Notes", Ui.Card(notes)));
        }

        if (d.Attachments.Count > 0)
        {
            var list = new StackPanel { Spacing = 10 };
            foreach (var attachment in d.Attachments)
            {
                var a = attachment;
                var save = Ui.Button("Save as…", () => SaveAttachmentAsync(a));
                var row = new DockPanel();
                DockPanel.SetDock(save, Dock.Right);
                save.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(save);
                row.Children.Add(Ui.Stack(2, Ui.Text(a.Name, wrap: false),
                    Ui.Muted($"{Ui.FormatSize(a.Data.Length)} · added {Formatting.LocalTime(a.AddedUtc)}")));
                list.Children.Add(row);
            }
            panel.Children.Add(Ui.Muted("Attachments"));
            panel.Children.Add(Ui.Card(list));
        }

        panel.Children.Add(Ui.Muted($"Created {Formatting.LocalTime(entry.CreatedUtc)}  ·  Last modified {Formatting.LocalTime(entry.UpdatedUtc)}"));
        _detail.Content = panel;
        _detailScroller.Offset = default;
    }

    private static Control Notice(IBrush color, string title, string text)
    {
        var bar = new Border { Width = 4, Background = color, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 10, 0) };
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        dock.Children.Add(bar);
        dock.Children.Add(Ui.Stack(2, Ui.Text(title, bold: true), Ui.Para(text)));
        return Ui.Card(dock);
    }

    /// <summary>Label above a value, with Show (for secrets) and Copy buttons on the right.</summary>
    private static Control FieldRow(string label, string value, bool secret, Func<Task> copy)
    {
        var text = new SelectableTextBlock
        {
            Text = secret ? HiddenPassword : value,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = secret ? Ui.Mono : FontFamily.Default,
        };
        var buttons = Ui.Row(6);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        if (secret)
        {
            var show = new ToggleButton { Content = "Show" };
            show.IsCheckedChanged += (_, _) =>
            {
                bool reveal = show.IsChecked == true;
                text.Text = reveal ? value : HiddenPassword;
                show.Content = reveal ? "Hide" : "Show";
            };
            buttons.Children.Add(show);
        }
        buttons.Children.Add(Ui.Button("Copy", copy));
        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(Ui.Stack(2, Ui.Muted(label), text));
        return dock;
    }

    private Control BuildTotpRow(TotpSettings totp)
    {
        var code = new SelectableTextBlock { FontFamily = Ui.Mono, FontSize = 24 };
        var seconds = Ui.Muted("");
        var bar = new ProgressBar { Minimum = 0, Maximum = totp.Period, Width = 80, Height = 4, MinHeight = 4, VerticalAlignment = VerticalAlignment.Center };
        var copy = Ui.Button("Copy", () => CopySecretAsync(totp.Code(DateTimeOffset.UtcNow), "2FA code"));
        var right = Ui.Row(10, Ui.Stack(2, bar, seconds), copy);
        right.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        dock.Children.Add(Ui.Stack(2, Ui.Muted("2FA code" + (totp.Issuer is { Length: > 0 } i ? " · " + i : "")), code));

        void Tick()
        {
            var now = DateTimeOffset.UtcNow;
            code.Text = TotpSettings.Pretty(totp.Code(now));
            int left = totp.SecondsLeft(now);
            bar.Value = left;
            seconds.Text = left.ToString(CultureInfo.CurrentCulture) + " s";
            if (left <= 5) code.Foreground = Ui.WarningBrush;
            else code.ClearValue(SelectableTextBlock.ForegroundProperty);
        }
        Tick();
        _totpTimer?.Stop();
        _totpTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _totpTimer.Tick += (_, _) => Tick();
        _totpTimer.Start();
        return dock;
    }

    private Control BuildSshRow(EntryData data)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Ui.Muted("SSH key"));
        SshKey? key = null;
        string? problem = null;
        try { key = SshAgent.FromEntry(data); }
        catch (FormatException ex) { problem = ex.Message; }
        if (key is null)
        {
            panel.Children.Add(Ui.Para(problem ?? "No usable private key found."));
            return Ui.Card(panel);
        }
        panel.Children.Add(new SelectableTextBlock { Text = $"{key.Type}  ·  {key.Fingerprint}", TextWrapping = TextWrapping.Wrap, FontFamily = Ui.Mono });
        var status = Ui.Muted("");
        var toggle = new Button();
        void Refresh()
        {
            bool added = SshAgent.IsAdded(key);
            toggle.Content = added ? "Remove from SSH agent" : "Add to SSH agent";
            status.Text = added
                ? "In the SSH agent: ssh and git can use it. It's removed when VaultKeeper locks."
                : data.Tags.Contains(SshAgent.AutoLoadTag, StringComparer.OrdinalIgnoreCase)
                    ? "Added automatically when the vault unlocks (tag #ssh-agent)."
                    : "Tip: tag the entry #ssh-agent to add it whenever the vault unlocks.";
        }
        toggle.Click += async (_, _) =>
        {
            toggle.IsEnabled = false;
            try
            {
                if (SshAgent.IsAdded(key)) await SshAgent.RemoveAsync(key);
                else if (await SshAgent.AddAsync(key, data.Title, TimeSpan.FromHours(12)) is { } error) ShowToast(error);
            }
            catch (Exception ex)
            {
                ShowToast("The SSH agent couldn't be reached: " + ex.Message);
            }
            toggle.IsEnabled = true;
            Refresh();
        };
        var copyPublic = Ui.Button("Copy public key", () => CopyAsync(key.PublicKeyLine, "Public key"));
        panel.Children.Add(Ui.Row(8, toggle, copyPublic));
        panel.Children.Add(status);
        Refresh();
        return Ui.Card(panel);
    }

    // ---------------------------------------------------------------- actions

    private async Task CopyAsync(string text, string what)
    {
        await SecureClipboard.CopyAsync(TopLevel.GetTopLevel(this), text);
        ShowToast($"{what} copied.");
    }

    private async Task CopySecretAsync(string text, string what)
    {
        await SecureClipboard.CopySecretAsync(TopLevel.GetTopLevel(this), text);
        ShowToast($"{what} copied. The clipboard clears in {SecureClipboard.SecretLifetime.TotalSeconds:0} seconds.");
    }

    private Task CopyPasswordAsync(VaultEntry entry) => CopySecretAsync(entry.Data.Password, "Password");

    private void OpenUrl(VaultEntry? entry)
    {
        var uri = UrlHelper.ToWebUri(entry?.Data.Url ?? "");
        if (uri is null)
        {
            ShowToast("That doesn't look like a web address, so it can't be opened.");
            return;
        }
        Desktop.OpenUrl(uri);
    }

    private void RestoreEntry(VaultEntry? entry)
    {
        if (entry is null || !entry.IsTrashed) return;
        _vault.RestoreEntry(entry);
        Reload(FolderNavItem.KeyFor(IsUnfiled(entry) ? null : entry.FolderId), entry.Id);
        ShowToast($"\"{entry.Title}\" restored.");
    }

    private async Task DeleteEntryAsync(VaultEntry? entry)
    {
        if (entry is null) return;
        if (!entry.IsTrashed)
        {
            _vault.TrashEntry(entry);
            if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
            Reload();
            ShowToast($"\"{entry.Title}\" moved to the recycle bin.");
            return;
        }
        if (!await Dialogs.ConfirmAsync(_window, "Delete this entry permanently?",
                $"\"{entry.Title}\" and its log will be permanently deleted. This can't be undone.", "Delete", destructive: true)) return;
        _vault.DeleteEntry(entry.Id);
        if (_selected?.Id == entry.Id) _selected = null;
        if (_editingEntry?.Id == entry.Id) { _isEditing = false; _editingEntry = null; }
        Reload();
        ShowToast("Entry deleted permanently.");
    }

    private async Task SaveAttachmentAsync(EntryAttachment attachment)
    {
        var ext = Path.GetExtension(attachment.Name).TrimStart('.');
        var path = await Dialogs.SaveFileAsync(_window, "Save attachment", attachment.Name, ext.Length > 0 ? ext : "bin", "File");
        if (path is null) return;
        await File.WriteAllBytesAsync(path, attachment.Data);
        ShowToast($"Saved {Path.GetFileName(path)}. It isn't encrypted there, so delete it when you're done.");
    }

    private async Task ShowHistoryAsync(VaultEntry? entry)
    {
        if (entry is null) return;
        var events = _vault.GetHistory(entry.Id);
        var panel = new StackPanel { Spacing = 12 };
        if (entry.Data.PasswordHistory.Count > 0)
        {
            panel.Children.Add(Ui.Text("Previous passwords", 15, bold: true));
            foreach (var old in entry.Data.PasswordHistory)
            {
                var o = old;
                panel.Children.Add(FieldRow("Replaced " + Formatting.LocalTime(o.ChangedUtc), o.Password, true,
                    () => CopySecretAsync(o.Password, "Previous password")));
            }
            panel.Children.Add(Ui.Text("Changes", 15, bold: true));
        }
        foreach (var ev in events)
        {
            var item = Ui.Stack(2, Ui.Text(ev.Action, bold: true));
            if (!string.IsNullOrEmpty(ev.Details)) item.Children.Add(Ui.Para(ev.Details));
            item.Children.Add(Ui.Muted(Formatting.LocalTime(ev.TimestampUtc)));
            panel.Children.Add(item);
        }
        if (events.Count == 0) panel.Children.Add(Ui.Para("No history recorded."));
        await new Dialog($"Log: {entry.Title}", panel, primary: null, close: "Close", width: 520).ShowAsync(_window);
    }
}
