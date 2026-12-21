using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>An SSH private key read from an entry, ready for the agent.</summary>
public sealed record SshKey(string Type, byte[] PublicBlob, byte[] AgentFields, string Comment)
{
    /// <summary>"SHA256:…" as ssh-keygen -l shows it.</summary>
    public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(PublicBlob)).TrimEnd('=');

    public string PublicKeyLine => Type + " " + Convert.ToBase64String(PublicBlob) + (Comment.Length > 0 ? " " + Comment : "");
}

/// <summary>
/// Loads SSH keys from the vault into Windows' OpenSSH agent (the "ssh-agent" service), so ssh, git and
/// scp can use them without the key file being on disk. Keys VaultKeeper added are removed when it locks.
/// </summary>
public static class SshAgent
{
    public const string AutoLoadTag = "ssh-agent";
    private const string PipeName = "openssh-ssh-agent";

    private const byte AgentFailure = 5, AgentSuccess = 6, AddIdentity = 17, RemoveIdentity = 18, AddIdConstrained = 25;
    private const byte ConstrainLifetime = 1;

    private static readonly Dictionary<string, (byte[] Blob, string Title)> Added = new(); // fingerprint -> key

    public static IReadOnlyCollection<string> AddedFingerprints { get { lock (Added) return Added.Keys.ToList(); } }

    // ------------------------------------------------------------ reading keys

    /// <summary>
    /// Finds a private key on the entry: a custom field (such as the SSH key template's "Private key"),
    /// the notes, or an attachment. Returns null if there's none; throws if there is one that can't be used.
    /// </summary>
    public static SshKey? FromEntry(EntryData data)
    {
        var texts = data.Fields.Select(f => f.Value)
            .Append(data.Notes)
            .Concat(data.Attachments.Where(a => a.Data.Length < 64 * 1024).Select(a => Encoding.UTF8.GetString(a.Data)));
        var text = texts.FirstOrDefault(t => t.Contains("-----BEGIN ", StringComparison.Ordinal) && t.Contains("PRIVATE KEY-----", StringComparison.Ordinal));
        return text is null ? null : Parse(text, data.Title);
    }

    public static bool HasKey(EntryData data)
    {
        try { return FromEntry(data) is not null; }
        catch (FormatException) { return true; }
    }

    public static SshKey Parse(string text, string fallbackComment)
    {
        int start = text.IndexOf("-----BEGIN ", StringComparison.Ordinal);
        var pem = text[start..];
        if (pem.StartsWith("-----BEGIN OPENSSH PRIVATE KEY-----", StringComparison.Ordinal))
            return ParseOpenSsh(PemBody(pem, "OPENSSH PRIVATE KEY"), fallbackComment);
        if (pem.Contains("ENCRYPTED", StringComparison.Ordinal))
            throw new FormatException("This key is protected with a passphrase. Remove it with \"ssh-keygen -p -f <file>\" (the vault already encrypts the key), then paste the key again.");
        if (pem.StartsWith("-----BEGIN RSA PRIVATE KEY-----", StringComparison.Ordinal) || pem.StartsWith("-----BEGIN PRIVATE KEY-----", StringComparison.Ordinal) ||
            pem.StartsWith("-----BEGIN EC PRIVATE KEY-----", StringComparison.Ordinal))
            return ParsePem(pem, fallbackComment);
        throw new FormatException("This key format isn't supported. Use an OpenSSH (ed25519, RSA or ECDSA) or PEM private key.");
    }

    private static byte[] PemBody(string pem, string label)
    {
        var begin = $"-----BEGIN {label}-----";
        var end = $"-----END {label}-----";
        int b = pem.IndexOf(begin, StringComparison.Ordinal) + begin.Length;
        int e = pem.IndexOf(end, b, StringComparison.Ordinal);
        if (e < 0) throw new FormatException("The key is incomplete (its END line is missing).");
        return Convert.FromBase64String(new string(pem[b..e].Where(c => !char.IsWhiteSpace(c)).ToArray()));
    }

    private static SshKey ParseOpenSsh(byte[] blob, string fallbackComment)
    {
        var magic = Encoding.ASCII.GetBytes("openssh-key-v1\0");
        if (!blob.AsSpan().StartsWith(magic)) throw new FormatException("This isn't a valid OpenSSH private key.");
        var r = new SshReader(blob, magic.Length);
        var cipher = r.String();
        r.Bytes(); // kdf name
        r.Bytes(); // kdf options
        if (cipher != "none")
            throw new FormatException("This key is protected with a passphrase. Remove it with \"ssh-keygen -p -f <file>\" (the vault already encrypts the key), then paste the key again.");
        if (r.UInt32() != 1) throw new FormatException("Files with more than one key aren't supported.");
        var publicBlob = r.Bytes();
        var priv = new SshReader(r.Bytes(), 0);
        if (priv.UInt32() != priv.UInt32()) throw new FormatException("The key is damaged.");
        int fieldsStart = priv.Position;
        var type = priv.String();
        switch (type)
        {
            case "ssh-ed25519": priv.Bytes(); priv.Bytes(); break;
            case "ssh-rsa": for (int i = 0; i < 6; i++) priv.Bytes(); break;
            case "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521": priv.Bytes(); priv.Bytes(); priv.Bytes(); break;
            default: throw new FormatException($"Key type {type} isn't supported.");
        }
        int fieldsEnd = priv.Position;
        var comment = priv.String();
        var fields = priv.Slice(fieldsStart, fieldsEnd);
        return new SshKey(type, publicBlob, fields, comment.Length > 0 ? comment : fallbackComment);
    }

    private static SshKey ParsePem(string pem, string comment)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            var p = rsa.ExportParameters(true);
            var pub = new SshWriter().String("ssh-rsa").MpInt(p.Exponent!).MpInt(p.Modulus!).ToArray();
            var fields = new SshWriter().String("ssh-rsa").MpInt(p.Modulus!).MpInt(p.Exponent!).MpInt(p.D!)
                .MpInt(p.InverseQ!).MpInt(p.P!).MpInt(p.Q!).ToArray();
            return new SshKey("ssh-rsa", pub, fields, comment);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException) { /* not RSA */ }

        try
        {
            using var ec = ECDsa.Create();
            ec.ImportFromPem(pem);
            var p = ec.ExportParameters(true);
            var (curve, size) = p.Curve.Oid.FriendlyName switch
            {
                "nistP256" or "ECDSA_P256" => ("nistp256", 32),
                "nistP384" or "ECDSA_P384" => ("nistp384", 48),
                "nistP521" or "ECDSA_P521" => ("nistp521", 66),
                var other => throw new FormatException($"Curve {other} isn't supported."),
            };
            var type = "ecdsa-sha2-" + curve;
            var q = new byte[1 + 2 * size];
            q[0] = 4;
            p.Q.X!.CopyTo(q, 1 + size - p.Q.X!.Length);
            p.Q.Y!.CopyTo(q, 1 + 2 * size - p.Q.Y!.Length);
            var pub = new SshWriter().String(type).String(curve).Bytes(q).ToArray();
            var fields = new SshWriter().String(type).String(curve).Bytes(q).MpInt(p.D!).ToArray();
            return new SshKey(type, pub, fields, comment);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new FormatException("The key couldn't be read: " + ex.Message);
        }
    }

    // ------------------------------------------------------------ talking to the agent

    /// <summary>Linux and macOS: the agent socket from SSH_AUTH_SOCK (ssh-agent, gpg-agent, GNOME Keyring, KeePassXC...).</summary>
    private static string? UnixSocketPath =>
        Environment.GetEnvironmentVariable("SSH_AUTH_SOCK") is { Length: > 0 } p ? p : null;

    public static bool IsAgentRunning => OperatingSystem.IsWindows()
        ? File.Exists(@"\\.\pipe\" + PipeName)
        : UnixSocketPath is { } p && File.Exists(p);

    /// <summary>Adds the key. Returns null on success, or a message saying what went wrong.</summary>
    public static async Task<string?> AddAsync(SshKey key, string title, TimeSpan lifetime)
    {
        if (!IsAgentRunning) return AgentMissingMessage;
        var comment = new SshWriter().String(key.Comment).ToArray();
        // Try with a lifetime first (a safety net if VaultKeeper is killed before it can remove the key).
        var constrained = Concat(new[] { AddIdConstrained }, key.AgentFields, comment, new[] { ConstrainLifetime }, BigEndian((uint)lifetime.TotalSeconds));
        var reply = await SendAsync(constrained);
        if (reply != AgentSuccess)
            reply = await SendAsync(Concat(new[] { AddIdentity }, key.AgentFields, comment));
        if (reply != AgentSuccess) return "The SSH agent refused the key.";
        lock (Added) Added[key.Fingerprint] = (key.PublicBlob, title);
        return null;
    }

    public static async Task<bool> RemoveAsync(SshKey key)
    {
        lock (Added) Added.Remove(key.Fingerprint);
        if (!IsAgentRunning) return false;
        return await SendAsync(Concat(new[] { RemoveIdentity }, new SshWriter().Bytes(key.PublicBlob).ToArray())) == AgentSuccess;
    }

    public static bool IsAdded(SshKey key) { lock (Added) return Added.ContainsKey(key.Fingerprint); }

    /// <summary>Removes every key VaultKeeper added (on lock and exit). Synchronous so it can run while closing.</summary>
    public static void RemoveAll()
    {
        List<byte[]> blobs;
        lock (Added) { blobs = Added.Values.Select(v => v.Blob).ToList(); Added.Clear(); }
        if (blobs.Count == 0 || !IsAgentRunning) return;
        foreach (var blob in blobs)
        {
            try { SendAsync(Concat(new[] { RemoveIdentity }, new SshWriter().Bytes(blob).ToArray())).Wait(2000); }
            catch { /* best effort */ }
        }
    }

    public static string AgentMissingMessage => OperatingSystem.IsWindows()
        ? "Windows' SSH agent isn't running. In an administrator PowerShell, run:  Get-Service ssh-agent | Set-Service -StartupType Automatic; Start-Service ssh-agent"
        : "No SSH agent was found (SSH_AUTH_SOCK isn't set). Start one, for example with: systemctl --user enable --now ssh-agent, and set SSH_AUTH_SOCK in your session.";

    private static async Task<byte> SendAsync(byte[] message)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var pipe = await ConnectAsync(cts.Token);
        var framed = Concat(BigEndian((uint)message.Length), message);
        await pipe.WriteAsync(framed, cts.Token);
        await pipe.FlushAsync(cts.Token);
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, cts.Token);
        int length = (int)((uint)header[0] << 24 | (uint)header[1] << 16 | (uint)header[2] << 8 | header[3]);
        if (length <= 0 || length > 256 * 1024) return AgentFailure;
        var body = new byte[length];
        await pipe.ReadExactlyAsync(body, cts.Token);
        CryptographicOperations.ZeroMemory(message);
        CryptographicOperations.ZeroMemory(framed);
        return body[0];
    }

    private static async Task<Stream> ConnectAsync(CancellationToken token)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await pipe.ConnectAsync(token); return pipe; }
            catch { pipe.Dispose(); throw; }
        }
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(UnixSocketPath ?? throw new IOException(AgentMissingMessage)), token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    private static byte[] BigEndian(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        int o = 0;
        foreach (var p in parts) { p.CopyTo(result, o); o += p.Length; }
        return result;
    }

    // ------------------------------------------------------------ SSH wire format

    private sealed class SshReader
    {
        private readonly byte[] _data;
        public int Position { get; private set; }
        public SshReader(byte[] data, int position) { _data = data; Position = position; }

        public uint UInt32()
        {
            if (Position + 4 > _data.Length) throw new FormatException("The key is damaged or incomplete.");
            uint v = (uint)_data[Position] << 24 | (uint)_data[Position + 1] << 16 | (uint)_data[Position + 2] << 8 | _data[Position + 3];
            Position += 4;
            return v;
        }

        public byte[] Bytes()
        {
            int length = (int)UInt32();
            if (length < 0 || Position + length > _data.Length) throw new FormatException("The key is damaged or incomplete.");
            var v = _data.AsSpan(Position, length).ToArray();
            Position += length;
            return v;
        }

        public string String() => Encoding.UTF8.GetString(Bytes());
        public byte[] Slice(int from, int to) => _data.AsSpan(from, to - from).ToArray();
    }

    private sealed class SshWriter
    {
        private readonly MemoryStream _ms = new();
        public SshWriter Bytes(byte[] v) { _ms.Write(BigEndian((uint)v.Length)); _ms.Write(v); return this; }
        public SshWriter String(string s) => Bytes(Encoding.UTF8.GetBytes(s));

        /// <summary>Unsigned big-endian integer as an SSH mpint (leading zero byte if the top bit is set).</summary>
        public SshWriter MpInt(byte[] unsignedBigEndian)
        {
            int i = 0;
            while (i < unsignedBigEndian.Length - 1 && unsignedBigEndian[i] == 0) i++;
            var trimmed = unsignedBigEndian[i..];
            if (trimmed.Length == 1 && trimmed[0] == 0) return Bytes(Array.Empty<byte>());
            return Bytes((trimmed[0] & 0x80) != 0 ? new byte[] { 0 }.Concat(trimmed).ToArray() : trimmed);
        }

        public byte[] ToArray() => _ms.ToArray();
    }
}
