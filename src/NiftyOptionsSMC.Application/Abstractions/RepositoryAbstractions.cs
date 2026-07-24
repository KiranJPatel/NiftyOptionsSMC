using NiftyOptionsSMC.Domain.Entities;

namespace NiftyOptionsSMC.Application.Abstractions;

/// <summary>
/// Reads config-driven thresholds from the SignalDefinitions table — the anti-hardcoding
/// table (§6, §13). Anything that would otherwise be a magic number (polling interval,
/// confluence price tolerance, ITM ratio threshold, ...) is read through here.
///
/// The Get* methods throw when a key is missing or malformed — appropriate at call sites
/// that treat the setting as mandatory. The Try* methods return null instead — appropriate
/// for optional settings with a documented code-level fallback (e.g. a first-run default
/// before the operator has visited the config screen and the row exists in the table yet).
/// </summary>
public interface ISignalDefinitionProvider
{
    Task<string> GetValueAsync(string key, CancellationToken ct = default);

    Task<double> GetDoubleAsync(string key, CancellationToken ct = default);

    Task<int> GetIntAsync(string key, CancellationToken ct = default);

    Task<string?> TryGetValueAsync(string key, CancellationToken ct = default);

    Task<double?> TryGetDoubleAsync(string key, CancellationToken ct = default);

    Task<int?> TryGetIntAsync(string key, CancellationToken ct = default);

    /// <summary>Upserts a definition — used by first-run seeding and the alerts config page (§10).</summary>
    Task SetAsync(string key, string value, string? description = null, CancellationToken ct = default);
}

/// <summary>Persistence for Symbols, LotSizes, ExpiryConventions, and TradingHolidays (§6).</summary>
public interface IReferenceDataRepository
{
    Task<IReadOnlyList<Symbol>> GetActiveSymbolsAsync(CancellationToken ct = default);
    Task<Symbol?> GetSymbolByCodeAsync(string code, CancellationToken ct = default);
    Task<long> UpsertSymbolAsync(Symbol symbol, CancellationToken ct = default);

    Task<IReadOnlyList<Domain.ValueObjects.LotSize>> GetLotSizeHistoryAsync(long symbolId, CancellationToken ct = default);
    Task InsertLotSizeAsync(Domain.ValueObjects.LotSize lotSize, CancellationToken ct = default);

    Task<IReadOnlyList<Domain.ValueObjects.ExpiryConvention>> GetExpiryConventionHistoryAsync(long symbolId, Domain.Enums.ContractType contractType, CancellationToken ct = default);
    Task InsertExpiryConventionAsync(Domain.ValueObjects.ExpiryConvention convention, CancellationToken ct = default);

    Task<bool> IsHolidayAsync(DateOnly date, string segment, CancellationToken ct = default);
    Task ReplaceHolidaysAsync(string segment, IReadOnlyList<TradingHoliday> holidays, CancellationToken ct = default);
}

/// <summary>Persistence for option-chain snapshots and their strike rows (§6).</summary>
public interface IOptionChainRepository
{
    Task<long> InsertSnapshotAsync(OptionChainSnapshot snapshot, CancellationToken ct = default);

    Task<OptionChainSnapshot?> GetByIdAsync(long snapshotId, CancellationToken ct = default);

    Task<OptionChainSnapshot?> GetLatestSnapshotAsync(long symbolId, DateOnly expiryDate, CancellationToken ct = default);

    Task<IReadOnlyList<OptionChainSnapshot>> GetRecentSnapshotsAsync(long symbolId, DateOnly expiryDate, int count, CancellationToken ct = default);

    /// <summary>
    /// The last <paramref name="count"/> snapshots for a symbol regardless of which expiry
    /// was nearest at the time — used to build the Volume Price Analysis bar series
    /// (Application.VolumePriceAnalysis.BarAggregator), where continuity of the underlying's
    /// spot price matters more than which specific expiry's chain happened to be polled.
    /// </summary>
    Task<IReadOnlyList<OptionChainSnapshot>> GetRecentSnapshotsBySymbolAsync(long symbolId, int count, CancellationToken ct = default);
}

/// <summary>Persistence for computed Greeks (§6, §7.6).</summary>
public interface IGreeksRepository
{
    Task InsertManyAsync(IReadOnlyList<ComputedGreek> greeks, CancellationToken ct = default);

    Task<IReadOnlyList<ComputedGreek>> GetForSnapshotAsync(long snapshotId, CancellationToken ct = default);
}

/// <summary>Persistence for derived OI analytics (§6, §7).</summary>
public interface IOiAnalyticsRepository
{
    Task<long> InsertAsync(OiAnalyticsSnapshot analytics, CancellationToken ct = default);

    Task<OiAnalyticsSnapshot?> GetForSnapshotAsync(long snapshotId, CancellationToken ct = default);

    Task<IReadOnlyList<OiAnalyticsSnapshot>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default);
}

/// <summary>Persistence for SMC structure events and confluence signals (§6, §8).</summary>
public interface ISmcRepository
{
    Task<long> InsertEventAsync(SmcStructureEvent evt, CancellationToken ct = default);

    Task<IReadOnlyList<SmcStructureEvent>> GetRecentEventsAsync(long symbolId, string timeframe, int count, CancellationToken ct = default);

    Task<long> InsertConfluenceSignalAsync(ConfluenceSignal signal, CancellationToken ct = default);

    Task<IReadOnlyList<ConfluenceSignal>> GetRecentConfluenceSignalsAsync(int count, CancellationToken ct = default);
}

/// <summary>Persistence for dispatched alerts (§6, §9).</summary>
public interface IAlertRepository
{
    Task<long> InsertAsync(Alert alert, CancellationToken ct = default);

    Task<IReadOnlyList<Alert>> GetRecentAsync(int count, CancellationToken ct = default);
}

/// <summary>
/// Persistence for detected Volume Price Analysis signals (Coulling/Wyckoff methodology —
/// see Application.VolumePriceAnalysis). Only non-None signals are expected to be inserted,
/// so this stays a meaningful event log rather than one row per poll cycle.
/// </summary>
public interface IVpaSignalRepository
{
    Task<long> InsertAsync(VpaSignal signal, CancellationToken ct = default);

    Task<VpaSignal?> GetLatestAsync(long symbolId, CancellationToken ct = default);

    Task<IReadOnlyList<VpaSignal>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default);
}

/// <summary>
/// Persistence for composite bias readings (see DecisionSupport.MarketBiasCalculator) — not
/// part of the original §6 schema; added so the dashboard has real history to read rather
/// than only ever seeing the current in-memory poll's result.
/// </summary>
public interface IMarketBiasRepository
{
    Task<long> InsertAsync(MarketBiasSnapshot snapshot, CancellationToken ct = default);

    Task<MarketBiasSnapshot?> GetLatestAsync(long symbolId, CancellationToken ct = default);

    Task<IReadOnlyList<MarketBiasSnapshot>> GetRecentAsync(long symbolId, int count, CancellationToken ct = default);

    /// <summary>
    /// A bias reading joined with its snapshot's own spot price, oldest first — the exact
    /// shape <c>DecisionSupport.SignalAccuracyCalculator</c> needs, and a one-query join
    /// rather than N+1 lookups (GetRecentAsync + a GetByIdAsync per row) for what's otherwise
    /// the same information.
    /// </summary>
    Task<IReadOnlyList<BiasSpotPoint>> GetRecentWithSpotAsync(long symbolId, int count, CancellationToken ct = default);
}

/// <summary>One (timestamp, direction, spot) point — see <see cref="IMarketBiasRepository.GetRecentWithSpotAsync"/>.</summary>
public sealed record BiasSpotPoint(DateTime CreatedAtUtc, string Direction, double Spot);
