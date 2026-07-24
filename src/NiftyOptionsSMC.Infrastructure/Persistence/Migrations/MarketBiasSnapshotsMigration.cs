using NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Migrations;

/// <summary>
/// A one-off, targeted rebuild of the <c>MarketBiasSnapshots</c> table, needed for exactly
/// one reason: <see cref="DataRetentionService"/> prunes old rows from the raw,
/// high-volume tables (<c>OptionChainSnapshots</c> and everything that hangs off it), but
/// <c>MarketBiasSnapshots</c> — deliberately kept forever, since it's the lightweight summary
/// history the dashboard's trend/accuracy features read — originally had a hard
/// <c>FOREIGN KEY REFERENCES OptionChainSnapshots(SnapshotId)</c>. With <c>PRAGMA
/// foreign_keys=ON</c> (always on in this codebase — see <see cref="Sqlite.SqliteConnection.Open"/>),
/// that FK makes every referenced <c>OptionChainSnapshots</c> row permanently un-prunable,
/// which defeats retention entirely for exactly the rows that matter (a bias reading is
/// computed on every poll cycle, so nearly every snapshot ends up referenced).
///
/// The fix has two parts, applied together here: denormalize the snapshot's own
/// <c>UnderlyingValue</c> onto <c>MarketBiasSnapshots.Spot</c> (so trend/accuracy queries
/// never need to join against the raw table in the first place — see
/// <c>MarketBiasRepository.GetRecentWithSpotAsync</c>), and drop the FK constraint on
/// <c>SnapshotId</c> so it becomes a plain informational column: still populated, still
/// useful for drilling down to the original chain snapshot *if it hasn't been pruned yet*,
/// but no longer something SQLite will block a DELETE over.
///
/// SQLite has no <c>ALTER TABLE ... DROP CONSTRAINT</c>, so this follows SQLite's own
/// documented safe procedure for changing a table's constraints: create the new-shape table,
/// copy the data across (backfilling Spot from the still-present old data during this one
/// migration), drop the old table, rename the new one into place, recreate the index, and
/// verify with <c>PRAGMA foreign_key_check</c> before committing.
/// </summary>
public static class MarketBiasSnapshotsMigration
{
    /// <summary>
    /// Idempotent and safe to call on every startup: a fresh database (whose baseline schema
    /// already has the new shape — see <see cref="SchemaMigration.Sql"/>) or an
    /// already-migrated one is detected and left untouched.
    /// </summary>
    public static void ApplyIfNeeded(SqliteConnection connection)
    {
        if (!NeedsMigration(connection))
            return;

        // PRAGMA foreign_keys is a no-op if changed while inside a transaction (per SQLite's
        // own documentation) -- it must be toggled before BEGIN, not after.
        connection.ExecuteNonQuery("PRAGMA foreign_keys = OFF;");

        try
        {
            using (var tx = connection.BeginTransaction())
            {
                connection.ExecuteNonQuery("""
                    CREATE TABLE MarketBiasSnapshots_new (
                        BiasSnapshotId  INTEGER PRIMARY KEY AUTOINCREMENT,
                        SymbolId        INTEGER NOT NULL REFERENCES Symbols(SymbolId),
                        SnapshotId      INTEGER NOT NULL,
                        Direction       TEXT NOT NULL,
                        Score           REAL NOT NULL,
                        Confidence      REAL NOT NULL,
                        Spot            REAL NOT NULL,
                        FactorsJson     TEXT NOT NULL,
                        CreatedAtUtc    TEXT NOT NULL
                    );
                    """);

                // LEFT JOIN, not JOIN: defensive against a hypothetical already-orphaned row
                // (shouldn't exist given the FK was enforced up to this exact moment, but a
                // migration is exactly the wrong place to let an edge case turn into a thrown
                // exception that aborts startup) -- COALESCE backfills 0.0 in that case rather
                // than dropping the historical row entirely.
                connection.ExecuteNonQuery("""
                    INSERT INTO MarketBiasSnapshots_new
                        (BiasSnapshotId, SymbolId, SnapshotId, Direction, Score, Confidence, Spot, FactorsJson, CreatedAtUtc)
                    SELECT b.BiasSnapshotId, b.SymbolId, b.SnapshotId, b.Direction, b.Score, b.Confidence,
                           COALESCE(s.UnderlyingValue, 0.0), b.FactorsJson, b.CreatedAtUtc
                    FROM MarketBiasSnapshots b
                    LEFT JOIN OptionChainSnapshots s ON s.SnapshotId = b.SnapshotId;
                    """);

                connection.ExecuteNonQuery("DROP TABLE MarketBiasSnapshots;");
                connection.ExecuteNonQuery("ALTER TABLE MarketBiasSnapshots_new RENAME TO MarketBiasSnapshots;");
                connection.ExecuteNonQuery("CREATE INDEX IF NOT EXISTS IX_MarketBiasSnapshots_Symbol_Created ON MarketBiasSnapshots(SymbolId, CreatedAtUtc DESC);");

                VerifyNoForeignKeyViolations(connection);

                tx.Commit();
            }
        }
        finally
        {
            // Restored unconditionally, including on the exception path -- leaving foreign_keys
            // permanently OFF for the rest of this connection's life would silently disable the
            // integrity checking every other table in this schema relies on.
            connection.ExecuteNonQuery("PRAGMA foreign_keys = ON;");
        }
    }

    private static bool NeedsMigration(SqliteConnection connection)
    {
        bool hasSpotColumn = false;
        using (var cmd = connection.CreateCommand("PRAGMA table_info(MarketBiasSnapshots);"))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "Spot", StringComparison.OrdinalIgnoreCase))
                    hasSpotColumn = true;
            }
        }

        if (!hasSpotColumn)
            return true;

        // Belt-and-suspenders: even if Spot is already present, also check for a lingering FK
        // on SnapshotId (covers a hypothetical partially-migrated state) via PRAGMA foreign_key_list,
        // which lists one row per FK constraint the table currently has.
        using (var cmd = connection.CreateCommand("PRAGMA foreign_key_list(MarketBiasSnapshots);"))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                // Column 3 ("from") is the local column the FK constraint is on.
                if (string.Equals(reader.GetString(3), "SnapshotId", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static void VerifyNoForeignKeyViolations(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand("PRAGMA foreign_key_check;");
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
            throw new SqliteException(0, "MarketBiasSnapshots migration introduced a foreign-key violation elsewhere in the schema; aborting.");
    }
}
