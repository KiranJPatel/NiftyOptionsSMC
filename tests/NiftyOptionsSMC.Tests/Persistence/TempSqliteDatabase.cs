using NiftyOptionsSMC.Infrastructure.Persistence;
using NiftyOptionsSMC.Infrastructure.Persistence.Migrations;

namespace NiftyOptionsSMC.Tests.Persistence;

/// <summary>
/// A fresh, migrated SQLite database in the OS temp directory, unique per instance so
/// parallel/sequential tests never see each other's data. Deletes the main file plus any
/// WAL-mode sidecar files (-wal, -shm) on dispose.
/// </summary>
public sealed class TempSqliteDatabase : IDisposable
{
    public string Path { get; }
    public SqliteConnectionFactory Factory { get; }

    public TempSqliteDatabase()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"niftyoptionssmc-test-{Guid.NewGuid():N}.db");
        Factory = new SqliteConnectionFactory(new SqlitePersistenceOptions { DatabasePath = Path });

        using var conn = Factory.Open();
        SchemaMigration.Apply(conn);
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var file = Path + suffix;
            if (File.Exists(file))
            {
                try { File.Delete(file); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
