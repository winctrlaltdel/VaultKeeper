using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using VaultKeeper.Linux.Platform;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Views;

/// <summary>First start: create a vault, or open one that's synced from another computer.</summary>
public sealed class SetupView : UserControl
{
    private readonly MainWindow _window;
    private readonly RadioButton _pin = new() { Content = "PIN (4–8 digits)", GroupName = "type", IsChecked = true };
    private readonly RadioButton _password = new() { Content = "Password (8+ characters)", GroupName = "type" };
    private readonly TextBox _secret = Ui.Secret("Enter a PIN");
    private readonly TextBox _confirm = Ui.Secret("Enter it again");
    private readonly TextBlock _secretLabel = Ui.Text("PIN", 13, opacity: 0.85);
    private readonly TextBlock _confirmLabel = Ui.Text("Confirm PIN", 13, opacity: 0.85);
    private readonly TextBlock _hint = Ui.Muted("Tip: a 6–8 digit PIN is much harder to guess than 4 digits.");
    private readonly TextBlock _keyringNote = Ui.Muted("");
    private readonly TextBlock _error = Ui.Error();
    private readonly TextBlock _title = Ui.Heading("Welcome to VaultKeeper", 26);
    private readonly TextBlock _intro = Ui.Para("Your passwords are stored on this computer, encrypted with AES-256. " +
                                                "Choose how you'll unlock them.");
    private readonly TextBlock _joinInfo = Ui.Muted("");
    private readonly Button _create;
    private readonly Button _joinLink;
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false };
    private SyncSetupInput? _join;

    public SetupView(MainWindow window)
    {
        _window = window;
        _create = Ui.Button("Create vault", CreateAsync, accent: true);
        _create.HorizontalAlignment = HorizontalAlignment.Stretch;
        _create.HorizontalContentAlignment = HorizontalAlignment.Center;
        _joinLink = Ui.Link("Already use VaultKeeper on another computer? Open your synced vault", () => _ = JoinAsync());
        _joinInfo.IsVisible = false;

        _pin.IsCheckedChanged += (_, _) => UpdateType();
        _secret.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _confirm.Focus(); } };
        _confirm.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = CreateAsync(); } };

        if (VaultService.KeyProtector is LinuxKeyProtector protector && !protector.KeyringAvailable)
        {
            _keyringNote.Text = "No desktop keyring (GNOME Keyring or KWallet) was found, so this computer's key is kept in a private " +
                                "file instead. A password protects the vault better than a short PIN in that case.";
        }
        _keyringNote.IsVisible = _keyringNote.Text!.Length > 0;

        var form = Ui.Stack(14,
            _title,
            _intro,
            _joinInfo,
            Ui.Labeled("Unlock with", Ui.Row(16, _pin, _password)),
            Ui.Stack(4, _secretLabel, _secret),
            Ui.Stack(4, _confirmLabel, _confirm),
            _hint,
            _keyringNote,
            _error,
            _busy,
            _create,
            _joinLink);

        Content = new ScrollViewer
        {
            Content = new Border
            {
                Child = form,
                MaxWidth = 460,
                Margin = new Thickness(24, 60),
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        AttachedToVisualTree += (_, _) => _secret.Focus();
    }

    private CredentialType SelectedType => _password.IsChecked == true ? CredentialType.Password : CredentialType.Pin;

    private void UpdateType()
    {
        bool pin = SelectedType == CredentialType.Pin;
        _secretLabel.Text = pin ? "PIN" : "Master password";
        _confirmLabel.Text = pin ? "Confirm PIN" : "Confirm password";
        _secret.PlaceholderText = pin ? "Enter a PIN" : "Enter a password";
        _secret.MaxLength = _confirm.MaxLength = pin ? CredentialRules.PinMax : 0;
        _secret.Text = _confirm.Text = "";
        _hint.Text = pin
            ? "Tip: a 6–8 digit PIN is much harder to guess than 4 digits."
            : "Tip: a passphrase of 4+ random words is strong and easy to remember.";
        Ui.ShowError(_error, null);
    }

    private async Task CreateAsync()
    {
        if (!_create.IsEnabled) return;
        var secret = _secret.Text ?? "";
        var problem = CredentialRules.Validate(SelectedType, secret, _confirm.Text ?? "");
        if (problem is not null)
        {
            Ui.ShowError(_error, problem);
            return;
        }
        SetBusy(true);
        try
        {
            if (_join is not null)
            {
                var status = await VaultService.Instance.JoinFromCloudAsync(
                    _join.Location.FolderPath, _join.Location.Provider, _join.Passphrase, secret, SelectedType);
                if (status != SyncSetupStatus.Ok)
                {
                    Ui.ShowError(_error, SyncDialogs.Describe(status, joining: true));
                    SetBusy(false);
                    return;
                }
            }
            else
            {
                await VaultService.Instance.CreateAsync(secret, SelectedType);
            }
            _window.OnUnlocked();
        }
        catch (Exception ex)
        {
            Ui.ShowError(_error, "Couldn't create the vault: " + ex.Message);
            SetBusy(false);
        }
    }

    private async Task JoinAsync()
    {
        if (!await SyncDialogs.ShowFirstTimeWarningAsync(_window)) return;
        var input = await SyncDialogs.ShowSetupAsync(_window, joining: true, async candidate =>
        {
            try
            {
                var status = await VaultService.Instance.InspectCloudVaultAsync(candidate.Location.FolderPath, candidate.Passphrase);
                return SyncDialogs.Describe(status, joining: true);
            }
            catch (Exception ex)
            {
                return "Couldn't read the synced vault: " + ex.Message;
            }
        });
        if (input is null) return;
        _join = input;
        _title.Text = "Set up this computer";
        _intro.Text = "Now choose how you'll unlock VaultKeeper on this computer. It can be different from your other computer. " +
                      "It protects the vault here only; the cloud copy stays locked with your sync passphrase.";
        _joinInfo.Text = $"{input.Location.Provider}: {VaultService.CloudFilePath(input.Location.FolderPath)}";
        _joinInfo.IsVisible = true;
        _joinLink.IsVisible = false;
        _create.Content = "Open vault";
        Ui.ShowError(_error, null);
        _secret.Focus();
    }

    private void SetBusy(bool busy)
    {
        _busy.IsVisible = busy;
        _create.IsEnabled = !busy;
        _secret.IsEnabled = _confirm.IsEnabled = _pin.IsEnabled = _password.IsEnabled = !busy;
    }
}
