using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>The lock screen: PIN or password, plus the key file or YubiKey when one is set up.</summary>
public sealed class LockView : UserControl
{
    private readonly MainWindow _window;
    private readonly VaultService _vault = VaultService.Instance;
    private readonly TextBox _secret = Ui.Secret();
    private readonly TextBlock _secretLabel = Ui.Text("PIN", 13, opacity: 0.85);
    private readonly TextBox _keyFile = Ui.Box("Key file");
    private readonly StackPanel _keyFilePanel;
    private readonly TextBlock _yubiHint = Ui.Muted("Plug in your YubiKey. Touch it if it blinks.");
    private readonly TextBlock _error = Ui.Error();
    private readonly TextBlock _lockout = new() { Foreground = Ui.WarningBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _unlock;
    private readonly Button _recovery;
    private readonly ProgressBar _busyBar = new() { IsIndeterminate = true, IsVisible = false };
    private readonly DispatcherTimer _lockoutTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _busy;

    public LockView(MainWindow window)
    {
        _window = window;
        _unlock = Ui.Button("Unlock", TryUnlockAsync, accent: true);
        _unlock.HorizontalAlignment = HorizontalAlignment.Stretch;
        _unlock.HorizontalContentAlignment = HorizontalAlignment.Center;
        _recovery = Ui.Link(IsPin ? "Forgot your PIN? Use recovery key" : "Forgot your password? Use recovery key", () => _ = RecoveryAsync());
        _recovery.IsVisible = _vault.HasRecoveryKey;

        var browse = Ui.Button("Browse…", BrowseKeyFileAsync);
        var keyRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(8, 0, 0, 0);
        keyRow.Children.Add(browse);
        keyRow.Children.Add(_keyFile);
        _keyFilePanel = Ui.Labeled("Key file", keyRow);
        _keyFilePanel.IsVisible = _vault.SecondFactor == SecondFactorKind.KeyFile;
        _keyFile.Text = _vault.SecondFactor == SecondFactorKind.KeyFile ? _vault.LastKeyFilePath ?? "" : "";
        _yubiHint.IsVisible = _vault.SecondFactor == SecondFactorKind.YubiKey;

        _secretLabel.Text = IsPin ? "PIN" : "Master password";
        _secret.PlaceholderText = IsPin ? "Enter your PIN" : "Enter your password";
        _secret.MaxLength = IsPin ? CredentialRules.PinMax : 0;
        _secret.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = TryUnlockAsync(); } };

        var lockIcon = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(16),
            Background = Ui.Brush("#0067C0"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = "🔒", FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White },
        };
        var title = Ui.Heading("VaultKeeper is locked", 24);
        title.HorizontalAlignment = HorizontalAlignment.Center;

        var form = Ui.Stack(14,
            lockIcon,
            title,
            Ui.Stack(4, _secretLabel, _secret),
            _keyFilePanel,
            _yubiHint,
            _error,
            _lockout,
            _busyBar,
            _unlock,
            _recovery);

        Content = new ScrollViewer
        {
            Content = new Border { Child = form, Width = 380, Margin = new Thickness(24, 80), HorizontalAlignment = HorizontalAlignment.Center },
        };
        _lockoutTimer.Tick += (_, _) => UpdateLockoutState();
        AttachedToVisualTree += (_, _) =>
        {
            UpdateLockoutState();
            Dispatcher.UIThread.Post(() => _secret.Focus(), DispatcherPriority.Input);
        };
        DetachedFromVisualTree += (_, _) => _lockoutTimer.Stop();
    }

    private bool IsPin => _vault.CurrentCredentialType == CredentialType.Pin;

    private async Task TryUnlockAsync()
    {
        if (_busy || !_unlock.IsEnabled) return;
        var secret = _secret.Text ?? "";
        if (secret.Length == 0) return;

        Ui.ShowError(_error, null);
        SetBusy(true);
        UnlockResult result;
        byte[]? factor = null;
        try
        {
            switch (_vault.SecondFactor)
            {
                case SecondFactorKind.KeyFile:
                    var path = _keyFile.Text ?? "";
                    if (path.Length == 0 || !File.Exists(path))
                    {
                        SetBusy(false);
                        Ui.ShowError(_error, "Pick your key file. If it's on a USB stick, plug that in first.");
                        return;
                    }
                    factor = VaultService.KeyFileMaterial(path);
                    break;
                case SecondFactorKind.YubiKey:
                    Ui.ShowError(_error, "Touch your YubiKey if it blinks…");
                    var yk = await YubiKeyHelper.ChallengeResponseAsync(_vault.YubiKeyChallenge);
                    Ui.ShowError(_error, null);
                    if (yk.Response is null)
                    {
                        SetBusy(false);
                        Ui.ShowError(_error, (yk.Error ?? "The YubiKey didn't answer.") +
                            " On Linux the YubiKey also needs its udev rules (the libfido2 or yubikey-personalization package).");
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
            Ui.ShowError(_error, "Couldn't open the vault: " + ex.Message);
            return;
        }
        SetBusy(false);

        switch (result.Status)
        {
            case UnlockStatus.Success:
                if (_vault.SecondFactor == SecondFactorKind.KeyFile) _vault.RememberKeyFilePath(_keyFile.Text ?? "");
                _window.OnUnlocked();
                return;
            case UnlockStatus.WrongSecret:
                _secret.Text = "";
                Ui.ShowError(_error, _vault.SecondFactor switch
                {
                    SecondFactorKind.KeyFile => IsPin ? "Incorrect PIN or key file." : "Incorrect password or key file.",
                    SecondFactorKind.YubiKey => IsPin ? "Incorrect PIN, or a different YubiKey." : "Incorrect password, or a different YubiKey.",
                    _ => IsPin ? "Incorrect PIN." : "Incorrect password.",
                });
                break;
            case UnlockStatus.WrongWindowsAccount:
                Ui.ShowError(_error, "This vault's key is protected for a different user or computer, or your desktop keyring is " +
                                     "locked or not running, so it can't be opened here. Unlock the keyring and try again, or use your " +
                                     "recovery key.");
                break;
        }
        UpdateLockoutState();
        if (_secret.IsEnabled) _secret.Focus();
    }

    private async Task BrowseKeyFileAsync()
    {
        var path = await Dialogs.OpenFileAsync(_window, "Choose your key file");
        if (path is not null)
        {
            _keyFile.Text = path;
            _secret.Focus();
        }
    }

    private async Task RecoveryAsync()
    {
        if (_busy || _vault.GetLockoutRemaining() > TimeSpan.Zero) return;
        var box = Ui.Box("XXXX-XXXX-XXXX-XXXX-XXXX-XXXX-XXXX");
        box.FontFamily = Ui.Mono;
        var error = Ui.Error();
        var dialog = new Dialog("Unlock with recovery key", Ui.Stack(10,
            Ui.Para("Type the recovery key from your printed recovery sheet. Dashes and spaces don't matter. You'll then choose a new " +
                    (IsPin ? "PIN." : "password.")),
            Ui.Labeled("Recovery key", box),
            error), primary: "Unlock");
        dialog.OnPrimary = async () =>
        {
            var result = await _vault.UnlockWithRecoveryKeyAsync(box.Text ?? "");
            if (result.Status == UnlockStatus.Success) return true;
            Ui.ShowError(error, result.Status == UnlockStatus.LockedOut
                ? $"Too many failed attempts. Try again in {result.RetryAfter:m\\:ss}."
                : "That recovery key doesn't match. Check it and try again.");
            return false;
        };
        dialog.Opened += (_, _) => box.Focus();
        var unlocked = await dialog.ShowAsync(_window) == DialogResult.Primary;
        UpdateLockoutState();
        if (!unlocked) return;

        await ChooseNewCredentialAsync();
        _window.OnUnlocked();
    }

    /// <summary>After a recovery-key unlock: a new PIN or password is required (there's no Cancel).</summary>
    private async Task ChooseNewCredentialAsync()
    {
        var pin = new RadioButton { Content = "PIN (4–8 digits)", GroupName = "newtype", IsChecked = IsPin };
        var password = new RadioButton { Content = "Password (8+ characters)", GroupName = "newtype", IsChecked = !IsPin };
        var secret = Ui.Secret();
        var confirm = Ui.Secret();
        var error = Ui.Error();
        var note = "Your recovery key worked. Choose a new way to unlock VaultKeeper on this computer.";
        if (_vault.SecondFactor != SecondFactorKind.None) note += " Your key file or YubiKey requirement is turned off; you can set it up again from the ⋯ menu.";
        var dialog = new Dialog("Choose a new PIN or password", Ui.Stack(12,
            Ui.Para(note),
            Ui.Labeled("Unlock with", Ui.Row(16, pin, password)),
            Ui.Labeled("New PIN / password", secret),
            Ui.Labeled("Confirm", confirm),
            error), primary: "Save", close: null);
        dialog.OnPrimary = async () =>
        {
            var type = password.IsChecked == true ? CredentialType.Password : CredentialType.Pin;
            var problem = CredentialRules.Validate(type, secret.Text ?? "", confirm.Text ?? "");
            Ui.ShowError(error, problem);
            if (problem is not null) return false;
            await _vault.ResetCredentialAfterRecoveryAsync(secret.Text!, type);
            return true;
        };
        // Closing the window without a new PIN isn't allowed: it stays until one is saved.
        dialog.MustAnswer = true;
        await dialog.ShowAsync(_window);
    }

    private void UpdateLockoutState()
    {
        var remaining = _vault.GetLockoutRemaining();
        bool locked = remaining > TimeSpan.Zero;
        _unlock.IsEnabled = !locked && !_busy;
        _secret.IsEnabled = !locked && !_busy;
        _lockout.IsVisible = locked;
        if (locked)
        {
            _lockout.Text = $"Too many failed attempts. Try again in {remaining:m\\:ss}.";
            _lockoutTimer.Start();
        }
        else if (_lockoutTimer.IsEnabled)
        {
            _lockoutTimer.Stop();
            _secret.Focus();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _busyBar.IsVisible = busy;
        _unlock.IsEnabled = !busy;
        _secret.IsEnabled = !busy;
    }
}
