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
            await VaultService.Instance.CreateAsync(SecretBox.Password, SelectedType);
            App.MainWindow!.OnUnlocked();
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Couldn't create the vault: " + ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        Busy.IsActive = busy;
        CreateButton.IsEnabled = !busy;
        SecretBox.IsEnabled = ConfirmBox.IsEnabled = TypeRadio.IsEnabled = !busy;
    }
}
