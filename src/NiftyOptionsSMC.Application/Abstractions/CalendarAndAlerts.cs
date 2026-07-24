using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Domain.ValueObjects;

namespace NiftyOptionsSMC.Application.Abstractions;

/// <summary>
/// Resolves the date-effective lot size for a symbol (§3.6). Never a literal in code —
/// the concrete implementation looks the value up from the LotSizes table for a specific
/// as-of date.
/// </summary>
public interface ILotSizeProvider
{
    Task<LotSize> GetEffectiveLotSizeAsync(long symbolId, DateOnly asOf, CancellationToken ct = default);
}

/// <summary>
/// Resolves the date-effective expiry weekday and next expiry date for a symbol + contract
/// tenor (§3.7), rolling back over holidays via IHolidayCalendar. Never hardcodes
/// "next Thursday"/"next Tuesday" anywhere.
/// </summary>
public interface IExpiryConventionResolver
{
    Task<DayOfWeek> GetExpiryWeekdayAsync(long symbolId, ContractType contractType, DateOnly asOf, CancellationToken ct = default);

    Task<DateOnly> ResolveNextExpiryAsync(long symbolId, ContractType contractType, DateOnly fromDate, CancellationToken ct = default);
}

/// <summary>
/// The FO-segment trading holiday calendar (§3.4), backed by TradingHolidays and refreshed
/// from NSE's live holiday-master endpoint via INseClient.
/// </summary>
public interface IHolidayCalendar
{
    Task<bool> IsTradingHolidayAsync(DateOnly date, string segment = "FO", CancellationToken ct = default);

    /// <summary>Re-pulls the holiday master from NSE and upserts TradingHolidays.</summary>
    Task RefreshAsync(CancellationToken ct = default);
}

/// <summary>
/// Self-explanatory payload for one alert firing (§9). Carries enough context to be
/// understood without opening the dashboard.
/// </summary>
public sealed record AlertPayload(
    string Symbol,
    SignalTier Tier,
    string Summary,
    IReadOnlyDictionary<string, string> Facts,
    DateTime FiredAtUtc);

/// <summary>
/// One of the three alert delivery channels (§9), all behind this shared interface so
/// adding a fourth channel is a registration change, not a call-site change.
/// </summary>
public interface IAlertChannel
{
    AlertChannel Channel { get; }

    Task SendAsync(AlertPayload payload, CancellationToken ct = default);
}
