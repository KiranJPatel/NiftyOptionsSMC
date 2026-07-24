using System.Globalization;
using System.Runtime.InteropServices;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

/// <summary>Forward-only cursor over a <see cref="SqliteCommand"/>'s result set.</summary>
public sealed class SqliteDataReader : IDisposable
{
    private readonly SqliteCommand _command;
    private bool _finished;

    internal SqliteDataReader(SqliteCommand command) => _command = command;

    /// <summary>Advances to the next row; returns false once the result set is exhausted.</summary>
    public bool Read()
    {
        if (_finished)
            return false;

        int rc = NativeMethods.sqlite3_step(_command.Stmt);
        switch (rc)
        {
            case NativeMethods.SQLITE_ROW:
                return true;
            case NativeMethods.SQLITE_DONE:
                _finished = true;
                return false;
            default:
                throw new SqliteException(rc, _command.Connection.ReadErrorMessage());
        }
    }

    public bool IsDBNull(int ordinal) => NativeMethods.sqlite3_column_type(_command.Stmt, ordinal) == NativeMethods.SQLITE_NULL;

    public long GetInt64(int ordinal) => NativeMethods.sqlite3_column_int64(_command.Stmt, ordinal);
    public int GetInt32(int ordinal) => checked((int)GetInt64(ordinal));
    public double GetDouble(int ordinal) => NativeMethods.sqlite3_column_double(_command.Stmt, ordinal);
    public bool GetBoolean(int ordinal) => GetInt64(ordinal) != 0;

    public string GetString(int ordinal) =>
        Marshal.PtrToStringUTF8(NativeMethods.sqlite3_column_text(_command.Stmt, ordinal)) ?? string.Empty;

    public DateTime GetDateTime(int ordinal) =>
        DateTime.Parse(GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public DateOnly GetDateOnly(int ordinal) =>
        DateOnly.ParseExact(GetString(ordinal), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public long? GetNullableInt64(int ordinal) => IsDBNull(ordinal) ? null : GetInt64(ordinal);
    public double? GetNullableDouble(int ordinal) => IsDBNull(ordinal) ? null : GetDouble(ordinal);
    public string? GetNullableString(int ordinal) => IsDBNull(ordinal) ? null : GetString(ordinal);
    public DateOnly? GetNullableDateOnly(int ordinal) => IsDBNull(ordinal) ? null : GetDateOnly(ordinal);

    public int GetOrdinal(string columnName)
    {
        int count = NativeMethods.sqlite3_column_count(_command.Stmt);
        for (int i = 0; i < count; i++)
        {
            string? name = Marshal.PtrToStringUTF8(NativeMethods.sqlite3_column_name(_command.Stmt, i));
            if (string.Equals(name, columnName, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        throw new ArgumentException($"Column '{columnName}' was not found in the result set.", nameof(columnName));
    }

    /// <summary>Resets the underlying command so it can be reused — does not close the connection.</summary>
    public void Dispose() => _command.Reset();
}
