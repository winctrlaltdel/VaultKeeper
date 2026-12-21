using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace VaultKeeper.Services;

/// <summary>
/// Ties a blob to the signed-in user on this computer, so that a copied vault file is useless elsewhere
/// (which is what makes a short PIN reasonable against offline guessing). Windows uses DPAPI; the Linux app
/// supplies its own (the desktop keyring, or a private key file).
/// </summary>
public interface IUserKeyProtector
{
    /// <summary>Protects <paramref name="data"/> for the current user. <paramref name="purpose"/> keeps uses apart.</summary>
    byte[] Protect(byte[] data, byte[] purpose);

    /// <summary>Reverses <see cref="Protect"/>. Throws <see cref="CryptographicException"/> for another user or computer.</summary>
    byte[] Unprotect(byte[] blob, byte[] purpose);
}

/// <summary>Windows Data Protection API, current-user scope.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiUserKeyProtector : IUserKeyProtector
{
    public byte[] Protect(byte[] data, byte[] purpose) =>
        ProtectedData.Protect(data, purpose, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] blob, byte[] purpose) =>
        ProtectedData.Unprotect(blob, purpose, DataProtectionScope.CurrentUser);
}

public sealed partial class VaultService
{
    /// <summary>
    /// How the wrapped vault key is tied to this user. Defaults to DPAPI on Windows; other platforms must set
    /// it before the vault is created or unlocked.
    /// </summary>
    public static IUserKeyProtector KeyProtector { get; set; } = OperatingSystem.IsWindows()
        ? new DpapiUserKeyProtector()
        : new MissingKeyProtector();

    private sealed class MissingKeyProtector : IUserKeyProtector
    {
        public byte[] Protect(byte[] data, byte[] purpose) => throw new PlatformNotSupportedException("No key protector is set for this platform.");
        public byte[] Unprotect(byte[] blob, byte[] purpose) => throw new PlatformNotSupportedException("No key protector is set for this platform.");
    }
}
