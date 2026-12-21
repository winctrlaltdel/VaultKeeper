using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Models;

namespace VaultKeeper.Views;

/// <summary>
/// The small always-on-top notice in the corner of the screen: "Sign in to UniFi?" with Sign in, Not now and
/// Never for this app. It is shown without taking focus away from the app.
/// </summary>
public sealed class SignInPromptWindow : Window
{
    public IntPtr Target { get; }
    public event Action<IntPtr, VaultEntry?>? SignIn;
    public event Action? NotNow;
    public event Action? Never;

    private readonly DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(45) };
    private bool _done;

    public SignInPromptWindow(IntPtr target, string processName, IReadOnlyList<VaultEntry> matches)
    {
        Target = target;
        Title = "VaultKeeper sign-in";
        SystemBackdrop = new MicaBackdrop();

        var appName = Path.GetFileNameWithoutExtension(processName);
        var heading = new TextBlock
        {
            Text = matches.Count == 1 ? $"Sign in to {matches[0].Title}?" : $"Sign in to {appName}?",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var detail = new TextBlock
        {
            Text = matches.Count == 1
                ? $"VaultKeeper can type this login into {appName} after a fingerprint check."
                : $"{matches.Count} logins match {appName}. Pick one and VaultKeeper types it after a fingerprint check.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        };

        ComboBox? picker = null;
        if (matches.Count > 1)
        {
            picker = new ComboBox
            {
                ItemsSource = matches.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
                DisplayMemberPath = nameof(VaultEntry.Title),
                SelectedIndex = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
        }

        var signIn = new Button { Content = "Sign in", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var notNow = new Button { Content = "Not now" };
        var never = new HyperlinkButton { Content = "Never for this app", Padding = new Thickness(6, 4, 6, 4) };
        signIn.Click += (_, _) => Finish(() => SignIn?.Invoke(Target, matches.Count == 1 ? matches[0] : picker?.SelectedItem as VaultEntry));
        notNow.Click += (_, _) => Finish(() => NotNow?.Invoke());
        never.Click += (_, _) => Finish(() => Never?.Invoke());

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(signIn);
        buttons.Children.Add(notNow);
        buttons.Children.Add(never);

        var icon = new FontIcon { Glyph = "\uE72E", FontSize = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0) };
        var text = new StackPanel { Spacing = 6 };
        text.Children.Add(heading);
        text.Children.Add(detail);
        if (picker is not null) text.Children.Add(picker);
        text.Children.Add(buttons);

        var root = new Grid { Padding = new Thickness(16, 14, 16, 14) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(text, 1);
        root.Children.Add(icon);
        root.Children.Add(text);
        if (App.MainWindow?.Content is FrameworkElement main) root.RequestedTheme = main.ActualTheme;
        Content = root;

        var presenter = OverlappedPresenter.Create();
        presenter.IsAlwaysOnTop = true;
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "VaultKeeper.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);

        // Size for the screen's scaling, and sit in the bottom-right corner of the screen the app is on.
        uint dpi = GetDpiForWindow(target);
        double scale = (dpi == 0 ? 96 : dpi) / 96.0;
        int width = (int)(400 * scale), height = (int)((picker is null ? 132 : 172) * scale), margin = (int)(16 * scale);
        var area = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(target), DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + area.Width - width - margin, area.Y + area.Height - height - margin, width, height));

        _timeout.Tick += (_, _) => Finish(() => NotNow?.Invoke());
        Closed += (_, _) => _timeout.Stop();
    }

    /// <summary>Shows the notice without taking the keyboard away from the app the user is in.</summary>
    public void Show()
    {
        AppWindow.Show(false);
        _timeout.Start();
    }

    private void Finish(Action action)
    {
        if (_done) return;
        _done = true;
        _timeout.Stop();
        action();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}
