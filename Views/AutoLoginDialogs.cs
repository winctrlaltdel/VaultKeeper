using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VaultKeeper.Helpers;
using VaultKeeper.Services;

namespace VaultKeeper.Views;

/// <summary>Dialogs for fingerprint + badge setup and for connecting Firefox.</summary>
public static class AutoLoginDialogs
{
    // ================================================================ fingerprint + badge

    public static async Task<string?> ShowBiometricSetupAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;

        if (vault.IsBiometricEnrolled)
        {
            var on = new ContentDialog
            {
                Title = "Badge + fingerprint unlock is on",
                Content = Paragraph("On the lock screen, choose \"Unlock with badge + fingerprint\", tap your badge, then touch the " +
                                    "fingerprint reader. Your PIN or password keeps working too.\n\n" +
                                    "Auto-login in Firefox asks for your fingerprint before every sign-in."),
                PrimaryButtonText = "Set up again",
                SecondaryButtonText = "Turn off",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            var choice = await on.ShowAsync();
            if (choice == ContentDialogResult.Secondary)
            {
                vault.RemoveBiometric();
                await WindowsHello.DeleteKeyAsync();
                return "Badge + fingerprint unlock is off.";
            }
            if (choice != ContentDialogResult.Primary) return null;
        }

        if (!await WindowsHello.IsAvailableAsync())
        {
            await new ContentDialog
            {
                Title = "Windows Hello isn't ready",
                Content = Paragraph("Set up your fingerprint in Windows first: Settings → Accounts → Sign-in options → Fingerprint recognition (Windows Hello). Then try again."),
                CloseButtonText = "OK",
                XamlRoot = root,
            }.ShowAsync();
            return null;
        }

        var panel = new StackPanel { Spacing = 12, MaxWidth = 480 };
        panel.Children.Add(Paragraph(
            "Unlock VaultKeeper with your badge and your fingerprint instead of typing your PIN. Both are needed: the badge alone, " +
            "or the fingerprint alone, can't open the vault."));
        panel.Children.Add(Paragraph(
            "1.  Click the box below, then tap your badge on the keyboard's WAVE ID reader.\n" +
            "2.  Click \"Save\" and touch the fingerprint reader when Windows asks."));
        var badgeBox = new PasswordBox { Header = "Badge", PlaceholderText = "Tap your badge now" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(ColorUtil.Parse("#C42B1C")),
        };
        panel.Children.Add(badgeBox);
        panel.Children.Add(status);
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            Title = "Set up badge + fingerprint unlock",
            Content = panel,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = root,
        };
        dialog.Opened += (_, _) => badgeBox.Focus(FocusState.Programmatic);
        badgeBox.PasswordChanged += (_, _) =>
        {
            bool ok = badgeBox.Password.Trim().Length >= VaultService.MinBadgeLength;
            dialog.IsPrimaryButtonEnabled = ok;
            status.Text = ok ? "Badge read. Click Save, then touch the fingerprint reader." : "";
        };
        // The reader ends with Enter; don't let it close the dialog before the badge is complete.
        badgeBox.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) e.Handled = true; };

        string? message = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var badge = badgeBox.Password;
                dialog.IsPrimaryButtonEnabled = false;
                status.Text = "Touch the fingerprint reader…";
                error.Visibility = Visibility.Collapsed;

                string? problem = null;
                try
                {
                    var (signature, helloError) = await WindowsHello.SignAsync(vault.GetOrCreateBioChallenge(), createNewKey: true);
                    if (signature is not null)
                    {
                        vault.EnrollBiometricWithHelloKey(signature, badge);
                    }
                    else if (helloError is not null && helloError.Contains("cancel", StringComparison.OrdinalIgnoreCase))
                    {
                        problem = helloError;
                    }
                    else
                    {
                        problem = await EnrollWithConsentAsync(vault, badge);
                    }
                }
                catch (Exception)
                {
                    // This PC can't create a Windows Hello key for the app: fall back to a Hello check.
                    problem = await EnrollWithConsentAsync(vault, badge);
                }

                if (problem is null)
                {
                    message = "Badge + fingerprint unlock is on. Try it next time VaultKeeper locks.";
                }
                else
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    status.Text = "";
                    dialog.IsPrimaryButtonEnabled = true;
                    args.Cancel = true;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
        return message;
    }

    private static async Task<string?> EnrollWithConsentAsync(VaultService vault, string badge)
    {
        if (!await WindowsHello.VerifyAsync(App.MainWindow!, "Set up VaultKeeper fingerprint unlock"))
            return "The fingerprint check was cancelled.";
        vault.EnrollBiometricWithConsent(badge);
        return null;
    }

    // ================================================================ Firefox

    public static async Task ShowFirefoxAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 540 };
        panel.Children.Add(Paragraph(
            "When you open the login page of a site you've saved, Firefox asks for your fingerprint, then fills in your " +
            "username or email and password and signs you in. It only fills a site whose address matches the entry's URL."));

        var connected = new InfoBar { IsClosable = false };
        var connectButton = new Button();
        panel.Children.Add(connected);

        void Refresh()
        {
            bool registered = FirefoxRegistration.IsRegistered;
            connected.IsOpen = true;
            connected.Severity = registered ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
            connected.Title = registered ? "Firefox can reach VaultKeeper" : "Step 1: let Firefox reach VaultKeeper";
            connected.Message = registered
                ? $"Connected add-ons: {vault.PairedBrowserCount}."
                : "Click \"Connect Firefox\". This registers VaultKeeper with Firefox for your Windows account.";
            connectButton.Content = registered ? "Disconnect Firefox" : "Connect Firefox";
        }

        connectButton.Click += (_, _) =>
        {
            if (FirefoxRegistration.IsRegistered)
            {
                FirefoxRegistration.Unregister();
                vault.UnpairAllBrowserClients();
            }
            else
            {
                FirefoxRegistration.Register();
            }
            Refresh();
        };
        panel.Children.Add(connectButton);

        var folder = FirefoxRegistration.ExtensionFolder;
        panel.Children.Add(new TextBlock
        {
            Text = "Step 2: add the VaultKeeper add-on to Firefox",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        panel.Children.Add(Paragraph(
            "For testing: in Firefox, open about:debugging#/runtime/this-firefox, click \"Load Temporary Add-on…\" and choose " +
            "manifest.json in this folder. (Firefox removes temporary add-ons when it restarts; sign it through Mozilla to keep it.)"));
        var path = new TextBox { Text = Path.Combine(folder, "manifest.json"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        var copy = new Button { Content = "Copy path" };
        copy.Click += (_, _) => ClipboardService.Copy(path.Text);
        panel.Children.Add(path);
        panel.Children.Add(copy);

        panel.Children.Add(new TextBlock
        {
            Text = "Step 3: connect the add-on",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });
        panel.Children.Add(Paragraph(
            "Click the VaultKeeper button in Firefox's toolbar, then \"Connect\". VaultKeeper asks you to approve it here; " +
            "check that both show the same code."));

        Refresh();
        await new ContentDialog
        {
            Title = "Firefox auto-login",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = "Close",
            XamlRoot = root,
        }.ShowAsync();
    }

    // ================================================================ Chrome and Edge

    public static async Task ShowChromiumAsync(XamlRoot root)
    {
        var vault = VaultService.Instance;
        var panel = new StackPanel { Spacing = 12, MaxWidth = 540 };
        panel.Children.Add(Paragraph(
            "The same auto-login, 2FA code fill, save prompt and passkeys as in Firefox, for Google Chrome and Microsoft Edge. " +
            "Install the extension from the Chrome Web Store (Edge can use it too), or load the copy that comes with VaultKeeper."));

        var connected = new InfoBar { IsClosable = false };
        var connectButton = new Button();
        panel.Children.Add(connected);
        void Refresh()
        {
            bool registered = ChromiumRegistration.IsRegistered;
            connected.IsOpen = true;
            connected.Severity = registered ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
            connected.Title = registered ? "Chrome and Edge can reach VaultKeeper" : "Step 1: let Chrome and Edge reach VaultKeeper";
            connected.Message = registered
                ? $"Connected browser add-ons (all browsers): {vault.PairedBrowserCount}."
                : "Click \"Connect Chrome and Edge\". This registers VaultKeeper with both browsers for your Windows account.";
            connectButton.Content = registered ? "Disconnect Chrome and Edge" : "Connect Chrome and Edge";
        }
        connectButton.Click += (_, _) =>
        {
            if (ChromiumRegistration.IsRegistered) ChromiumRegistration.Unregister();
            else ChromiumRegistration.Register();
            Refresh();
        };
        panel.Children.Add(connectButton);

        panel.Children.Add(new TextBlock { Text = "Step 2: install the extension", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(Paragraph(
            "From the Chrome Web Store (in Edge, click \"Allow extensions from other stores\" when asked):"));
        var store = new HyperlinkButton { Content = "Open VaultKeeper Auto-Login in the Chrome Web Store", NavigateUri = new Uri(BrowserBridge.ChromeWebStoreUrl) };
        panel.Children.Add(store);
        panel.Children.Add(Paragraph(
            "Or load the copy that comes with VaultKeeper: open chrome://extensions (or edge://extensions), turn on Developer mode, " +
            "click \"Load unpacked\" and choose this folder. Use one or the other, not both."));
        var path = new TextBox { Text = ChromiumRegistration.ExtensionFolder, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        var copy = new Button { Content = "Copy path" };
        copy.Click += (_, _) => ClipboardService.Copy(path.Text);
        panel.Children.Add(path);
        panel.Children.Add(copy);

        panel.Children.Add(new TextBlock { Text = "Step 3: connect the extension", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(Paragraph(
            "Click the VaultKeeper button in the browser's toolbar (pin it from the puzzle-piece menu), then \"Connect\", and approve it " +
            "here after checking that both show the same code."));

        Refresh();
        await new ContentDialog
        {
            Title = "Chrome and Edge auto-login",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = "Close",
            XamlRoot = root,
        }.ShowAsync();
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
