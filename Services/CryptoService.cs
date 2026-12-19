using System.Security.Cryptography;
using System.Text;
using KeePassLib.Cryptography.KeyDerivation;

namespace VaultKeeper.Services;

/// <summary>
/// Low-level primitives. Blob format for everything we encrypt:
///   [1 byte version][12 byte nonce][16 byte GCM tag][ciphertext]
/// </summary>
public static class CryptoService
{
    public const int KeySize = 32;      // AES-256
    public const int SaltSize = 16;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    /// <summary>OWASP's current recommendation for PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 600_000;

    private const byte FormatVersion = 1;

    // Argon2id (memory-hard, resists GPU guessing): 64 MiB, 3 passes, 2 lanes.
    public const ulong Argon2Memory = 64UL * 1024 * 1024;
    public const ulong Argon2Iterations = 3;
    public const uint Argon2Parallelism = 2;

    /// <summary>Argon2id key derivation (KeePassLib's implementation, the same one KeePass uses).</summary>
    public static byte[] DeriveKeyArgon2id(string secret, byte[] salt)
    {
        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);
        byte[] message = SHA256.HashData(secretBytes);
        CryptographicOperations.ZeroMemory(secretBytes);
        try
        {
            var kdf = new Argon2Kdf(Argon2Type.ID);
            var parameters = kdf.GetDefaultParameters();
            parameters.SetByteArray(Argon2Kdf.ParamSalt, salt);
            parameters.SetUInt64(Argon2Kdf.ParamIterations, Argon2Iterations);
            parameters.SetUInt64(Argon2Kdf.ParamMemory, Argon2Memory);
            parameters.SetUInt32(Argon2Kdf.ParamParallelism, Argon2Parallelism);
            return kdf.Transform(message, parameters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(message);
        }
    }

    public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

    /// <summary>Turns the PIN/password into a 256-bit key-encryption key.</summary>
    public static byte[] DeriveKey(string secret, byte[] salt, int iterations)
    {
        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(secretBytes, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretBytes);
        }
    }

    public static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData)
    {
        var output = new byte[1 + NonceSize + TagSize + plaintext.Length];
        output[0] = FormatVersion;
        Span<byte> nonce = output.AsSpan(1, NonceSize);
        Span<byte> tag = output.AsSpan(1 + NonceSize, TagSize);
        Span<byte> ciphertext = output.AsSpan(1 + NonceSize + TagSize);

        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
        return output;
    }

    /// <summary>Throws <see cref="CryptographicException"/> if the key is wrong or the data was tampered with.</summary>
    public static byte[] Decrypt(byte[] key, byte[] blob, ReadOnlySpan<byte> associatedData)
    {
        if (blob.Length < 1 + NonceSize + TagSize || blob[0] != FormatVersion)
        {
            throw new CryptographicException("Unsupported or damaged encrypted data.");
        }

        ReadOnlySpan<byte> nonce = blob.AsSpan(1, NonceSize);
        ReadOnlySpan<byte> tag = blob.AsSpan(1 + NonceSize, TagSize);
        ReadOnlySpan<byte> ciphertext = blob.AsSpan(1 + NonceSize + TagSize);

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
        return plaintext;
    }

    /// <summary>
    /// Associated data binds each ciphertext to the row it belongs to, so encrypted blobs
    /// can't be swapped between entries or tables without detection.
    /// </summary>
    public static byte[] Aad(string context) => Encoding.UTF8.GetBytes("VaultKeeper/v1/" + context);
}
