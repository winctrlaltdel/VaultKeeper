using Yubico.YubiKey;
using Yubico.YubiKey.Otp;

namespace VaultKeeper.Services;

/// <summary>
/// YubiKey HMAC-SHA1 challenge-response (the same method KeePassXC uses). Slot 2 ("long press") has to be
/// set up for HMAC-SHA1 challenge-response first, for example with the free YubiKey Manager app.
/// </summary>
public static class YubiKeyHelper
{
    public sealed record Result(byte[]? Response, string? Error);

    public static Task<Result> ChallengeResponseAsync(byte[] challenge, Action? onTouchNeeded = null) => Task.Run(() =>
    {
        try
        {
            var device = YubiKeyDevice.FindAll().FirstOrDefault();
            if (device is null) return new Result(null, "No YubiKey was found. Plug it in and try again.");
            using var otp = new OtpSession(device);
            if (!otp.IsLongPressConfigured)
                return new Result(null, "Slot 2 of your YubiKey isn't set up. Set it up for HMAC-SHA1 challenge-response with YubiKey Manager, then try again.");
            var response = otp.CalculateChallengeResponse(Slot.LongPress)
                .UseChallenge(challenge)
                .UseYubiOtp(false)
                .UseTouchNotifier(onTouchNeeded ?? (() => { }))
                .GetDataBytes()
                .ToArray();
            return response.Length == 0
                ? new Result(null, "The YubiKey didn't answer. If it's blinking, touch it.")
                : new Result(response, null);
        }
        catch (Exception ex)
        {
            return new Result(null, "The YubiKey couldn't answer: " + ex.Message +
                " If slot 2 is set up for Yubico OTP instead of challenge-response, reconfigure it with YubiKey Manager.");
        }
    });
}
