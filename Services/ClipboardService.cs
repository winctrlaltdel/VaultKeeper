using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;

namespace VaultKeeper.Services;

public static class ClipboardService
{
    public static TimeSpan SecretLifetime =>
        TimeSpan.FromSeconds(Math.Clamp(VaultService.Instance.Settings.ClipboardClearSeconds, 5, 600));

    private static string? _lastSecret;
    private static DispatcherQueueTimer? _clearTimer;

    /// <summary>Copies ordinary text (username, URL).</summary>
    public static void Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    /// <summary>
    /// Copies a password: kept out of Windows clipboard history and cloud sync,
    /// and cleared after <see cref="SecretLifetime"/> if it's still on the clipboard.
    /// </summary>
    public static void CopySecret(string text, DispatcherQueue dispatcher)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContentWithOptions(package, new ClipboardContentOptions
        {
            IsAllowedInHistory = false,
            IsRoamable = false,
        });

        _lastSecret = text;
        _clearTimer?.Stop();
        _clearTimer = dispatcher.CreateTimer();
        _clearTimer.Interval = SecretLifetime;
        _clearTimer.IsRepeating = false;
        _clearTimer.Tick += async (_, _) => await ClearIfOursAsync();
        _clearTimer.Start();
    }

    public static async Task ClearIfOursAsync()
    {
        var secret = _lastSecret;
        _lastSecret = null;
        _clearTimer?.Stop();
        if (secret is null) return;

        try
        {
            var content = Clipboard.GetContent();
            if (content.Contains(StandardDataFormats.Text) && await content.GetTextAsync() == secret)
            {
                Clipboard.Clear();
            }
        }
        catch
        {
            // Clipboard can be briefly locked by another app; nothing useful to do.
        }
    }
}
