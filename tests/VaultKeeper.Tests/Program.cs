using System.Text;
using VaultKeeper.Helpers;
using VaultKeeper.Models;
using VaultKeeper.Services;

// Minimal self-checking runner: every Check that fails is printed, and the exit code is the failure count.
int failures = 0, passed = 0;
void Check(bool ok, string what)
{
    if (ok) passed++;
    else { failures++; Console.WriteLine("FAIL: " + what); }
}
void Test(string name, Action body)
{
    try { body(); Console.WriteLine("ran   " + name); }
    catch (Exception ex) { failures++; Console.WriteLine($"FAIL: {name} threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
}

var dir = Path.Combine(Path.GetTempPath(), "VaultKeeperTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
string Write(string name, string text) { var p = Path.Combine(dir, name); File.WriteAllText(p, text, new UTF8Encoding(true)); return p; }

// ---------------------------------------------------------------- CSV parsing

Test("CSV parser handles quotes, commas and line breaks", () =>
{
    var rows = ImportExport.ParseCsv("a,b,c\r\n\"x, y\",\"say \"\"hi\"\"\",\"line1\nline2\"\n");
    Check(rows.Count == 2, "two rows");
    Check(rows[1][0] == "x, y", "comma in quotes");
    Check(rows[1][1] == "say \"hi\"", "doubled quotes");
    Check(rows[1][2] == "line1\nline2", "newline in quotes");
});

Test("Bitwarden CSV", () =>
{
    var p = Write("bw.csv",
        "folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\n" +
        "Social/Fun,1,login,Twitter,,,0,https://twitter.com,me@x.com,pw1,JBSWY3DPEHPK3PXP\n" +
        ",,note,My note,secret text,,0,,,,\n");
    var r = ImportExport.ImportCsv(p);
    Check(r.Format == "Bitwarden CSV", "format detected: " + r.Format);
    Check(r.Entries.Count == 2, "2 entries");
    var t = r.Entries[0];
    Check(t.Data.Title == "Twitter" && t.Data.Username == "me@x.com" && t.Data.Password == "pw1" && t.Data.Url == "https://twitter.com", "login fields");
    Check(t.FolderPath.SequenceEqual(new[] { "Social", "Fun" }), "nested folder path");
    Check(t.Data.Fields.Any(f => f.Name == "TOTP" && f.Protected && f.Value == "JBSWY3DPEHPK3PXP"), "TOTP kept as protected field");
    Check(t.Data.Fields.All(f => f.Name != "favorite"), "bookkeeping column ignored");
    Check(r.Entries[1].Data.EntryType == "note" && r.Entries[1].Data.Notes == "secret text", "secure note");
});

Test("Firefox CSV gets titles from the site", () =>
{
    var p = Write("ff.csv",
        "\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\",\"timeCreated\",\"timeLastUsed\",\"timePasswordChanged\"\n" +
        "\"https://www.example.com\",\"bob\",\"pw\",,\"https://www.example.com\",\"{1}\",\"1\",\"1\",\"1\"\n");
    var r = ImportExport.ImportCsv(p);
    Check(r.Format == "Firefox CSV", "format: " + r.Format);
    Check(r.Entries.Single().Data.Title == "example.com", "title from host: " + r.Entries.Single().Data.Title);
    Check(r.Entries.Single().Data.Fields.Count == 0, "no junk fields");
});

Test("KeePassXC CSV drops the root group", () =>
{
    var p = Write("kpx.csv",
        "\"Group\",\"Title\",\"Username\",\"Password\",\"URL\",\"Notes\",\"TOTP\",\"Icon\",\"Last Modified\",\"Created\"\n" +
        "\"Root/Work\",\"Mail\",\"me\",\"pw\",\"https://mail\",\"\",\"\",\"0\",\"2024\",\"2024\"\n");
    var r = ImportExport.ImportCsv(p);
    Check(r.Format == "KeePassXC CSV", "format: " + r.Format);
    Check(r.Entries.Single().FolderPath.SequenceEqual(new[] { "Work" }), "path Work");
});

Test("Chrome CSV and a file with no usable columns", () =>
{
    var r = ImportExport.ImportCsv(Write("chrome.csv", "name,url,username,password,note\nsite,https://a.b,u,p,n\n"));
    Check(r.Format == "Chrome / Edge CSV", "format: " + r.Format);
    bool threw = false;
    try { ImportExport.ImportCsv(Write("bad.csv", "foo,bar\n1,2\n")); } catch (ImportException) { threw = true; }
    Check(threw, "rejects a CSV without username/password columns");
});

// ---------------------------------------------------------------- Bitwarden JSON

Test("Bitwarden JSON with login, card, hidden field and history", () =>
{
    var p = Write("bw.json", """
    { "encrypted": false,
      "folders": [ { "id": "f1", "name": "Banking" } ],
      "items": [
        { "type": 1, "name": "Bank", "folderId": "f1", "notes": "n",
          "login": { "username": "u", "password": "new", "totp": "otpauth://totp/x?secret=ABC", "uris": [ { "uri": "https://bank" }, { "uri": "https://bank2" } ] },
          "fields": [ { "name": "PIN", "value": "1234", "type": 1 } ],
          "passwordHistory": [ { "lastUsedDate": "2024-01-01T00:00:00Z", "password": "old" } ] },
        { "type": 3, "name": "Visa", "card": { "cardholderName": "A B", "number": "4111", "expMonth": "3", "expYear": "2029", "code": "123", "brand": "Visa" } }
      ] }
    """);
    var r = ImportExport.ImportBitwardenJson(p);
    Check(r.Entries.Count == 2, "2 items");
    var bank = r.Entries[0];
    Check(bank.FolderPath.SequenceEqual(new[] { "Banking" }), "folder");
    Check(bank.Data.Url == "https://bank" && bank.Data.Fields.Any(f => f.Name == "URL 2"), "uris");
    Check(bank.Data.Fields.Any(f => f.Name == "PIN" && f.Protected), "hidden field protected");
    Check(bank.Data.PasswordHistory.Single().Password == "old", "password history");
    var card = r.Entries[1].Data;
    Check(card.EntryType == "card", "card type");
    Check(card.Fields.Any(f => f.Name == "Card number" && f.Value == "4111" && f.Protected), "card number");
    Check(card.Fields.Any(f => f.Name == "Expiry (MM/YY)" && f.Value == "03/29"), "expiry " + string.Join(";", card.Fields.Select(f => f.Name + "=" + f.Value)));
    bool threw = false;
    try { ImportExport.ImportBitwardenJson(Write("enc.json", "{\"encrypted\": true, \"items\": []}")); } catch (ImportException) { threw = true; }
    Check(threw, "encrypted export rejected");
});

// ---------------------------------------------------------------- KeePass round trip

var folders = new List<VaultFolder>
{
    new("a", "Work", 0),
    new("b", "Servers", 1, "a"),
    new("c", "Home", 2),
};
EntryData Sample(string title, string pw) => new()
{
    Title = title, Username = "user-" + title, Password = pw, Url = "https://" + title + ".example",
    Notes = "notes for " + title, Tags = new() { "t1", "t2" },
    ExpiresEnabled = true, ExpiresOn = new DateOnly(2030, 5, 17),
    Fields = new() { new("PIN", "9999", true), new("Account no", "42", false) },
    Attachments = new() { new("key.txt", Encoding.UTF8.GetBytes("license-123"), DateTimeOffset.UtcNow) },
    PasswordHistory = new() { new("older", DateTimeOffset.UtcNow.AddDays(-1)), new("oldest", DateTimeOffset.UtcNow.AddDays(-10)) },
};
var now = DateTimeOffset.UtcNow;
var entries = new List<VaultEntry>
{
    new("e1", "b", Sample("db1", "pw-db1"), now, now),
    new("e2", null, Sample("loose", "pw-loose"), now, now),
    new("e3", "c", new EntryData { Title = "trashed", Password = "x", DeletedUtc = now }, now, now),
};

Test("KeePass export and import round trip", () =>
{
    var kdbx = Path.Combine(dir, "export.kdbx");
    ImportExport.ExportKdbx(kdbx, "correct horse", null, folders, entries);
    Check(File.Exists(kdbx), "file written");

    bool wrong = false;
    try { ImportExport.ImportKdbx(kdbx, "wrong", null); } catch (ImportException ex) { wrong = ex.Message.Contains("wrong"); }
    Check(wrong, "wrong password reported");

    var r = ImportExport.ImportKdbx(kdbx, "correct horse", null);
    Check(r.Entries.Count == 2, "trashed entry left out, got " + r.Entries.Count);
    var db1 = r.Entries.Single(e => e.Data.Title == "db1");
    Check(db1.FolderPath.SequenceEqual(new[] { "Work", "Servers" }), "nested group path: " + string.Join("/", db1.FolderPath));
    var d = db1.Data;
    Check(d.Username == "user-db1" && d.Password == "pw-db1" && d.Url == "https://db1.example" && d.Notes == "notes for db1", "standard fields");
    Check(d.Tags.OrderBy(t => t).SequenceEqual(new[] { "t1", "t2" }), "tags: " + string.Join(",", d.Tags));
    Check(d.ExpiresEnabled && d.ExpiresOn == new DateOnly(2030, 5, 17), "expiry " + d.ExpiresOn);
    Check(d.Fields.Any(f => f.Name == "PIN" && f.Value == "9999" && f.Protected), "protected custom field");
    Check(d.Fields.Any(f => f.Name == "Account no" && f.Value == "42" && !f.Protected), "plain custom field");
    Check(d.Attachments.SingleOrDefault()?.Name == "key.txt" && Encoding.UTF8.GetString(d.Attachments[0].Data) == "license-123", "attachment");
    Check(d.PasswordHistory.Select(h => h.Password).SequenceEqual(new[] { "older", "oldest" }), "history newest first: " + string.Join(",", d.PasswordHistory.Select(h => h.Password)));
    Check(r.Entries.Single(e => e.Data.Title == "loose").FolderPath.Count == 0, "root entry has no folder");
});

Test("KeePass with a key file", () =>
{
    var keyFile = Write("my.key", "some random key file content 1234567890");
    var kdbx = Path.Combine(dir, "withkey.kdbx");
    ImportExport.ExportKdbx(kdbx, "pw12345678", keyFile, folders, entries);
    bool needsKey = false;
    try { ImportExport.ImportKdbx(kdbx, "pw12345678", null); } catch (ImportException) { needsKey = true; }
    Check(needsKey, "password alone is not enough");
    Check(ImportExport.ImportKdbx(kdbx, "pw12345678", keyFile).Entries.Count == 2, "opens with password + key file");
});

// ---------------------------------------------------------------- CSV round trip

Test("CSV export and import round trip, formula cells neutralised", () =>
{
    var list = new List<VaultEntry>(entries)
    {
        new("e4", "a", new EntryData { Title = "=HYPERLINK(\"x\")", Username = "a,b", Password = "p\"q", Notes = "multi\nline" }, now, now),
    };
    var csv = Path.Combine(dir, "export.csv");
    ImportExport.ExportCsv(csv, folders, list);
    var text = File.ReadAllText(csv);
    Check(!text.Contains("trashed"), "trash not exported");
    Check(text.Contains("'=HYPERLINK"), "formula prefixed");
    var r = ImportExport.ImportCsv(csv);
    Check(r.Entries.Count == 3, "3 back, got " + r.Entries.Count);
    var e4 = r.Entries.Single(e => e.Data.Username == "a,b");
    Check(e4.Data.Password == "p\"q" && e4.Data.Notes == "multi\nline", "quotes and line breaks survive");
    Check(r.Entries.Single(e => e.Data.Title == "db1").FolderPath.SequenceEqual(new[] { "Work", "Servers" }), "folder path survives");
});

// ---------------------------------------------------------------- folder tree and generators

Test("Folder tree order, paths and loops", () =>
{
    var loop = new List<VaultFolder> { new("x", "X", 0, "y"), new("y", "Y", 1, "x"), new("z", "Z", 2, "missing") };
    var order = FolderTree.Order(loop);
    Check(order.Count == 3, "all folders shown even with a parent loop, got " + order.Count);
    var tree = FolderTree.Order(folders);
    Check(tree.Select(n => n.Path).SequenceEqual(new[] { "Home", "Work", "Work / Servers" }), "order: " + string.Join(" | ", tree.Select(n => n.Path)));
    Check(FolderTree.SelfAndDescendants(folders, "a").SetEquals(new[] { "a", "b" }), "descendants");
});

Test("Password generator", () =>
{
    var pw = PasswordGenerator.Generate(32, true, true, true, true, true);
    Check(pw.Length == 32, "length");
    Check(pw.Any(char.IsLower) && pw.Any(char.IsUpper) && pw.Any(char.IsDigit) && pw.Any(c => !char.IsLetterOrDigit(c)), "every chosen set present: " + pw);
    Check(!pw.Any(c => "Il1O0".Contains(c)), "no look-alikes");
});

// ---------------------------------------------------------------- 2FA codes and password health

Test("TOTP codes match RFC 6238", () =>
{
    // RFC 6238 appendix B: SHA-1 secret "12345678901234567890", 8 digits.
    var t = TotpSettings.TryParse("otpauth://totp/Example:alice@example.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8&issuer=Example")!;
    Check(t.Code(DateTimeOffset.FromUnixTimeSeconds(59)) == "94287082", "T=59 -> 94287082, got " + t.Code(DateTimeOffset.FromUnixTimeSeconds(59)));
    Check(t.Code(DateTimeOffset.FromUnixTimeSeconds(1111111109)) == "07081804", "T=1111111109");
    Check(t.Code(DateTimeOffset.FromUnixTimeSeconds(20000000000)) == "65353130", "T=20000000000");
    Check(t.Issuer == "Example" && t.Account == "alice@example.com", "issuer and account");
    var plain = TotpSettings.TryParse("gezd gnbv gy3t qojq gezd gnbv gy3t qojq")!;
    Check(plain is not null && plain.Digits == 6 && plain.Code(DateTimeOffset.FromUnixTimeSeconds(59)) == "287082", "plain Base32 secret, 6 digits");
    Check(TotpSettings.TryParse("not a secret!") is null, "junk rejected");
    Check(TotpSettings.TryParse("otpauth://hotp/x?secret=GEZDGNBV") is null, "HOTP rejected");
    var sha256 = TotpSettings.TryParse("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZA&digits=8&algorithm=SHA256")!;
    Check(sha256.Code(DateTimeOffset.FromUnixTimeSeconds(59)) == "46119246", "SHA-256 vector");
    var data = new EntryData { Fields = { new CustomField("otp", "JBSWY3DPEHPK3PXP", true) } };
    Check(TotpSettings.FromEntry(data) is not null, "KeePassXC 'otp' field recognised");
    Check(TotpSettings.Pretty("123456") == "123 456", "pretty");
});

Test("Password health finds weak, reused and old passwords", () =>
{
    var now = DateTimeOffset.UtcNow;
    var old = now.AddDays(-500);
    var list = new List<VaultEntry>
    {
        new("w1", null, new EntryData { Title = "weak", Password = "password1" }, now, now),
        new("w2", null, new EntryData { Title = "pattern", Password = "Summer2024!" }, now, now),
        new("s1", null, new EntryData { Title = "strong a", Password = "x7#Lq9!vR2@mZp4$Tb8w" }, now, now),
        new("s2", null, new EntryData { Title = "strong b", Password = "x7#Lq9!vR2@mZp4$Tb8w" }, now, now),
        new("o1", null, new EntryData { Title = "old", Password = "Kf8$mQ2!zR7#pL4@wX9v" }, old, old),
        new("o2", null, new EntryData { Title = "changed recently", Password = "Hn3@vB8!qM5#tK2$rY7c",
            PasswordHistory = { new PasswordHistoryItem("older", now.AddDays(-10)) } }, old, old),
        new("t1", null, new EntryData { Title = "trashed", Password = "123456", DeletedUtc = now }, now, now),
        new("n1", null, new EntryData { Title = "note" }, now, now),
    };
    var r = PasswordHealth.Analyze(list, now);
    Check(r.Checked == 6, "trash and empty passwords skipped, got " + r.Checked);
    Check(r.Weak.Select(i => i.Entry.Id).OrderBy(x => x).SequenceEqual(new[] { "w1", "w2" }), "weak: " + string.Join(",", r.Weak.Select(i => i.Entry.Id)));
    Check(r.Reused.Count == 1 && r.Reused[0].Count == 2, "one reused pair");
    Check(r.Old.Select(i => i.Entry.Id).SequenceEqual(new[] { "o1" }), "old: " + string.Join(",", r.Old.Select(i => i.Entry.Id)));
    Check(r.Score == 17, "score 1 of 6 clean = 17, got " + r.Score);
    Check(PasswordHealth.Estimate("correct-horse-battery-staple-orbit").Rating >= StrengthRating.Strong, "long passphrase is strong");
    Check(PasswordHealth.Estimate("aaaaaaaaaaaaaaaa").Rating <= StrengthRating.Weak, "repeats are weak");
    Check(PasswordHealth.Estimate("P@ssw0rd").Rating == StrengthRating.VeryWeak, "leetspeak common password");
    Check(PasswordHealth.Sha1Hex("password") == "5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8", "SHA-1 for the breach check");
    var range = PasswordHealth.ParseRange("1E4C9B93F3F0682250B6CF8331B7EE68FD8:3861493\r\n0000000000000000000000000000000000A:0\r\n");
    Check(range["1E4C9B93F3F0682250B6CF8331B7EE68FD8"] == 3861493 && range.Count == 2, "range response parsed");
});

// ---------------------------------------------------------------- auto-type, passkeys, SSH keys

Test("Auto-type sequences and window matching", () =>
{
    var d = new EntryData { Title = "GitHub", Username = "me", Password = "p{w}", Url = "https://github.com/login" };
    var steps = AutoTypeSequence.Parse(AutoTypeSequence.SequenceFor(d), d);
    Check(steps.Count == 4 && steps[0] is TypeText { Text: "me" } && steps[1] is PressKey { Name: "Tab" }
          && steps[2] is TypeText { Text: "p{w}" } && steps[3] is PressKey { Name: "Enter" }, "default sequence");
    d.Fields.Add(new CustomField("Auto-Type", "{USERNAME}{ENTER}{DELAY 300}{PASSWORD}{TAB 2}{{}x{}}", false));
    steps = AutoTypeSequence.Parse(AutoTypeSequence.SequenceFor(d), d);
    Check(steps.OfType<Pause>().Single().Milliseconds == 300 && steps.OfType<PressKey>().Count(k => k.Name == "Tab") == 2, "custom sequence");
    Check(steps[^1] is TypeText { Text: "{x}" }, "literal braces");
    var threw = false;
    try { AutoTypeSequence.Parse("{NOPE}", d); } catch (FormatException) { threw = true; }
    Check(threw, "unknown placeholder rejected");
    Check(AutoTypeSequence.MatchesWindow(d, "Sign in to GitHub · GitHub - Mozilla Firefox"), "title match");
    var bank = new EntryData { Title = "My bank", Url = "https://secure.examplebank.co.uk" };
    Check(AutoTypeSequence.SiteName(bank.Url) == "examplebank", "site name, co.uk: " + AutoTypeSequence.SiteName(bank.Url));
    Check(AutoTypeSequence.MatchesWindow(bank, "ExampleBank online banking"), "site-name match");
    Check(!AutoTypeSequence.MatchesWindow(bank, "Notepad"), "no match");
    var rdp = new EntryData { Title = "server", Fields = { new CustomField("Auto-Type Window", "*Remote Desktop*", false) } };
    Check(AutoTypeSequence.MatchesWindow(rdp, "srv01 - Remote Desktop Connection") && !AutoTypeSequence.MatchesWindow(rdp, "server notes"), "wildcard window");
    var unifi = AutoTypeSequence.WithTraining(new EntryData { Title = "Router", Username = "admin", Password = "x" },
        "UniFi OS Server.exe", null, "{PASSWORD}{ENTER}");
    Check(AutoTypeSequence.IsTrained(unifi) && AutoTypeSequence.SequenceFor(unifi) == "{PASSWORD}{ENTER}", "training stored");
    Check(AutoTypeSequence.MatchesWindow(unifi, "UniFi OS", @"C:\Program Files\UniFi OS Server\unifi os server.exe"), "trained app match");
    Check(!AutoTypeSequence.MatchesWindow(unifi, "Router admin - Notepad", "notepad.exe"), "trained app ignores other apps");
    var narrowed = AutoTypeSequence.WithTraining(unifi, "unifi os server", "*Sign in*", "{PASSWORD}{ENTER}");
    Check(AutoTypeSequence.MatchesWindow(narrowed, "UniFi - Sign in", "UniFi OS Server.exe")
          && !AutoTypeSequence.MatchesWindow(narrowed, "UniFi - Dashboard", "UniFi OS Server.exe"), "trained app + window pattern");
    var forgotten = AutoTypeSequence.WithTraining(narrowed, null, null, null);
    Check(!AutoTypeSequence.IsTrained(forgotten) && forgotten.Fields.Count == 0, "training forgotten");
});

Test("Passkeys: create, sign and verify", () =>
{
    var page = new Uri("https://login.example.com/signin");
    Check(Passkeys.IsValidRpId(page, "example.com") && Passkeys.IsValidRpId(page, "login.example.com"), "rp id allowed");
    Check(!Passkeys.IsValidRpId(page, "other.com") && !Passkeys.IsValidRpId(page, "com"), "foreign rp id refused");
    Check(!Passkeys.IsValidRpId(new Uri("http://example.com"), "example.com"), "http refused");
    Check(!Passkeys.IsValidRpId(new Uri("https://a.example.co.uk"), "co.uk"), "public suffix refused");
    var challenge = Passkeys.B64Url(new byte[] { 1, 2, 3, 4, 5 });
    var created = Passkeys.Create(page, "example.com", Passkeys.B64Url(new byte[] { 9, 9 }), "alice", challenge);
    var attestation = new System.Formats.Cbor.CborReader(created.AttestationObject);
    Check(attestation.ReadStartMap() == 3, "attestation map");
    var client = System.Text.Json.Nodes.JsonNode.Parse(created.ClientData)!;
    Check((string?)client["type"] == "webauthn.create" && (string?)client["origin"] == "https://login.example.com" && (string?)client["challenge"] == challenge, "client data");
    Check(created.AuthenticatorData[32] == 0x5D, "flags UP UV BE BS AT");
    var data = new EntryData();
    Passkeys.Store(data, created.Passkey);
    var stored = Passkeys.Of(data)!;
    Check(stored.RpId == "example.com" && stored.Username == "alice", "stored in KPEX fields");
    var a = Passkeys.Sign(stored, page, challenge);
    using var pub = System.Security.Cryptography.ECDsa.Create();
    pub.ImportSubjectPublicKeyInfo(created.PublicKeySpki, out _);
    var signed = a.AuthenticatorData.Concat(System.Security.Cryptography.SHA256.HashData(a.ClientData)).ToArray();
    Check(pub.VerifyData(signed, a.Signature, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence), "assertion signature verifies");
    Check(Passkeys.FromB64Url(Passkeys.B64Url(new byte[] { 251, 255, 0 })).SequenceEqual(new byte[] { 251, 255, 0 }), "base64url round trip");
});

Test("SSH keys: OpenSSH ed25519, PEM RSA and ECDSA", () =>
{
    var ed = SshAgent.Parse("""
-----BEGIN OPENSSH PRIVATE KEY-----
b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
QyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImwwAAAJi5tP/8ubT/
/AAAAAtzc2gtZWQyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImww
AAAEB/hzQJpRWOIUjIqeyJftMs9EISpXZxNBFivE5CYeO7zXboyo0V5kTgxYL/WT9VinK4
Lb0wEfbgqofOqN64oibDAAAAEHRlc3RAdmF1bHRrZWVwZXIBAgMEBQ==
-----END OPENSSH PRIVATE KEY-----
""", "fallback");
    Check(ed.Type == "ssh-ed25519" && ed.Comment == "test@vaultkeeper", "ed25519 parsed");
    Check(ed.Fingerprint == "SHA256:w+PoT4NJga9HItVzXlghe/gLfb24ARAOtESNJ0yBtbY", "ed25519 fingerprint " + ed.Fingerprint);
    var squashed = SshAgent.Parse("""
-----BEGIN OPENSSH PRIVATE KEY-----
b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
QyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImwwAAAJi5tP/8ubT/
/AAAAAtzc2gtZWQyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImww
AAAEB/hzQJpRWOIUjIqeyJftMs9EISpXZxNBFivE5CYeO7zXboyo0V5kTgxYL/WT9VinK4
Lb0wEfbgqofOqN64oibDAAAAEHRlc3RAdmF1bHRrZWVwZXIBAgMEBQ==
-----END OPENSSH PRIVATE KEY-----
""".Replace("\n", " "), "x");
    Check(squashed.Fingerprint == ed.Fingerprint, "pasted on one line still works");
    var rsa = SshAgent.Parse("""
-----BEGIN RSA PRIVATE KEY-----
MIICWwIBAAKBgQDNkJv3ZwPGVPWPYVWxZcIyxKI6Ti5rjQhhlCL0T1sk9n0LI9Lm
38kzCOHtSwSIHjdnyGEGAXsF/fmS06nVeMflyra4OgWo0bnoxPf1c0mo2AXfNw4F
iuSlLR9bO32aTZfck6bjsDV9vz7OC9XmDrLbcZfKsMOlporeOQbsUBo6YwIDAQAB
AoGAcqmTFfE0PdDuGEgm0Ij+RetAwl0Rr5Q/dI544OXS5U9IeIpG/dkeFYWC4CXU
JUkVhqJS3FK/GJyONcQzG4v/k8EMVIOOqgRPlPhS0VQin9YzKjB1HrMHvdeONW+T
ADqw3vYjRybOepjF6SoJhsPRBgT8RLDfrZxskafpqs3B/IECQQD6vqL8fN+fAUJk
cCDXTUvgP/QMAtSFKw8piN7calsuFYU3+Vpusn+tKl32faNnuKPNmywMH32EzmSv
onrZbB9TAkEA0d+PyvjEIppxtywxOUXBGrX6KDgoB45/adSjGWgfrpX3SNaXqtpL
o/1mBwo2vOJWorXSdP2Uwsn2Pe7qJHzmsQJAWC6DE1i3LCw9NSVZ513/uTXElhTI
uKyUAH9qIQomVuaqmyzOaO/NhxDHStCUjv2YXc6chwbsFbCgKERz/9LOkQJAAWpa
k+ndmMYl4jBgHJzF0qJLj53hVzu0zEfs2a0EGa9VPZ6E41gZjn+VApMlD10PbIWB
Z9yV9kJacMx9s8VL4QJASzSIGOm4+VZWaBC+A+KzV2TLrMj2zBoYqNu6+dkdjFfD
4lOrZW7ViH4UKYSRADfKKnmpjeXctesyvohPPz2uRw==
-----END RSA PRIVATE KEY-----
""", "rsa");
    Check(rsa.Type == "ssh-rsa" && rsa.Fingerprint == "SHA256:19U/oOXok4ou851r27/jCsK0L/4z14qeK2pMkUKy4YA", "RSA PEM fingerprint " + rsa.Fingerprint);
    var ec = SshAgent.Parse("""
-----BEGIN OPENSSH PRIVATE KEY-----
b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAaAAAABNlY2RzYS
1zaGEyLW5pc3RwMjU2AAAACG5pc3RwMjU2AAAAQQQeaXbMoGNEc16F6HkOEe5DYuOCRgw6
QmOCge2P2Hwgg0muuSCMqJPuZGg8qEtkTzZD46fK8Q+2zVmmIVYDe+qHAAAAoOySOnfskj
p3AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBB5pdsygY0RzXoXo
eQ4R7kNi44JGDDpCY4KB7Y/YfCCDSa65IIyok+5kaDyoS2RPNkPjp8rxD7bNWaYhVgN76o
cAAAAhAJpBLhoBf0W1yZaB/qlKxksLJHs/Y3x9Xx2xwG/XxbbiAAAAAmVjAQIDBAU=
-----END OPENSSH PRIVATE KEY-----
""", "x");
    Check(ec.Type == "ecdsa-sha2-nistp256" && ec.Fingerprint == "SHA256:1fp0D6IMvhNOaOTLrk0lDCldMnizxvlaNVEOhg+RzVc", "ECDSA fingerprint " + ec.Fingerprint);
    var note = new EntryData { Title = "srv", Fields = { new CustomField("Private key", "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW\nQyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImwwAAAJi5tP/8ubT/\n/AAAAAtzc2gtZWQyNTUxOQAAACB26MqNFeZE4MWC/1k/VYpyuC29MBH24KqHzqjeuKImww\nAAAEB/hzQJpRWOIUjIqeyJftMs9EISpXZxNBFivE5CYeO7zXboyo0V5kTgxYL/WT9VinK4\nLb0wEfbgqofOqN64oibDAAAAEHRlc3RAdmF1bHRrZWVwZXIBAgMEBQ==\n-----END OPENSSH PRIVATE KEY-----".Replace("|", "\n"), true) } };
    Check(SshAgent.HasKey(note), "found in a custom field");
});

Test("Share files: encrypt, open, wrong password", () =>
{
    var salt = ShareFile.NewSalt();
    var key = ShareFile.DeriveKey("correct horse battery", salt);
    var payload = new SharePayload { ShareId = "s1", Name = "Team", Items = { new ShareItem { Id = "a", Path = { "Sub" }, Data = new EntryData { Title = "Wiki", Password = "pw" } } } };
    var bytes = ShareFile.Seal(payload, key, salt);
    Check(ShareFile.SaltOf(bytes) is { } s2 && s2.AsSpan().SequenceEqual(salt), "salt stored in header");
    var back = ShareFile.Open(bytes, key, out var err);
    Check(err == ShareFileError.None && back?.ShareId == "s1" && back.Items[0].Data?.Title == "Wiki" && back.Items[0].Path[0] == "Sub", "round trip");
    var wrong = ShareFile.DeriveKey("wrong password!!", salt);
    Check(ShareFile.Open(bytes, wrong, out err) is null && err == ShareFileError.WrongPassword, "wrong password refused");
    Check(ShareFile.Open(Encoding.UTF8.GetBytes("not a share file at all"), key, out err) is null && err == ShareFileError.NotAShareFile, "garbage refused");
    var pw = ShareFile.NewPassword();
    Check(pw.Length == 24 && pw.Split('-').Length == 5, "generated password shape " + pw);
    var withHistory = new EntryData { Title = "x", Password = "new", PasswordHistory = { new PasswordHistoryItem("old", DateTimeOffset.UtcNow) }, DeletedUtc = DateTimeOffset.UtcNow };
    Check(ShareFile.Shareable(withHistory).PasswordHistory.Count == 0 && ShareFile.Shareable(withHistory).DeletedUtc is null, "old passwords not shared");
    Check(ShareFile.Hash(withHistory, new List<string>()) == ShareFile.Hash(new EntryData { Title = "x", Password = "new" }, new List<string>()), "hash ignores history");
    Check(ShareFile.Hash(withHistory, new List<string>()) != ShareFile.Hash(withHistory, new List<string> { "Sub" }), "hash includes folder");
});

Test("Shared folder merge", () =>
{
    var now = DateTimeOffset.UtcNow;
    var none = new List<string>();
    EntryData D(string title, string pw = "p") => new() { Title = title, Password = pw };
    LocalShareItem L(string id, EntryData d, DateTimeOffset? t = null) => new(id, new List<string>(), d, t ?? now.AddMinutes(-10));
    ShareItem F(string id, EntryData d, DateTimeOffset? t = null) => new() { Id = id, Data = d, ModifiedUtc = t ?? now.AddMinutes(-10) };
    ShareLink K(string local, EntryData d) => new() { LocalId = local, Hash = ShareFile.Hash(d, none) };
    var noLinks = new Dictionary<string, ShareLink>();

    // First sync of a new share: everything local goes into the file.
    var r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", D("A")), L("l2", D("B")) }, new List<ShareItem>(), noLinks, now);
    Check(r.FileChanged && r.Items.Count == 2 && r.LocalActions.Count == 0 && r.Links.Count == 2, "new share writes all entries");

    // Joining: everything in the file is created here.
    r = ShareMerge.Plan(ShareMode.TwoWay, new List<LocalShareItem>(), new[] { F("s1", D("A")), F("s2", D("B")) }, noLinks, now);
    Check(!r.FileChanged && r.LocalActions.Count(a => a is ShareCreateLocal) == 2, "join creates entries");

    var a = D("A");
    var links = new Dictionary<string, ShareLink> { ["s1"] = K("l1", a) };

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", a) }, new[] { F("s1", a) }, links, now);
    Check(!r.FileChanged && r.LocalActions.Count == 0, "nothing changed, nothing to do");

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", a) }, new[] { F("s1", D("A", "new")) }, links, now);
    Check(!r.FileChanged && r.LocalActions.Single() is ShareUpdateLocal { LocalId: "l1" }, "someone else's edit comes in");

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", D("A", "mine")) }, new[] { F("s1", a) }, links, now);
    Check(r.FileChanged && r.LocalActions.Count == 0 && r.Items.Single().Data!.Password == "mine", "my edit goes out");

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", D("A", "mine"), now.AddMinutes(-5)) }, new[] { F("s1", D("A", "theirs"), now.AddMinutes(-1)) }, links, now);
    Check(r.LocalActions.Single() is ShareUpdateLocal && !r.FileChanged, "both edited: newer (theirs) wins");
    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", D("A", "mine"), now.AddMinutes(-1)) }, new[] { F("s1", D("A", "theirs"), now.AddMinutes(-5)) }, links, now);
    Check(r.FileChanged && r.Items.Single().Data!.Password == "mine", "both edited: newer (mine) wins");

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", a) }, new[] { new ShareItem { Id = "s1", Deleted = true, ModifiedUtc = now } }, links, now);
    Check(r.LocalActions.Single() is ShareTrashLocal { LocalId: "l1" } && r.Links.Count == 0, "deleted elsewhere goes to recycle bin here");

    r = ShareMerge.Plan(ShareMode.TwoWay, new List<LocalShareItem>(), new[] { F("s1", a) }, links, now);
    Check(r.FileChanged && r.Items.Single().Deleted && r.LocalActions.Count == 0, "deleted here leaves a tombstone");

    r = ShareMerge.Plan(ShareMode.TwoWay, new List<LocalShareItem>(), new[] { F("s1", D("A", "edited")) }, links, now);
    Check(r.LocalActions.Single() is ShareCreateLocal && !r.Items.Single().Deleted, "an edit beats a deletion");

    r = ShareMerge.Plan(ShareMode.ReceiveOnly, new[] { L("l1", D("A", "mine")), L("l9", D("Private")) }, new[] { F("s1", a) }, links, now);
    Check(!r.FileChanged && r.LocalActions.Single() is ShareUpdateLocal && r.Items.Count == 1, "receive only: file wins, nothing written");

    r = ShareMerge.Plan(ShareMode.SendOnly, new[] { L("l1", a) }, new[] { F("s1", D("A", "theirs")) }, links, now);
    Check(r.FileChanged && r.LocalActions.Count == 0 && r.Items.Single().Data!.Password == "p", "send only: mine overwrites theirs");

    r = ShareMerge.Plan(ShareMode.TwoWay, new[] { L("l1", a) }, new[] { F("s1", a), new ShareItem { Id = "old", Deleted = true, ModifiedUtc = now.AddDays(-100) } }, links, now);
    Check(r.FileChanged && r.Items.Count == 1, "old tombstones are pruned");
});

Test("Version order: betas before v1.0", () =>
{
    ParsedVersion V(string t) => AppInfo.Parse(t)!;
    Check(V("v1.0").CompareTo(V("b1.7")) > 0, "v1.0 is newer than b1.7");
    Check(V("b1.7").CompareTo(V("b1.6")) > 0, "b1.7 is newer than b1.6");
    Check(V("v1.0.1").CompareTo(V("v1.0")) > 0, "v1.0.1 is newer than v1.0");
    Check(V("1.1.0-beta").CompareTo(V("v1.0")) > 0 && V("1.1.0-beta").CompareTo(V("v1.1")) < 0, "1.1 beta sits between 1.0 and 1.1");
    Check(AppInfo.Parse("nightly") is null, "not a version");
});

Test("Error logs leave out the Windows user name", () =>
{
    var user = Environment.UserName;
    var scrubbed = CrashLog.Scrub($"Could not find C:\\Users\\{user}\\AppData\\x.db");
    Check(!scrubbed.Contains("\\" + user + "\\", StringComparison.OrdinalIgnoreCase) && scrubbed.Contains("<user>"), "user name replaced: " + scrubbed);
    var text = CrashLog.Describe(new InvalidOperationException("outer", new IOException("inner")));
    Check(text.Contains("outer") && text.Contains("caused by") && text.Contains("inner"), "inner exceptions included");
});

try { Directory.Delete(dir, true); } catch { }
Console.WriteLine($"\n{passed} checks passed, {failures} failed.");
return failures;
