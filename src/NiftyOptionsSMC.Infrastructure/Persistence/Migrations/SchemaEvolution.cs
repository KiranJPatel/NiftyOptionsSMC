using NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Migrations;

/// <summary>
/// SQLite's <c>ALTER TABLE ... ADD COLUMN</c> has no <c>IF NOT EXISTS</c> form, unlike the
/// <c>CREATE TABLE</c>/<c>CREATE INDEX</c> statements <see cref="SchemaMigration"/> is built
/// from — so evolving a table already created by a prior deployment (adding
/// <c>OptionChainSnapshots.NseReportedTimestamp</c>, for instance) needs its own idempotency
/// check rather than relying on the statement itself to be a safe no-op. This inspects
/// <c>PRAGMA table_info</c> first and only issues the ALTER when the column is genuinely
/// missing, so it's safe to run against both a brand-new database (where the column is
/// already present from <see cref="SchemaMigration.Sql"/>) and an existing one from an
/// earlier version of this schema.
/// </summary>
public static class SchemaEvolution
{
    /// <summary>Adds <paramref name="columnName"/> to <paramref name="tableName"/> if it doesn't already exist.</summary>
    /// <param name="columnDefinitionSql">Everything after the column name in the ALTER TABLE statement, e.g. "TEXT NOT NULL DEFAULT ''".</param>
    public static void EnsureColumnExists(SqliteConnection connection, string tableName, string columnName, string columnDefinitionSql)
    {
        if (ColumnExists(connection, tableName, columnName))
            return;

        connection.ExecuteNonQuery($"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnDefinitionSql};");
    }

    private static bool ColumnExists(SqliteConnection connection, string tableName, string columnName)
    {
        // PRAGMA table_info(tableName) returns one row per column: (cid, name, type, notnull, dflt_value, pk).
        using var cmd = connection.CreateCommand($"PRAGMA table_info({tableName});");
        using var reader = cmd.ExecuteReader();

        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
