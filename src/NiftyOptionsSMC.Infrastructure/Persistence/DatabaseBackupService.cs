using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NiftyOptionsSMC.Infrastructure.Persistence;

/// <summary>Tunables for <see cref="DatabaseBackupService"/>.</summary>
public sealed record DatabaseBackupOptions
{
    public bool Enabled { get; init; } = true;

    /// <summary>How often to take a backup. Every 24h by default — "nightly", in spirit, without
    /// needing a cron-style time-of-day scheduler for a single-file SQLite deployment.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(24);

    public string BackupDirectory { get; init; } = "data/backups";

    /// <summary>How many backups to keep — older ones are pruned after each successful new backup.</summary>
    public int RetainCount { get; init; } = 7;

    public void Validate()
    {
        if (Interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(Interval), Interval, "Interval must be positive.");
        if (string.IsNullOrWhiteSpace(BackupDirectory))
            throw new ArgumentException("BackupDirectory cannot be empty.", nameof(BackupDirectory));
        if (RetainCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(RetainCount), RetainCount, "RetainCount must be positive.");
    }
}

/// <summary>
/// Periodically writes a compacted, consistent point-in-time copy of the database via
/// SQLite's <c>VACUUM INTO</c> — unlike a plain <c>VACUUM</c> (which rewrites the live file
/// in place), <c>VACUUM INTO</c> writes to a *new* file and only needs a read lock on the
/// source, so it runs safely alongside the polling Worker's writes without blocking them.
/// Prunes down to <see cref="DatabaseBackupOptions.RetainCount"/> after every successful run.
/// </summary>
public sealed class DatabaseBackupService(
    SqliteConnectionFactory factory,
    DatabaseBackupOptions options,
    ILogger<DatabaseBackupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        options.Validate();

        if (!options.Enabled)
        {
            logger.LogInformation("Database backup service disabled via configuration.");
            return;
        }

        Directory.CreateDirectory(options.BackupDirectory);
        logger.LogInformation(
            "Database backup service starting. Interval: {IntervalHours}h, retaining last {RetainCount} backups in {Directory}.",
            options.Interval.TotalHours, options.RetainCount, options.BackupDirectory);

        using var timer = new PeriodicTimer(options.Interval);

        do
        {
            try
            {
                RunBackupCycle();
            }
            catch (Exception ex)
            {
                // A failed backup cycle is never allowed to take down the service — log it
                // and try again next interval. A missed backup is recoverable; a crashed
                // backup service silently means *no* backups ever again is not.
                logger.LogError(ex, "Database backup cycle failed; will retry next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private void RunBackupCycle()
    {
        string fileName = $"niftyoptionssmc-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.db";
        string path = Path.Combine(options.BackupDirectory, fileName);

        using (var conn = factory.Open())
        using (var cmd = conn.CreateCommand("VACUUM INTO @Path;"))
        {
            cmd.BindText("@Path", path);
            cmd.ExecuteNonQuery();
        }

        var size = new FileInfo(path).Length;
        logger.LogInformation("Database backup written: {Path} ({SizeKb} KB).", path, size / 1024);

        PruneOldBackups();
    }

    private void PruneOldBackups()
    {
        var files = new DirectoryInfo(options.BackupDirectory)
            .GetFiles("niftyoptionssmc-*.db")
            .OrderByDescending(f => f.CreationTimeUtc)
            .ToList();

        foreach (var stale in files.Skip(options.RetainCount))
        {
            try
            {
                stale.Delete();
                logger.LogInformation("Pruned old backup {File} (beyond retain count of {RetainCount}).", stale.Name, options.RetainCount);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to prune old backup {File}; will retry after the next backup.", stale.Name);
            }
        }
    }
}
