using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using VaultKeeper.Services;

namespace VaultKeeper.Linux.Platform;

/// <summary>
/// The Linux stand-in for Windows DPAPI. A random 256-bit device key is kept in the desktop keyring
/// (Secret Service: GNOME Keyring, KWallet, KeePassXC...) through libsecret's <c>secret-tool</c>. Without a
/// keyring it falls back to a private key file (mode 0600) in ~/.config/VaultKeeper, outside the vault's folder.
/// Protected blobs say which store holds their key, so a vault keeps opening the way it was set up.
/// </summary>
public sealed class LinuxKeyProtector : IUserKeyProtector
{
    private static readonly byte[] Magic = "VKLX"u8.ToArray();
    private const byte Version = 1;
    private const byte StoreKeyring = 1, StoreFile = 2;
    private const string Attributes = "application vaultkeeper type device-key";

    private byte[]? _keyringKey;
    private byte[]? _fileKey;

    public static string KeyFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VaultKeeper", "device.key");

    /// <summary>True when the desktop keyring can be used (checked once, the first time it's needed).</summary>
    public bool KeyringAvailable => _keyringAvailable ??= ProbeKeyring();
    private bool? _keyringAvailable;

    public byte[] Protect(byte[] data, byte[] purpose)
    {
        byte store;
        byte[] key;
        if (KeyringAvailable && (TryKeyringKey(create: true) is { } k))
        {
            store = StoreKeyring;
            key = k;
        }
        else
        {
            store = StoreFile;
            key = FileKey(create: true) ?? throw new CryptographicException("Couldn't create the device key file.");
        }
        var sealedData = CryptoService.Encrypt(key, data, Aad(purpose, store));
        var result = new byte[Magic.Length + 2 + sealedData.Length];
        Magic.CopyTo(result, 0);
        result[4] = Version;
        result[5] = store;
        sealedData.CopyTo(result, 6);
        return result;
    }

    public byte[] Unprotect(byte[] blob, byte[] purpose)
    {
        if (blob.Length < 6 || !blob.AsSpan(0, 4).SequenceEqual(Magic) || blob[4] != Version)
            throw new CryptographicException("This vault was protected on another operating system or user account.");
        byte store = blob[5];
        var key = store switch
        {
            StoreKeyring => TryKeyringKey(create: false)
                ?? throw new CryptographicException("The desktop keyring doesn't have VaultKeeper's device key (or it's locked)."),
            StoreFile => FileKey(create: false)
                ?? throw new CryptographicException("VaultKeeper's device key file is missing: " + KeyFilePath),
            _ => throw new CryptographicException("Unknown key store."),
        };
        return CryptoService.Decrypt(key, blob[6..], Aad(purpose, store));
    }

    private static byte[] Aad(byte[] purpose, byte store)
    {
        var aad = new byte[purpose.Length + 1];
        purpose.CopyTo(aad, 0);
        aad[^1] = store;
        return aad;
    }

    // ------------------------------------------------------------ keyring (libsecret)

    private static bool ProbeKeyring()
    {
        if (Environment.GetEnvironmentVariable("VAULTKEEPER_NO_KEYRING") == "1") return false;
        if (FindSecretTool() is null) return false;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"))
            && !File.Exists($"/run/user/{GetUid()}/bus")) return false;
        // A lookup with no match exits 1 quickly; a missing Secret Service fails with an error on stderr.
        var (code, _, err) = Run(FindSecretTool()!, "lookup application vaultkeeper type probe", null, TimeSpan.FromSeconds(10));
        return code == 0 || (code == 1 && string.IsNullOrWhiteSpace(err));
    }

    private byte[]? TryKeyringKey(bool create)
    {
        if (_keyringKey is not null) return _keyringKey;
        var tool = FindSecretTool();
        if (tool is null) return null;
        // The keyring may ask the user to unlock it, so allow time for that.
        var (code, output, _) = Run(tool, "lookup " + Attributes, null, TimeSpan.FromMinutes(2));
        if (code == 0 && TryDecodeKey(output.Trim()) is { } existing) return _keyringKey = existing;
        if (!create) return null;

        var fresh = CryptoService.RandomBytes(32);
        var encoded = Convert.ToBase64String(fresh);
        var (storeCode, _, _) = Run(tool, "store --label=\"VaultKeeper device key\" " + Attributes, encoded, TimeSpan.FromMinutes(2));
        if (storeCode != 0) return null;
        // Read it back so we only rely on what the keyring really kept.
        var (checkCode, check, _) = Run(tool, "lookup " + Attributes, null, TimeSpan.FromMinutes(2));
        if (checkCode != 0 || TryDecodeKey(check.Trim()) is not { } kept || !kept.AsSpan().SequenceEqual(fresh)) return null;
        return _keyringKey = kept;
    }

    private static byte[]? TryDecodeKey(string text)
    {
        try
        {
            var bytes = Convert.FromBase64String(text);
            return bytes.Length == 32 ? bytes : null;
        }
        catch (FormatException) { return null; }
    }

    private static string? FindSecretTool()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin").Split(':'))
        {
            var path = Path.Combine(dir, "secret-tool");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    // ------------------------------------------------------------ key file fallback

    private byte[]? FileKey(bool create)
    {
        if (_fileKey is not null) return _fileKey;
        try
        {
            if (File.Exists(KeyFilePath))
            {
                var existing = TryDecodeKey(File.ReadAllText(KeyFilePath).Trim());
                if (existing is not null) return _fileKey = existing;
                if (!create) return null;
            }
            if (!create) return null;

            var dir = Path.GetDirectoryName(KeyFilePath)!;
            Directory.CreateDirectory(dir);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var fresh = CryptoService.RandomBytes(32);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(KeyFilePath, options))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(Convert.ToBase64String(fresh));
            }
            return _fileKey = fresh;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------ helpers

    private static int GetUid()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                    return int.Parse(line.Split('\t', StringSplitOptions.RemoveEmptyEntries)[1]);
        }
        catch { /* not Linux */ }
        return 0;
    }

    private static (int Code, string Output, string Error) Run(string file, string arguments, string? input, TimeSpan timeout)
    {
        try
        {
            var psi = new ProcessStartInfo(file, arguments)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(psi)!;
            if (input is not null) process.StandardInput.Write(input);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(); } catch { }
                return (-1, "", "timed out");
            }
            return (process.ExitCode, output.Result, error.Result);
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}
