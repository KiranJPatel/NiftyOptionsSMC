using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class VpaSignalRepository(SqliteConnectionFactory factory) : IVpaSignalRepository
{
    public Task<long> InsertAsync(VpaSignal signal, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO VpaSignals
                (SymbolId, SignalType, Direction, Rationale, BarTimestamp, OpenPrice, HighPrice, LowPrice, ClosePrice, Volume, DetectedAtUtc)
            VALUES
                (@SymbolId, @SignalType, @Direction, @Rationale, @BarTimestamp, @OpenPrice, @HighPrice, @LowPrice, @ClosePrice, @Volume, @DetectedAtUtc);
            """);
        cmd.BindInt64("@SymbolId", signal.SymbolId);
        cmd.BindText("@SignalType", signal.SignalType.ToString());
        cmd.BindText("@Direction", signal.Direction?.ToString());
        cmd.BindText("@Rationale", signal.Rationale);
        cmd.BindDateTime("@BarTimestamp", signal.BarTimestamp);
        cmd.BindDouble("@OpenPrice", signal.Open);
        cmd.BindDouble("@HighPrice", signal.High);
        cmd.BindDouble("@LowPrice", signal.Low);
        cmd.BindDouble("@ClosePrice", signal.Close);
        cmd.BindInt64("@Volume", signal.Volume);
        cmd.BindDateTime("@DetectedAtUtc", signal.DetectedAtUtc);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<VpaSignal?> GetLatestAsync(long symbolId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT VpaSignalId, SymbolId, SignalType, Direction, Rationale, BarTimestamp, OpenPrice, HighPrice, LowPrice, ClosePrice, Volume, DetectedAtUtc
            FROM VpaSignals WHERE SymbolId = @SymbolId ORDER BY DetectedAtUtc DESC LIMIT 1;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }, ct);

    public Task<IReadOnlyList<VpaSignal>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT VpaSignalId, SymbolId, SignalType, Direction, Rationale, BarTimestamp, OpenPrice, HighPrice, LowPrice, ClosePrice, Volume, DetectedAtUtc
            FROM VpaSignals WHERE SymbolId = @SymbolId ORDER BY DetectedAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<VpaSignal>();
        while (reader.Read())
            result.Add(Map(reader));

        return (IReadOnlyList<VpaSignal>)result;
    }, ct);

    private static VpaSignal Map(Sqlite.SqliteDataReader reader) => new()
    {
        VpaSignalId = reader.GetInt64(0),
        SymbolId = reader.GetInt64(1),
        SignalType = Enum.Parse<VpaSignalType>(reader.GetString(2)),
        Direction = reader.GetNullableString(3) is { } d ? Enum.Parse<Direction>(d) : null,
        Rationale = reader.GetString(4),
        BarTimestamp = reader.GetDateTime(5),
        Open = reader.GetDouble(6),
        High = reader.GetDouble(7),
        Low = reader.GetDouble(8),
        Close = reader.GetDouble(9),
        Volume = reader.GetInt64(10),
        DetectedAtUtc = reader.GetDateTime(11),
    };
}
