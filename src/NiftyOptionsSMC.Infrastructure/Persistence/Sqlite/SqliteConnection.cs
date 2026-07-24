using System.Runtime.InteropServices;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Owns one native sqlite3 database handle. Not thread-safe for concurrent use of the same
/// instance from multiple threads at once (SQLite handles generally aren't, without
/// SQLITE_OPEN_FULLMUTEX) — callers that need concurrent DB access should either serialize
/// through a single writer (this platform's intended pattern, given a background polling
/// Worker is the only writer) or open one connection per thread/operation.
/// </summary>
public sealed class SqliteConnection : IDisposable
{
    private IntPtr _db;
    private bool _disposed;

    private SqliteConnection(IntPtr db) => _db = db;

    internal IntPtr Handle => _db;

    /// <summary>
    /// Opens (creating if necessary) the database at <paramref name="path"/>, and applies the
    /// production-hardening pragmas this codebase's prior platforms have all converged on:
    /// WAL journaling (readers don't block the writer), a busy timeout (so a transient lock
    /// contention becomes a short wait instead of an immediate SQLITE_BUSY error), and
    /// foreign key enforcement (off by default in SQLite, which silently allows orphaned rows
    /// otherwise).
    /// </summary>
    public static SqliteConnection Open(string path, int busyTimeoutMs = 5000)
    {
        int rc = NativeMethods.sqlite3_open_v2(
            path, out var db,
            NativeMethods.SQLITE_OPEN_READWRITE | NativeMethods.SQLITE_OPEN_CREATE,
            IntPtr.Zero);

        if (rc != NativeMethods.SQLITE_OK)
        {
            string message = db == IntPtr.Zero ? "failed to allocate sqlite3 handle" : ReadErrorMessage(db);
            NativeMethods.sqlite3_close_v2(db);
            throw new SqliteException(rc, $"Failed to open '{path}': {message}");
        }

        var connection = new SqliteConnection(db);

        NativeMethods.sqlite3_busy_timeout(db, busyTimeoutMs);
        connection.ExecuteNonQuery("PRAGMA journal_mode = WAL;");
        connection.ExecuteNonQuery("PRAGMA foreign_keys = ON;");
        connection.ExecuteNonQuery("PRAGMA synchronous = NORMAL;"); // safe with WAL, meaningfully faster than FULL

        return connection;
    }

    public SqliteCommand CreateCommand(string sql) => new(this, sql);

    /// <summary>Runs a statement with no parameters and no result set (DDL, PRAGMAs, ...).</summary>
    public void ExecuteNonQuery(string sql)
    {
        int rc = NativeMethods.sqlite3_exec(_db, sql, IntPtr.Zero, IntPtr.Zero, out var errMsg);
        if (rc != NativeMethods.SQLITE_OK)
        {
            string message = errMsg != IntPtr.Zero ? Marshal.PtrToStringUTF8(errMsg) ?? "(no message)" : ReadErrorMessage(_db);
            if (errMsg != IntPtr.Zero)
                NativeMethods.sqlite3_free(errMsg);
            throw new SqliteException(rc, $"{message} (sql: {Truncate(sql)})");
        }
    }

    public SqliteTransaction BeginTransaction()
    {
        ExecuteNonQuery("BEGIN IMMEDIATE;");
        return new SqliteTransaction(this);
    }

    public long LastInsertRowId => NativeMethods.sqlite3_last_insert_rowid(_db);

    internal string ReadErrorMessage() => ReadErrorMessage(_db);

    private static string ReadErrorMessage(IntPtr db) =>
        Marshal.PtrToStringUTF8(NativeMethods.sqlite3_errmsg(db)) ?? "(no message)";

    private static string Truncate(string sql) => sql.Length > 200 ? sql[..200] + "..." : sql;

    public void Dispose()
    {
        if (_disposed)
            return;

        if (_db != IntPtr.Zero)
        {
            NativeMethods.sqlite3_close_v2(_db);
            _db = IntPtr.Zero;
        }

        _disposed = true;
    }
}

/// <summary>
/// Minimal transaction wrapper. <see cref="Dispose"/> rolls back if <see cref="Commit"/> was
/// never called — the standard "commit explicitly, dispose rolls back otherwise" pattern, so
/// an exception thrown mid-transaction can't leave a partial write committed by accident.
/// </summary>
public sealed class SqliteTransaction(SqliteConnection connection) : IDisposable
{
    private bool _completed;

    public void Commit()
    {
        connection.ExecuteNonQuery("COMMIT;");
        _completed = true;
    }

    public void Rollback()
    {
        connection.ExecuteNonQuery("ROLLBACK;");
        _completed = true;
    }

    public void Dispose()
    {
        if (!_completed)
            Rollback();
    }
}
