using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Domain.ValueObjects;

namespace NiftyOptionsSMC.Infrastructure.Persistence.Repositories;

public sealed class ReferenceDataRepository(SqliteConnectionFactory factory) : IReferenceDataRepository
{
    public Task<IReadOnlyList<Symbol>> GetActiveSymbolsAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("SELECT SymbolId, Code, SymbolType, IsActive FROM Symbols WHERE IsActive = 1 ORDER BY Code;");
        using var reader = cmd.ExecuteReader();

        var result = new List<Symbol>();
        while (reader.Read())
            result.Add(MapSymbol(reader));

        return (IReadOnlyList<Symbol>)result;
    }, ct);

    public Task<Symbol?> GetSymbolByCodeAsync(string code, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("SELECT SymbolId, Code, SymbolType, IsActive FROM Symbols WHERE Code = @Code;");
        cmd.BindText("@Code", code);
        using var reader = cmd.ExecuteReader();

        return reader.Read() ? MapSymbol(reader) : null;
    }, ct);

    public Task<long> UpsertSymbolAsync(Symbol symbol, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO Symbols (Code, SymbolType, IsActive) VALUES (@Code, @SymbolType, @IsActive)
            ON CONFLICT(Code) DO UPDATE SET SymbolType = excluded.SymbolType, IsActive = excluded.IsActive;
            """);
        cmd.BindText("@Code", symbol.Code);
        cmd.BindText("@SymbolType", symbol.SymbolType.ToString());
        cmd.BindBool("@IsActive", symbol.IsActive);
        cmd.ExecuteNonQuery();

        using var lookup = conn.CreateCommand("SELECT SymbolId FROM Symbols WHERE Code = @Code;");
        lookup.BindText("@Code", symbol.Code);
        using var reader = lookup.ExecuteReader();
        reader.Read();
        return reader.GetInt64(0);
    }, ct);

    public Task<IReadOnlyList<LotSize>> GetLotSizeHistoryAsync(long symbolId, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT LotSizeId, SymbolId, LotSizeValue, EffectiveFrom, EffectiveTo, SourceCircular
            FROM LotSizes WHERE SymbolId = @SymbolId ORDER BY EffectiveFrom;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        using var reader = cmd.ExecuteReader();

        var result = new List<LotSize>();
        while (reader.Read())
        {
            result.Add(new LotSize(
                reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2),
                reader.GetDateOnly(3), reader.GetNullableDateOnly(4), reader.GetNullableString(5)));
        }

        return (IReadOnlyList<LotSize>)result;
    }, ct);

    public Task InsertLotSizeAsync(LotSize lotSize, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO LotSizes (SymbolId, LotSizeValue, EffectiveFrom, EffectiveTo, SourceCircular)
            VALUES (@SymbolId, @LotSizeValue, @EffectiveFrom, @EffectiveTo, @SourceCircular);
            """);
        cmd.BindInt64("@SymbolId", lotSize.SymbolId);
        cmd.BindInt32("@LotSizeValue", lotSize.LotSizeValue);
        cmd.BindDateOnly("@EffectiveFrom", lotSize.EffectiveFrom);
        cmd.BindDateOnly("@EffectiveTo", lotSize.EffectiveTo);
        cmd.BindText("@SourceCircular", lotSize.SourceCircular);
        cmd.ExecuteNonQuery();
    }, ct);

    public Task<IReadOnlyList<ExpiryConvention>> GetExpiryConventionHistoryAsync(long symbolId, ContractType contractType, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            SELECT ExpiryConventionId, SymbolId, ContractType, ExpiryWeekday, EffectiveFrom, EffectiveTo, SourceCircular
            FROM ExpiryConventions WHERE SymbolId = @SymbolId AND ContractType = @ContractType ORDER BY EffectiveFrom;
            """);
        cmd.BindInt64("@SymbolId", symbolId);
        cmd.BindText("@ContractType", contractType.ToString());
        using var reader = cmd.ExecuteReader();

        var result = new List<ExpiryConvention>();
        while (reader.Read())
        {
            result.Add(new ExpiryConvention(
                reader.GetInt64(0), reader.GetInt64(1), Enum.Parse<ContractType>(reader.GetString(2)),
                (DayOfWeek)reader.GetInt32(3), reader.GetDateOnly(4), reader.GetNullableDateOnly(5), reader.GetNullableString(6)));
        }

        return (IReadOnlyList<ExpiryConvention>)result;
    }, ct);

    public Task InsertExpiryConventionAsync(ExpiryConvention convention, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("""
            INSERT INTO ExpiryConventions (SymbolId, ContractType, ExpiryWeekday, EffectiveFrom, EffectiveTo, SourceCircular)
            VALUES (@SymbolId, @ContractType, @ExpiryWeekday, @EffectiveFrom, @EffectiveTo, @SourceCircular);
            """);
        cmd.BindInt64("@SymbolId", convention.SymbolId);
        cmd.BindText("@ContractType", convention.ContractType.ToString());
        cmd.BindInt32("@ExpiryWeekday", (int)convention.ExpiryWeekday);
        cmd.BindDateOnly("@EffectiveFrom", convention.EffectiveFrom);
        cmd.BindDateOnly("@EffectiveTo", convention.EffectiveTo);
        cmd.BindText("@SourceCircular", convention.SourceCircular);
        cmd.ExecuteNonQuery();
    }, ct);

    public Task<bool> IsHolidayAsync(DateOnly date, string segment, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var cmd = conn.CreateCommand("SELECT COUNT(*) FROM TradingHolidays WHERE HolidayDate = @Date AND Segment = @Segment;");
        cmd.BindDateOnly("@Date", date);
        cmd.BindText("@Segment", segment);
        using var reader = cmd.ExecuteReader();
        reader.Read();
        return reader.GetInt64(0) > 0;
    }, ct);

    public Task ReplaceHolidaysAsync(string segment, IReadOnlyList<TradingHoliday> holidays, CancellationToken ct = default) => Task.Run(() =>
    {
        using var conn = factory.Open();
        using var tx = conn.BeginTransaction();

        using (var delete = conn.CreateCommand("DELETE FROM TradingHolidays WHERE Segment = @Segment;"))
        {
            delete.BindText("@Segment", segment);
            delete.ExecuteNonQuery();
        }

        using (var insert = conn.CreateCommand("""
            INSERT INTO TradingHolidays (HolidayDate, Segment, Description) VALUES (@Date, @Segment, @Description)
            ON CONFLICT(HolidayDate, Segment) DO UPDATE SET Description = excluded.Description;
            """))
        {
            foreach (var holiday in holidays)
            {
                insert.BindDateOnly("@Date", holiday.HolidayDate);
                insert.BindText("@Segment", segment);
                insert.BindText("@Description", holiday.Description);
                insert.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }, ct);

    private static Symbol MapSymbol(Sqlite.SqliteDataReader reader) => new()
    {
        SymbolId = reader.GetInt64(0),
        Code = reader.GetString(1),
        SymbolType = Enum.Parse<SymbolType>(reader.GetString(2)),
        IsActive = reader.GetBoolean(3),
    };
}
