namespace NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

/// <summary>
/// A prepared statement. Parameters are bound by name (SQLite's <c>$Name</c>/<c>:Name</c>/
/// <c>@Name</c> syntax all work) rather than by position — positional binding in hand-written
/// SQL is a well-known source of silent bugs the moment a column gets reordered.
/// </summary>
public sealed class SqliteCommand : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly IntPtr _stmt;
    private bool _disposed;

    internal SqliteCommand(SqliteConnection connection, string sql)
    {
        _connection = connection;
        int rc = NativeMethods.sqlite3_prepare_v2(connection.Handle, sql, -1, out _stmt, IntPtr.Zero);
        if (rc != NativeMethods.SQLITE_OK)
            throw new SqliteException(rc, $"{connection.ReadErrorMessage()} (sql: {sql})");
    }

    internal IntPtr Stmt => _stmt;
    internal SqliteConnection Connection => _connection;

    public void BindText(string paramName, string? value) => BindAt(paramName, index =>
        value is null
            ? NativeMethods.sqlite3_bind_null(_stmt, index)
            : NativeMethods.sqlite3_bind_text(_stmt, index, value, -1, NativeMethods.SQLITE_TRANSIENT));

    public void BindInt64(string paramName, long? value) => BindAt(paramName, index =>
        value is null ? NativeMethods.sqlite3_bind_null(_stmt, index) : NativeMethods.sqlite3_bind_int64(_stmt, index, value.Value));

    public void BindInt32(string paramName, int? value) => BindInt64(paramName, value);

    public void BindDouble(string paramName, double? value) => BindAt(paramName, index =>
        value is null ? NativeMethods.sqlite3_bind_null(_stmt, index) : NativeMethods.sqlite3_bind_double(_stmt, index, value.Value));

    public void BindBool(string paramName, bool? value) => BindInt64(paramName, value is null ? null : value.Value ? 1L : 0L);

    /// <summary>Stored as ISO-8601 round-trip text ("O" format) — sortable and unambiguous across time zones/cultures.</summary>
    public void BindDateTime(string paramName, DateTime? value) => BindText(paramName, value?.ToString("O"));

    public void BindDateOnly(string paramName, DateOnly? value) => BindText(paramName, value?.ToString("yyyy-MM-dd"));

    private void BindAt(string paramName, Func<int, int> bind)
    {
        int index = NativeMethods.sqlite3_bind_parameter_index(_stmt, paramName);
        if (index == 0)
            throw new ArgumentException($"Parameter '{paramName}' was not found in this statement's SQL text.", nameof(paramName));

        int rc = bind(index);
        if (rc != NativeMethods.SQLITE_OK)
            throw new SqliteException(rc, _connection.ReadErrorMessage());
    }

    /// <summary>Runs an INSERT/UPDATE/DELETE, returns the number of rows changed, and resets the statement for reuse.</summary>
    public int ExecuteNonQuery()
    {
        int rc = NativeMethods.sqlite3_step(_stmt);
        if (rc != NativeMethods.SQLITE_DONE && rc != NativeMethods.SQLITE_ROW)
            throw new SqliteException(rc, _connection.ReadErrorMessage());

        int changes = NativeMethods.sqlite3_changes(_connection.Handle);
        Reset();
        return changes;
    }

    /// <summary>Convenience for INSERT statements: executes, then returns sqlite3_last_insert_rowid.</summary>
    public long ExecuteInsertReturningRowId()
    {
        ExecuteNonQuery();
        return _connection.LastInsertRowId;
    }

    /// <summary>
    /// Runs a SELECT. The returned reader owns stepping this statement — dispose the reader
    /// (or read it to completion) before reusing this command.
    /// </summary>
    public SqliteDataReader ExecuteReader() => new(this);

    public void Reset()
    {
        NativeMethods.sqlite3_reset(_stmt);
        NativeMethods.sqlite3_clear_bindings(_stmt);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        NativeMethods.sqlite3_finalize(_stmt);
        _disposed = true;
    }
}
