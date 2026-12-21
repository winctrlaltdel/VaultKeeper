using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Models;
using VaultKeeper.Services;

namespace VaultKeeper.Views;

/// <summary>
/// Training: teach VaultKeeper which login belongs to a desktop app (e.g. UniFi OS Server) and which keys to type,
/// then test it. What is trained is kept on the entry, in its "Auto-Type App", "Auto-Type Window" and "Auto-Type"
/// fields, so it syncs and exports with the entry.
/// </summary>
public static class TrainingDialog
{
    private sealed record TrainedItem(VaultEntry Entry)
    {
        public string Label
        {
            get
            {
                var app = AutoTypeSequence.TrainedApp(Entry.Data) is { } a ? Path.GetFileNameWithoutExtension(a) : "any app";
                var window = AutoTypeSequence.WindowPattern(Entry.Data) is { } w ? $", window \"{w}\"" : "";
                return $"{Entry.Title}  →  {app}{window}  ·  {SequenceLabel(AutoTypeSequence.SequenceFor(Entry.Data))}";
            }
        }
    }

    private static string SequenceLabel(string sequence) =>
        AutoTypeSequence.Presets.FirstOrDefault(p => p.Sequence == sequence).Label is { } label ? label.Split(" (")[0] : sequence;

    private enum TrainAction { None, New, Change, Test, Forget, AllowApps }

    /// <summary>Shows Training. Returns a message for the toast, or null.</summary>
    public static async Task<string?> ShowAsync(XamlRoot root)
    {
        while (true)
        {
            var (action, entry) = await ShowListAsync(root);
            switch (action)
            {
                case TrainAction.New:
                case TrainAction.Change:
                    var saved = await ShowEditorAsync(root, new EditorState(entry));
                    if (saved is not null) return saved;
                    break; // cancelled: back to the list
                case TrainAction.Test when entry is not null:
                    return await TestAsync(entry);
                case TrainAction.Forget when entry is not null:
                    var fresh = Fresh(entry);
                    if (fresh is not null)
                        VaultService.Instance.UpdateEntry(fresh, AutoTypeSequence.WithTraining(fresh.Data, null, null, null), fresh.FolderId);
                    break;
                case TrainAction.AllowApps:
                    var settings = VaultService.Instance.Settings.Copy();
                    settings.SignInOfferIgnoredApps.Clear();
                    VaultService.Instance.SaveSettings(settings);
                    App.MainWindow?.ResetSignInOffers();
                    break;
                default:
                    return null;
            }
        }
    }

    private static VaultEntry? Fresh(VaultEntry entry) =>
        VaultService.Instance.GetEntries().FirstOrDefault(e => e.Id == entry.Id && !e.IsTrashed);

    private static async Task<(TrainAction, VaultEntry?)> ShowListAsync(XamlRoot root)
    {
        var trained = VaultService.Instance.GetEntries()
            .Where(e => !e.IsTrashed && AutoTypeSequence.IsTrained(e.Data))
            .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new TrainedItem(e))
            .ToList();

        var panel = new StackPanel { Spacing = 12, MinWidth = 480 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "Teach VaultKeeper the sign-in screens of the programs on this PC. Open the program's sign-in window, " +
                   "press Train a new app, pick the window and the login, and choose what to type. When that window comes " +
                   "to the front, VaultKeeper offers to sign in, and the auto-type hotkey uses it too.",
        });

        var list = new ListView
        {
            ItemsSource = trained,
            DisplayMemberPath = nameof(TrainedItem.Label),
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 240,
            Visibility = trained.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        if (trained.Count > 0) list.SelectedIndex = 0;
        panel.Children.Add(Heading("Trained apps"));
        if (trained.Count == 0) panel.Children.Add(new TextBlock { Text = "Nothing trained yet.", Opacity = 0.7 });
        panel.Children.Add(list);

        var result = TrainAction.None;
        ContentDialog? dialog = null;
        Button Act(string text, TrainAction action, bool needsSelection, bool accent = false)
        {
            var button = new Button { Content = text, IsEnabled = !needsSelection || trained.Count > 0 };
            if (accent) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            button.Click += (_, _) => { result = action; dialog?.Hide(); };
            return button;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(Act("Train a new app…", TrainAction.New, false, accent: true));
        buttons.Children.Add(Act("Change…", TrainAction.Change, true));
        buttons.Children.Add(Act("Test", TrainAction.Test, true));
        buttons.Children.Add(Act("Forget", TrainAction.Forget, true));
        panel.Children.Add(buttons);

        var ignored = VaultService.Instance.Settings.SignInOfferIgnoredApps;
        if (ignored.Count > 0)
        {
            panel.Children.Add(Heading("No sign-in offers"));
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
                Text = "You chose \"Never for this app\" for: " + string.Join(", ", ignored.Select(Path.GetFileNameWithoutExtension)) + ".",
            });
            panel.Children.Add(Act("Offer again for these apps", TrainAction.AllowApps, false));
        }

        if (!VaultService.Instance.Settings.OfferAutoTypeSignIn)
        {
            panel.Children.Add(Caption("Sign-in offers are turned off in Settings, so only the auto-type hotkey uses what you train here."));
        }

        dialog = new ContentDialog
        {
            Title = "Training",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = "Done",
            XamlRoot = root,
        };
        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            return (TrainAction.None, null); // another dialog is open
        }
        var selected = (list.SelectedItem as TrainedItem)?.Entry;
        return result == TrainAction.New ? (TrainAction.New, null) : (result, selected);
    }

    private static async Task<string> TestAsync(VaultEntry entry)
    {
        var window = KeyboardTyper.ListAppWindows()
            .FirstOrDefault(w => AutoTypeSequence.MatchesWindow(entry.Data, w.Title, w.ProcessName));
        if (window is null)
        {
            var app = AutoTypeSequence.TrainedApp(entry.Data) is { } a ? Path.GetFileNameWithoutExtension(a) : "the app";
            return $"Open {app}'s sign-in window first, then press Test again.";
        }
        var main = App.MainWindow;
        if (main is null) return "Couldn't test.";
        return await main.RunAutoTypeAsync(window.Handle, entry, null)
            ? $"Typed the login for {entry.Title} into \"{window.Title}\"."
            : "The test didn't finish, so the login may not have been typed.";
    }

    /// <summary>What the editor shows; kept while a test runs so the dialog comes back as it was.</summary>
    private sealed class EditorState
    {
        public EditorState(VaultEntry? entry)
        {
            Original = entry;
            Entry = entry;
            if (entry is not null)
            {
                App = AutoTypeSequence.TrainedApp(entry.Data);
                Pattern = AutoTypeSequence.WindowPattern(entry.Data);
                UsePattern = Pattern is not null;
                Sequence = AutoTypeSequence.SequenceFor(entry.Data);
            }
        }

        public VaultEntry? Original { get; }
        public VaultEntry? Entry { get; set; }
        public IntPtr Window { get; set; }
        public string? App { get; set; }
        public string? Pattern { get; set; }
        public bool UsePattern { get; set; }
        public string Sequence { get; set; } = AutoTypeSequence.Presets[0].Sequence;
        public string? Message { get; set; }
    }

    private sealed record WindowChoice(IntPtr Handle, string Title, string ProcessName)
    {
        public string Label => Handle == IntPtr.Zero
            ? $"{Path.GetFileNameWithoutExtension(ProcessName)} (not open right now)"
            : $"{Title}  ({Path.GetFileNameWithoutExtension(ProcessName)})";
    }

    private enum EditorResult { Cancel, Save, Test }

    /// <summary>Train a new app, or change a training. Returns the toast message once saved, or null if cancelled.</summary>
    private static async Task<string?> ShowEditorAsync(XamlRoot root, EditorState state)
    {
        while (true)
        {
            var result = await ShowEditorOnceAsync(root, state);
            if (result == EditorResult.Cancel) return null;
            if (result == EditorResult.Save) return Save(state);

            // Test: type into the window now, then come back to the editor.
            var main = App.MainWindow;
            if (main is null || state.Entry is null) return null;
            bool typed = await main.RunAutoTypeAsync(state.Window, state.Entry, state.Sequence);
            state.Message = typed
                ? "The test typed the login. If the app signed in, press Save. If not, try different keys."
                : "The test didn't finish (the window may have closed, or the fingerprint check was cancelled).";
        }
    }

    private static string Save(EditorState state)
    {
        var vault = VaultService.Instance;
        if (state.Original is { } original && original.Id != state.Entry!.Id && Fresh(original) is { } old)
            vault.UpdateEntry(old, AutoTypeSequence.WithTraining(old.Data, null, null, null), old.FolderId);
        var entry = Fresh(state.Entry!) ?? state.Entry!;
        vault.UpdateEntry(entry, AutoTypeSequence.WithTraining(entry.Data, state.App, state.UsePattern ? state.Pattern : null, state.Sequence),
            entry.FolderId);
        App.MainWindow?.ResetSignInOffers();
        return $"Trained {Path.GetFileNameWithoutExtension(state.App)} to sign in with {entry.Title}.";
    }

    private static async Task<EditorResult> ShowEditorOnceAsync(XamlRoot root, EditorState state)
    {
        var panel = new StackPanel { Spacing = 10, MinWidth = 480 };

        // 1. The window.
        var windows = KeyboardTyper.ListAppWindows().Select(w => new WindowChoice(w.Handle, w.Title, w.ProcessName)).ToList();
        if (state.App is { } knownApp && !windows.Any(w => AutoTypeSequence.AppKey(w.ProcessName) == AutoTypeSequence.AppKey(knownApp)))
            windows.Insert(0, new WindowChoice(IntPtr.Zero, "", knownApp));
        var windowBox = new ComboBox
        {
            ItemsSource = windows,
            DisplayMemberPath = nameof(WindowChoice.Label),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Open the app's sign-in window, then press Refresh",
        };
        int windowIndex = state.Window != IntPtr.Zero ? windows.FindIndex(w => w.Handle == state.Window) : -1;
        if (windowIndex < 0 && state.App is not null)
            windowIndex = windows.FindIndex(w => AutoTypeSequence.AppKey(w.ProcessName) == AutoTypeSequence.AppKey(state.App));
        windowBox.SelectedIndex = windowIndex;
        var refresh = new Button { Content = new SymbolIcon(Symbol.Refresh), VerticalAlignment = VerticalAlignment.Bottom };
        ToolTipService.SetToolTip(refresh, "Refresh the list of windows");
        var windowRow = new Grid { ColumnSpacing = 8 };
        windowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        windowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(refresh, 1);
        windowRow.Children.Add(windowBox);
        windowRow.Children.Add(refresh);
        panel.Children.Add(Heading("1. The app's sign-in window"));
        panel.Children.Add(windowRow);

        var usePattern = new CheckBox { Content = "Only when the window title looks like this (* matches anything):", IsChecked = state.UsePattern };
        var pattern = new TextBox { Text = state.Pattern ?? "", IsEnabled = state.UsePattern };
        usePattern.Checked += (_, _) => pattern.IsEnabled = true;
        usePattern.Unchecked += (_, _) => pattern.IsEnabled = false;
        panel.Children.Add(usePattern);
        panel.Children.Add(pattern);
        panel.Children.Add(Caption("Leave this off unless the app shows other windows that shouldn't get the login."));

        // 2. The login.
        var search = new AutoSuggestBox { PlaceholderText = "Search your logins", QueryIcon = new SymbolIcon(Symbol.Find) };
        var entries = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 170, DisplayMemberPath = nameof(VaultEntry.Title) };
        var all = VaultService.Instance.GetEntries()
            .Where(e => !e.IsTrashed && (e.Data.Password.Length > 0 || e.Data.Username.Length > 0))
            .OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        void Fill(string q)
        {
            var items = q.Length == 0 ? all : all.Where(e => e.Matches(q)).ToList();
            entries.ItemsSource = items;
            var keep = state.Entry is { } current ? items.FindIndex(e => e.Id == current.Id) : -1;
            entries.SelectedIndex = keep >= 0 ? keep : (items.Count == 1 ? 0 : -1);
            if (entries.SelectedItem is not null) entries.ScrollIntoView(entries.SelectedItem);
        }
        Fill("");
        search.TextChanged += (_, _) => Fill(search.Text.Trim());
        entries.SelectionChanged += (_, _) => { if (entries.SelectedItem is VaultEntry e) state.Entry = e; };
        panel.Children.Add(Heading("2. The login to use"));
        panel.Children.Add(search);
        panel.Children.Add(entries);

        // 3. The keys.
        var presets = AutoTypeSequence.Presets.Select(p => p.Label).Append("Custom keys").ToList();
        var keysBox = new ComboBox { ItemsSource = presets, HorizontalAlignment = HorizontalAlignment.Stretch };
        var keys = new TextBox { Text = state.Sequence, FontFamily = new FontFamily("Consolas") };
        int presetIndex = Array.FindIndex(AutoTypeSequence.Presets, p => p.Sequence == state.Sequence);
        keysBox.SelectedIndex = presetIndex >= 0 ? presetIndex : presets.Count - 1;
        bool syncing = false;
        keysBox.SelectionChanged += (_, _) =>
        {
            if (syncing || keysBox.SelectedIndex < 0 || keysBox.SelectedIndex >= AutoTypeSequence.Presets.Length) return;
            syncing = true;
            keys.Text = AutoTypeSequence.Presets[keysBox.SelectedIndex].Sequence;
            syncing = false;
        };
        keys.TextChanged += (_, _) =>
        {
            if (syncing) return;
            syncing = true;
            int i = Array.FindIndex(AutoTypeSequence.Presets, p => p.Sequence == keys.Text.Trim());
            keysBox.SelectedIndex = i >= 0 ? i : presets.Count - 1;
            syncing = false;
        };
        panel.Children.Add(Heading("3. What to type"));
        panel.Children.Add(keysBox);
        panel.Children.Add(keys);
        panel.Children.Add(Caption("Keys: {USERNAME} {PASSWORD} {TOTP} {TAB} {ENTER} {DELAY 1000} {ESC} {UP} {DOWN}, and plain text. " +
                                   "Click into the app's first box yourself if it doesn't start there."));

        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        panel.Children.Add(error);
        if (state.Message is { } message)
        {
            panel.Children.Insert(0, new InfoBar { IsOpen = true, IsClosable = false, Message = message, Severity = InfoBarSeverity.Informational });
            state.Message = null;
        }

        void ApplyWindow()
        {
            if (windowBox.SelectedItem is not WindowChoice w) return;
            state.Window = w.Handle;
            state.App = w.ProcessName;
            if (w.Handle != IntPtr.Zero && (pattern.Text.Length == 0 || pattern.IsEnabled == false)) pattern.Text = w.Title;
            // Suggest the login whose name or website matches this window, if none is picked yet.
            if (state.Entry is null && w.Handle != IntPtr.Zero)
            {
                var guess = all.FirstOrDefault(e => AutoTypeSequence.MatchesWindow(e.Data, w.Title, w.ProcessName))
                            ?? all.FirstOrDefault(e => e.Title.Length >= 3 && w.ProcessName.Contains(e.Title, StringComparison.OrdinalIgnoreCase));
                if (guess is not null)
                {
                    state.Entry = guess;
                    Fill(search.Text.Trim());
                }
            }
        }
        windowBox.SelectionChanged += (_, _) => ApplyWindow();
        ApplyWindow();
        refresh.Click += (_, _) =>
        {
            var current = windowBox.SelectedItem as WindowChoice;
            var fresh = KeyboardTyper.ListAppWindows().Select(w => new WindowChoice(w.Handle, w.Title, w.ProcessName)).ToList();
            windowBox.ItemsSource = fresh;
            windowBox.SelectedIndex = current is null ? -1 : fresh.FindIndex(w => w.Handle == current.Handle);
        };

        var result = EditorResult.Cancel;
        var dialog = new ContentDialog
        {
            Title = state.Original is null ? "Train a new app" : $"Change training for {state.Original.Title}",
            Content = new ScrollViewer { Content = panel, MaxHeight = 600, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Test now",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };

        string? Validate(bool forTest)
        {
            state.UsePattern = usePattern.IsChecked == true;
            state.Pattern = pattern.Text.Trim();
            state.Sequence = keys.Text.Trim();
            if (windowBox.SelectedItem is not WindowChoice w || string.IsNullOrEmpty(state.App)) return "Pick the app's window first.";
            if (forTest && w.Handle == IntPtr.Zero) return "Open the app's sign-in window and press Refresh to test it.";
            if (forTest && !KeyboardTyper.IsWindow(w.Handle)) return "That window has closed. Press Refresh and pick it again.";
            if (state.UsePattern && state.Pattern.Length == 0) return "Type the window title to match, or turn that option off.";
            if (state.Entry is null) return "Pick the login to use.";
            if (state.Sequence.Length == 0) return "Choose what to type.";
            try { AutoTypeSequence.Parse(state.Sequence, state.Entry.Data, () => "000000"); }
            catch (FormatException ex) { return ex.Message; }
            if (state.Sequence.Contains("{TOTP}", StringComparison.OrdinalIgnoreCase) && TotpSettings.FromEntry(state.Entry.Data) is null)
                return $"{state.Entry.Title} has no 2FA code, so {{TOTP}} can't be typed.";
            return null;
        }
        void Check(ContentDialogButtonClickEventArgs args, bool forTest, EditorResult ok)
        {
            var problem = Validate(forTest);
            if (problem is null) { result = ok; return; }
            error.Text = problem;
            error.Visibility = Visibility.Visible;
            args.Cancel = true;
        }
        dialog.PrimaryButtonClick += (_, args) => Check(args, false, EditorResult.Save);
        dialog.SecondaryButtonClick += (_, args) => Check(args, true, EditorResult.Test);

        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            return EditorResult.Cancel;
        }
        return result;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        Margin = new Thickness(0, 6, 0, 0),
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.7,
        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
    };
}
