using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NiftyOptionsSMC.Infrastructure.Persistence;

/// <summary>Tunables for <see cref="DataRetentionService"/>.</summary>
public sealed record DataRetentionOptions
{
    /// <summary>
    /// Defaults to <c>false</c> — deliberately opt-in, unlike <see cref="DatabaseBackupOptions"/>
    /// (which defaults to enabled, since taking a backup is unambiguously safe). Deleting
    /// historical option-chain data is a one-way door: a research use of this data months from
    /// now is exactly the kind of thing a silent, enabled-by-default deletion policy would
    /// quietly foreclose. An operator who wants bounded storage growth turns this on
    /// deliberately, having decided that trade-off for themselves.
    /// </summary>
    public bool Enabled { get; init; } = false;

    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Raw snapshot-level data (option chain strike rows, computed Greeks, OI analytics,
    /// and the snapshots themselves) older than this many days is deleted. The lightweight
    /// summary tables this platform's history-dependent features actually read —
    /// MarketBiasSnapshots (trend/accuracy), VpaSignals, and Alerts — are never touched by
    /// this service; they're self-contained (see MarketBiasSnapshotsMigration's remarks on
    /// why MarketBiasSnapshots specifically no longer depends on the raw data surviving) and
    /// small enough to keep indefinitely.
    /// </summary>
    public int RetentionDays { get; init; } = 90;

    public void Validate()
    {
        if (Interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(Interval), Interval, "Interval must be positive.");
        if (RetentionDays < 1)
            throw new ArgumentOutOfRangeException(nameof(RetentionDays), RetentionDays, "RetentionDays must be at least 1.");
    }
}

/// <summary>
/// Periodically deletes raw option-chain data (strike rows, Greeks, OI analytics, and the
/// snapshots themselves) older than <see cref="DataRetentionOptions.RetentionDays"/> — this
/// platform's only genuinely unbounded-growth tables, since a poll cycle every 60s across
/// multiple symbols accumulates rows indefinitely otherwise. Off by default; see
/// <see cref="DataRetentionOptions.Enabled"/>.
///
/// Deletes in strict child-before-parent order within one transaction, matching the schema's
/// foreign-key structure exactly (ComputedGreeks -> OptionChainStrikeRows via StrikeRowId;
/// OiAnalyticsSnapshots and OptionChainStrikeRows -> OptionChainSnapshots via SnapshotId) —
/// this works without any FK relaxation because, unlike MarketBiasSnapshots, nothing outside
/// this same delete transaction needs those old child/parent rows to keep existing.
/// </summary>
public sealed class DataRetentionService(
    SqliteConnectionFactory factory,
    DataRetentionOptions options,
    ILogger<DataRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        options.Validate();

        if (!options.Enabled)
        {
            logger.LogInformation("Data retention service disabled via configuration (DataRetention:Enabled=false, the default).");
            return;
        }

        logger.LogInformation(
            "Data retention service starting. Interval: {IntervalHours}h, retaining raw snapshot data for {RetentionDays} days.",
            options.Interval.TotalHours, options.RetentionDays);

        using var timer = new PeriodicTimer(options.Interval);

        do
        {
            try
            {
                RunRetentionCycle();
            }
            catch (Exception ex)
            {
                // A failed retention cycle must never take down the service -- log it and try
                // again next interval. Unbounded growth is a slow, monitorable problem; a
                // crashed retention service silently means it never runs again is worse.
                logger.LogError(ex, "Data retention cycle failed; will retry next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private void RunRetentionCycle()
    {
        var cutoffUtc = DateTime.UtcNow.AddDays(-options.RetentionDays);

        using var conn = factory.Open();
        using var tx = conn.BeginTransaction();

        int greeksDeleted;
        using (var cmd = conn.CreateCommand("""
            DELETE FROM ComputedGreeks WHERE StrikeRowId IN (
                SELECT StrikeRowId FROM OptionChainStrikeRows WHERE SnapshotId IN (
                    SELECT SnapshotId FROM OptionChainSnapshots WHERE CapturedAtUtc < @CutoffUtc
                )
            );
            """))
        {
            cmd.BindDateTime("@CutoffUtc", cutoffUtc);
            greeksDeleted = cmd.ExecuteNonQuery();
        }

        int oiAnalyticsDeleted;
        using (var cmd = conn.CreateCommand("""
            DELETE FROM OiAnalyticsSnapshots WHERE SnapshotId IN (
                SELECT SnapshotId FROM OptionChainSnapshots WHERE CapturedAtUtc < @CutoffUtc
            );
            """))
        {
            cmd.BindDateTime("@CutoffUtc", cutoffUtc);
            oiAnalyticsDeleted = cmd.ExecuteNonQuery();
        }

        int strikeRowsDeleted;
        using (var cmd = conn.CreateCommand("""
            DELETE FROM OptionChainStrikeRows WHERE SnapshotId IN (
                SELECT SnapshotId FROM OptionChainSnapshots WHERE CapturedAtUtc < @CutoffUtc
            );
            """))
        {
            cmd.BindDateTime("@CutoffUtc", cutoffUtc);
            strikeRowsDeleted = cmd.ExecuteNonQuery();
        }

        int snapshotsDeleted;
        using (var cmd = conn.CreateCommand("DELETE FROM OptionChainSnapshots WHERE CapturedAtUtc < @CutoffUtc;"))
        {
            cmd.BindDateTime("@CutoffUtc", cutoffUtc);
            snapshotsDeleted = cmd.ExecuteNonQuery();
        }

        tx.Commit();

        logger.LogInformation(
            "Data retention cycle complete (cutoff {CutoffUtc}): {Snapshots} snapshots, {StrikeRows} strike rows, {Greeks} Greeks, {OiAnalytics} OI analytics rows deleted. MarketBiasSnapshots/VpaSignals/Alerts were not touched.",
            cutoffUtc, snapshotsDeleted, strikeRowsDeleted, greeksDeleted, oiAnalyticsDeleted);
    }
}
