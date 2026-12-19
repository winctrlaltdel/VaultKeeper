using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VaultKeeper.Services;
using Windows.System;

namespace VaultKeeper.Views;

public sealed partial class SetupPage : Page
{
    public SetupPage()
    {
        InitializeComponent();
        Loaded += (_, _) => SecretBox.Focus(FocusState.Programmatic);
    }

    /// <summary>Set when the user is opening a vault synced from another PC instead of creating one.</summary>
    private SyncSetupInput? _join;

    private CredentialType SelectedType => TypeRadio.SelectedIndex == 1 ? CredentialType.Password : CredentialType.Pin;

    private void TypeRadio_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Can fire during InitializeComponent before the boxes exist.
        if (SecretBox is null || ConfirmBox is null || HintText is null || ErrorText is null) return;

        bool pin = SelectedType == CredentialType.Pin;
        SecretBox.Header = pin ? "PIN" : "Master password";
        ConfirmBox.Header = pin ? "Confirm PIN" : "Confirm password";
        SecretBox.MaxLength = ConfirmBox.MaxLength = pin ? CredentialRules.PinMax : 0;
        SecretBox.Password = ConfirmBox.Password = "";
        HintText.Text = pin
            ? "Tip: a 6–8 digit PIN is much harder to guess than 4 digits."
            : "Tip: a passphrase of 4+ random words is strong and easy to remember.";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Box_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (ReferenceEquals(sender, SecretBox)) ConfirmBox.Focus(FocusState.Programmatic);
        else _ = CreateAsync();
    }

    private void Create_Click(object sender, RoutedEventArgs e) => _ = CreateAsync();

    private async Task CreateAsync()
    {
        if (!CreateButton.IsEnabled) return;

        var error = CredentialRules.Validate(SelectedType, SecretBox.Password, ConfirmBox.Password);
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        SetBusy(true);
        try
        {
            if (_join is not null)
            {
                var status = await VaultService.Instance.JoinFromCloudAsync(
                    _join.Location.FolderPath, _join.Location.Provider, _join.Passphrase, SecretBox.Password, SelectedType);
                if (status != SyncSetupStatus.Ok)
                {
                    ErrorText.Text = SyncDialogs.Describe(status, joining: true);
                    ErrorText.Visibility = Visibility.Visible;
                    SetBusy(false);
                    return;
                }
            }
            else
            {
                await VaultService.Instance.CreateAsync(SecretBox.Password, SelectedType);
            }
            App.MainWindow!.OnUnlocked();
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Couldn't create the vault: " + ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            SetBusy(false);
        }
    }

    private async void Join_Click(object sender, RoutedEventArgs e)
    {
        if (!await SyncDialogs.ShowFirstTimeWarningAsync(XamlRoot)) return;

        var input = await SyncDialogs.ShowSetupAsync(XamlRoot, joining: true, async candidate =>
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
        TitleText.Text = "Set up this PC";
        IntroText.Text = "Now choose how you'll unlock VaultKeeper on this PC. It can be different from your other PC. " +
                         "It protects the vault on this PC only; the cloud copy stays locked with your sync passphrase.";
        JoinInfo.Message = $"{input.Location.Provider}: {VaultService.CloudFilePath(input.Location.FolderPath)}";
        JoinInfo.IsOpen = true;
        JoinLink.Visibility = Visibility.Collapsed;
        CreateButton.Content = "Open vault";
        ErrorText.Visibility = Visibility.Collapsed;
        SecretBox.Focus(FocusState.Programmatic);
    }

    private void SetBusy(bool busy)
    {
        Busy.IsActive = busy;
        CreateButton.IsEnabled = !busy;
        SecretBox.IsEnabled = ConfirmBox.IsEnabled = TypeRadio.IsEnabled = !busy;
    }
}
