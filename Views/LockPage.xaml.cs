using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VaultKeeper.Services;


namespace VaultKeeper.Views;

public sealed partial class LockPage : Page
{
    private readonly VaultService _vault = VaultService.Instance;
    private DispatcherQueueTimer? _lockoutTimer;
    private bool _busy;

    public LockPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => _lockoutTimer?.Stop();
    }

    private bool IsPin => _vault.CurrentCredentialType == CredentialType.Pin;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SecretBox.Header = IsPin ? "PIN" : "Master password";
        SecretBox.PlaceholderText = IsPin ? "Enter your PIN" : "Enter your password";
        SecretBox.MaxLength = IsPin ? CredentialRules.PinMax : 0;
        BioButton.Visibility = _vault.IsBiometricEnrolled ? Visibility.Visible : Visibility.Collapsed;
        KeyFilePanel.Visibility = _vault.SecondFactor == SecondFactorKind.KeyFile ? Visibility.Visible : Visibility.Collapsed;
        KeyFileBox.Text = _vault.SecondFactor == SecondFactorKind.KeyFile ? _vault.LastKeyFilePath ?? "" : "";
        YubiKeyHint.Visibility = _vault.SecondFactor == SecondFactorKind.YubiKey ? Visibility.Visible : Visibility.Collapsed;
        RecoveryLink.Visibility = _vault.HasRecoveryKey ? Visibility.Visible : Visibility.Collapsed;
        RecoveryLink.Content = IsPin ? "Forgot your PIN? Use recovery key" : "Forgot your password? Use recovery key";
        UpdateLockoutState();
        SecretBox.Focus(FocusState.Programmatic);
    }

    // ---- badge + fingerprint ----

    private void BioButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _vault.GetLockoutRemaining() > TimeSpan.Zero) return;
        ErrorText.Visibility = Visibility.Collapsed;
        BadgeBox.Password = "";
        BadgePrompt.Text = "Tap your badge on the keyboard's reader…";
        BadgePanel.Visibility = Visibility.Visible;
        BioButton.Visibility = Visibility.Collapsed;
        BadgeBox.Focus(FocusState.Programmatic);
    }

    private void CancelBio_Click(object sender, RoutedEventArgs e) => ResetBio();

    private void ResetBio()
    {
        BadgeBox.Password = "";
        BadgePanel.Visibility = Visibility.Collapsed;
        BioButton.Visibility = _vault.IsBiometricEnrolled ? Visibility.Visible : Visibility.Collapsed;
    }

    // The WAVE ID reader types the badge number followed by Enter.
    private async void BadgeBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        var badge = BadgeBox.Password;
        BadgeBox.Password = "";
        if (badge.Trim().Length < VaultService.MinBadgeLength)
        {
            BadgePrompt.Text = "The badge wasn't read. Tap it again…";
            return;
        }

        BadgePrompt.Text = "Now touch the fingerprint reader…";
        SetBusy(true);
        UnlockResult result;
        try
        {
            if (_vault.BiometricMode == BiometricMode.HelloKey)
            {
                var (signature, error) = await WindowsHello.SignAsync(_vault.GetOrCreateBioChallenge(), createNewKey: false);
                if (signature is null)
                {
                    SetBusy(false);
                    ShowError(error ?? "Windows Hello couldn't complete the check.");
                    ResetBio();
                    return;
                }
                result = _vault.UnlockWithHelloKey(signature, badge);
            }
            else
            {
                if (!await WindowsHello.VerifyAsync(App.MainWindow!, "Unlock VaultKeeper"))
                {
                    SetBusy(false);
                    ShowError("The fingerprint check was cancelled.");
                    ResetBio();
                    return;
                }
                result = _vault.UnlockWithConsent(badge);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ShowError("Fingerprint unlock failed: " + ex.Message);
            ResetBio();
            return;
        }
        SetBusy(false);

        if (result.Status == UnlockStatus.Success)
        {
            App.MainWindow!.OnUnlocked();
            return;
        }
        ShowError(result.Status switch
        {
            UnlockStatus.WrongSecret => "That badge doesn't match the one set up for this vault.",
            UnlockStatus.WrongWindowsAccount => "Fingerprint unlock was set up under a different Windows account.",
            _ => "Couldn't unlock.",
        });
        ResetBio();
        UpdateLockoutState();
    }

    private void SecretBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            _ = TryUnlockAsync();
        }
    }

    private void Unlock_Click(object sender, RoutedEventArgs e) => _ = TryUnlockAsync();

    private async Task TryUnlockAsync()
    {
        if (_busy || !UnlockButton.IsEnabled) return;
        var secret = SecretBox.Password;
        if (secret.Length == 0) return;

        ErrorText.Visibility = Visibility.Collapsed;
        SetBusy(true);
        UnlockResult result;
        byte[]? factor = null;
        try
        {
            switch (_vault.SecondFactor)
            {
                case SecondFactorKind.KeyFile:
                    if (KeyFileBox.Text.Length == 0 || !File.Exists(KeyFileBox.Text))
                    {
                        SetBusy(false);
                        ShowError("Pick your key file. If it's on a USB stick, plug that in first.");
                        return;
                    }
                    factor = VaultService.KeyFileMaterial(KeyFileBox.Text);
                    break;
                case SecondFactorKind.YubiKey:
                    ShowError("Touch your YubiKey if it blinks…");
                    var yk = await YubiKeyHelper.ChallengeResponseAsync(_vault.YubiKeyChallenge);
                    ErrorText.Visibility = Visibility.Collapsed;
                    if (yk.Response is null)
                    {
                        SetBusy(false);
                        ShowError(yk.Error ?? "The YubiKey didn't answer.");
                        return;
                    }
                    factor = yk.Response;
                    break;
            }
            result = await _vault.UnlockAsync(secret, factor);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            ShowError("Couldn't open the vault: " + ex.Message);
            return;
        }
        SetBusy(false);

        switch (result.Status)
        {
            case UnlockStatus.Success:
                if (_vault.SecondFactor == SecondFactorKind.KeyFile) _vault.RememberKeyFilePath(KeyFileBox.Text);
                App.MainWindow!.OnUnlocked();
                return;

            case UnlockStatus.WrongSecret:
                SecretBox.Password = "";
                ShowError(_vault.SecondFactor switch
                {
                    SecondFactorKind.KeyFile => IsPin ? "Incorrect PIN or key file." : "Incorrect password or key file.",
                    SecondFactorKind.YubiKey => IsPin ? "Incorrect PIN, or a different YubiKey." : "Incorrect password, or a different YubiKey.",
                    _ => IsPin ? "Incorrect PIN." : "Incorrect password.",
                });
                break;

            case UnlockStatus.WrongWindowsAccount:
                ShowError("This vault is protected by a different Windows account or PC, so it can't be opened here.");
                break;
        }

        UpdateLockoutState();
        if (SecretBox.IsEnabled) SecretBox.Focus(FocusState.Programmatic);
    }

    // ---- key file ----

    private async void BrowseKeyFile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        if (await picker.PickSingleFileAsync() is { } file)
        {
            KeyFileBox.Text = file.Path;
            SecretBox.Focus(FocusState.Programmatic);
        }
    }

    // ---- recovery key ----

    private async void Recovery_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _vault.GetLockoutRemaining() > TimeSpan.Zero) return;
        var box = new TextBox { Header = "Recovery key", PlaceholderText = "XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas") };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
        var panel = new StackPanel { Spacing = 10, MaxWidth = 420 };
        panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Type the recovery key from your printed recovery sheet. Dashes and spaces don't matter. You'll then choose a new " + (IsPin ? "PIN." : "password.") });
        panel.Children.Add(box);
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            Title = "Unlock with recovery key",
            Content = panel,
            PrimaryButtonText = "Unlock",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        bool unlocked = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                var result = await _vault.UnlockWithRecoveryKeyAsync(box.Text);
                dialog.IsPrimaryButtonEnabled = true;
                if (result.Status == UnlockStatus.Success) { unlocked = true; return; }
                error.Text = result.Status == UnlockStatus.LockedOut
                    ? $"Too many failed attempts. Try again in {result.RetryAfter:m\\:ss}."
                    : "That recovery key doesn't match. Check it and try again.";
                error.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
            finally
            {
                deferral.Complete();
            }
        };
        await dialog.ShowAsync();
        UpdateLockoutState();
        if (!unlocked) return;

        await ChooseNewCredentialAsync();
        App.MainWindow!.OnUnlocked();
    }

    /// <summary>After a recovery-key unlock: a new PIN or password is required (there's no Cancel).</summary>
    private async Task ChooseNewCredentialAsync()
    {
        var type = new RadioButtons { Header = "Unlock with", Items = { "PIN (4–8 digits)", "Password (8+ characters)" }, SelectedIndex = IsPin ? 0 : 1 };
        var secret = new PasswordBox { Header = "New PIN / password", MaxLength = IsPin ? CredentialRules.PinMax : 0 };
        var confirm = new PasswordBox { Header = "Confirm", MaxLength = secret.MaxLength };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
        type.SelectionChanged += (_, _) =>
        {
            secret.MaxLength = confirm.MaxLength = type.SelectedIndex == 0 ? CredentialRules.PinMax : 0;
            secret.Password = confirm.Password = "";
        };
        var panel = new StackPanel { Spacing = 12, MinWidth = 340 };
        var note = "Your recovery key worked. Choose a new way to unlock VaultKeeper on this PC.";
        if (_vault.SecondFactor != SecondFactorKind.None) note += " Your key file or YubiKey requirement is turned off; you can set it up again from the ⋯ menu.";
        panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = note });
        panel.Children.Add(type);
        panel.Children.Add(secret);
        panel.Children.Add(confirm);
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            Title = "Choose a new PIN or password",
            Content = panel,
            PrimaryButtonText = "Save",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var newType = type.SelectedIndex == 0 ? CredentialType.Pin : CredentialType.Password;
                var problem = CredentialRules.Validate(newType, secret.Password, confirm.Password);
                if (problem is not null)
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                    return;
                }
                dialog.IsPrimaryButtonEnabled = false;
                await _vault.ResetCredentialAfterRecoveryAsync(secret.Password, newType);
            }
            finally
            {
                deferral.Complete();
            }
        };
        // Escape would close it without a new PIN: keep asking until one is saved.
        while (await dialog.ShowAsync() != ContentDialogResult.Primary) { }
    }

    private void UpdateLockoutState()
    {
        var remaining = _vault.GetLockoutRemaining();
        bool locked = remaining > TimeSpan.Zero;

        UnlockButton.IsEnabled = !locked && !_busy;
        SecretBox.IsEnabled = !locked && !_busy;
        LockoutText.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;

        if (locked)
        {
            LockoutText.Text = $"Too many failed attempts. Try again in {remaining:m\\:ss}.";
            if (_lockoutTimer is null)
            {
                _lockoutTimer = DispatcherQueue.CreateTimer();
                _lockoutTimer.Interval = TimeSpan.FromSeconds(1);
                _lockoutTimer.Tick += (_, _) => UpdateLockoutState();
            }
            _lockoutTimer.Start();
        }
        else if (_lockoutTimer?.IsRunning == true)
        {
            _lockoutTimer.Stop();
            SecretBox.Focus(FocusState.Programmatic);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Busy.IsActive = busy;
        UnlockButton.IsEnabled = !busy;
        SecretBox.IsEnabled = !busy;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
