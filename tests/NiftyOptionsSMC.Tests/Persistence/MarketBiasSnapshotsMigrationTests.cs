using NiftyOptionsSMC.Infrastructure.Persistence;
using NiftyOptionsSMC.Infrastructure.Persistence.Migrations;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class MarketBiasSnapshotsMigrationTests
{
    /// <summary>A bare, unmigrated temp database file — deliberately bypasses TempSqliteDatabase's
    /// constructor (which always applies today's *current* schema) so these tests can build the
    /// deliberately old, pre-migration table shape by hand, simulating a real pre-existing
    /// deployment from before this migration existed.</summary>
    private static (string Path, SqliteConnectionFactory Factory) NewBareDatabase()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"niftyoptionssmc-migtest-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(new SqlitePersistenceOptions { DatabasePath = path });
        return (path, factory);
    }

    private static void DeleteDatabaseFiles(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var file = path + suffix;
            if (File.Exists(file))
            {
                try { File.Delete(file); } catch { /* best-effort cleanup */ }
            }
        }
    }

    /// <summary>Builds the OLD schema shape (FK on SnapshotId, no Spot column) directly, exactly as
    /// an earlier version of SchemaMigration.Sql would have — this is the pre-migration state a
    /// real, already-deployed database is in.</summary>
    private static void BuildOldSchema(Infrastructure.Persistence.Sqlite.SqliteConnection conn)
    {
        conn.ExecuteNonQuery("""
            CREATE TABLE Symbols (
                SymbolId    INTEGER PRIMARY KEY AUTOINCREMENT,
                Code        TEXT NOT NULL UNIQUE,
                SymbolType  TEXT NOT NULL,
                IsActive    INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE OptionChainSnapshots (
                SnapshotId       INTEGER PRIMARY KEY AUTOINCREMENT,
                SymbolId         INTEGER NOT NULL REFERENCES Symbols(SymbolId),
                ExpiryDate       TEXT NOT NULL,
                CapturedAtUtc    TEXT NOT NULL,
                UnderlyingValue  REAL NOT NULL
            );
            CREATE TABLE MarketBiasSnapshots (
                BiasSnapshotId  INTEGER PRIMARY KEY AUTOINCREMENT,
                SymbolId        INTEGER NOT NULL REFERENCES Symbols(SymbolId),
                SnapshotId      INTEGER NOT NULL REFERENCES OptionChainSnapshots(SnapshotId),
                Direction       TEXT NOT NULL,
                Score           REAL NOT NULL,
                Confidence      REAL NOT NULL,
                FactorsJson     TEXT NOT NULL,
                CreatedAtUtc    TEXT NOT NULL
            );
            CREATE INDEX IX_MarketBiasSnapshots_Symbol_Created ON MarketBiasSnapshots(SymbolId, CreatedAtUtc DESC);
            """);
    }

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: MarketBiasSnapshotsMigration (FK relaxation + Spot backfill)");

        suite.Add("Migrating a real old-shape database preserves every row and correctly backfills Spot", () =>
        {
            var (path, factory) = NewBareDatabase();
            try
            {
                using (var conn = factory.Open())
                {
                    BuildOldSchema(conn);

                    using (var cmd = conn.CreateCommand("INSERT INTO Symbols (Code, SymbolType, IsActive) VALUES ('NIFTY', 'Index', 1);"))
                        cmd.ExecuteNonQuery();

                    using (var cmd = conn.CreateCommand("""
                        INSERT INTO OptionChainSnapshots (SymbolId, ExpiryDate, CapturedAtUtc, UnderlyingValue)
                        VALUES (1, '2026-07-03', '2026-07-06T09:00:00', 24800.0);
                        """))
                        cmd.ExecuteNonQuery();

                    using (var cmd = conn.CreateCommand("""
                        INSERT INTO MarketBiasSnapshots (SymbolId, SnapshotId, Direction, Score, Confidence, FactorsJson, CreatedAtUtc)
                        VALUES (1, 1, 'Bullish', 0.55, 0.55, '[]', '2026-07-06T09:00:00');
                        """))
                        cmd.ExecuteNonQuery();

                    // Now apply the full current migration -- this is the exact call the app
                    // makes on every startup, including against a real pre-existing database.
                    SchemaMigration.Apply(conn);
                }

                using (var conn = factory.Open())
                {
                    using var cmd = conn.CreateCommand("SELECT SymbolId, SnapshotId, Direction, Score, Spot, FactorsJson FROM MarketBiasSnapshots WHERE BiasSnapshotId = 1;");
                    using var reader = cmd.ExecuteReader();
                    Assert.IsTrue(reader.Read(), "the pre-existing row must survive the migration");
                    Assert.AreEqual(1L, reader.GetInt64(0));
                    Assert.AreEqual(1L, reader.GetInt64(1));
                    Assert.AreEqual("Bullish", reader.GetString(2));
                    Assert.AreEqual(0.55, reader.GetDouble(3), tolerance: 1e-9);
                    Assert.AreEqual(24800.0, reader.GetDouble(4), tolerance: 1e-9, message: "Spot must be correctly backfilled from the old row's OptionChainSnapshots.UnderlyingValue");
                    Assert.AreEqual("[]", reader.GetString(5));
                }
            }
            finally
            {
                DeleteDatabaseFiles(path);
            }
        });

        suite.Add("After migration, the old OptionChainSnapshots row can be deleted without a foreign-key violation", () =>
        {
            var (path, factory) = NewBareDatabase();
            try
            {
                using (var conn = factory.Open())
                {
                    BuildOldSchema(conn);
                    using (var cmd = conn.CreateCommand("INSERT INTO Symbols (Code, SymbolType, IsActive) VALUES ('NIFTY', 'Index', 1);"))
                        cmd.ExecuteNonQuery();
                    using (var cmd = conn.CreateCommand("INSERT INTO OptionChainSnapshots (SymbolId, ExpiryDate, CapturedAtUtc, UnderlyingValue) VALUES (1, '2026-07-03', '2026-07-06T09:00:00', 24800.0);"))
                        cmd.ExecuteNonQuery();
                    using (var cmd = conn.CreateCommand("INSERT INTO MarketBiasSnapshots (SymbolId, SnapshotId, Direction, Score, Confidence, FactorsJson, CreatedAtUtc) VALUES (1, 1, 'Bullish', 0.55, 0.55, '[]', '2026-07-06T09:00:00');"))
                        cmd.ExecuteNonQuery();

                    SchemaMigration.Apply(conn);

                    // Before the fix, this DELETE would throw a foreign-key-constraint SqliteException.
                    using var deleteCmd = conn.CreateCommand("DELETE FROM OptionChainSnapshots WHERE SnapshotId = 1;");
                    deleteCmd.ExecuteNonQuery();

                    using var verifyCmd = conn.CreateCommand("SELECT COUNT(*) FROM MarketBiasSnapshots;");
                    using var reader = verifyCmd.ExecuteReader();
                    reader.Read();
                    Assert.AreEqual(1L, reader.GetInt64(0), "the bias row itself must remain after its parent snapshot is gone");
                }
            }
            finally
            {
                DeleteDatabaseFiles(path);
            }
        });

        suite.Add("Applying the migration twice in a row (old schema, then already-migrated) is a safe no-op", () =>
        {
            var (path, factory) = NewBareDatabase();
            try
            {
                using var conn = factory.Open();
                BuildOldSchema(conn);
                using (var cmd = conn.CreateCommand("INSERT INTO Symbols (Code, SymbolType, IsActive) VALUES ('NIFTY', 'Index', 1);"))
                    cmd.ExecuteNonQuery();

                SchemaMigration.Apply(conn);
                SchemaMigration.Apply(conn); // second call must not throw or duplicate anything
            }
            finally
            {
                DeleteDatabaseFiles(path);
            }
        });

        suite.Add("A brand-new database (created via TempSqliteDatabase, i.e. today's baseline schema) needs no migration and already has Spot + no FK on SnapshotId", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();

            bool hasSpot = false;
            using (var cmd = conn.CreateCommand("PRAGMA table_info(MarketBiasSnapshots);"))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(1) == "Spot")
                        hasSpot = true;
                }
            }
            Assert.IsTrue(hasSpot);

            bool hasFkOnSnapshotId = false;
            using (var cmd = conn.CreateCommand("PRAGMA foreign_key_list(MarketBiasSnapshots);"))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(3) == "SnapshotId")
                        hasFkOnSnapshotId = true;
                }
            }
            Assert.IsFalse(hasFkOnSnapshotId);
        });

        return suite;
    }
}
