using NiftyOptionsSMC.Infrastructure.Persistence.Migrations;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class SchemaEvolutionTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: SchemaEvolution (safe column addition)");

        suite.Add("EnsureColumnExists adds a genuinely missing column", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();

            conn.ExecuteNonQuery("CREATE TABLE OldStyleTable (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);");
            SchemaEvolution.EnsureColumnExists(conn, "OldStyleTable", "NewColumn", "TEXT NOT NULL DEFAULT 'x'");

            using var cmd = conn.CreateCommand("PRAGMA table_info(OldStyleTable);");
            using var reader = cmd.ExecuteReader();
            var columnNames = new List<string>();
            while (reader.Read())
                columnNames.Add(reader.GetString(1));

            Assert.IsTrue(columnNames.Contains("NewColumn"));
        });

        suite.Add("EnsureColumnExists is a safe no-op when the column already exists", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();

            conn.ExecuteNonQuery("CREATE TABLE T (Id INTEGER PRIMARY KEY, Existing TEXT NOT NULL DEFAULT '');");

            // Calling this twice must not throw (a raw ALTER TABLE ADD COLUMN would fail the
            // second time with "duplicate column name" — that's exactly what this guards against).
            SchemaEvolution.EnsureColumnExists(conn, "T", "Existing", "TEXT NOT NULL DEFAULT ''");
            SchemaEvolution.EnsureColumnExists(conn, "T", "Existing", "TEXT NOT NULL DEFAULT ''");
        });

        suite.Add("A pre-existing row gets the new column's default value, satisfying NOT NULL", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();

            conn.ExecuteNonQuery("CREATE TABLE T (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);");
            using (var insert = conn.CreateCommand("INSERT INTO T (Id, Name) VALUES (1, 'pre-existing row');"))
                insert.ExecuteNonQuery();

            SchemaEvolution.EnsureColumnExists(conn, "T", "NewCol", "TEXT NOT NULL DEFAULT 'backfilled'");

            using var select = conn.CreateCommand("SELECT NewCol FROM T WHERE Id = 1;");
            using var reader = select.ExecuteReader();
            reader.Read();
            Assert.AreEqual("backfilled", reader.GetString(0));
        });

        suite.Add("SchemaMigration.Apply run twice against the same connection does not throw (full idempotency including column evolution)", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();

            SchemaMigration.Apply(conn);
            SchemaMigration.Apply(conn); // second run must be a safe no-op end to end
        });

        return suite;
    }
}
