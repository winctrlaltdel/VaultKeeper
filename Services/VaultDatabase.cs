using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace VaultKeeper.Services;

internal sealed record EntryRow(string Id, string? FolderId, byte[] Data, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc);
internal sealed record FolderRow(string Id, byte[] Data, int SortOrder);
internal sealed record HistoryRow(long Id, byte[] Data, DateTimeOffset TimestampUtc);

/// <summary>
/// Thin SQLite layer. It only ever sees encrypted blobs, IDs and timestamps; it knows nothing
/// about keys. Every multi-step change runs inside a transaction.
/// </summary>
internal sealed class VaultDatabase
{
    private const int SchemaVersion = 2;
    private readonly string _connectionString;

    public VaultDatabase(string filePath)
    {
        FilePath = filePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
        EnsureSchema();
    }

    public string FilePath { get; }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        // Overwrite deleted content with zeros instead of leaving it in free pages.
        cmd.CommandText = "PRAGMA secure_delete = ON;";
        cmd.ExecuteNonQuery();
        return connection;
    }

    private void EnsureSchema()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS meta (
                key   TEXT PRIMARY KEY,
                value BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS folders (
                id         TEXT PRIMARY KEY,
                data       BLOB NOT NULL,
                sort_order INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS entries (
                id          TEXT PRIMARY KEY,
                folder_id   TEXT NULL REFERENCES folders(id) ON DELETE SET NULL,
                data        BLOB NOT NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS history (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                entry_id      TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
                data          BLOB NOT NULL,
                timestamp_utc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_entries_folder ON entries(folder_id);
            CREATE INDEX IF NOT EXISTS ix_history_entry ON history(entry_id);
            """;
        cmd.ExecuteNonQuery();
        Migrate(c);
    }

    /// <summary>
    /// v2 (b1.1) makes the vault mergeable for cloud sync: folders get a change time, history rows get a
    /// globally unique id, and deletions leave a small "tombstone" so other devices learn about them.
    /// </summary>
    private static void Migrate(SqliteConnection c)
    {
        long version;
        using (var q = c.CreateCommand())
        {
            q.CommandText = "PRAGMA user_version";
            version = Convert.ToInt64(q.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        if (version >= SchemaVersion) return;

        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            ALTER TABLE folders ADD COLUMN updated_utc TEXT NOT NULL DEFAULT '{EpochText}';
            ALTER TABLE history ADD COLUMN uid TEXT;
            UPDATE history SET uid = lower(hex(randomblob(16))) WHERE uid IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS ux_history_uid ON history(uid);
            CREATE TABLE IF NOT EXISTS tombstones (
                id          TEXT PRIMARY KEY,
                kind        TEXT NOT NULL,
                deleted_utc TEXT NOT NULL
            );
            PRAGMA user_version = {SchemaVersion};
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private const string EpochText = "1970-01-01T00:00:00.0000000+00:00";

    // ------------------------------------------------------------------ meta

    public byte[]? GetMeta(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as byte[];
    }

    public string? GetMetaString(string key) => GetMeta(key) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    public void SetMetaString(string key, string value) =>
        SetMetaMany(new Dictionary<string, byte[]> { [key] = Encoding.UTF8.GetBytes(value) });

    public void SetMetaMany(IReadOnlyDictionary<string, byte[]> values)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (key, value) in values)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteMeta(params string[] keys)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var key in keys)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM meta WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // --------------------------------------------------------------- folders

    public List<FolderRow> GetFolders()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, data, sort_order FROM folders ORDER BY sort_order, rowid";
        using var r = cmd.ExecuteReader();
        var list = new List<FolderRow>();
        while (r.Read())
        {
            list.Add(new FolderRow(r.GetString(0), r.GetFieldValue<byte[]>(1), r.GetInt32(2)));
        }
        return list;
    }

    public int InsertFolder(string id, byte[] data)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        int sort;
        using (var q = c.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT COALESCE(MAX(sort_order), 0) + 1 FROM folders";
            sort = Convert.ToInt32(q.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO folders (id, data, sort_order, updated_utc) VALUES ($id, $d, $s, $u)";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$d", data);
            cmd.Parameters.AddWithValue("$s", sort);
            cmd.Parameters.AddWithValue("$u", FormatTime(DateTimeOffset.UtcNow));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return sort;
    }

    public void UpdateFolder(string id, byte[] data)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE folders SET data = $d, updated_utc = $u WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$d", data);
        cmd.Parameters.AddWithValue("$u", FormatTime(DateTimeOffset.UtcNow));
        cmd.ExecuteNonQuery();
    }

    public List<string> GetEntryIdsInFolder(string folderId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id FROM entries WHERE folder_id = $f";
        cmd.Parameters.AddWithValue("$f", folderId);
        using var r = cmd.ExecuteReader();
        var ids = new List<string>();
        while (r.Read()) ids.Add(r.GetString(0));
        return ids;
    }

    /// <summary>Deletes a folder; its entries become "No folder" and each gets a history row.</summary>
    public void DeleteFolder(string folderId, IReadOnlyList<(string EntryId, byte[] History)> history, DateTimeOffset timestampUtc)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE entries SET folder_id = NULL, updated_utc = $u WHERE folder_id = $f";
            cmd.Parameters.AddWithValue("$f", folderId);
            cmd.Parameters.AddWithValue("$u", FormatTime(timestampUtc));
            cmd.ExecuteNonQuery();
        }
        AddTombstone(c, tx, folderId, "folder", timestampUtc);
        foreach (var (entryId, blob) in history)
        {
            InsertHistory(c, tx, entryId, blob, timestampUtc);
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM folders WHERE id = $f";
            cmd.Parameters.AddWithValue("$f", folderId);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // --------------------------------------------------------------- entries

    public List<EntryRow> GetEntries()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, folder_id, data, created_utc, updated_utc FROM entries";
        using var r = cmd.ExecuteReader();
        var list = new List<EntryRow>();
        while (r.Read())
        {
            list.Add(new EntryRow(
                r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.GetFieldValue<byte[]>(2),
                ParseTime(r.GetString(3)),
                ParseTime(r.GetString(4))));
        }
        return list;
    }

    /// <summary>Inserts or updates an entry and appends its history rows atomically.</summary>
    public void SaveEntry(string id, string? folderId, byte[] data, DateTimeOffset createdUtc, DateTimeOffset updatedUtc,
                          bool isNew, IReadOnlyList<byte[]> history)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            if (isNew)
            {
                cmd.CommandText = "INSERT INTO entries (id, folder_id, data, created_utc, updated_utc) VALUES ($id, $f, $d, $c, $u)";
                cmd.Parameters.AddWithValue("$c", FormatTime(createdUtc));
            }
            else
            {
                cmd.CommandText = "UPDATE entries SET folder_id = $f, data = $d, updated_utc = $u WHERE id = $id";
            }
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$f", (object?)folderId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$d", data);
            cmd.Parameters.AddWithValue("$u", FormatTime(updatedUtc));
            cmd.ExecuteNonQuery();
        }
        foreach (var blob in history)
        {
            InsertHistory(c, tx, id, blob, updatedUtc);
        }
        tx.Commit();
    }

    public void DeleteEntry(string id)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var sql in new[] { "DELETE FROM history WHERE entry_id = $id", "DELETE FROM entries WHERE id = $id" })
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        AddTombstone(c, tx, id, "entry", DateTimeOffset.UtcNow);
        tx.Commit();
    }

    private static void AddTombstone(SqliteConnection c, SqliteTransaction tx, string id, string kind, DateTimeOffset whenUtc)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO tombstones (id, kind, deleted_utc) VALUES ($id, $k, $t) " +
                          "ON CONFLICT(id) DO UPDATE SET deleted_utc = excluded.deleted_utc";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$k", kind);
        cmd.Parameters.AddWithValue("$t", FormatTime(whenUtc));
        cmd.ExecuteNonQuery();
    }

    // --------------------------------------------------------------- history

    public List<HistoryRow> GetHistory(string entryId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, data, timestamp_utc FROM history WHERE entry_id = $id ORDER BY id DESC";
        cmd.Parameters.AddWithValue("$id", entryId);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryRow>();
        while (r.Read())
        {
            list.Add(new HistoryRow(r.GetInt64(0), r.GetFieldValue<byte[]>(1), ParseTime(r.GetString(2))));
        }
        return list;
    }

    private static void InsertHistory(SqliteConnection c, SqliteTransaction tx, string entryId, byte[] data, DateTimeOffset timestampUtc)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO history (uid, entry_id, data, timestamp_utc) VALUES ($uid, $e, $d, $t)";
        cmd.Parameters.AddWithValue("$uid", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("$e", entryId);
        cmd.Parameters.AddWithValue("$d", data);
        cmd.Parameters.AddWithValue("$t", FormatTime(timestampUtc));
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ sync

    /// <summary>Reads the meta table of another vault file (e.g. the copy in cloud storage).</summary>
    public static Dictionary<string, byte[]> ReadMetaFromFile(string path)
    {
        using var c = OpenFile(path, readOnly: true);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM meta";
        using var r = cmd.ExecuteReader();
        var meta = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (r.Read()) meta[r.GetString(0)] = r.GetFieldValue<byte[]>(1);
        return meta;
    }

    /// <summary>Fingerprint of the vault's content (ids and change times). Equal hashes = nothing to sync.</summary>
    public string ContentHash()
    {
        using var c = Open();
        return ContentHash(c, "main");
    }

    public static string ContentHashOfFile(string path)
    {
        using var c = OpenFile(path, readOnly: true);
        return ContentHash(c, "main");
    }

    private static string ContentHash(SqliteConnection c, string schema)
    {
        var sb = new StringBuilder();
        string[] queries =
        {
            $"SELECT id || '|' || updated_utc || '|' || ifnull(folder_id, '') FROM {schema}.entries ORDER BY id",
            $"SELECT id || '|' || updated_utc FROM {schema}.folders ORDER BY id",
            $"SELECT id || '|' || deleted_utc FROM {schema}.tombstones ORDER BY id",
            $"SELECT ifnull(uid, '') FROM {schema}.history ORDER BY uid",
        };
        foreach (var sql in queries)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            while (r.Read()) sb.Append(r.GetString(0)).Append('\n');
            sb.Append("#\n");
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>
    /// Merges another copy of this vault into this one. Per item, the most recent change wins; deletions
    /// win over older edits; history from both sides is kept. Returns true if anything here changed.
    /// </summary>
    public bool MergeFrom(string otherVaultPath)
    {
        using var c = Open();
        Exec(c, null, "ATTACH DATABASE $p AS remote", ("$p", otherVaultPath));
        try
        {
            var before = ContentHash(c, "main");
            using (var tx = c.BeginTransaction())
            {
                foreach (var sql in MergeStatements) Exec(c, tx, sql);
                tx.Commit();
            }
            return ContentHash(c, "main") != before;
        }
        finally
        {
            Exec(c, null, "DETACH DATABASE remote");
        }
    }

    private static readonly string[] MergeStatements =
    {
        // 1. Learn about deletions made elsewhere.
        """
        INSERT INTO tombstones (id, kind, deleted_utc)
        SELECT id, kind, deleted_utc FROM remote.tombstones WHERE 1
        ON CONFLICT(id) DO UPDATE SET deleted_utc = excluded.deleted_utc
        WHERE excluded.deleted_utc > tombstones.deleted_utc
        """,
        // 2. Folders: newer change wins, unless deleted afterwards.
        """
        INSERT INTO folders (id, data, sort_order, updated_utc)
        SELECT r.id, r.data, r.sort_order, r.updated_utc FROM remote.folders r
        WHERE NOT EXISTS (SELECT 1 FROM tombstones t WHERE t.id = r.id AND t.deleted_utc >= r.updated_utc)
        ON CONFLICT(id) DO UPDATE SET data = excluded.data, sort_order = excluded.sort_order, updated_utc = excluded.updated_utc
        WHERE excluded.updated_utc > folders.updated_utc
        """,
        // 3. Entries: same rule; a folder that doesn't exist here means "No folder".
        """
        INSERT INTO entries (id, folder_id, data, created_utc, updated_utc)
        SELECT r.id,
               CASE WHEN r.folder_id IN (SELECT id FROM folders) THEN r.folder_id ELSE NULL END,
               r.data, r.created_utc, r.updated_utc
        FROM remote.entries r
        WHERE NOT EXISTS (SELECT 1 FROM tombstones t WHERE t.id = r.id AND t.deleted_utc >= r.updated_utc)
        ON CONFLICT(id) DO UPDATE SET folder_id = excluded.folder_id, data = excluded.data, updated_utc = excluded.updated_utc
        WHERE excluded.updated_utc > entries.updated_utc
        """,
        // 4. Apply deletions that are newer than the local copy.
        "DELETE FROM entries WHERE EXISTS (SELECT 1 FROM tombstones t WHERE t.id = entries.id AND t.deleted_utc >= entries.updated_utc)",
        "DELETE FROM folders WHERE EXISTS (SELECT 1 FROM tombstones t WHERE t.id = folders.id AND t.deleted_utc >= folders.updated_utc)",
        // 5. History: keep every log line from both sides.
        """
        INSERT INTO history (uid, entry_id, data, timestamp_utc)
        SELECT r.uid, r.entry_id, r.data, r.timestamp_utc FROM remote.history r
        WHERE r.uid IS NOT NULL
          AND r.entry_id IN (SELECT id FROM entries)
          AND r.uid NOT IN (SELECT uid FROM history WHERE uid IS NOT NULL)
        """,
    };

    /// <summary>
    /// Writes a clean single-file copy of this vault for cloud storage, keeping only the meta keys listed
    /// (this PC's Windows-bound key, lockout counters and sync settings are left out).
    /// </summary>
    public void CreatePortableSnapshot(string path, IReadOnlyList<string> keepMetaKeys)
    {
        if (File.Exists(path)) File.Delete(path);
        using (var c = Open())
        {
            Exec(c, null, "VACUUM INTO $p", ("$p", path));
        }

        using var s = OpenFile(path, readOnly: false);
        Exec(s, null, "PRAGMA secure_delete = ON");
        using (var cmd = s.CreateCommand())
        {
            var names = keepMetaKeys.Select((_, i) => "$k" + i.ToString(CultureInfo.InvariantCulture)).ToList();
            cmd.CommandText = "DELETE FROM meta WHERE key NOT IN (" + string.Join(", ", names) + ")";
            for (int i = 0; i < keepMetaKeys.Count; i++) cmd.Parameters.AddWithValue(names[i], keepMetaKeys[i]);
            cmd.ExecuteNonQuery();
        }
        Exec(s, null, "VACUUM");
    }

    private static SqliteConnection OpenFile(string path, bool readOnly)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    private static void Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------- helpers

    private static string FormatTime(DateTimeOffset value) => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
