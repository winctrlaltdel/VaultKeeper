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
    Check(t is not null, "otpauth link parses");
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

try { Directory.Delete(dir, true); } catch { }
Console.WriteLine($"\n{passed} checks passed, {failures} failed.");
return failures;
