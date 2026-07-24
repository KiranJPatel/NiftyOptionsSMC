using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Domain.Entities;

/// <summary>
/// One detected SMC/ICT structure event (§8), entirely independent of OI analytics —
/// this engine consumes only price/volume series, never option-chain data directly.
/// </summary>
public sealed class SmcStructureEvent
{
    public long SmcEventId { get; set; }
    public required long SymbolId { get; set; }
    public required string Timeframe { get; set; }       // '5m','15m','1h','1d', ...
    public required SmcEventType EventType { get; set; }
    public required Direction Direction { get; set; }
    public required double PriceLevel { get; set; }
    public required DateTime DetectedAtUtc { get; set; }
}

/// <summary>
/// The system's headline capability (§8): an OI-derived level from §7 that falls within a
/// configurable price tolerance of an independently-detected SMC structure level.
/// </summary>
public sealed class ConfluenceSignal
{
    public long ConfluenceId { get; set; }
    public required long OiAnalyticsId { get; set; }
    public required long SmcEventId { get; set; }
    public required double PriceToleranceUsed { get; set; }   // config-driven, never hardcoded
    public required double StrengthScore { get; set; }
    public required DateTime DetectedAtUtc { get; set; }
}

/// <summary>
/// Config-driven thresholds — the anti-hardcoding table (§13 deliverable: a repo-wide
/// search must confirm no hardcoded lot size, symbol list, or signal threshold exists
/// anywhere outside LotSizes, ExpiryConventions, and this table).
/// </summary>
public sealed class SignalDefinition
{
    public long SignalDefinitionId { get; set; }
    public required string Key { get; set; }              // 'PollingIntervalSeconds', 'ConfluencePriceTolerancePct', ...
    public required string Value { get; set; }
    public string? Description { get; set; }
}

/// <summary>A dispatched alert payload, one row per channel per firing (§9).</summary>
public sealed class Alert
{
    public long AlertId { get; set; }
    public required AlertChannel Channel { get; set; }
    public required string Payload { get; set; }           // JSON
    public required DateTime SentAtUtc { get; set; }
    public string AckStatus { get; set; } = "Sent";
}

/// <summary>
/// A persisted composite bias reading (see NiftyOptionsSMC.Application.DecisionSupport.
/// MarketBiasCalculator) — not part of the original §6 schema, added so the dashboard has
/// something to read on load and a history to chart, rather than only ever seeing whatever
/// the current in-memory poll cycle just computed.
/// </summary>
public sealed class MarketBiasSnapshot
{
    public long BiasSnapshotId { get; set; }
    public required long SymbolId { get; set; }
    public required long SnapshotId { get; set; }
    public required string Direction { get; set; }         // BiasDirection.ToString()
    public required double Score { get; set; }
    public required double Confidence { get; set; }

    /// <summary>
    /// The underlying's spot value at the time of this reading, denormalized directly onto
    /// this row rather than requiring a join against OptionChainSnapshots — see
    /// Infrastructure.Persistence.Migrations.MarketBiasSnapshotsMigration for why: this table
    /// is kept forever (it's the lightweight summary history the dashboard's trend/accuracy
    /// features read), while the raw OptionChainSnapshots this SnapshotId originally pointed
    /// at may eventually be pruned by DataRetentionService. Without its own copy of Spot,
    /// every historical bias reading would go blind the moment its source snapshot aged out.
    /// </summary>
    public required double Spot { get; set; }

    public required string FactorsJson { get; set; }        // serialized IReadOnlyList<BiasFactor>
    public required DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// A detected Volume Price Analysis signal (see Application.VolumePriceAnalysis) — only
/// non-<see cref="VpaSignalType.None"/> signals are persisted, so this table stays a
/// meaningful event log rather than one row per poll cycle. Carries the source bar's own
/// OHLCV alongside the classification so a historical row is self-contained for review
/// without needing to reconstruct the bar series it came from.
/// </summary>
public sealed class VpaSignal
{
    public long VpaSignalId { get; set; }
    public required long SymbolId { get; set; }
    public required VpaSignalType SignalType { get; set; }
    public Direction? Direction { get; set; }
    public required string Rationale { get; set; }
    public required DateTime BarTimestamp { get; set; }
    public required double Open { get; set; }
    public required double High { get; set; }
    public required double Low { get; set; }
    public required double Close { get; set; }
    public required long Volume { get; set; }
    public required DateTime DetectedAtUtc { get; set; }
}
