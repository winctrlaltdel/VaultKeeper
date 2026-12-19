using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Windows.Security.Credentials;
using Windows.Security.Credentials.UI;
using Windows.Security.Cryptography;

namespace VaultKeeper.Services;

/// <summary>
/// Windows Hello (fingerprint on the KSI keyboard). Fingerprints are enrolled and stored by Windows;
/// VaultKeeper never sees or stores them.
/// </summary>
public static class WindowsHello
{
    private const string CredentialName = "VaultKeeper";

    // The Windows Hello prompt ("Windows Security") is a window of this class.
    private const string PromptWindowClass = "Credential Dialog Xaml Host";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    private const int AnyProcess = -1; // ASFW_ANY

    /// <summary>
    /// Called by the Firefox relay (which Firefox started, so it may hand out focus): lets VaultKeeper
    /// bring the Windows Hello prompt to the front.
    /// </summary>
    public static void AllowFocusHandoff()
    {
        try { AllowSetForegroundWindow(AnyProcess); } catch { /* best effort */ }
    }

    /// <summary>
    /// The fingerprint reader only listens to the prompt while it's the active window; otherwise Windows
    /// falls back to the PIN. Make the prompt active as soon as it appears.
    /// </summary>
    private static async Task FocusPromptAsync(CancellationToken token)
    {
        IntPtr focused = IntPtr.Zero;
        for (int i = 0; i < 50 && !token.IsCancellationRequested; i++) // up to ~5 seconds
        {
            var prompt = FindWindow(PromptWindowClass, null);
            if (prompt != IntPtr.Zero && prompt != focused)
            {
                SetForegroundWindow(prompt);
                focused = prompt;
            }
            try { await Task.Delay(100, token); } catch (TaskCanceledException) { return; }
        }
    }

    private static async Task<T> WithFocusedPrompt<T>(Func<Task<T>> operation)
    {
        using var cts = new CancellationTokenSource();
        var focusTask = FocusPromptAsync(cts.Token);
        try
        {
            return await operation();
        }
        finally
        {
            cts.Cancel();
            try { await focusTask; } catch { /* ignore */ }
        }
    }

    public static async Task<bool> IsAvailableAsync()
    {
        try
        {
            return await UserConsentVerifier.CheckAvailabilityAsync() == UserConsentVerifierAvailability.Available;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Shows the Windows Hello prompt (fingerprint) for this app's window. True when verified.</summary>
    public static async Task<bool> VerifyAsync(Window owner, string message)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(owner);
        var result = await WithFocusedPrompt(async () =>
            await UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd, message));
        return result == UserConsentVerificationResult.Verified;
    }

    /// <summary>
    /// Signs a challenge with this PC's Windows Hello key (prompts for the fingerprint). The signature is
    /// deterministic, so it can serve as key material. Returns null and an error message on failure.
    /// </summary>
    public static async Task<(byte[]? Signature, string? Error)> SignAsync(byte[] challenge, bool createNewKey)
    {
        if (!await KeyCredentialManager.IsSupportedAsync())
        {
            return (null, "Windows Hello isn't set up on this PC.");
        }

        var credential = createNewKey
            ? await WithFocusedPrompt(async () =>
                await KeyCredentialManager.RequestCreateAsync(CredentialName, KeyCredentialCreationOption.ReplaceExisting))
            : await KeyCredentialManager.OpenAsync(CredentialName);
        if (credential.Status != KeyCredentialStatus.Success)
        {
            return (null, Describe(credential.Status));
        }

        var signed = await WithFocusedPrompt(async () =>
            await credential.Credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(challenge)));
        if (signed.Status != KeyCredentialStatus.Success)
        {
            return (null, Describe(signed.Status));
        }
        CryptographicBuffer.CopyToByteArray(signed.Result, out byte[] signature);
        return (signature, null);
    }

    public static async Task DeleteKeyAsync()
    {
        try { await KeyCredentialManager.DeleteAsync(CredentialName); } catch { /* not there */ }
    }

    private static string Describe(KeyCredentialStatus status) => status switch
    {
        KeyCredentialStatus.UserCanceled => "The fingerprint check was cancelled.",
        KeyCredentialStatus.NotFound => "The Windows Hello key for VaultKeeper is missing. Set up fingerprint + badge again.",
        KeyCredentialStatus.UserPrefersPassword => "Windows Hello was skipped.",
        KeyCredentialStatus.SecurityDeviceLocked => "Windows Hello is locked. Sign in to Windows again and retry.",
        _ => "Windows Hello couldn't complete the check.",
    };
}
