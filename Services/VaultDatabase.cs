using System.Globalization;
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
    private const int SchemaVersion = 1;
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
            PRAGMA user_version = {SchemaVersion};
            """;
        cmd.ExecuteNonQuery();
    }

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
            cmd.CommandText = "INSERT INTO folders (id, data, sort_order) VALUES ($id, $d, $s)";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$d", data);
            cmd.Parameters.AddWithValue("$s", sort);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return sort;
    }

    public void UpdateFolder(string id, byte[] data)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE folders SET data = $d WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$d", data);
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
            cmd.CommandText = "UPDATE entries SET folder_id = NULL WHERE folder_id = $f";
            cmd.Parameters.AddWithValue("$f", folderId);
            cmd.ExecuteNonQuery();
        }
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
        tx.Commit();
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
        cmd.CommandText = "INSERT INTO history (entry_id, data, timestamp_utc) VALUES ($e, $d, $t)";
        cmd.Parameters.AddWithValue("$e", entryId);
        cmd.Parameters.AddWithValue("$d", data);
        cmd.Parameters.AddWithValue("$t", FormatTime(timestampUtc));
        cmd.ExecuteNonQuery();
    }

    private static string FormatTime(DateTimeOffset value) => value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
