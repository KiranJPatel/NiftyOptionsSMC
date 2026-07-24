namespace NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

/// <summary>Thrown whenever a native sqlite3 call returns a non-OK/ROW/DONE result code.</summary>
public sealed class SqliteException(int resultCode, string message)
    : Exception($"SQLite error {resultCode}: {message}")
{
    public int ResultCode { get; } = resultCode;
}
