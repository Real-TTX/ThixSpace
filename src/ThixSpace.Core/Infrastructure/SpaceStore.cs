using Microsoft.Data.Sqlite;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Infrastructure;

/// <summary>
/// Sources and analyses on disk (SQLite, space.db). Only the business layer uses this class; the UI never sees a query.
///
/// Tables follow the relational rules of the project: PascalCase names, a 64-bit key "Id", the audit columns
/// CreateDate/CreateUserId/UpdateDate/UpdateUserId and UpdateState (0 deleted, 1 created, 2 updated). A deleted row stays as a
/// tombstone (UpdateState 0, without content) until the cloud has it. "SyncId" is the key the row has in the cloud (a GUID).
/// Dates are Unix milliseconds (UTC). The tree of an analysis lives in AnalysisTree, so lists never load it.
/// </summary>
internal static class SpaceStore
{
    /// <summary>The one local user of a desktop installation (CreateUserId / UpdateUserId).</summary>
    public const long LocalUserId = 1;

    private const int SchemaVersion = 1;

    private static readonly object Gate = new();
    private static SqliteConnection? _connection;
    private static string? _openedPath;

    // ---- Sources ---------------------------------------------------------------------------------------------------

    public static List<ScanSource> LoadSources()
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT SyncId, Name, Kind, Path, UserName, DeviceName, ProtectedPassword, CreateDate, ClientUpdateDate, SyncState FROM Source WHERE UpdateState <> 0 ORDER BY Name";
            using var reader = command.ExecuteReader();
            var sources = new List<ScanSource>();
            while (reader.Read())
            {
                sources.Add(ReadSource(reader));
            }

            return sources;
        }
    }

    /// <summary>A source (also a deleted one: <paramref name="isDeleted"/>), or null.</summary>
    public static ScanSource? FindSource(Guid id, out bool isDeleted)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT SyncId, Name, Kind, Path, UserName, DeviceName, ProtectedPassword, CreateDate, ClientUpdateDate, SyncState, UpdateState FROM Source WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                isDeleted = false;
                return null;
            }

            isDeleted = reader.GetInt32(10) == 0;
            return ReadSource(reader);
        }
    }

    /// <summary>Inserts or replaces a source (by its SyncId). <paramref name="protectedPassword"/> null keeps the stored one.</summary>
    public static void SaveSource(ScanSource source, string? protectedPassword)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = """
                INSERT INTO Source (SyncId, Name, Kind, Path, UserName, DeviceName, ProtectedPassword, ClientUpdateDate, SyncState,
                                    CreateDate, CreateUserId, UpdateDate, UpdateUserId, UpdateState)
                VALUES ($id, $name, $kind, $path, $user, $device, COALESCE($password, ''), $clientUpdate, $syncState, $created, $userId, $now, $userId, 1)
                ON CONFLICT (SyncId) DO UPDATE SET Name = excluded.Name, Kind = excluded.Kind, Path = excluded.Path, UserName = excluded.UserName,
                    DeviceName = excluded.DeviceName, ProtectedPassword = COALESCE($password, Source.ProtectedPassword),
                    ClientUpdateDate = excluded.ClientUpdateDate, SyncState = excluded.SyncState,
                    UpdateDate = excluded.UpdateDate, UpdateUserId = excluded.UpdateUserId, UpdateState = 2;
                """;
            command.Parameters.AddWithValue("$id", source.Id.ToString("D"));
            command.Parameters.AddWithValue("$name", source.Name);
            command.Parameters.AddWithValue("$kind", (int)source.Kind);
            command.Parameters.AddWithValue("$path", source.Path);
            command.Parameters.AddWithValue("$user", source.UserName);
            command.Parameters.AddWithValue("$device", source.DeviceName);
            command.Parameters.AddWithValue("$password", (object?)protectedPassword ?? DBNull.Value);
            command.Parameters.AddWithValue("$clientUpdate", ToMilliseconds(source.UpdateDate));
            command.Parameters.AddWithValue("$syncState", (int)source.SyncState);
            command.Parameters.AddWithValue("$created", ToMilliseconds(source.CreateDate));
            command.Parameters.AddWithValue("$now", Now());
            command.Parameters.AddWithValue("$userId", LocalUserId);
            command.ExecuteNonQuery();
        }
    }

    public static string ReadProtectedPassword(Guid sourceId)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT ProtectedPassword FROM Source WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", sourceId.ToString("D"));
            return command.ExecuteScalar() as string ?? "";
        }
    }

    /// <summary>Marks a source deleted (tombstone without content), or removes it at once when <paramref name="keepTombstone"/> is false.</summary>
    public static void DeleteSource(Guid id, DateTimeOffset when, bool keepTombstone) =>
        MarkDeleted("Source", id, when, keepTombstone, "Name = '', Path = '', UserName = '', ProtectedPassword = ''");

    public static void SetSourceSynced(Guid id, DateTimeOffset sentUpdate) => SetSynced("Source", id, sentUpdate);

    // ---- Analyses --------------------------------------------------------------------------------------------------

    public static List<Analysis> LoadAnalyses()
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = $"SELECT {AnalysisColumns} FROM Analysis WHERE UpdateState <> 0 ORDER BY StartedAt DESC";
            using var reader = command.ExecuteReader();
            var analyses = new List<Analysis>();
            while (reader.Read())
            {
                analyses.Add(ReadAnalysis(reader));
            }

            return analyses;
        }
    }

    public static bool AnalysisExists(Guid id, out bool isDeleted)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT UpdateState FROM Analysis WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            var state = command.ExecuteScalar();
            isDeleted = state is long value && value == 0;
            return state is not null;
        }
    }

    /// <summary>Inserts an analysis with its tree (an analysis never changes afterwards).</summary>
    public static void InsertAnalysis(Analysis analysis, byte[] tree, DateTimeOffset clientUpdate)
    {
        lock (Gate)
        {
            using var transaction = Connection.BeginTransaction();
            using var command = Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR REPLACE INTO Analysis (SyncId, SourceSyncId, SourceName, Path, StartedAt, FinishedAt, TotalBytes, FileCount, FolderCount, SkippedCount,
                                                 VolumeTotalBytes, VolumeFreeBytes, DeviceName, IsIncomplete, SyncState, ClientUpdateDate,
                                                 CreateDate, CreateUserId, UpdateDate, UpdateUserId, UpdateState)
                VALUES ($id, $source, $sourceName, $path, $started, $finished, $total, $files, $folders, $skipped,
                        $volumeTotal, $volumeFree, $device, $incomplete, $syncState, $clientUpdate, $now, $user, $now, $user, 1);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$id", analysis.Id.ToString("D"));
            command.Parameters.AddWithValue("$source", analysis.SourceId.ToString("D"));
            command.Parameters.AddWithValue("$sourceName", analysis.SourceName);
            command.Parameters.AddWithValue("$path", analysis.Path);
            command.Parameters.AddWithValue("$started", ToMilliseconds(analysis.StartedAt));
            command.Parameters.AddWithValue("$finished", ToMilliseconds(analysis.FinishedAt));
            command.Parameters.AddWithValue("$total", analysis.TotalBytes);
            command.Parameters.AddWithValue("$files", analysis.FileCount);
            command.Parameters.AddWithValue("$folders", analysis.FolderCount);
            command.Parameters.AddWithValue("$skipped", analysis.SkippedCount);
            command.Parameters.AddWithValue("$volumeTotal", (object?)analysis.VolumeTotalBytes ?? DBNull.Value);
            command.Parameters.AddWithValue("$volumeFree", (object?)analysis.VolumeFreeBytes ?? DBNull.Value);
            command.Parameters.AddWithValue("$device", analysis.DeviceName);
            command.Parameters.AddWithValue("$incomplete", analysis.IsIncomplete ? 1 : 0);
            command.Parameters.AddWithValue("$syncState", (int)analysis.SyncState);
            command.Parameters.AddWithValue("$clientUpdate", ToMilliseconds(clientUpdate));
            command.Parameters.AddWithValue("$now", Now());
            command.Parameters.AddWithValue("$user", LocalUserId);
            var rowId = (long)command.ExecuteScalar()!;

            using var treeCommand = Connection.CreateCommand();
            treeCommand.Transaction = transaction;
            treeCommand.CommandText = """
                INSERT OR REPLACE INTO AnalysisTree (AnalysisId, Tree, CreateDate, CreateUserId, UpdateDate, UpdateUserId)
                VALUES ($analysis, $tree, $now, $user, $now, $user)
                """;
            treeCommand.Parameters.AddWithValue("$analysis", rowId);
            treeCommand.Parameters.AddWithValue("$tree", tree);
            treeCommand.Parameters.AddWithValue("$now", Now());
            treeCommand.Parameters.AddWithValue("$user", LocalUserId);
            treeCommand.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public static byte[]? ReadTree(Guid analysisId)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "SELECT t.Tree FROM AnalysisTree t JOIN Analysis a ON a.Id = t.AnalysisId WHERE a.SyncId = $id AND a.UpdateState <> 0";
            command.Parameters.AddWithValue("$id", analysisId.ToString("D"));
            return command.ExecuteScalar() as byte[];
        }
    }

    public static void DeleteAnalysis(Guid id, DateTimeOffset when, bool keepTombstone)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "DELETE FROM AnalysisTree WHERE AnalysisId = (SELECT Id FROM Analysis WHERE SyncId = $id)";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.ExecuteNonQuery();
        }

        MarkDeleted("Analysis", id, when, keepTombstone, "TotalBytes = 0");
    }

    public static void SetAnalysisSynced(Guid id, DateTimeOffset sentUpdate) => SetSynced("Analysis", id, sentUpdate);

    public static void SetAnalysisSyncState(Guid id, SyncState state) => SetSyncState("Analysis", id, state);

    public static void SetSourceSyncState(Guid id, SyncState state) => SetSyncState("Source", id, state);

    // ---- Sync ------------------------------------------------------------------------------------------------------

    /// <summary>What has to go to the cloud: rows that changed here (SyncState Pending), tombstones included.</summary>
    public static List<PendingRow> Pending(int limit)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = """
                SELECT 'source', SyncId, ClientUpdateDate, UpdateState FROM Source WHERE SyncState = 1
                UNION ALL
                SELECT 'analysis', SyncId, ClientUpdateDate, UpdateState FROM Analysis WHERE SyncState = 1
                LIMIT $limit
                """;
            command.Parameters.AddWithValue("$limit", limit);
            using var reader = command.ExecuteReader();
            var rows = new List<PendingRow>();
            while (reader.Read())
            {
                rows.Add(new PendingRow(reader.GetString(0), Guid.Parse(reader.GetString(1)), FromMilliseconds(reader.GetInt64(2)), reader.GetInt32(3) == 0));
            }

            return rows;
        }
    }

    /// <summary>Everything goes up again (a new connection to the cloud): every row becomes Pending.</summary>
    public static void MarkAllPending()
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "UPDATE Source SET SyncState = 1 WHERE SyncState <> 2; UPDATE Analysis SET SyncState = 1 WHERE SyncState <> 2;";
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Without the cloud nobody needs the tombstones.</summary>
    public static void RemoveTombstones()
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = "DELETE FROM Source WHERE UpdateState = 0; DELETE FROM Analysis WHERE UpdateState = 0;";
            command.ExecuteNonQuery();
        }
    }

    /// <summary>The time a row was last changed on a device (null: not there).</summary>
    public static DateTimeOffset? ClientUpdateDate(string table, Guid id)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = $"SELECT ClientUpdateDate FROM {table} WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            return command.ExecuteScalar() is long value ? FromMilliseconds(value) : null;
        }
    }

    /// <summary>Closes the database (exit, tests).</summary>
    public static void Close()
    {
        lock (Gate)
        {
            _connection?.Dispose();
            _connection = null;
            _openedPath = null;
            SqliteConnection.ClearAllPools();
        }
    }

    // ---- Plumbing --------------------------------------------------------------------------------------------------

    private const string AnalysisColumns =
        "SyncId, SourceSyncId, SourceName, Path, StartedAt, FinishedAt, TotalBytes, FileCount, FolderCount, SkippedCount, VolumeTotalBytes, VolumeFreeBytes, DeviceName, IsIncomplete, SyncState";

    private static SqliteConnection Connection
    {
        get
        {
            var path = AppPaths.DatabaseFile;
            if (_connection is not null && _openedPath == path)
            {
                return _connection;
            }

            _connection?.Dispose();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            _connection.Open();
            _openedPath = path;
            CreateSchema(_connection);
            return _connection;
        }
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;
            CREATE TABLE IF NOT EXISTS Source (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SyncId TEXT NOT NULL UNIQUE,
                Name TEXT NOT NULL,
                Kind INTEGER NOT NULL,
                Path TEXT NOT NULL,
                UserName TEXT NOT NULL DEFAULT '',
                DeviceName TEXT NOT NULL DEFAULT '',
                ProtectedPassword TEXT NOT NULL DEFAULT '',
                ClientUpdateDate INTEGER NOT NULL,
                SyncState INTEGER NOT NULL DEFAULT 0,
                CreateDate INTEGER NOT NULL,
                CreateUserId INTEGER NOT NULL,
                UpdateDate INTEGER NOT NULL,
                UpdateUserId INTEGER NOT NULL,
                UpdateState INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE IF NOT EXISTS Analysis (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SyncId TEXT NOT NULL UNIQUE,
                SourceSyncId TEXT NOT NULL,
                SourceName TEXT NOT NULL,
                Path TEXT NOT NULL,
                StartedAt INTEGER NOT NULL,
                FinishedAt INTEGER NOT NULL,
                TotalBytes INTEGER NOT NULL,
                FileCount INTEGER NOT NULL,
                FolderCount INTEGER NOT NULL,
                SkippedCount INTEGER NOT NULL,
                VolumeTotalBytes INTEGER NULL,
                VolumeFreeBytes INTEGER NULL,
                DeviceName TEXT NOT NULL,
                IsIncomplete INTEGER NOT NULL DEFAULT 0,
                ClientUpdateDate INTEGER NOT NULL DEFAULT 0,
                SyncState INTEGER NOT NULL DEFAULT 0,
                CreateDate INTEGER NOT NULL,
                CreateUserId INTEGER NOT NULL,
                UpdateDate INTEGER NOT NULL,
                UpdateUserId INTEGER NOT NULL,
                UpdateState INTEGER NOT NULL DEFAULT 1
            );
            CREATE INDEX IF NOT EXISTS IX_Analysis_Source ON Analysis (SourceSyncId, StartedAt);
            CREATE TABLE IF NOT EXISTS AnalysisTree (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                AnalysisId INTEGER NOT NULL UNIQUE REFERENCES Analysis (Id) ON DELETE CASCADE,
                Tree BLOB NOT NULL,
                CreateDate INTEGER NOT NULL,
                CreateUserId INTEGER NOT NULL,
                UpdateDate INTEGER NOT NULL,
                UpdateUserId INTEGER NOT NULL
            );
            PRAGMA user_version = {SchemaVersion};
            """;
        command.ExecuteNonQuery();
    }

    private static void MarkDeleted(string table, Guid id, DateTimeOffset when, bool keepTombstone, string clear)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = keepTombstone
                ? $"UPDATE {table} SET {clear}, ClientUpdateDate = $when, SyncState = 1, UpdateDate = $now, UpdateUserId = $user, UpdateState = 0 WHERE SyncId = $id"
                : $"DELETE FROM {table} WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$when", ToMilliseconds(when));
            command.Parameters.AddWithValue("$now", Now());
            command.Parameters.AddWithValue("$user", LocalUserId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>The cloud has the row as it was sent: synced (unless it changed again meanwhile); a tombstone goes.</summary>
    private static void SetSynced(string table, Guid id, DateTimeOffset sentUpdate)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = $"""
                DELETE FROM {table} WHERE SyncId = $id AND UpdateState = 0 AND ClientUpdateDate <= $sent;
                UPDATE {table} SET SyncState = 0 WHERE SyncId = $id AND ClientUpdateDate <= $sent AND SyncState = 1;
                """;
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$sent", ToMilliseconds(sentUpdate));
            command.ExecuteNonQuery();
        }
    }

    private static void SetSyncState(string table, Guid id, SyncState state)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = $"UPDATE {table} SET SyncState = $state WHERE SyncId = $id";
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.Parameters.AddWithValue("$state", (int)state);
            command.ExecuteNonQuery();
        }
    }

    private static ScanSource ReadSource(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        Name = reader.GetString(1),
        Kind = (SourceKind)reader.GetInt32(2),
        Path = reader.GetString(3),
        UserName = reader.GetString(4),
        DeviceName = reader.GetString(5),
        HasPassword = reader.GetString(6).Length > 0,
        CreateDate = FromMilliseconds(reader.GetInt64(7)),
        UpdateDate = FromMilliseconds(reader.GetInt64(8)),
        SyncState = (SyncState)reader.GetInt32(9),
    };

    private static Analysis ReadAnalysis(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        SourceId = Guid.Parse(reader.GetString(1)),
        SourceName = reader.GetString(2),
        Path = reader.GetString(3),
        StartedAt = FromMilliseconds(reader.GetInt64(4)),
        FinishedAt = FromMilliseconds(reader.GetInt64(5)),
        TotalBytes = reader.GetInt64(6),
        FileCount = reader.GetInt64(7),
        FolderCount = reader.GetInt64(8),
        SkippedCount = reader.GetInt64(9),
        VolumeTotalBytes = reader.IsDBNull(10) ? null : reader.GetInt64(10),
        VolumeFreeBytes = reader.IsDBNull(11) ? null : reader.GetInt64(11),
        DeviceName = reader.GetString(12),
        IsIncomplete = reader.GetInt32(13) != 0,
        SyncState = (SyncState)reader.GetInt32(14),
    };

    private static long Now() => AppClock.UtcNow.ToUnixTimeMilliseconds();

    private static long ToMilliseconds(DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    private static DateTimeOffset FromMilliseconds(long value) => DateTimeOffset.FromUnixTimeMilliseconds(value);
}

/// <summary>A row that has to go to the cloud.</summary>
internal sealed record PendingRow(string Kind, Guid Id, DateTimeOffset ClientUpdateDate, bool IsDeleted);
