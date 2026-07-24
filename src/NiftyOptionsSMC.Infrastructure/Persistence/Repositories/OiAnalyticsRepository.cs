using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class OiAnalyticsRepository(SqliteConnectionFactory factory) : IOiAnalyticsRepository
{
    public Task<long> InsertAsync(OiAnalyticsSnapshot analytics, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO OiAnalyticsSnapshots
                (SnapshotId, Pcr, MaxPainStrike, OiUpperBoundaryStrike, OiUpperBoundaryOi,
                 OiLowerBoundaryStrike, OiLowerBoundaryOi, CallExits, PutExits, CallItm, PutItm)
            VALUES
                (@SnapshotId, @Pcr, @MaxPainStrike, @OiUpperBoundaryStrike, @OiUpperBoundaryOi,
                 @OiLowerBoundaryStrike, @OiLowerBoundaryOi, @CallExits, @PutExits, @CallItm, @PutItm);
            """);
        cmd.BindInt64("@SnapshotId", analytics.SnapshotId);
        cmd.BindDouble("@Pcr", analytics.Pcr);
        cmd.BindDouble("@MaxPainStrike", analytics.MaxPainStrike);
        cmd.BindDouble("@OiUpperBoundaryStrike", analytics.OiUpperBoundaryStrike);
        cmd.BindInt64("@OiUpperBoundaryOi", analytics.OiUpperBoundaryOi);
        cmd.BindDouble("@OiLowerBoundaryStrike", analytics.OiLowerBoundaryStrike);
        cmd.BindInt64("@OiLowerBoundaryOi", analytics.OiLowerBoundaryOi);
        cmd.BindBool("@CallExits", analytics.CallExits);
        cmd.BindBool("@PutExits", analytics.PutExits);
        cmd.BindBool("@CallItm", analytics.CallItm);
        cmd.BindBool("@PutItm", analytics.PutItm);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<OiAnalyticsSnapshot?> GetForSnapshotAsync(long snapshotId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT OiAnalyticsId, SnapshotId, Pcr, MaxPainStrike, OiUpperBoundaryStrike, OiUpperBoundaryOi,
                   OiLowerBoundaryStrike, OiLowerBoundaryOi, CallExits, PutExits, CallItm, PutItm
            FROM OiAnalyticsSnapshots WHERE SnapshotId = @SnapshotId;
            """);
        cmd.BindInt64("@SnapshotId", snapshotId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }, ct);

    public Task<IReadOnlyList<OiAnalyticsSnapshot>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT a.OiAnalyticsId, a.SnapshotId, a.Pcr, a.MaxPainStrike, a.OiUpperBoundaryStrike, a.OiUpperBoundaryOi,
                   a.OiLowerBoundaryStrike, a.OiLowerBoundaryOi, a.CallExits, a.PutExits, a.CallItm, a.PutItm
            FROM OiAnalyticsSnapshots a
            JOIN OptionChainSnapshots s ON s.SnapshotId = a.SnapshotId
            WHERE s.SymbolId = @SymbolId
            ORDER BY s.CapturedAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<OiAnalyticsSnapshot>();
        while (reader.Read())
            result.Add(Map(reader));

        return (IReadOnlyList<OiAnalyticsSnapshot>)result;
    }, ct);

    private static OiAnalyticsSnapshot Map(Sqlite.SqliteDataReader reader) => new()
    {
        OiAnalyticsId = reader.GetInt64(0),
        SnapshotId = reader.GetInt64(1),
        Pcr = reader.GetDouble(2),
        MaxPainStrike = reader.GetDouble(3),
        OiUpperBoundaryStrike = reader.GetDouble(4),
        OiUpperBoundaryOi = reader.GetInt64(5),
        OiLowerBoundaryStrike = reader.GetDouble(6),
        OiLowerBoundaryOi = reader.GetInt64(7),
        CallExits = reader.GetBoolean(8),
        PutExits = reader.GetBoolean(9),
        CallItm = reader.GetBoolean(10),
        PutItm = reader.GetBoolean(11),
    };
}
