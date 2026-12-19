using System.Globalization;
using System.Text;
using System.Text.Json;
using KeePassLib;
using KeePassLib.Collections;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Interfaces;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using VaultKeeper.Models;

namespace VaultKeeper.Services;

/// <summary>An entry read from another password manager, with the folder path it came from.</summary>
public sealed class ImportedEntry
{
    public List<string> FolderPath { get; set; } = new();
    public EntryData Data { get; set; } = new();
    /// <summary>Entry id in a VaultKeeper backup (used to skip entries that still exist).</summary>
    public string? SourceId { get; set; }
}

public sealed record ImportResult(string Format, List<ImportedEntry> Entries, List<string> Warnings);

public sealed record ImportSummary(int Added, int Duplicates, int FoldersCreated, List<string> Warnings);

public sealed class ImportException(string message) : Exception(message);

/// <summary>Reads and writes KeePass, CSV and Bitwarden files.</summary>
public static class ImportExport
{
    public const long MaxAttachmentBytes = 5L * 1024 * 1024;

    // ================================================================ KeePass (.kdbx)

    private static CompositeKey KeePassKey(string? password, string? keyFile)
    {
        var key = new CompositeKey();
        if (!string.IsNullOrEmpty(password)) key.AddUserKey(new KcpPassword(password));
        if (!string.IsNullOrEmpty(keyFile)) key.AddUserKey(new KcpKeyFile(keyFile));
        if (key.UserKeyCount == 0) throw new ImportException("Enter the database password, choose a key file, or both.");
        return key;
    }

    public static ImportResult ImportKdbx(string path, string? password, string? keyFile)
    {
        var db = new PwDatabase();
        try
        {
            db.Open(IOConnectionInfo.FromPath(path), KeePassKey(password, keyFile), new NullStatusLogger());
        }
        catch (InvalidCompositeKeyException)
        {
            throw new ImportException("The password or key file is wrong.");
        }
        catch (Exception ex) when (ex is not ImportException)
        {
            throw new ImportException("This file couldn't be opened as a KeePass database. " + ex.Message);
        }

        var entries = new List<ImportedEntry>();
        var warnings = new List<string>();
        try
        {
            void Walk(PwGroup group, List<string> path)
            {
                foreach (PwEntry pe in group.Entries) entries.Add(FromKeePass(pe, path, warnings));
                foreach (PwGroup sub in group.Groups)
                {
                    if (db.RecycleBinEnabled && sub.Uuid.Equals(db.RecycleBinUuid)) continue;
                    Walk(sub, new List<string>(path) { sub.Name });
                }
            }
            Walk(db.RootGroup, new List<string>());
        }
        finally
        {
            db.Close();
        }
        return new ImportResult("KeePass database", entries, warnings);
    }

    private static ImportedEntry FromKeePass(PwEntry pe, List<string> path, List<string> warnings)
    {
        var d = new EntryData
        {
            Title = pe.Strings.ReadSafe(PwDefs.TitleField),
            Username = pe.Strings.ReadSafe(PwDefs.UserNameField),
            Password = pe.Strings.ReadSafe(PwDefs.PasswordField),
            Url = pe.Strings.ReadSafe(PwDefs.UrlField),
            Notes = pe.Strings.ReadSafe(PwDefs.NotesField),
        };
        foreach (var tag in pe.Tags) if (!string.IsNullOrWhiteSpace(tag)) d.Tags.Add(tag.Trim());
        if (pe.Expires)
        {
            d.ExpiresEnabled = true;
            d.ExpiresOn = DateOnly.FromDateTime(pe.ExpiryTime.ToLocalTime());
        }
        foreach (KeyValuePair<string, ProtectedString> kv in pe.Strings)
        {
            if (PwDefs.IsStandardField(kv.Key)) continue;
            d.Fields.Add(new CustomField(kv.Key, kv.Value.ReadString(), kv.Value.IsProtected));
        }
        foreach (KeyValuePair<string, ProtectedBinary> kv in pe.Binaries)
        {
            var bytes = kv.Value.ReadData();
            if (bytes.Length > MaxAttachmentBytes)
            {
                warnings.Add($"\"{d.Title}\": attachment \"{kv.Key}\" is larger than 5 MB and was left out.");
                continue;
            }
            d.Attachments.Add(new EntryAttachment(kv.Key, bytes, DateTimeOffset.UtcNow));
        }
        // KeePass keeps whole old copies of the entry; VaultKeeper keeps old passwords.
        var seen = new HashSet<string> { d.Password };
        foreach (PwEntry old in pe.History.Reverse())
        {
            var pw = old.Strings.ReadSafe(PwDefs.PasswordField);
            if (pw.Length == 0 || !seen.Add(pw)) continue;
            d.PasswordHistory.Add(new PasswordHistoryItem(pw, new DateTimeOffset(DateTime.SpecifyKind(old.LastModificationTime, DateTimeKind.Utc))));
            if (d.PasswordHistory.Count >= 20) break;
        }
        if (d.Title.Length == 0) d.Title = TitleFromUrl(d.Url) ?? (d.Username.Length > 0 ? d.Username : "Untitled");
        return new ImportedEntry { FolderPath = path, Data = d };
    }

    public static void ExportKdbx(string path, string? password, string? keyFile,
                                  IReadOnlyList<VaultFolder> folders, IReadOnlyList<VaultEntry> entries)
    {
        var db = new PwDatabase();
        db.New(IOConnectionInfo.FromPath(path), KeePassKey(password, keyFile));
        db.Name = "VaultKeeper export";
        db.RootGroup.Name = "VaultKeeper";
        db.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();

        var groups = new Dictionary<string, PwGroup>();
        foreach (var node in FolderTree.Order(folders))
        {
            var parent = node.Folder.ParentId is string p && groups.TryGetValue(p, out var pg) ? pg : db.RootGroup;
            var g = new PwGroup(true, true, node.Folder.Name, PwIcon.Folder);
            parent.AddGroup(g, true);
            groups[node.Folder.Id] = g;
        }

        foreach (var entry in entries.Where(e => !e.IsTrashed))
        {
            var d = entry.Data;
            var pe = new PwEntry(true, true);
            pe.Strings.Set(PwDefs.TitleField, new ProtectedString(db.MemoryProtection.ProtectTitle, d.Title));
            pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(db.MemoryProtection.ProtectUserName, d.Username));
            pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, d.Password));
            pe.Strings.Set(PwDefs.UrlField, new ProtectedString(db.MemoryProtection.ProtectUrl, d.Url));
            pe.Strings.Set(PwDefs.NotesField, new ProtectedString(db.MemoryProtection.ProtectNotes, d.Notes));
            foreach (var f in d.Fields)
            {
                var name = f.Name.Trim().Length > 0 ? f.Name.Trim() : "Field";
                var unique = name;
                for (int i = 2; PwDefs.IsStandardField(unique) || pe.Strings.Exists(unique); i++) unique = $"{name} ({i})";
                pe.Strings.Set(unique, new ProtectedString(f.Protected, f.Value));
            }
            foreach (var tag in d.Tags) pe.AddTag(tag);
            if (d.ExpiresEnabled && d.ExpiresOn is DateOnly on)
            {
                pe.Expires = true;
                pe.ExpiryTime = on.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
            }
            pe.CreationTime = entry.CreatedUtc.UtcDateTime;
            pe.LastModificationTime = entry.UpdatedUtc.UtcDateTime;

            // Old passwords become KeePass history entries (oldest first, without attachments).
            foreach (var old in d.PasswordHistory.OrderBy(h => h.ChangedUtc))
            {
                var h = pe.CloneDeep();
                h.History = new PwObjectList<PwEntry>();
                h.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, old.Password));
                h.LastModificationTime = old.ChangedUtc.UtcDateTime;
                pe.History.Add(h);
            }
            foreach (var a in d.Attachments)
            {
                var name = a.Name;
                for (int i = 2; pe.Binaries.Get(name) is not null; i++) name = $"{Path.GetFileNameWithoutExtension(a.Name)} ({i}){Path.GetExtension(a.Name)}";
                pe.Binaries.Set(name, new ProtectedBinary(false, a.Data));
            }

            var target = entry.FolderId is string fid && groups.TryGetValue(fid, out var eg) ? eg : db.RootGroup;
            target.AddEntry(pe, true);
        }

        db.Save(new NullStatusLogger());
        db.Close();
    }

    // ================================================================ CSV

    private static readonly string[] TitleCols = { "title", "name", "account", "item name" };
    private static readonly string[] UserCols = { "username", "login_username", "user name", "login name", "user", "login", "email", "e-mail" };
    private static readonly string[] PassCols = { "password", "login_password", "pass" };
    private static readonly string[] UrlCols = { "url", "login_uri", "uri", "website", "web site", "urls", "web address", "hostname", "origin" };
    private static readonly string[] NotesCols = { "notes", "note", "extra", "comments", "comment" };
    private static readonly string[] FolderCols = { "folder", "group", "grouping", "vault", "path" };
    private static readonly string[] TagCols = { "tags", "tag", "labels" };
    private static readonly string[] TotpCols = { "totp", "login_totp", "otpauth", "otp", "one-time password", "2fa" };
    private static readonly string[] ExpiresCols = { "expires", "expiry", "expiration" };
    private static readonly string[] TypeCols = { "type" };

    public static ImportResult ImportCsv(string path)
    {
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException ex) { throw new ImportException("The file couldn't be read. " + ex.Message); }

        var rows = ParseCsv(text);
        if (rows.Count < 2) throw new ImportException("The file has no rows to import.");
        var header = rows[0].Select(h => h.Trim().Trim('\uFEFF').ToLowerInvariant()).ToArray();

        int Col(string[] names) => Array.FindIndex(header, h => names.Contains(h));
        int title = Col(TitleCols), user = Col(UserCols), pass = Col(PassCols), url = Col(UrlCols), notes = Col(NotesCols),
            folder = Col(FolderCols), tags = Col(TagCols), totp = Col(TotpCols), expires = Col(ExpiresCols), type = Col(TypeCols);
        if (pass < 0 && user < 0) throw new ImportException("The first row of the file must name the columns, including Username or Password.");

        bool keePassXc = header.Contains("group") && header.Contains("title") && header.Contains("last modified");
        string format =
            header.Contains("login_uri") ? "Bitwarden CSV" :
            keePassXc ? "KeePassXC CSV" :
            header.Contains("httprealm") ? "Firefox CSV" :
            header.Contains("grouping") ? "LastPass CSV" :
            header.Contains("otpauth") || header.Contains("archived") ? "1Password CSV" :
            header.SequenceEqual(new[] { "name", "url", "username", "password", "note" }) || header.SequenceEqual(new[] { "name", "url", "username", "password" }) ? "Chrome / Edge CSV" :
            "CSV";

        var known = new HashSet<int> { title, user, pass, url, notes, folder, tags, totp, expires, type };
        // Columns that are just bookkeeping in other apps' exports.
        var ignore = new HashSet<string> { "favorite", "fav", "reprompt", "httprealm", "formactionorigin", "guid", "timecreated", "timelastused",
            "timepasswordchanged", "last modified", "created", "icon", "archived", "fields" };

        var entries = new List<ImportedEntry>();
        var warnings = new List<string>();
        foreach (var row in rows.Skip(1))
        {
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            string Get(int i) => i >= 0 && i < row.Length ? row[i] : "";
            var kind = Get(type).Trim().ToLowerInvariant();
            if (kind.Length > 0 && kind is not ("login" or "note" or "securenote" or "secure note" or "password")) 
            {
                warnings.Add($"Skipped \"{Get(title)}\": items of type \"{kind}\" aren't in this CSV format.");
                continue;
            }
            var d = kind is "note" or "securenote" or "secure note" ? EntryTemplates.For("note").Create() : new EntryData();
            d.Title = Get(title).Trim();
            d.Username = Get(user).Trim();
            d.Password = Get(pass);
            d.Url = Get(url).Trim();
            d.Notes = Get(notes);
            foreach (var t in Get(tags).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) d.Tags.Add(t);
            if (Get(totp).Trim() is { Length: > 0 } otp) d.Fields.Add(new CustomField("TOTP", otp, true));
            if (DateOnly.TryParse(Get(expires), CultureInfo.InvariantCulture, DateTimeStyles.None, out var exp)
                || DateOnly.TryParse(Get(expires), CultureInfo.CurrentCulture, DateTimeStyles.None, out exp))
            {
                d.ExpiresEnabled = true;
                d.ExpiresOn = exp;
            }
            for (int i = 0; i < header.Length; i++)
            {
                if (known.Contains(i) || ignore.Contains(header[i])) continue;
                var v = Get(i);
                if (v.Length > 0) d.Fields.Add(new CustomField(rows[0][i].Trim(), v, false));
            }
            if (d.Title.Length == 0) d.Title = TitleFromUrl(d.Url) ?? (d.Username.Length > 0 ? d.Username : "Untitled");

            var folderPath = SplitFolder(Get(folder));
            if (keePassXc && folderPath.Count > 0) folderPath.RemoveAt(0); // first part is the database's root group
            entries.Add(new ImportedEntry { FolderPath = folderPath, Data = d });
        }
        return new ImportResult(format, entries, warnings);
    }

    public static void ExportCsv(string path, IReadOnlyList<VaultFolder> folders, IReadOnlyList<VaultEntry> entries)
    {
        var paths = FolderTree.Order(folders).ToDictionary(n => n.Folder.Id, n => n.Path.Replace(" / ", "/"));
        var sb = new StringBuilder();
        sb.Append("Folder,Title,Username,Password,URL,Notes,Tags,Expires,TOTP,Type\r\n");
        foreach (var e in entries.Where(e => !e.IsTrashed))
        {
            var d = e.Data;
            var totp = d.Fields.FirstOrDefault(f => f.Name.Equals("TOTP", StringComparison.OrdinalIgnoreCase) || f.Name.Equals("otp", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
            var cells = new[]
            {
                e.FolderId is string id && paths.TryGetValue(id, out var p) ? p : "",
                d.Title, d.Username, d.Password, d.Url, d.Notes, string.Join(",", d.Tags),
                d.ExpiresEnabled && d.ExpiresOn is DateOnly on ? on.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
                totp, d.EntryType,
            };
            sb.Append(string.Join(",", cells.Select(CsvCell))).Append("\r\n");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string CsvCell(string value)
    {
        value ??= "";
        // Stop spreadsheet apps from running a cell as a formula.
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    /// <summary>RFC 4180 CSV: quoted cells, doubled quotes, line breaks inside quotes.</summary>
    public static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row.ToArray()); row.Clear();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    // ================================================================ Bitwarden JSON

    public static ImportResult ImportBitwardenJson(string path)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is JsonException or IOException) { throw new ImportException("This isn't a Bitwarden JSON export. " + ex.Message); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("encrypted", out var enc) && enc.ValueKind == JsonValueKind.True)
                throw new ImportException("This Bitwarden export is encrypted. Export again and choose the format \"JSON\" (not \"JSON (Encrypted)\").");
            if (!root.TryGetProperty("items", out var items)) throw new ImportException("This isn't a Bitwarden JSON export.");

            var folderNames = new Dictionary<string, string>();
            if (root.TryGetProperty("folders", out var folders))
                foreach (var f in folders.EnumerateArray())
                    if (Str(f, "id") is { Length: > 0 } id) folderNames[id] = Str(f, "name");

            var entries = new List<ImportedEntry>();
            var warnings = new List<string>();
            foreach (var item in items.EnumerateArray())
            {
                int type = item.TryGetProperty("type", out var t) && t.TryGetInt32(out var ti) ? ti : 1;
                EntryData d = type switch
                {
                    2 => EntryTemplates.For("note").Create(),
                    3 => EntryTemplates.For("card").Create(),
                    _ => new EntryData(),
                };
                d.Title = Str(item, "name");
                d.Notes = Str(item, "notes");
                if (item.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.Object)
                {
                    d.Username = Str(login, "username");
                    d.Password = Str(login, "password");
                    if (login.TryGetProperty("uris", out var uris) && uris.ValueKind == JsonValueKind.Array)
                    {
                        var list = uris.EnumerateArray().Select(u => Str(u, "uri")).Where(u => u.Length > 0).ToList();
                        if (list.Count > 0) d.Url = list[0];
                        for (int i = 1; i < list.Count; i++) d.Fields.Add(new CustomField($"URL {i + 1}", list[i], false));
                    }
                    if (Str(login, "totp") is { Length: > 0 } otp) d.Fields.Add(new CustomField("TOTP", otp, true));
                }
                if (type == 3 && item.TryGetProperty("card", out var card))
                {
                    void SetField(string name, string value) =>
                        d.Fields = d.Fields.Select(f => f.Name == name ? f with { Value = value } : f).ToList();
                    SetField("Cardholder name", Str(card, "cardholderName"));
                    SetField("Card number", Str(card, "number"));
                    var mm = Str(card, "expMonth"); var yy = Str(card, "expYear");
                    if (mm.Length > 0 || yy.Length > 0) SetField("Expiry (MM/YY)", $"{mm.PadLeft(2, '0')}/{(yy.Length == 4 ? yy[2..] : yy)}");
                    SetField("Security code (CVV)", Str(card, "code"));
                    if (Str(card, "brand") is { Length: > 0 } brand) d.Fields.Add(new CustomField("Brand", brand, false));
                }
                if (type == 4 && item.TryGetProperty("identity", out var identity) && identity.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in identity.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } v)
                            d.Fields.Add(new CustomField(p.Name, v, p.Name is "ssn" or "passportNumber" or "licenseNumber"));
                }
                if (item.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in fields.EnumerateArray())
                    {
                        bool hidden = f.TryGetProperty("type", out var ft) && ft.TryGetInt32(out var fti) && fti == 1;
                        d.Fields.Add(new CustomField(Str(f, "name"), Str(f, "value"), hidden));
                    }
                }
                if (item.TryGetProperty("passwordHistory", out var ph) && ph.ValueKind == JsonValueKind.Array)
                {
                    foreach (var h in ph.EnumerateArray())
                    {
                        var pw = Str(h, "password");
                        if (pw.Length == 0) continue;
                        DateTimeOffset.TryParse(Str(h, "lastUsedDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when);
                        d.PasswordHistory.Add(new PasswordHistoryItem(pw, when == default ? DateTimeOffset.UtcNow : when));
                    }
                    d.PasswordHistory = d.PasswordHistory.OrderByDescending(h => h.ChangedUtc).Take(20).ToList();
                }
                if (d.Title.Length == 0) d.Title = TitleFromUrl(d.Url) ?? "Untitled";

                var folderId = Str(item, "folderId");
                var folderPath = folderId.Length > 0 && folderNames.TryGetValue(folderId, out var fname) ? SplitFolder(fname) : new List<string>();
                entries.Add(new ImportedEntry { FolderPath = folderPath, Data = d });
            }
            return new ImportResult("Bitwarden JSON", entries, warnings);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString() ?? "",
                JsonValueKind.Number => v.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => "",
            }
            : "";

    // ================================================================ helpers

    private static List<string> SplitFolder(string value) =>
        value.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string? TitleFromUrl(string url)
    {
        if (url.Length == 0) return null;
        var withScheme = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
        return Uri.TryCreate(withScheme, UriKind.Absolute, out var uri) && uri.Host.Length > 0
            ? (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host)
            : null;
    }
}
