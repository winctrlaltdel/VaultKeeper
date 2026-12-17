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
        UpdateLockoutState();
        SecretBox.Focus(FocusState.Programmatic);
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
