using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class SmcRepository(SqliteConnectionFactory factory) : ISmcRepository
{
    public Task<long> InsertEventAsync(SmcStructureEvent evt, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO SmcStructureEvents (SymbolId, Timeframe, EventType, Direction, PriceLevel, DetectedAtUtc)
            VALUES (@SymbolId, @Timeframe, @EventType, @Direction, @PriceLevel, @DetectedAtUtc);
            """);
        cmd.BindInt64("@SymbolId", evt.SymbolId);
        cmd.BindText("@Timeframe", evt.Timeframe);
        cmd.BindText("@EventType", evt.EventType.ToString());
        cmd.BindText("@Direction", evt.Direction.ToString());
        cmd.BindDouble("@PriceLevel", evt.PriceLevel);
        cmd.BindDateTime("@DetectedAtUtc", evt.DetectedAtUtc);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<IReadOnlyList<SmcStructureEvent>> GetRecentEventsAsync(long symbolId, string timeframe, int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT SmcEventId, SymbolId, Timeframe, EventType, Direction, PriceLevel, DetectedAtUtc
            FROM SmcStructureEvents WHERE SymbolId = @SymbolId AND Timeframe = @Timeframe
            ORDER BY DetectedAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindText("@Timeframe", timeframe);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<SmcStructureEvent>();
        while (reader.Read())
        {
            result.Add(new SmcStructureEvent
            {
                SmcEventId = reader.GetInt64(0),
                SymbolId = reader.GetInt64(1),
                Timeframe = reader.GetString(2),
                EventType = Enum.Parse<SmcEventType>(reader.GetString(3)),
                Direction = Enum.Parse<Direction>(reader.GetString(4)),
                PriceLevel = reader.GetDouble(5),
                DetectedAtUtc = reader.GetDateTime(6),
            });
        }

        return (IReadOnlyList<SmcStructureEvent>)result;
    }, ct);

    public Task<long> InsertConfluenceSignalAsync(ConfluenceSignal signal, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO ConfluenceSignals (OiAnalyticsId, SmcEventId, PriceToleranceUsed, StrengthScore, DetectedAtUtc)
            VALUES (@OiAnalyticsId, @SmcEventId, @PriceToleranceUsed, @StrengthScore, @DetectedAtUtc);
            """);
        cmd.BindInt64("@OiAnalyticsId", signal.OiAnalyticsId);
        cmd.BindInt64("@SmcEventId", signal.SmcEventId);
        cmd.BindDouble("@PriceToleranceUsed", signal.PriceToleranceUsed);
        cmd.BindDouble("@StrengthScore", signal.StrengthScore);
        cmd.BindDateTime("@DetectedAtUtc", signal.DetectedAtUtc);
        return cmd.ExecuteInsertReturningRowId();
    }, ct);

    public Task<IReadOnlyList<ConfluenceSignal>> GetRecentConfluenceSignalsAsync(int count, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT ConfluenceId, OiAnalyticsId, SmcEventId, PriceToleranceUsed, StrengthScore, DetectedAtUtc
            FROM ConfluenceSignals ORDER BY DetectedAtUtc DESC LIMIT @Count;
            """);
        cmd.BindInt32("@Count", count);
        using var reader = cmd.ExecuteReader();

        var result = new List<ConfluenceSignal>();
        while (reader.Read())
        {
            result.Add(new ConfluenceSignal
            {
                ConfluenceId = reader.GetInt64(0),
                OiAnalyticsId = reader.GetInt64(1),
                SmcEventId = reader.GetInt64(2),
                PriceToleranceUsed = reader.GetDouble(3),
                StrengthScore = reader.GetDouble(4),
                DetectedAtUtc = reader.GetDateTime(5),
            });
        }

        return (IReadOnlyList<ConfluenceSignal>)result;
    }, ct);
}
