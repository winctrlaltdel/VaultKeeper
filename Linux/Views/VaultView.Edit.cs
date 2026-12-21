using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

public sealed partial class VaultView
{
    private const long MaxAttachmentBytes = 5L * 1024 * 1024;
    private const long MaxAttachmentsPerEntry = 10L * 1024 * 1024;
    private const int MaxCustomIconBytes = 512 * 1024;

    private VaultEntry? _editingEntry;   // entry being edited (null = creating a new one)
    private EntryData _draft = new();    // working copy for the edit form

    private sealed class FieldEditor
    {
        public required Control Root;
        public required TextBox Name;
        public required TextBox Value;
        public required ToggleButton Protect;
    }

    private readonly List<FieldEditor> _fieldRows = new();

    private void BeginEdit(VaultEntry? entry, EntryTemplate? template)
    {
        StopTotpTimer();
        _isEditing = true;
        _editingEntry = entry;
        _draft = entry?.Data.Clone() ?? template?.Create() ?? new EntryData();

        var title = Ui.Box("e.g. Google account", _draft.Title);
        var username = Ui.Box("Username or email", _draft.Username);
        var password = Ui.Secret("Password");
        password.Text = _draft.Password;
        password.FontFamily = Ui.Mono;
        var reveal = new ToggleButton { Content = "Show" };
        reveal.IsCheckedChanged += (_, _) =>
        {
            password.RevealPassword = reveal.IsChecked == true;
            reveal.Content = reveal.IsChecked == true ? "Hide" : "Show";
        };
        var strength = Ui.Muted("");
        void UpdateStrength()
        {
            var pw = password.Text ?? "";
            if (pw.Length == 0) { strength.Text = ""; return; }
            var (rating, bits, reason) = PasswordHealth.Estimate(pw);
            strength.Text = $"Strength: {PasswordHealth.Describe(rating)} (about {bits:0} bits)" + (reason is null ? "" : " · " + reason);
        }
        password.TextChanged += (_, _) => UpdateStrength();
        UpdateStrength();
        var generate = Ui.Button("Generate…", async () =>
        {
            if (await GeneratorDialog.ShowAsync(_window) is { } generated)
            {
                password.Text = generated;
                reveal.IsChecked = true;
            }
        });
        var passwordRow = new DockPanel();
        var passwordButtons = Ui.Row(6, reveal, generate);
        passwordButtons.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(passwordButtons, Dock.Right);
        passwordRow.Children.Add(passwordButtons);
        passwordRow.Children.Add(password);

        var url = Ui.Box("https://example.com", _draft.Url);
        var tags = Ui.Box("work, email", string.Join(", ", _draft.Tags));
        var notes = Ui.MultiLine(_draft.Notes);

        // Folder
        var choices = new List<FolderChoice> { new(null, "No folder") };
        choices.AddRange(FolderTree.Order(_folders).Select(n => new FolderChoice(n.Folder.Id, n.Path)));
        var folderCombo = new ComboBox { ItemsSource = choices, HorizontalAlignment = HorizontalAlignment.Stretch };
        var folderId = entry is not null ? entry.FolderId : (_currentNav?.Kind == NavKind.Folder ? _currentNav.FolderId : null);
        folderCombo.SelectedItem = choices.FirstOrDefault(c => c.Id == folderId) ?? choices[0];

        // Expiration
        var expires = new CheckBox { Content = "Password expires", IsChecked = _draft.ExpiresEnabled };
        var expiresDate = new CalendarDatePicker
        {
            SelectedDate = _draft.ExpiresOn?.ToDateTime(TimeOnly.MinValue),
            IsEnabled = _draft.ExpiresEnabled,
            Width = 200,
        };
        expires.IsCheckedChanged += (_, _) =>
        {
            expiresDate.IsEnabled = expires.IsChecked == true;
            if (expires.IsChecked == true && expiresDate.SelectedDate is null) expiresDate.SelectedDate = DateTime.Today.AddDays(90);
        };

        // Icon
        var iconHost = new ContentControl();
        var removeImage = new Button { Content = "Remove picture" };
        void UpdateIcon()
        {
            iconHost.Content = Ui.EntryIcon(_draft, title.Text ?? "", 52);
            removeImage.IsEnabled = _draft.CustomIcon is { Length: > 0 };
        }
        title.TextChanged += (_, _) => UpdateIcon();
        var colors = new WrapPanel { MaxWidth = 420 };
        foreach (var c in IconCatalog.Colors)
        {
            var color = c;
            var swatch = new Button
            {
                Width = 28, Height = 28, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(0),
                Background = Ui.Brush(color.Hex), CornerRadius = new CornerRadius(14),
            };
            ToolTip.SetTip(swatch, color.Name);
            swatch.Click += (_, _) => { _draft.IconColor = color.Hex; UpdateIcon(); };
            colors.Children.Add(swatch);
        }
        var pickImage = Ui.Button("Use a picture…", async () =>
        {
            var path = await Dialogs.OpenFileAsync(_window, "Choose a picture", ("Images", new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.ico" }));
            if (path is null) return;
            var bytes = await File.ReadAllBytesAsync(path);
            if (bytes.Length > MaxCustomIconBytes) { ShowToast("That image is larger than 512 KB. Please choose a smaller one."); return; }
            try
            {
                using var stream = new MemoryStream(bytes);
                _ = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 64);
            }
            catch
            {
                ShowToast("That file couldn't be read as an image.");
                return;
            }
            _draft.CustomIcon = bytes;
            UpdateIcon();
        });
        removeImage.Click += (_, _) => { _draft.CustomIcon = null; UpdateIcon(); };
        UpdateIcon();
        var iconRow = new DockPanel();
        iconHost.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(iconHost, Dock.Left);
        iconRow.Children.Add(iconHost);
        iconRow.Children.Add(Ui.Stack(6, colors, Ui.Row(8, pickImage, removeImage)));

        // Custom fields
        var fieldsPanel = new StackPanel { Spacing = 8 };
        _fieldRows.Clear();
        foreach (var f in _draft.Fields) AddFieldRow(fieldsPanel, f);
        var addField = Ui.Button("+ Add field", () => AddFieldRow(fieldsPanel, new CustomField("", "", false), focus: true));
        var addTotp = Ui.Button("+ Add 2FA code…", () => AddTotpFieldAsync(fieldsPanel));
        var fieldsBlock = Ui.Stack(8, Ui.Text("Custom fields", bold: true), fieldsPanel, Ui.Row(8, addField, addTotp));

        // Attachments
        var attachments = new StackPanel { Spacing = 8 };
        void BuildAttachments()
        {
            attachments.Children.Clear();
            attachments.Children.Add(Ui.Text("Attachments", bold: true));
            foreach (var attachment in _draft.Attachments)
            {
                var a = attachment;
                var remove = Ui.Button("Remove", () => { _draft.Attachments.Remove(a); BuildAttachments(); });
                var row = new DockPanel();
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var name = Ui.Text($"{a.Name}  ({Ui.FormatSize(a.Data.Length)})", wrap: false);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                attachments.Children.Add(row);
            }
            attachments.Children.Add(Ui.Button("Attach a file…", async () =>
            {
                var path = await Dialogs.OpenFileAsync(_window, "Attach a file");
                if (path is null) return;
                var info = new FileInfo(path);
                if (info.Length > MaxAttachmentBytes) { ShowToast("That file is larger than 5 MB."); return; }
                if (_draft.Attachments.Sum(x => (long)x.Data.Length) + info.Length > MaxAttachmentsPerEntry)
                {
                    ShowToast("Attachments on one entry are limited to 10 MB in total.");
                    return;
                }
                _draft.Attachments.Add(new EntryAttachment(info.Name, await File.ReadAllBytesAsync(path), DateTimeOffset.UtcNow));
                BuildAttachments();
            }));
            attachments.Children.Add(Ui.Muted("Up to 5 MB per file and 10 MB per entry. Attachments are encrypted with the entry."));
        }
        BuildAttachments();

        var validation = Ui.Error();
        var save = Ui.Button("Save", () =>
        {
            var t = title.Text?.Trim() ?? "";
            if (t.Length == 0) { Ui.ShowError(validation, "Please enter a name/title."); title.Focus(); return; }
            DateOnly? expiresOn = expiresDate.SelectedDate is DateTime picked ? DateOnly.FromDateTime(picked) : null;
            if (expires.IsChecked == true && expiresOn is null) { Ui.ShowError(validation, "Pick an expiration date, or turn expiration off."); return; }

            _draft.Title = t;
            _draft.Username = username.Text?.Trim() ?? "";
            _draft.Password = password.Text ?? "";
            _draft.Url = url.Text?.Trim() ?? "";
            _draft.Tags = ParseTags(tags.Text ?? "");
            _draft.Notes = (notes.Text ?? "").TrimEnd();
            _draft.Fields = ReadFieldsEditor();
            if (TotpSettings.FieldOf(_draft) is { } totpField && TotpSettings.TryParse(totpField.Value) is null)
            {
                Ui.ShowError(validation, $"The \"{totpField.Name}\" field isn't a valid 2FA setup key. Fix it or remove the field.");
                return;
            }
            _draft.ExpiresEnabled = expires.IsChecked == true;
            _draft.ExpiresOn = expires.IsChecked == true ? expiresOn : null;
            var targetFolder = (folderCombo.SelectedItem as FolderChoice)?.Id;

            string id;
            try
            {
                if (_editingEntry is null)
                {
                    id = _vault.CreateEntry(_draft, targetFolder).Id;
                    ShowToast("Entry created.");
                }
                else
                {
                    id = _editingEntry.Id;
                    ShowToast(_vault.UpdateEntry(_editingEntry, _draft, targetFolder) ? "Changes saved." : "No changes to save.");
                }
            }
            catch (Exception ex)
            {
                Ui.ShowError(validation, "Couldn't save: " + ex.Message);
                return;
            }

            _isEditing = false;
            _editingEntry = null;
            Reload(null, id);
            if (_entriesList.SelectedItem is not VaultEntry shown || shown.Id != id)
            {
                _search.Text = "";
                Reload(FolderNavItem.AllKey, id);
            }
        }, accent: true);
        void Cancel()
        {
            _isEditing = false;
            var back = _editingEntry ?? _selected;
            _editingEntry = null;
            if (back is not null) ShowEntry(back);
            else ShowEmptyDetail();
        }
        var cancel = Ui.Button("Cancel", Cancel);

        var panel = Ui.Stack(14,
            Ui.Heading(entry is null ? "New " + (template?.Name.ToLowerInvariant() ?? "entry") : "Edit entry", 22),
            iconRow,
            Ui.Labeled("Name", title),
            Ui.Labeled("Username", username),
            Ui.Labeled("Password", passwordRow),
            strength,
            Ui.Labeled("Website", url),
            Ui.Labeled("Folder", folderCombo),
            Ui.Labeled("Tags (comma separated)", tags),
            Ui.Labeled("Notes", notes),
            fieldsBlock,
            attachments,
            Ui.Row(12, expires, expiresDate),
            validation,
            Ui.Row(8, save, cancel));
        panel.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Cancel(); }
        };
        _detail.Content = panel;
        _detailScroller.Offset = default;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => title.Focus(), Avalonia.Threading.DispatcherPriority.Input);
    }

    private static List<string> ParseTags(string text) =>
        text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private void AddFieldRow(StackPanel host, CustomField field, bool focus = false)
    {
        var name = Ui.Box("Name (e.g. PIN)", field.Name);
        name.Width = 170;
        var value = Ui.Box("Value", field.Value);
        var protect = new ToggleButton { Content = "Hidden", IsChecked = field.Protected };
        ToolTip.SetTip(protect, "Hide this value (for PINs, card numbers, recovery codes)");
        void Apply() => value.PasswordChar = protect.IsChecked == true ? '•' : '\0';
        protect.IsCheckedChanged += (_, _) => Apply();
        Apply();
        var remove = new Button { Content = "✕" };
        ToolTip.SetTip(remove, "Remove field");
        var buttons = Ui.Row(6, protect, remove);
        buttons.Margin = new Thickness(6, 0, 0, 0);
        name.Margin = new Thickness(0, 0, 6, 0);
        var row = new DockPanel();
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(name);
        row.Children.Add(buttons);
        row.Children.Add(value);
        var editor = new FieldEditor { Root = row, Name = name, Value = value, Protect = protect };
        remove.Click += (_, _) => { _fieldRows.Remove(editor); host.Children.Remove(row); };
        _fieldRows.Add(editor);
        host.Children.Add(row);
        if (focus) name.Focus();
    }

    private List<CustomField> ReadFieldsEditor() =>
        _fieldRows
            .Where(r => (r.Name.Text ?? "").Trim().Length > 0 || (r.Value.Text ?? "").Length > 0)
            .Select(r => new CustomField((r.Name.Text ?? "").Trim().Length > 0 ? r.Name.Text!.Trim() : "Field", r.Value.Text ?? "", r.Protect.IsChecked == true))
            .ToList();

    private async Task AddTotpFieldAsync(StackPanel host)
    {
        if (_fieldRows.Any(r => TotpSettings.FieldNames.Any(n => n.Equals((r.Name.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase))))
        {
            ShowToast("This entry already has a 2FA (TOTP) field.");
            return;
        }
        var box = Ui.Box("JBSW Y3DP EHPK 3PXP   or   otpauth://totp/…");
        var error = Ui.Error();
        var dialog = new Dialog("Add a 2FA code", Ui.Stack(10,
            Ui.Para("When a site shows a QR code for an authenticator app, look for \"Can't scan it?\" or \"Enter a setup key\" and paste that key here. " +
                    "VaultKeeper then shows the current 6-digit code on this entry, and browser auto-login can fill it in."),
            Ui.Labeled("Secret key or otpauth:// link", box),
            error), primary: "Add");
        dialog.OnPrimary = () =>
        {
            var parsed = TotpSettings.TryParse(box.Text ?? "");
            Ui.ShowError(error, parsed is null ? "That isn't a valid setup key. It should be letters A–Z and digits 2–7, or an otpauth://totp/ link." : null);
            return Task.FromResult(parsed is not null);
        };
        dialog.Opened += (_, _) => box.Focus();
        if (await dialog.ShowAsync(_window) != DialogResult.Primary) return;
        AddFieldRow(host, new CustomField("TOTP", (box.Text ?? "").Trim(), true));
        ShowToast("2FA code added. Save the entry to keep it.");
    }
}
