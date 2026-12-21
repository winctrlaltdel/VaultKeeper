using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Models;
using VaultKeeper.Services;
using Windows.Storage.Pickers;

namespace VaultKeeper.Views;

/// <summary>Templates, custom fields and attachments on the main screen.</summary>
public sealed partial class VaultPage
{
    private const long MaxAttachmentBytes = 5L * 1024 * 1024;
    private const long MaxAttachmentsPerEntry = 10L * 1024 * 1024;

    private sealed class FieldRow
    {
        public required Grid Root { get; init; }
        public required TextBox Name { get; init; }
        public required TextBox Plain { get; init; }
        public required PasswordBox Secret { get; init; }
        public required ToggleButton Protect { get; init; }
        public string Value => Protect.IsChecked == true ? Secret.Password : Plain.Text;
    }

    private readonly List<FieldRow> _fieldRows = new();

    // ---------------------------------------------------------------- templates

    private void BuildTemplatesMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var template in EntryTemplates.All)
        {
            var t = template;
            var item = new MenuFlyoutItem { Text = t.Name, Icon = new FontIcon { Glyph = t.Glyph } };
            item.Click += (_, _) => BeginEdit(null, t);
            menu.Items.Add(item);
        }
        TemplatesButton.Flyout = menu;
    }

    // ---------------------------------------------------------------- custom fields: edit

    private void BuildFieldsEditor()
    {
        _fieldRows.Clear();
        FieldsEdit.Children.Clear();
        FieldsEdit.Children.Add(new TextBlock { Text = "Custom fields", Style = Res("BodyStrongTextBlockStyle") });
        foreach (var field in _draft.Fields) AddFieldRow(field);
        var add = new Button { Content = "Add field" };
        add.Click += (_, _) => AddFieldRow(new CustomField("", "", false), focus: true);
        var addTotp = new Button { Content = "Add 2FA code (TOTP)…" };
        ToolTipService.SetToolTip(addTotp, "Store the secret from a site's authenticator-app setup so VaultKeeper can show the 6-digit codes");
        addTotp.Click += async (_, _) => await AddTotpFieldAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(add);
        buttons.Children.Add(addTotp);
        FieldsEdit.Children.Add(buttons);
    }

    private async Task AddTotpFieldAsync()
    {
        if (_fieldRows.Any(r => TotpSettings.FieldNames.Any(n => n.Equals(r.Name.Text.Trim(), StringComparison.OrdinalIgnoreCase))))
        {
            ShowToast("This entry already has a 2FA (TOTP) field.", InfoBarSeverity.Informational);
            return;
        }
        var box = new TextBox
        {
            PlaceholderText = "JBSW Y3DP EHPK 3PXP   or   otpauth://totp/…",
            Header = "Secret key or otpauth:// link",
        };
        var error = new TextBlock { Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"], TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 10, MaxWidth = 440 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "When a site shows a QR code for an authenticator app, look for \"Can't scan it?\" or \"Enter a setup key\" and paste that key here. " +
                   "VaultKeeper then shows the current 6-digit code on this entry, and Firefox auto-login can fill it in.",
        });
        panel.Children.Add(box);
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            Title = "Add a 2FA code",
            Content = panel,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var parsed = TotpSettings.TryParse(box.Text);
            if (parsed is null)
            {
                error.Text = "That isn't a valid setup key. It should be letters A–Z and digits 2–7, or an otpauth://totp/ link.";
                error.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }
            error.Text = "Current code: " + TotpSettings.Pretty(parsed.Code(DateTimeOffset.UtcNow));
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        AddFieldRow(new CustomField("TOTP", box.Text.Trim(), true));
        ShowToast("2FA code added. Save the entry to keep it.", InfoBarSeverity.Informational);
    }

    private void AddFieldRow(CustomField field, bool focus = false)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBox { PlaceholderText = "Name (e.g. PIN)", Text = field.Name };
        var plain = new TextBox { PlaceholderText = "Value", Text = field.Protected ? "" : field.Value };
        var secret = new PasswordBox { PlaceholderText = "Value", Password = field.Protected ? field.Value : "", PasswordRevealMode = PasswordRevealMode.Peek };
        var protect = new ToggleButton { IsChecked = field.Protected, Content = new FontIcon { Glyph = "\uE72E", FontSize = 14 } };
        ToolTipService.SetToolTip(protect, "Hide this value (for PINs, card numbers, recovery codes)");
        var remove = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 } };
        ToolTipService.SetToolTip(remove, "Remove field");

        Grid.SetColumn(plain, 1);
        Grid.SetColumn(secret, 1);
        Grid.SetColumn(protect, 2);
        Grid.SetColumn(remove, 3);
        grid.Children.Add(name);
        grid.Children.Add(plain);
        grid.Children.Add(secret);
        grid.Children.Add(protect);
        grid.Children.Add(remove);

        void ShowValueBox()
        {
            bool hidden = protect.IsChecked == true;
            plain.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
            secret.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        }
        protect.Checked += (_, _) => { secret.Password = plain.Text; plain.Text = ""; ShowValueBox(); };
        protect.Unchecked += (_, _) => { plain.Text = secret.Password; secret.Password = ""; ShowValueBox(); };
        ShowValueBox();

        var row = new FieldRow { Root = grid, Name = name, Plain = plain, Secret = secret, Protect = protect };
        remove.Click += (_, _) => { _fieldRows.Remove(row); FieldsEdit.Children.Remove(grid); };
        _fieldRows.Add(row);
        // Insert above the "Add field" button (the last child) when it exists.
        int index = FieldsEdit.Children.Count > 0 && FieldsEdit.Children[^1] is Button ? FieldsEdit.Children.Count - 1 : FieldsEdit.Children.Count;
        FieldsEdit.Children.Insert(index, grid);
        if (focus) name.Focus(FocusState.Programmatic);
    }

    private List<CustomField> ReadFieldsEditor() =>
        _fieldRows
            .Where(r => r.Name.Text.Trim().Length > 0 || r.Value.Length > 0)
            .Select(r => new CustomField(r.Name.Text.Trim().Length > 0 ? r.Name.Text.Trim() : "Field", r.Value, r.Protect.IsChecked == true))
            .ToList();

    // ---------------------------------------------------------------- custom fields: view

    private void BuildFieldsView(EntryData data)
    {
        StopTotpTimer();
        FieldsView.Children.Clear();
        FieldsView.Visibility = Vis(data.Fields.Count > 0 || SshAgent.HasKey(data));
        if (SshAgent.HasKey(data)) FieldsView.Children.Add(BuildSshRow(data));
        if (data.Fields.Count == 0) return;
        FieldsView.Children.Add(new TextBlock { Text = "Custom fields", Style = Res("CaptionTextBlockStyle"), Opacity = 0.7 });

        var card = new StackPanel { Spacing = 14 };
        var totpField = TotpSettings.FieldOf(data);
        if (totpField is not null && TotpSettings.TryParse(totpField.Value) is { } totp)
        {
            card.Children.Add(BuildTotpRow(totp));
        }
        foreach (var field in data.Fields)
        {
            var f = field;
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(new TextBlock { Text = f.Name, Style = Res("CaptionTextBlockStyle"), Opacity = 0.7 });
            var value = new TextBlock
            {
                Text = f.Protected ? HiddenPassword : f.Value,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = !f.Protected,
            };
            text.Children.Add(value);
            grid.Children.Add(text);

            if (f.Protected)
            {
                var show = new ToggleButton { Content = new FontIcon { Glyph = "\uE7B3", FontSize = 14 }, VerticalAlignment = VerticalAlignment.Center };
                ToolTipService.SetToolTip(show, "Show / hide");
                show.Checked += (_, _) => { value.Text = f.Value; value.IsTextSelectionEnabled = true; };
                show.Unchecked += (_, _) => { value.Text = HiddenPassword; value.IsTextSelectionEnabled = false; };
                Grid.SetColumn(show, 1);
                grid.Children.Add(show);
            }
            var copy = new Button { Content = new FontIcon { Glyph = "\uE8C8", FontSize = 14 }, VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(copy, "Copy " + f.Name);
            copy.Click += (_, _) =>
            {
                if (f.Protected) ClipboardService.CopySecret(f.Value, DispatcherQueue);
                else ClipboardService.Copy(f.Value);
                ShowToast($"{f.Name} copied.");
            };
            Grid.SetColumn(copy, 2);
            grid.Children.Add(copy);
            card.Children.Add(grid);
        }
        FieldsView.Children.Add(Card(card));
    }

    // ---------------------------------------------------------------- 2FA codes

    private DispatcherQueueTimer? _totpTimer;

    private Grid BuildTotpRow(TotpSettings totp)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = "2FA code" + (totp.Issuer is { Length: > 0 } i ? " · " + i : ""), Style = Res("CaptionTextBlockStyle"), Opacity = 0.7 });
        var code = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 22, IsTextSelectionEnabled = true };
        text.Children.Add(code);
        grid.Children.Add(text);
        var ring = new ProgressRing { IsIndeterminate = false, Width = 22, Height = 22, Maximum = totp.Period, VerticalAlignment = VerticalAlignment.Center };
        var seconds = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var ringHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        ringHost.Children.Add(ring);
        ringHost.Children.Add(seconds);
        ToolTipService.SetToolTip(ringHost, "Seconds until the next code");
        Grid.SetColumn(ringHost, 1);
        grid.Children.Add(ringHost);
        var copy = new Button { Content = new FontIcon { Glyph = "\uE8C8", FontSize = 14 }, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(copy, "Copy 2FA code");
        copy.Click += (_, _) =>
        {
            ClipboardService.CopySecret(totp.Code(DateTimeOffset.UtcNow), DispatcherQueue);
            ShowToast("2FA code copied.");
        };
        Grid.SetColumn(copy, 2);
        grid.Children.Add(copy);

        void Tick()
        {
            var now = DateTimeOffset.UtcNow;
            code.Text = TotpSettings.Pretty(totp.Code(now));
            int left = totp.SecondsLeft(now);
            ring.Value = left;
            seconds.Text = left.ToString(System.Globalization.CultureInfo.CurrentCulture);
            code.Foreground = left <= 5 ? (Brush)Application.Current.Resources["SystemFillColorCautionBrush"] : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        }
        Tick();
        _totpTimer?.Stop();
        _totpTimer = DispatcherQueue.CreateTimer();
        _totpTimer.Interval = TimeSpan.FromSeconds(1);
        _totpTimer.Tick += (_, _) => Tick();
        _totpTimer.Start();
        return grid;
    }

    private void StopTotpTimer() => _totpTimer?.Stop();

    // ---------------------------------------------------------------- SSH agent

    private UIElement BuildSshRow(EntryData data)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new TextBlock { Text = "SSH key", Style = Res("CaptionTextBlockStyle"), Opacity = 0.7 });
        SshKey? key = null;
        string? problem = null;
        try { key = SshAgent.FromEntry(data); }
        catch (FormatException ex) { problem = ex.Message; }
        if (key is null)
        {
            panel.Children.Add(new TextBlock { Text = problem ?? "No usable private key found.", TextWrapping = TextWrapping.Wrap });
            return Card(panel);
        }
        panel.Children.Add(new TextBlock { Text = $"{key.Type}  ·  {key.Fingerprint}", TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), IsTextSelectionEnabled = true });
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = Res("CaptionTextBlockStyle"), Opacity = 0.8 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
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
            if (SshAgent.IsAdded(key)) await SshAgent.RemoveAsync(key);
            else if (await SshAgent.AddAsync(key, data.Title, TimeSpan.FromHours(12)) is { } error) ShowToast(error, InfoBarSeverity.Warning);
            toggle.IsEnabled = true;
            Refresh();
        };
        var copyPublic = new Button { Content = "Copy public key" };
        copyPublic.Click += (_, _) => { ClipboardService.Copy(key.PublicKeyLine); ShowToast("Public key copied."); };
        buttons.Children.Add(toggle);
        buttons.Children.Add(copyPublic);
        panel.Children.Add(buttons);
        panel.Children.Add(status);
        Refresh();
        return Card(panel);
    }

    // ---------------------------------------------------------------- attachments

    private void BuildAttachmentsEditor()
    {
        AttachmentsEdit.Children.Clear();
        AttachmentsEdit.Children.Add(new TextBlock { Text = "Attachments", Style = Res("BodyStrongTextBlockStyle") });
        foreach (var attachment in _draft.Attachments)
        {
            var a = attachment;
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = $"{a.Name}  ({FormatSize(a.Data.Length)})", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var remove = new Button { Content = "Remove" };
            remove.Click += (_, _) => { _draft.Attachments.Remove(a); BuildAttachmentsEditor(); };
            Grid.SetColumn(remove, 1);
            grid.Children.Add(remove);
            AttachmentsEdit.Children.Add(grid);
        }
        var add = new Button { Content = "Attach a file…" };
        add.Click += async (_, _) => await AddAttachmentAsync();
        AttachmentsEdit.Children.Add(add);
        AttachmentsEdit.Children.Add(new TextBlock
        {
            Text = "Up to 5 MB per file and 10 MB per entry. Attachments are encrypted with the entry.",
            Style = Res("CaptionTextBlockStyle"),
            Opacity = 0.7,
        });
    }

    private async Task AddAttachmentAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var info = new FileInfo(file.Path);
        if (info.Length > MaxAttachmentBytes)
        {
            ShowToast("That file is larger than 5 MB.", InfoBarSeverity.Warning);
            return;
        }
        if (_draft.Attachments.Sum(a => (long)a.Data.Length) + info.Length > MaxAttachmentsPerEntry)
        {
            ShowToast("Attachments on one entry are limited to 10 MB in total.", InfoBarSeverity.Warning);
            return;
        }
        var bytes = await File.ReadAllBytesAsync(file.Path);
        _draft.Attachments.Add(new EntryAttachment(file.Name, bytes, DateTimeOffset.UtcNow));
        BuildAttachmentsEditor();
    }

    private void BuildAttachmentsView(EntryData data)
    {
        AttachmentsView.Children.Clear();
        AttachmentsView.Visibility = Vis(data.Attachments.Count > 0);
        if (data.Attachments.Count == 0) return;
        AttachmentsView.Children.Add(new TextBlock { Text = "Attachments", Style = Res("CaptionTextBlockStyle"), Opacity = 0.7 });

        var list = new StackPanel { Spacing = 10 };
        foreach (var attachment in data.Attachments)
        {
            var a = attachment;
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = $"{FormatSize(a.Data.Length)} · added {Formatting.LocalTime(a.AddedUtc)}",
                Style = Res("CaptionTextBlockStyle"),
                Opacity = 0.7,
            });
            grid.Children.Add(text);
            var save = new Button { Content = "Save as…", VerticalAlignment = VerticalAlignment.Center };
            save.Click += async (_, _) => await SaveAttachmentAsync(a);
            Grid.SetColumn(save, 1);
            grid.Children.Add(save);
            list.Children.Add(grid);
        }
        AttachmentsView.Children.Add(Card(list));
    }

    private async Task SaveAttachmentAsync(EntryAttachment attachment)
    {
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(attachment.Name) };
        var ext = Path.GetExtension(attachment.Name);
        picker.FileTypeChoices.Add("File", new List<string> { ext.Length > 0 ? ext : ".bin" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        await File.WriteAllBytesAsync(file.Path, attachment.Data);
        ShowToast($"Saved {file.Name}. It isn't encrypted there, so delete it when you're done.", InfoBarSeverity.Informational);
    }

    // ---------------------------------------------------------------- helpers

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.0} MB" : bytes >= 1024 ? $"{bytes / 1024.0:0} KB" : $"{bytes} bytes";

    private static Style Res(string key) => (Style)Application.Current.Resources[key];

    private static Border Card(UIElement content) => new()
    {
        Padding = new Thickness(16),
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
        Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
        Child = content,
    };
}

/// <summary>Subfolders: moving folders by menu or drag and drop.</summary>
public sealed partial class VaultPage
{
    private FolderNavItem? _draggedFolder;

    private void FoldersList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        // Only real folders can be moved; "All items", "Recycle bin" and the other views stay put.
        if (e.Items.FirstOrDefault() is not FolderNavItem { Kind: NavKind.Folder } nav)
        {
            e.Cancel = true;
            return;
        }
        _draggedFolder = nav;
        _draggedEntries = null;
        e.Data.SetText(nav.Name);
        e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
    }

    private void FoldersList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => _draggedFolder = null;

    private bool CanDropFolderOn(FolderNavItem? nav) => _draggedFolder is not null && CanDropFolderOn(nav, _draggedFolder);

    private bool CanDropFolderOn(FolderNavItem? target, FolderNavItem dragged)
    {
        if (target is null || dragged.FolderId is null) return false;
        var current = _folders.FirstOrDefault(f => f.Id == dragged.FolderId);
        if (current is null) return false;
        return target.Kind switch
        {
            NavKind.Unfiled => current.ParentId is not null, // "No folder" = top level
            NavKind.Folder => target.FolderId is not null
                && target.FolderId != current.ParentId
                && !FolderTree.SelfAndDescendants(_folders, dragged.FolderId).Contains(target.FolderId),
            _ => false,
        };
    }

    private MenuFlyoutSubItem BuildMoveFolderMenu(FolderNavItem folder)
    {
        var sub = new MenuFlyoutSubItem { Text = "Move folder to", Icon = new FontIcon { Glyph = "\uE8DE" } };
        var current = _folders.FirstOrDefault(f => f.Id == folder.FolderId);
        var top = new MenuFlyoutItem { Text = "Top level", IsEnabled = current?.ParentId is not null };
        top.Click += (_, _) => MoveFolder(folder, null);
        sub.Items.Add(top);
        var blocked = folder.FolderId is null ? new HashSet<string>() : FolderTree.SelfAndDescendants(_folders, folder.FolderId);
        var targets = FolderTree.Order(_folders).Where(n => !blocked.Contains(n.Folder.Id)).ToList();
        if (targets.Count > 0) sub.Items.Add(new MenuFlyoutSeparator());
        foreach (var n in targets)
        {
            var id = n.Folder.Id;
            var item = new MenuFlyoutItem { Text = n.Path, IsEnabled = current?.ParentId != id };
            item.Click += (_, _) => MoveFolder(folder, id);
            sub.Items.Add(item);
        }
        return sub;
    }

    private void MoveFolder(FolderNavItem folder, string? parentId)
    {
        if (folder.FolderId is null) return;
        try
        {
            _vault.MoveFolder(folder.FolderId, parentId);
            Reload(folder.Key, _selected?.Id);
            ShowToast(parentId is null ? $"Moved \"{folder.Name}\" to the top level." : $"Moved \"{folder.Name}\" into \"{FolderName(parentId)}\".");
        }
        catch (InvalidOperationException ex)
        {
            ShowToast(ex.Message, InfoBarSeverity.Warning);
        }
    }
}
