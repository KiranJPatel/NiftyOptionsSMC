using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Domain.Entities;

/// <summary>One poll of one symbol's option chain for one expiry (§6).</summary>
public sealed class OptionChainSnapshot
{
    public long SnapshotId { get; set; }
    public required long SymbolId { get; set; }
    public required DateOnly ExpiryDate { get; set; }
    public required DateTime CapturedAtUtc { get; set; }
    public required double UnderlyingValue { get; set; }

    /// <summary>
    /// NSE's own <c>records.timestamp</c> string, verbatim (e.g. "05-Jul-2026 15:29:59") —
    /// kept alongside <see cref="CapturedAtUtc"/> (our poll clock) rather than instead of it,
    /// because the two answer different questions. CapturedAtUtc is "when did we ask"; this
    /// is "how fresh was the answer" — NSE doesn't refresh every second, so two consecutive
    /// polls can return an identical value here even though CapturedAtUtc always advances.
    /// The polling Worker compares this against the previous snapshot's value to detect a
    /// stale/replayed response before treating it as a genuine new data point (see
    /// OiAnalyticsPollingWorker's staleness check) — without this, a stale response would
    /// silently corrupt Volume Price Analysis's volume-delta calculation and could fire a
    /// false No Demand/No Supply signal from data that never actually changed.
    /// </summary>
    public string NseReportedTimestamp { get; set; } = string.Empty;

    public List<OptionChainStrikeRow> StrikeRows { get; set; } = [];
}

/// <summary>One strike x option-type row within a snapshot (§6).</summary>
public sealed class OptionChainStrikeRow
{
    public long StrikeRowId { get; set; }
    public required long SnapshotId { get; set; }
    public required double StrikePrice { get; set; }
    public required OptionType OptionType { get; set; }
    public required long OpenInterest { get; set; }
    public required long ChangeInOpenInterest { get; set; }
    public required double LastPrice { get; set; }

    /// <summary>NSE's own IV; null when an illiquid strike reports none (§7.6 fallback applies).</summary>
    public double? ImpliedVolatility { get; set; }

    public required long TotalTradedVolume { get; set; }
    public double? BidPrice { get; set; }
    public long? BidQty { get; set; }
    public double? AskPrice { get; set; }
    public long? AskQty { get; set; }
}
