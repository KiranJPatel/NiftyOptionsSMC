using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Persistence.Sqlite;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class OptionChainRepository(SqliteConnectionFactory factory) : IOptionChainRepository
{
    private const string SnapshotColumns = "SnapshotId, SymbolId, ExpiryDate, CapturedAtUtc, UnderlyingValue, NseReportedTimestamp";

    public Task<long> InsertSnapshotAsync(OptionChainSnapshot snapshot, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var tx = conn.BeginTransaction();

        long snapshotId;
        using (var cmd = conn.CreateCommand("""
            INSERT INTO OptionChainSnapshots (SymbolId, ExpiryDate, CapturedAtUtc, UnderlyingValue, NseReportedTimestamp)
            VALUES (@SymbolId, @ExpiryDate, @CapturedAtUtc, @UnderlyingValue, @NseReportedTimestamp);
            """))
        {
            cmd.BindInt64("@SymbolId", snapshot.SymbolId);
            cmd.BindDateOnly("@ExpiryDate", snapshot.ExpiryDate);
            cmd.BindDateTime("@CapturedAtUtc", snapshot.CapturedAtUtc);
            cmd.BindDouble("@UnderlyingValue", snapshot.UnderlyingValue);
            cmd.BindText("@NseReportedTimestamp", snapshot.NseReportedTimestamp);
            snapshotId = cmd.ExecuteInsertReturningRowId();
        }

        using (var rowCmd = conn.CreateCommand("""
            INSERT INTO OptionChainStrikeRows
                (SnapshotId, StrikePrice, OptionType, OpenInterest, ChangeInOpenInterest, LastPrice,
                 ImpliedVolatility, TotalTradedVolume, BidPrice, BidQty, AskPrice, AskQty)
            VALUES
                (@SnapshotId, @StrikePrice, @OptionType, @OpenInterest, @ChangeInOpenInterest, @LastPrice,
                 @ImpliedVolatility, @TotalTradedVolume, @BidPrice, @BidQty, @AskPrice, @AskQty);
            """))
        {
            foreach (var row in snapshot.StrikeRows)
            {
                rowCmd.BindInt64("@SnapshotId", snapshotId);
                rowCmd.BindDouble("@StrikePrice", row.StrikePrice);
                rowCmd.BindText("@OptionType", row.OptionType.ToString());
                rowCmd.BindInt64("@OpenInterest", row.OpenInterest);
                rowCmd.BindInt64("@ChangeInOpenInterest", row.ChangeInOpenInterest);
                rowCmd.BindDouble("@LastPrice", row.LastPrice);
                rowCmd.BindDouble("@ImpliedVolatility", row.ImpliedVolatility);
                rowCmd.BindInt64("@TotalTradedVolume", row.TotalTradedVolume);
                rowCmd.BindDouble("@BidPrice", row.BidPrice);
                rowCmd.BindInt64("@BidQty", row.BidQty);
                rowCmd.BindDouble("@AskPrice", row.AskPrice);
                rowCmd.BindInt64("@AskQty", row.AskQty);
                rowCmd.ExecuteNonQuery();
            }
        }

        tx.Commit();
        return snapshotId;
    }, ct);

    public Task<OptionChainSnapshot?> GetByIdAsync(long snapshotId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();

        OptionChainSnapshot snapshot;
        using (var cmd = conn.CreateCommand($"SELECT {SnapshotColumns} FROM OptionChainSnapshots WHERE SnapshotId = @SnapshotId;"))
        {
            cmd.BindInt64("@SnapshotId", snapshotId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return null;

            snapshot = MapSnapshot(reader);
        }

        snapshot.StrikeRows.AddRange(LoadStrikeRows(conn, snapshotId));
        return snapshot;
    }, ct);

    public Task<OptionChainSnapshot?> GetLatestSnapshotAsync(long symbolId, DateOnly expiryDate, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();

        OptionChainSnapshot snapshot;
        using (var cmd = conn.CreateCommand($"""
            SELECT {SnapshotColumns}
            FROM OptionChainSnapshots
            WHERE SymbolId = @SymbolId AND ExpiryDate = @ExpiryDate
            ORDER BY CapturedAtUtc DESC LIMIT 1;
            """))
        {
            cmd.BindInt64("@SymbolId", symbolId);
            cmd.BindDateOnly("@ExpiryDate", expiryDate);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                return null;

            snapshot = MapSnapshot(reader);
        }

        snapshot.StrikeRows.AddRange(LoadStrikeRows(conn, snapshot.SnapshotId));
        return snapshot;
    }, ct);

    public Task<IReadOnlyList<OptionChainSnapshot>> GetRecentSnapshotsAsync(long symbolId, DateOnly expiryDate, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();

        var snapshots = new List<OptionChainSnapshot>();
        using (var cmd = conn.CreateCommand($"""
            SELECT {SnapshotColumns}
            FROM OptionChainSnapshots
            WHERE SymbolId = @SymbolId AND ExpiryDate = @ExpiryDate
            ORDER BY CapturedAtUtc DESC LIMIT @Count;
            """))
        {
            cmd.BindInt64("@SymbolId", symbolId);
            cmd.BindDateOnly("@ExpiryDate", expiryDate);
            cmd.BindInt32("@Count", count);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                snapshots.Add(MapSnapshot(reader));
        }

        foreach (var snapshot in snapshots)
            snapshot.StrikeRows.AddRange(LoadStrikeRows(conn, snapshot.SnapshotId));

        return (IReadOnlyList<OptionChainSnapshot>)snapshots;
    }, ct);

    public Task<IReadOnlyList<OptionChainSnapshot>> GetRecentSnapshotsBySymbolAsync(long symbolId, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();

        var snapshots = new List<OptionChainSnapshot>();
        using (var cmd = conn.CreateCommand($"""
            SELECT {SnapshotColumns}
            FROM OptionChainSnapshots
            WHERE SymbolId = @SymbolId
            ORDER BY CapturedAtUtc DESC LIMIT @Count;
            """))
        {
            cmd.BindInt64("@SymbolId", symbolId);
            cmd.BindInt32("@Count", count);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                snapshots.Add(MapSnapshot(reader));
        }

        foreach (var snapshot in snapshots)
            snapshot.StrikeRows.AddRange(LoadStrikeRows(conn, snapshot.SnapshotId));

        return (IReadOnlyList<OptionChainSnapshot>)snapshots;
    }, ct);

    private static OptionChainSnapshot MapSnapshot(SqliteDataReader reader) => new()
    {
        SnapshotId = reader.GetInt64(0),
        SymbolId = reader.GetInt64(1),
        ExpiryDate = reader.GetDateOnly(2),
        CapturedAtUtc = reader.GetDateTime(3),
        UnderlyingValue = reader.GetDouble(4),
        NseReportedTimestamp = reader.GetString(5),
    };

    private static List<OptionChainStrikeRow> LoadStrikeRows(SqliteConnection conn, long snapshotId)
    {
        using var cmd = conn.CreateCommand("""
            SELECT StrikeRowId, SnapshotId, StrikePrice, OptionType, OpenInterest, ChangeInOpenInterest,
                   LastPrice, ImpliedVolatility, TotalTradedVolume, BidPrice, BidQty, AskPrice, AskQty
            FROM OptionChainStrikeRows WHERE SnapshotId = @SnapshotId ORDER BY StrikePrice, OptionType;
            """);
        cmd.BindInt64("@SnapshotId", snapshotId);
        using var reader = cmd.ExecuteReader();

        var rows = new List<OptionChainStrikeRow>();
        while (reader.Read())
        {
            rows.Add(new OptionChainStrikeRow
            {
                StrikeRowId = reader.GetInt64(0),
                SnapshotId = reader.GetInt64(1),
                StrikePrice = reader.GetDouble(2),
                OptionType = Enum.Parse<OptionType>(reader.GetString(3)),
                OpenInterest = reader.GetInt64(4),
                ChangeInOpenInterest = reader.GetInt64(5),
                LastPrice = reader.GetDouble(6),
                ImpliedVolatility = reader.GetNullableDouble(7),
                TotalTradedVolume = reader.GetInt64(8),
                BidPrice = reader.GetNullableDouble(9),
                BidQty = reader.GetNullableInt64(10),
                AskPrice = reader.GetNullableDouble(11),
                AskQty = reader.GetNullableInt64(12),
            });
        }

        return rows;
    }
}
