using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>
/// Passkeys (WebAuthn credentials) kept in the vault, stored in the same custom fields KeePassXC uses
/// (KPEX_PASSKEY_*), so they survive a KeePass export and import. VaultKeeper acts as a software
/// authenticator: ES256 (P-256) keys, "none" attestation, user verified by Windows Hello.
/// </summary>
public static class Passkeys
{
    public const string CredentialIdField = "KPEX_PASSKEY_CREDENTIAL_ID";
    public const string PrivateKeyField = "KPEX_PASSKEY_PRIVATE_KEY_PEM";
    public const string RelyingPartyField = "KPEX_PASSKEY_RELYING_PARTY";
    public const string UsernameField = "KPEX_PASSKEY_USERNAME";
    public const string UserHandleField = "KPEX_PASSKEY_USER_HANDLE";
    public static readonly string[] AllFields = { CredentialIdField, PrivateKeyField, RelyingPartyField, UsernameField, UserHandleField };

    // Flags: UP (user present) 0x01, UV (user verified) 0x04, BE (backup eligible) 0x08, BS (backed up) 0x10, AT 0x40.
    private const byte FlagsAssertion = 0x01 | 0x04 | 0x08 | 0x10;
    private const byte FlagsAttestation = FlagsAssertion | 0x40;

    /// <summary>Identifies VaultKeeper as the authenticator model (random, fixed).</summary>
    private static readonly byte[] Aaguid = Convert.FromHexString("5A6F1C0E9B3D4E7FA2C84B1D6E903F27");

    public sealed record StoredPasskey(string CredentialId, string RpId, string Username, string UserHandle, string PrivateKeyPem);

    public static StoredPasskey? Of(EntryData d)
    {
        string? Get(string name) => d.Fields.FirstOrDefault(f => f.Name == name)?.Value;
        var id = Get(CredentialIdField); var rp = Get(RelyingPartyField); var pem = Get(PrivateKeyField);
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(rp) || string.IsNullOrEmpty(pem)) return null;
        return new StoredPasskey(id, rp, Get(UsernameField) ?? "", Get(UserHandleField) ?? "", pem);
    }

    public static bool IsPasskeyField(string name) => AllFields.Contains(name);

    /// <summary>
    /// Is <paramref name="rpId"/> allowed for this page? It must be the page's host or a parent domain of it
    /// (not a bare top-level domain), and the page must be https (or http://localhost).
    /// </summary>
    public static bool IsValidRpId(Uri page, string rpId)
    {
        bool secure = page.Scheme == Uri.UriSchemeHttps || (page.Scheme == Uri.UriSchemeHttp && page.IsLoopback);
        if (!secure || rpId.Length == 0) return false;
        rpId = rpId.ToLowerInvariant();
        var host = page.Host.ToLowerInvariant();
        if (host == rpId) return true;
        return host.EndsWith("." + rpId, StringComparison.Ordinal) && rpId.Contains('.') && !IsLikelyPublicSuffix(rpId);
    }

    private static bool IsLikelyPublicSuffix(string domain)
    {
        var labels = domain.Split('.');
        // "co.uk", "com.au" style two-label suffixes.
        return labels.Length == 2 && labels[0].Length <= 3 && labels[1].Length == 2;
    }

    public static string Origin(Uri page) => page.GetLeftPart(UriPartial.Authority);

    public static byte[] ClientDataJson(string type, string challengeB64Url, string origin) =>
        Encoding.UTF8.GetBytes(new JsonObject
        {
            ["type"] = type,
            ["challenge"] = challengeB64Url,
            ["origin"] = origin,
            ["crossOrigin"] = false,
        }.ToJsonString());

    public sealed record Created(StoredPasskey Passkey, byte[] ClientData, byte[] AttestationObject, byte[] AuthenticatorData, byte[] PublicKeySpki);

    /// <summary>Makes a new passkey for this site and user.</summary>
    public static Created Create(Uri page, string rpId, string userHandleB64Url, string username, string challengeB64Url)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var p = key.ExportParameters(false);

        var cose = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cose.WriteStartMap(5);
        cose.WriteInt32(1); cose.WriteInt32(2);      // kty: EC2
        cose.WriteInt32(3); cose.WriteInt32(-7);     // alg: ES256
        cose.WriteInt32(-1); cose.WriteInt32(1);     // crv: P-256
        cose.WriteInt32(-2); cose.WriteByteString(p.Q.X!);
        cose.WriteInt32(-3); cose.WriteByteString(p.Q.Y!);
        cose.WriteEndMap();
        var coseKey = cose.Encode();

        var authData = new List<byte>();
        authData.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)));
        authData.Add(FlagsAttestation);
        authData.AddRange(new byte[4]); // sign count 0: passkeys that sync don't count
        authData.AddRange(Aaguid);
        authData.Add((byte)(credentialId.Length >> 8));
        authData.Add((byte)credentialId.Length);
        authData.AddRange(credentialId);
        authData.AddRange(coseKey);
        var authBytes = authData.ToArray();

        var att = new CborWriter(CborConformanceMode.Ctap2Canonical);
        att.WriteStartMap(3);
        att.WriteTextString("fmt"); att.WriteTextString("none");
        att.WriteTextString("attStmt"); att.WriteStartMap(0); att.WriteEndMap();
        att.WriteTextString("authData"); att.WriteByteString(authBytes);
        att.WriteEndMap();

        var stored = new StoredPasskey(B64Url(credentialId), rpId, username, userHandleB64Url, key.ExportPkcs8PrivateKeyPem());
        return new Created(stored, ClientDataJson("webauthn.create", challengeB64Url, Origin(page)), att.Encode(), authBytes,
                           key.ExportSubjectPublicKeyInfo());
    }

    public sealed record Assertion(byte[] ClientData, byte[] AuthenticatorData, byte[] Signature);

    /// <summary>Signs a login challenge with a stored passkey.</summary>
    public static Assertion Sign(StoredPasskey passkey, Uri page, string challengeB64Url)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(passkey.PrivateKeyPem);
        var authData = new byte[37];
        SHA256.HashData(Encoding.UTF8.GetBytes(passkey.RpId)).CopyTo(authData, 0);
        authData[32] = FlagsAssertion;
        var clientData = ClientDataJson("webauthn.get", challengeB64Url, Origin(page));
        var signed = authData.Concat(SHA256.HashData(clientData)).ToArray();
        var signature = key.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new Assertion(clientData, authData, signature);
    }

    /// <summary>Adds (or replaces) the passkey fields on an entry.</summary>
    public static void Store(EntryData data, StoredPasskey p)
    {
        data.Fields.RemoveAll(f => IsPasskeyField(f.Name));
        data.Fields.Add(new CustomField(RelyingPartyField, p.RpId, false));
        data.Fields.Add(new CustomField(UsernameField, p.Username, false));
        data.Fields.Add(new CustomField(CredentialIdField, p.CredentialId, true));
        data.Fields.Add(new CustomField(UserHandleField, p.UserHandle, true));
        data.Fields.Add(new CustomField(PrivateKeyField, p.PrivateKeyPem, true));
    }

    public static string B64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
