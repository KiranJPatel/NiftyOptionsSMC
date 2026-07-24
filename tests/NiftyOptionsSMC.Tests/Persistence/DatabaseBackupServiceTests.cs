using Microsoft.Extensions.Logging.Abstractions;
using NiftyOptionsSMC.Infrastructure.Persistence;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class DatabaseBackupServiceTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: DatabaseBackupService");

        suite.Add("Creates at least one backup file via VACUUM INTO", () =>
        {
            using var db = new TempSqliteDatabase();
            string backupDir = Path.Combine(Path.GetTempPath(), $"backups-{Guid.NewGuid():N}");
            try
            {
                var options = new DatabaseBackupOptions { Enabled = true, Interval = TimeSpan.FromMilliseconds(50), BackupDirectory = backupDir, RetainCount = 10 };
                var service = new DatabaseBackupService(db.Factory, options, NullLogger<DatabaseBackupService>.Instance);

                service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                Thread.Sleep(300);
                service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

                var files = Directory.Exists(backupDir) ? Directory.GetFiles(backupDir, "niftyoptionssmc-*.db") : [];
                Assert.IsTrue(files.Length >= 1, $"expected at least one backup file, found {files.Length}");
            }
            finally
            {
                if (Directory.Exists(backupDir))
                    Directory.Delete(backupDir, recursive: true);
            }
        });

        suite.Add("Prunes backups beyond RetainCount", () =>
        {
            using var db = new TempSqliteDatabase();
            string backupDir = Path.Combine(Path.GetTempPath(), $"backups-{Guid.NewGuid():N}");
            try
            {
                var options = new DatabaseBackupOptions { Enabled = true, Interval = TimeSpan.FromMilliseconds(50), BackupDirectory = backupDir, RetainCount = 2 };
                var service = new DatabaseBackupService(db.Factory, options, NullLogger<DatabaseBackupService>.Instance);

                service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                Thread.Sleep(650); // several ticks at 50ms, well beyond RetainCount=2
                service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

                var files = Directory.GetFiles(backupDir, "niftyoptionssmc-*.db");
                Assert.IsTrue(files.Length <= 2, $"expected at most 2 retained backups, found {files.Length}");
            }
            finally
            {
                if (Directory.Exists(backupDir))
                    Directory.Delete(backupDir, recursive: true);
            }
        });

        suite.Add("Enabled=false creates no backup directory or files", () =>
        {
            using var db = new TempSqliteDatabase();
            string backupDir = Path.Combine(Path.GetTempPath(), $"backups-{Guid.NewGuid():N}");
            try
            {
                var options = new DatabaseBackupOptions { Enabled = false, Interval = TimeSpan.FromMilliseconds(50), BackupDirectory = backupDir };
                var service = new DatabaseBackupService(db.Factory, options, NullLogger<DatabaseBackupService>.Instance);

                service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                Thread.Sleep(200);
                service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

                Assert.IsFalse(Directory.Exists(backupDir), "a disabled service must not even create the backup directory");
            }
            finally
            {
                if (Directory.Exists(backupDir))
                    Directory.Delete(backupDir, recursive: true);
            }
        });

        suite.Add("Negative RetainCount throws on validation", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseBackupOptions { RetainCount = 0 }.Validate());
        });

        return suite;
    }
}
