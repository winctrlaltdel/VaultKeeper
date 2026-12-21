using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VaultKeeper.Helpers;

namespace VaultKeeper.Linux;

/// <summary>Small builders so the views read like the layout they make.</summary>
public static class Ui
{
    public static readonly FontFamily Mono = new("DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");
    public static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#C42B1C"));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#9D5D00"));
    public static readonly IBrush SuccessBrush = new SolidColorBrush(Color.Parse("#107C10"));

    public static IBrush Brush(string hex)
    {
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch { return new SolidColorBrush(Color.Parse("#0067C0")); }
    }

    public static TextBlock Text(string text, double size = 14, bool bold = false, double opacity = 1, bool wrap = true) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Opacity = opacity,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static TextBlock Heading(string text, double size = 20) => Text(text, size, bold: true);

    public static TextBlock Para(string text) => Text(text);

    public static TextBlock Muted(string text, double size = 12) => Text(text, size, opacity: 0.7);

    public static TextBlock Error() => new() { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };

    public static void ShowError(TextBlock target, string? message)
    {
        target.Text = message ?? "";
        target.IsVisible = !string.IsNullOrEmpty(message);
    }

    public static StackPanel Stack(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }

    public static StackPanel Labeled(string header, Control control) =>
        Stack(4, Text(header, 13, opacity: 0.85), control);

    public static TextBox Box(string? watermark = null, string text = "") => new() { PlaceholderText = watermark, Text = text };

    public static TextBox Secret(string? watermark = null) => new() { PlaceholderText = watermark, PasswordChar = '•', RevealPassword = false };

    public static TextBox MultiLine(string text = "", double minHeight = 90) => new()
    {
        Text = text,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = minHeight,
        MaxHeight = 260,
    };

    public static Button Button(string text, Action onClick, bool accent = false)
    {
        var button = new Button { Content = text };
        if (accent) button.Classes.Add("accent");
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button Button(string text, Func<Task> onClick, bool accent = false)
    {
        var button = new Button { Content = text };
        if (accent) button.Classes.Add("accent");
        button.Click += async (_, _) => await onClick();
        return button;
    }

    public static Button Link(string text, Action onClick)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DodgerBlue };
        var button = new Button { Content = label, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = new Cursor(StandardCursorType.Hand) };
        button.Classes.Add("link");
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>A rounded square with the entry's colour and first letter, or its own picture.</summary>
    public static Control EntryIcon(Models.EntryData data, string title, double size)
    {
        if (data.CustomIcon is { Length: > 0 } bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                var bitmap = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, (int)(size * 2));
                return new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(size / 5), ClipToBounds = true,
                    Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill },
                };
            }
            catch { /* fall back to the letter */ }
        }
        var letter = title.Trim().Length > 0 ? char.ToUpperInvariant(title.Trim()[0]).ToString() : "?";
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 5),
            Background = Brush(data.IconColor),
            Child = new TextBlock
            {
                Text = letter,
                Foreground = Brushes.White,
                FontWeight = FontWeight.SemiBold,
                FontSize = size * 0.48,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    public static Border Card(Control child) => new()
    {
        Child = child,
        Padding = new Thickness(14, 10),
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
        Background = new SolidColorBrush(Color.FromArgb(14, 128, 128, 128)),
    };

    public static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} bytes" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";
}

public enum DialogResult { None, Primary, Secondary }

/// <summary>
/// A modal dialog: content above a row of buttons. <see cref="OnPrimary"/> runs when the main button is
/// pressed and returns false to keep the dialog open (for example to show a validation message).
/// </summary>
public sealed class Dialog : Window
{
    private DialogResult _result = DialogResult.None;

    public Dialog(string title, Control content, string? primary = "OK", string? secondary = null, string? close = "Cancel",
                  bool destructive = false, double width = 480)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        PrimaryButton = new Button { Content = primary, IsVisible = primary is not null, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (!destructive) PrimaryButton.Classes.Add("accent");
        SecondaryButton = new Button { Content = secondary, IsVisible = secondary is not null, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        CloseButton = new Button { Content = close, IsVisible = close is not null, IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };

        PrimaryButton.Click += async (_, _) => await Finish(DialogResult.Primary, OnPrimary);
        SecondaryButton.Click += async (_, _) => await Finish(DialogResult.Secondary, OnSecondary);
        CloseButton.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { PrimaryButton, SecondaryButton, CloseButton },
        };
        var footer = new Border
        {
            Child = buttons,
            Padding = new Thickness(20, 14),
            Background = new SolidColorBrush(Color.FromArgb(18, 128, 128, 128)),
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        var body = new StackPanel { Spacing = 14, Margin = new Thickness(24, 20, 24, 20) };
        body.Children.Add(Ui.Heading(title, 18));
        body.Children.Add(content);
        Content = new DockPanel
        {
            Children =
            {
                footer,
                new ScrollViewer { Content = body, MaxHeight = 640, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            },
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && CloseButton.IsVisible) { e.Handled = true; Close(); }
        };
        Closing += (_, e) =>
        {
            if (MustAnswer && _result == DialogResult.None) e.Cancel = true;
        };
    }

    /// <summary>The dialog can only be closed with its main button.</summary>
    public bool MustAnswer { get; set; }

    public Button PrimaryButton { get; }
    public Button SecondaryButton { get; }
    public Button CloseButton { get; }
    public Func<Task<bool>>? OnPrimary { get; set; }
    public Func<Task<bool>>? OnSecondary { get; set; }

    private bool _busy;

    private async Task Finish(DialogResult result, Func<Task<bool>>? check)
    {
        if (_busy) return;
        if (check is not null)
        {
            _busy = true;
            PrimaryButton.IsEnabled = SecondaryButton.IsEnabled = false;
            bool ok;
            try { ok = await check(); }
            finally
            {
                _busy = false;
                PrimaryButton.IsEnabled = SecondaryButton.IsEnabled = true;
            }
            if (!ok) return;
        }
        _result = result;
        Close();
    }

    public async Task<DialogResult> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return _result;
    }
}

/// <summary>Ready-made dialogs and file pickers.</summary>
public static class Dialogs
{
    public static async Task MessageAsync(Window owner, string title, string text, string close = "OK") =>
        await new Dialog(title, Ui.Para(text), primary: null, close: close).ShowAsync(owner);

    public static async Task<bool> ConfirmAsync(Window owner, string title, string text, string yes, bool destructive = false) =>
        await new Dialog(title, Ui.Para(text), primary: yes, destructive: destructive).ShowAsync(owner) == DialogResult.Primary;

    public static async Task<string?> PromptAsync(Window owner, string title, string label, string initial, string ok,
                                                  Func<string, string?>? validate = null)
    {
        var box = Ui.Box(text: initial);
        var error = Ui.Error();
        var dialog = new Dialog(title, Ui.Stack(8, Ui.Labeled(label, box), error), primary: ok);
        dialog.OnPrimary = () =>
        {
            var value = box.Text?.Trim() ?? "";
            var problem = value.Length == 0 ? "This can't be empty." : validate?.Invoke(value);
            Ui.ShowError(error, problem);
            return Task.FromResult(problem is null);
        };
        dialog.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        return await dialog.ShowAsync(owner) == DialogResult.Primary ? box.Text!.Trim() : null;
    }

    public static async Task<string?> OpenFileAsync(TopLevel owner, string title, params (string Name, string[] Patterns)[] types)
    {
        var options = new FilePickerOpenOptions { Title = title, AllowMultiple = false };
        if (types.Length > 0)
        {
            options.FileTypeFilter = types.Select(t => new FilePickerFileType(t.Name) { Patterns = t.Patterns })
                .Append(new FilePickerFileType("All files") { Patterns = new[] { "*" } }).ToList();
        }
        var files = await owner.StorageProvider.OpenFilePickerAsync(options);
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveFileAsync(TopLevel owner, string title, string suggestedName, string extension, string typeName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(typeName) { Patterns = new[] { "*." + extension } } },
        });
        return file?.TryGetLocalPath();
    }

    public static async Task<string?> PickFolderAsync(TopLevel owner, string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
