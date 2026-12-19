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
        try
        {
            result = await _vault.UnlockAsync(secret);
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
                App.MainWindow!.OnUnlocked();
                return;

            case UnlockStatus.WrongSecret:
                SecretBox.Password = "";
                ShowError(IsPin ? "Incorrect PIN." : "Incorrect password.");
                break;

            case UnlockStatus.WrongWindowsAccount:
                ShowError("This vault is protected by a different Windows account or PC, so it can't be opened here.");
                break;
        }

        UpdateLockoutState();
        if (SecretBox.IsEnabled) SecretBox.Focus(FocusState.Programmatic);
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
