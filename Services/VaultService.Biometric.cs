using System.Security.Cryptography;
using System.Text;

namespace VaultKeeper.Services;

public enum BiometricMode { None, HelloKey, HelloConsent }

/// <summary>
/// Fingerprint + badge unlock. The vault key is wrapped with a key derived from BOTH:
///  - Windows Hello: a signature from this PC's Hello key (HelloKey mode), or, if this PC can't provide
///    one, a random secret protected by Windows (DPAPI) and released after a Hello check (HelloConsent mode);
///  - the badge number typed by the WAVE ID reader.
/// Neither alone can unlock the vault. Nothing here is synced to the cloud.
/// </summary>
public sealed partial class VaultService
{
    private static class BioMeta
    {
        public const string Mode = "bio_mode";
        public const string Challenge = "bio_challenge";
        public const string Secret = "bio_secret";
        public const string WrappedKey = "bio_wrapped_key";
    }

    private static readonly byte[] BioEntropy = Encoding.UTF8.GetBytes("VaultKeeper/bio-secret/v1");
    public const int MinBadgeLength = 4;

    public BiometricMode BiometricMode => _db.GetMetaString(BioMeta.Mode) switch
    {
        "hello-key" when _db.GetMeta(BioMeta.WrappedKey) is not null => BiometricMode.HelloKey,
        "hello-consent" when _db.GetMeta(BioMeta.WrappedKey) is not null => BiometricMode.HelloConsent,
        _ => BiometricMode.None,
    };

    public bool IsBiometricEnrolled => BiometricMode != BiometricMode.None;

    /// <summary>Random challenge signed by the Windows Hello key; created on first use.</summary>
    public byte[] GetOrCreateBioChallenge()
    {
        var existing = _db.GetMeta(BioMeta.Challenge);
        if (existing is not null) return existing;
        var challenge = CryptoService.RandomBytes(32);
        _db.SetMetaMany(new Dictionary<string, byte[]> { [BioMeta.Challenge] = challenge });
        return challenge;
    }

    /// <summary>Enrolls using a Windows Hello signature (preferred).</summary>
    public void EnrollBiometricWithHelloKey(byte[] signature, string badge) =>
        Enroll("hello-key", signature, badge, extra: null);

    /// <summary>Enrolls with a Windows-protected secret released after a Hello check (fallback).</summary>
    public void EnrollBiometricWithConsent(string badge)
    {
        var secret = CryptoService.RandomBytes(32);
        try
        {
            var protectedSecret = ProtectedData.Protect(secret, BioEntropy, DataProtectionScope.CurrentUser);
            Enroll("hello-consent", secret, badge, extra: protectedSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private void Enroll(string mode, byte[] material, string badge, byte[]? extra)
    {
        if (badge.Trim().Length < MinBadgeLength) throw new ArgumentException("The badge wasn't read. Tap it again.");
        var key = RequireKey();
        var bioKey = DeriveBioKey(material, badge);
        try
        {
            var values = new Dictionary<string, byte[]>
            {
                [BioMeta.Mode] = Encoding.UTF8.GetBytes(mode),
                [BioMeta.WrappedKey] = CryptoService.Encrypt(bioKey, key, CryptoService.Aad("bio-key")),
            };
            if (extra is not null) values[BioMeta.Secret] = extra;
            _db.SetMetaMany(values);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bioKey);
        }
    }

    public void RemoveBiometric() =>
        _db.DeleteMeta(BioMeta.Mode, BioMeta.WrappedKey, BioMeta.Secret, BioMeta.Challenge);

    /// <summary>Unlock with a Hello signature (HelloKey mode).</summary>
    public UnlockResult UnlockWithHelloKey(byte[] signature, string badge) => UnlockBio(signature, badge);

    /// <summary>Unlock after a successful Hello check (HelloConsent mode).</summary>
    public UnlockResult UnlockWithConsent(string badge)
    {
        var protectedSecret = _db.GetMeta(BioMeta.Secret);
        if (protectedSecret is null) return new UnlockResult(UnlockStatus.WrongSecret);
        byte[] secret;
        try
        {
            secret = ProtectedData.Unprotect(protectedSecret, BioEntropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return new UnlockResult(UnlockStatus.WrongWindowsAccount);
        }
        try
        {
            return UnlockBio(secret, badge);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private UnlockResult UnlockBio(byte[] material, string badge)
    {
        var remaining = GetLockoutRemaining();
        if (remaining > TimeSpan.Zero) return new UnlockResult(UnlockStatus.LockedOut, remaining);

        var wrapped = _db.GetMeta(BioMeta.WrappedKey);
        if (wrapped is null) return new UnlockResult(UnlockStatus.WrongSecret);

        var bioKey = DeriveBioKey(material, badge);
        try
        {
            var key = CryptoService.Decrypt(bioKey, wrapped, CryptoService.Aad("bio-key"));
            _db.DeleteMeta(Meta.FailedAttempts, Meta.LockoutUntil);
            _vaultKey = key;
            return new UnlockResult(UnlockStatus.Success);
        }
        catch (CryptographicException)
        {
            return new UnlockResult(UnlockStatus.WrongSecret, RegisterFailure());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bioKey);
        }
    }

    private static byte[] DeriveBioKey(byte[] material, string badge)
    {
        var badgeBytes = Encoding.UTF8.GetBytes(badge.Trim());
        var prefix = Encoding.UTF8.GetBytes("VaultKeeper/bio/v1");
        var buffer = new byte[prefix.Length + 1 + material.Length + 1 + badgeBytes.Length];
        try
        {
            int o = 0;
            prefix.CopyTo(buffer, o); o += prefix.Length + 1;
            material.CopyTo(buffer, o); o += material.Length + 1;
            badgeBytes.CopyTo(buffer, o);
            return SHA256.HashData(buffer);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            CryptographicOperations.ZeroMemory(badgeBytes);
        }
    }
}
