using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class MarketBiasRepository(SqliteConnectionFactory factory) : IMarketBiasRepository
{
    private const string Columns = "BiasSnapshotId, SymbolId, SnapshotId, Direction, Score, Confidence, Spot, FactorsJson, CreatedAtUtc";

    public Task<long> InsertAsync(MarketBiasSnapshot snapshot, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO MarketBiasSnapshots (SymbolId, SnapshotId, Direction, Score, Confidence, Spot, FactorsJson, CreatedAtUtc)
            VALUES (@SymbolId, @SnapshotId, @Direction, @Score, @Confidence, @Spot, @FactorsJson, @CreatedAtUtc);
            """);
        cmd.BindInt64("@SymbolId", snapshot.SymbolId);
        cmd.BindInt64("@SnapshotId", snapshot.SnapshotId);
        cmd.BindText("@Direction", snapshot.Direction);
        cmd.BindDouble("@Score", snapshot.Score);
        cmd.BindDouble("@Confidence", snapshot.Confidence);
        cmd.BindDouble("@Spot", snapshot.Spot);
        cmd.BindText("@FactorsJson", snapshot.FactorsJson);
        cmd.BindDateTime("@CreatedAtUtc", snapshot.CreatedAtUtc);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<MarketBiasSnapshot?> GetLatestAsync(long symbolId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand($"""
            SELECT {Columns}
            FROM MarketBiasSnapshots WHERE SymbolId = @SymbolId ORDER BY CreatedAtUtc DESC LIMIT 1;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }, ct);

    public Task<IReadOnlyList<MarketBiasSnapshot>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand($"""
            SELECT {Columns}
            FROM MarketBiasSnapshots WHERE SymbolId = @SymbolId ORDER BY CreatedAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<MarketBiasSnapshot>();
        while (reader.Read())
            result.Add(Map(reader));

        return (IReadOnlyList<MarketBiasSnapshot>)result;
    }, ct);

    public Task<IReadOnlyList<BiasSpotPoint>> GetRecentWithSpotAsync(long symbolId, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        // A plain SELECT against MarketBiasSnapshots' own denormalized Spot column, not a
        // JOIN against OptionChainSnapshots -- deliberately decoupled from the raw table's
        // retention lifecycle (see MarketBiasSnapshotsMigration's remarks). This continues to
        // return correct history even for readings whose original OptionChainSnapshots row
        // has since been pruned by DataRetentionService.
        using var cmd = conn.CreateCommand("""
            SELECT CreatedAtUtc, Direction, Spot
            FROM MarketBiasSnapshots
            WHERE SymbolId = @SymbolId
            ORDER BY CreatedAtUtc DESC
            LIMIT @Count;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<BiasSpotPoint>();
        while (reader.Read())
            result.Add(new BiasSpotPoint(reader.GetDateTime(0), reader.GetString(1), reader.GetDouble(2)));

        // Reader returns newest-first (matches every other GetRecentXAsync in this codebase's
        // convention); SignalAccuracyCalculator needs oldest-first to walk forward in time, so
        // reverse here rather than push that ordering requirement onto every caller.
        result.Reverse();
        return (IReadOnlyList<BiasSpotPoint>)result;
    }, ct);

    private static MarketBiasSnapshot Map(Sqlite.SqliteDataReader reader) => new()
    {
        BiasSnapshotId = reader.GetInt64(0),
        SymbolId = reader.GetInt64(1),
        SnapshotId = reader.GetInt64(2),
        Direction = reader.GetString(3),
        Score = reader.GetDouble(4),
        Confidence = reader.GetDouble(5),
        Spot = reader.GetDouble(6),
        FactorsJson = reader.GetString(7),
        CreatedAtUtc = reader.GetDateTime(8),
    };
}
