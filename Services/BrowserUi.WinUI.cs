using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

public sealed partial class BrowserRequestHandler
{
    public BrowserRequestHandler(MainWindow window) : this(new WinUiBrowserUi(window)) { }
}

/// <summary>The Windows side of <see cref="IBrowserUi"/>: Windows Hello and WinUI dialogs.</summary>
public sealed class WinUiBrowserUi : IBrowserUi
{
    private readonly MainWindow _window;

    public WinUiBrowserUi(MainWindow window) => _window = window;

    public string UnavailableMessage => "Windows Hello (fingerprint) isn't available on this PC.";
    public string CancelledMessage => "The fingerprint check was cancelled.";

    public async Task<UserCheck> VerifyUserAsync(string reason)
    {
        if (!await WindowsHello.IsAvailableAsync()) return UserCheck.Unavailable;
        return await WindowsHello.VerifyAsync(_window, reason) ? UserCheck.Passed : UserCheck.Cancelled;
    }

    public void MarkActivity() => _window.MarkActivity();

    public void NotifyExternalChange(string message) => _window.NotifyExternalChange(message);

    public async Task<bool?> ConfirmPairingAsync(string code)
    {
        if (_window.Content?.XamlRoot is not XamlRoot root) return null;
        try
        {
            _window.Activate();
            var dialog = new ContentDialog
            {
                Title = "Connect a browser to VaultKeeper?",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "The VaultKeeper add-on in your browser (Firefox, Chrome or Edge) wants to fill in your saved logins.\n\n" +
                           $"Check that the browser shows the same code:   {code}\n\n" +
                           "Every auto-login still asks for your fingerprint. Only connect if you just clicked Connect in the browser.",
                },
                PrimaryButtonText = "Connect",
                CloseButtonText = "Don't connect",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = root,
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<VaultEntry?> ChoosePasskeyAsync(string rpId, List<VaultEntry> entries)
    {
        if (_window.Content?.XamlRoot is not XamlRoot root) return null;
        _window.Activate();
        var list = new ListView { ItemsSource = entries, SelectedIndex = 0, SelectionMode = ListViewSelectionMode.Single };
        list.DisplayMemberPath = nameof(VaultEntry.Subtitle);
        var dialog = new ContentDialog
        {
            Title = $"Choose a passkey for {rpId}",
            Content = list,
            PrimaryButtonText = "Sign in",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
        };
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? list.SelectedItem as VaultEntry : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
