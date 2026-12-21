using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Platform;

/// <summary>
/// Copying to the clipboard. Passwords are marked so KDE's Klipper and other clipboard managers that honour
/// the hint leave them out of their history, and they're cleared after the time set in Settings if they're
/// still on the clipboard.
/// </summary>
public static class SecureClipboard
{
    private static readonly DataFormat<byte[]> KdePasswordHint = DataFormat.CreateBytesPlatformFormat("x-kde-passwordManagerHint");

    public static TimeSpan SecretLifetime =>
        TimeSpan.FromSeconds(Math.Clamp(VaultService.Instance.Settings.ClipboardClearSeconds, 5, 600));

    private static string? _lastSecret;
    private static DispatcherTimer? _clearTimer;
    private static IClipboard? _clipboard;

    public static async Task CopyAsync(TopLevel? top, string text)
    {
        if (top?.Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(text);
    }

    public static async Task CopySecretAsync(TopLevel? top, string text)
    {
        if (top?.Clipboard is not { } clipboard) return;
        _clipboard = clipboard;
        var item = new DataTransferItem();
        item.Set(DataFormat.Text, text);
        item.Set(KdePasswordHint, "secret"u8.ToArray());
        var transfer = new DataTransfer();
        transfer.Add(item);
        try
        {
            await clipboard.SetDataAsync(transfer);
        }
        catch
        {
            await clipboard.SetTextAsync(text);
        }

        _lastSecret = text;
        _clearTimer?.Stop();
        _clearTimer = new DispatcherTimer { Interval = SecretLifetime };
        _clearTimer.Tick += async (_, _) => await ClearIfOursAsync();
        _clearTimer.Start();
    }

    /// <summary>Clears the clipboard if it still holds the password VaultKeeper put there.</summary>
    public static async Task ClearIfOursAsync()
    {
        var secret = _lastSecret;
        _lastSecret = null;
        _clearTimer?.Stop();
        if (secret is null || _clipboard is null) return;
        try
        {
            if (await _clipboard.TryGetTextAsync() == secret) await _clipboard.ClearAsync();
        }
        catch
        {
            // Another app holds the clipboard; nothing useful to do.
        }
    }
}
