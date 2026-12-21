using System.Security.Cryptography;
using System.Text;

namespace VaultKeeper.Services;

public enum SecondFactorKind { None, KeyFile, YubiKey }

/// <summary>
/// Extra unlock options:
///  - a second factor (a key file or a YubiKey's HMAC-SHA1 challenge-response) that's needed together with
///    the PIN or password. The factor is mixed into the key that unwraps the vault key, so a PIN alone can't open it.
///  - an emergency recovery key: a long random code, printed on paper, that unlocks the vault if the PIN,
///    key file or YubiKey is lost. It isn't tied to Windows, so it also works after Windows is reinstalled.
/// Neither is synced to the cloud copy.
/// </summary>
public sealed partial class VaultService
{
    private static class FactorMeta
    {
        public const string Kind = "factor2";
        public const string Challenge = "factor2_challenge";
        public const string KeyFilePath = "factor2_keyfile_path";
        public const string RecoveryWrapped = "recovery_wrapped_key";
        public const string RecoverySalt = "recovery_salt";
        public const string RecoveryCreated = "recovery_created";
    }

    private byte[]? _factorMaterial; // what unlocked this session's second factor; needed to re-wrap on PIN changes

    public SecondFactorKind SecondFactor => _db.GetMetaString(FactorMeta.Kind) switch
    {
        "keyfile" => SecondFactorKind.KeyFile,
        "yubikey" => SecondFactorKind.YubiKey,
        _ => SecondFactorKind.None,
    };

    /// <summary>Where the key file was last picked from (a convenience; the file itself is what matters).</summary>
    public string? LastKeyFilePath => _db.GetMetaString(FactorMeta.KeyFilePath);

    public void RememberKeyFilePath(string path) => _db.SetMetaString(FactorMeta.KeyFilePath, path);

    /// <summary>The challenge sent to the YubiKey (random, stored here).</summary>
    public byte[] YubiKeyChallenge => _db.GetMeta(FactorMeta.Challenge) ?? Array.Empty<byte>();

    private void RememberFactor(byte[]? factor)
    {
        if (_factorMaterial is not null) CryptographicOperations.ZeroMemory(_factorMaterial);
        _factorMaterial = factor?.ToArray();
    }

    private byte[]? CurrentFactorOrThrow()
    {
        if (SecondFactor == SecondFactorKind.None) return null;
        return _factorMaterial?.ToArray() ?? throw new InvalidOperationException(
            "Your vault also needs your " + (SecondFactor == SecondFactorKind.KeyFile ? "key file" : "YubiKey") +
            ". Lock VaultKeeper, unlock it with your PIN or password and that, then try again.");
    }

    /// <summary>Mixes the second factor into the key derived from the PIN. Zeroes and replaces the input key.</summary>
    private static byte[] CombineFactor(byte[] kek, byte[]? factor)
    {
        if (factor is null) return kek;
        var prefix = Encoding.UTF8.GetBytes("VaultKeeper/factor2/v1");
        var buffer = new byte[prefix.Length + kek.Length + factor.Length];
        try
        {
            prefix.CopyTo(buffer, 0);
            kek.CopyTo(buffer, prefix.Length);
            factor.CopyTo(buffer, prefix.Length + kek.Length);
            return SHA256.HashData(buffer);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>A key file's contribution: the SHA-256 of its bytes. Any file works; it must never change.</summary>
    public static byte[] KeyFileMaterial(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length == 0) throw new InvalidOperationException("That file is empty, so it can't be used as a key file.");
        return SHA256.HashData(stream);
    }

    /// <summary>Creates a new key file with 64 random bytes (hex text, so it survives being emailed or synced).</summary>
    public static void CreateKeyFile(string path)
    {
        var bytes = CryptoService.RandomBytes(64);
        File.WriteAllText(path, "VaultKeeper key file. Keep a copy somewhere safe; don't edit it.\n" + Convert.ToHexString(bytes) + "\n");
        CryptographicOperations.ZeroMemory(bytes);
    }

    public static byte[] NewYubiKeyChallenge() => CryptoService.RandomBytes(32);

    /// <summary>
    /// Turns the second factor on, changes it or (with kind None) turns it off. Needs the current PIN or
    /// password. For a YubiKey, <paramref name="factor"/> is its response to <paramref name="challenge"/>.
    /// Returns false if the PIN or password is wrong.
    /// </summary>
    public async Task<bool> SetSecondFactorAsync(string currentSecret, SecondFactorKind kind, byte[]? factor, byte[]? challenge = null)
    {
        var key = RequireKey();
        var oldFactor = CurrentFactorOrThrow();
        var (status, verified) = await Task.Run(() => Unwrap(currentSecret, oldFactor));
        if (status != UnlockStatus.Success || verified is null) return false;
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(verified, key)) return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(verified);
        }

        var newFactor = kind == SecondFactorKind.None ? null : factor ?? throw new ArgumentNullException(nameof(factor));
        var record = await Task.Run(() => WrapKey(key, currentSecret, newFactor));
        SaveKeyRecord(record, CurrentCredentialType);
        switch (kind)
        {
            case SecondFactorKind.None:
                _db.DeleteMeta(FactorMeta.Kind, FactorMeta.Challenge, FactorMeta.KeyFilePath);
                break;
            case SecondFactorKind.KeyFile:
                _db.DeleteMeta(FactorMeta.Challenge);
                _db.SetMetaString(FactorMeta.Kind, "keyfile");
                break;
            case SecondFactorKind.YubiKey:
                _db.DeleteMeta(FactorMeta.KeyFilePath);
                _db.SetMetaMany(new Dictionary<string, byte[]>
                {
                    [FactorMeta.Kind] = Encoding.UTF8.GetBytes("yubikey"),
                    [FactorMeta.Challenge] = challenge ?? throw new ArgumentNullException(nameof(challenge)),
                });
                break;
        }
        RememberFactor(newFactor);
        return true;
    }

    // ================================================================ recovery key

    public bool HasRecoveryKey => _db.GetMeta(FactorMeta.RecoveryWrapped) is not null;

    public DateTimeOffset? RecoveryKeyCreated =>
        DateTimeOffset.TryParse(_db.GetMetaString(FactorMeta.RecoveryCreated), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : null;

    private const string RecoveryAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I/L

    /// <summary>
    /// Makes a new recovery key (replacing any earlier one) and returns it formatted in groups,
    /// e.g. "K7QX-M2PA-…". It's shown once and never stored in readable form.
    /// </summary>
    public string CreateRecoveryKey()
    {
        var key = RequireKey();
        var chars = new char[28]; // 28 × log2(31) ≈ 139 bits
        for (int i = 0; i < chars.Length; i++) chars[i] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
        var code = new string(chars);
        var salt = CryptoService.RandomBytes(CryptoService.SaltSize);
        var kek = RecoveryKek(code, salt);
        try
        {
            _db.SetMetaMany(new Dictionary<string, byte[]>
            {
                [FactorMeta.RecoveryWrapped] = CryptoService.Encrypt(kek, key, CryptoService.Aad("recovery-key")),
                [FactorMeta.RecoverySalt] = salt,
                [FactorMeta.RecoveryCreated] = Encoding.UTF8.GetBytes(DateTimeOffset.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture)),
            });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
        return FormatRecoveryKey(code);
    }

    public void RemoveRecoveryKey() =>
        _db.DeleteMeta(FactorMeta.RecoveryWrapped, FactorMeta.RecoverySalt, FactorMeta.RecoveryCreated);

    public static string FormatRecoveryKey(string code) =>
        string.Join("-", Enumerable.Range(0, (code.Length + 3) / 4).Select(i => code.Substring(i * 4, Math.Min(4, code.Length - i * 4))));

    /// <summary>Upper-cases and drops spaces and dashes, so the key can be typed any way.</summary>
    public static string NormalizeRecoveryKey(string typed) =>
        new string(typed.ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());

    private static byte[] RecoveryKek(string code, byte[] salt)
    {
        // The code has ~139 random bits, so it doesn't need slow stretching; Argon2id is used anyway for consistency.
        return CryptoService.DeriveKeyArgon2id("recovery:" + code, salt);
    }

    /// <summary>
    /// Unlocks with the recovery key. On success, call <see cref="ResetCredentialAfterRecoveryAsync"/> to
    /// choose a new PIN or password.
    /// </summary>
    public async Task<UnlockResult> UnlockWithRecoveryKeyAsync(string typed)
    {
        var remaining = GetLockoutRemaining();
        if (remaining > TimeSpan.Zero) return new UnlockResult(UnlockStatus.LockedOut, remaining);
        var wrapped = _db.GetMeta(FactorMeta.RecoveryWrapped);
        var salt = _db.GetMeta(FactorMeta.RecoverySalt);
        if (wrapped is null || salt is null) return new UnlockResult(UnlockStatus.WrongSecret);

        var code = NormalizeRecoveryKey(typed);
        var key = await Task.Run(() =>
        {
            var kek = RecoveryKek(code, salt);
            try { return CryptoService.Decrypt(kek, wrapped, CryptoService.Aad("recovery-key")); }
            catch (CryptographicException) { return null; }
            finally { CryptographicOperations.ZeroMemory(kek); }
        });
        if (key is null) return new UnlockResult(UnlockStatus.WrongSecret, RegisterFailure());
        _db.DeleteMeta(Meta.FailedAttempts, Meta.LockoutUntil);
        _vaultKey = key;
        RememberFactor(null);
        return new UnlockResult(UnlockStatus.Success);
    }

    /// <summary>
    /// After a recovery-key unlock: protects the vault with a new PIN or password on this PC and turns the
    /// second factor off (it may be what was lost). Also re-binds the vault to the current Windows account.
    /// </summary>
    public async Task ResetCredentialAfterRecoveryAsync(string newSecret, CredentialType type)
    {
        var key = RequireKey();
        var record = await Task.Run(() => WrapKey(key, newSecret));
        SaveKeyRecord(record, type);
        _db.DeleteMeta(FactorMeta.Kind, FactorMeta.Challenge, FactorMeta.KeyFilePath);
        RememberFactor(null);
    }
}
