namespace NiftyOptionsSMC.Application.Abstractions;

/// <summary>
/// One CE or PE leg's data for a strike, matching NSE's response shape (§3.2). NSE never
/// reports delta/gamma/theta/vega here — only OI/price/volume and (usually) IV.
/// </summary>
public sealed record OptionLegData(
    long OpenInterest,
    long ChangeInOpenInterest,
    double LastPrice,
    double? ImpliedVolatility,
    long TotalTradedVolume,
    long? BidQty,
    double? BidPrice,
    long? AskQty,
    double? AskPrice);

/// <summary>One strike x expiry entry within records.data (§3.2).</summary>
public sealed record OptionChainStrikeEntry(
    double StrikePrice,
    string ExpiryDate,
    OptionLegData? CE,
    OptionLegData? PE);

/// <summary>The records object of an option-chain response (§3.2).</summary>
public sealed record OptionChainRecords(
    IReadOnlyList<string> ExpiryDates,
    double UnderlyingValue,
    string Timestamp,
    IReadOnlyList<OptionChainStrikeEntry> Data);

/// <summary>
/// Full deserialized response from /api/option-chain-indices or /api/option-chain-equities
/// (§3.2). Only the `records` key is modeled — the sibling `filtered` key mentioned in
/// community threads is deliberately not deserialized until independently verified against
/// a live response, per the spec's own caution in §3.2.
/// </summary>
public sealed record OptionChainResponse(OptionChainRecords Records);

/// <summary>One entry in a segment's holiday list from /api/holiday-master (§3.4).</summary>
public sealed record HolidayEntry(
    int SrNo,
    string TradingDate,
    string WeekDay,
    string Description);

/// <summary>
/// Full holiday-master response: keyed by exchange segment code ('FO','CM','CD','COM', ...).
/// This platform uses the 'FO' key exclusively (§3.4) — the derivatives-segment calendar,
/// not the broader equities one.
/// </summary>
public sealed record HolidayMasterResponse(IReadOnlyDictionary<string, IReadOnlyList<HolidayEntry>> Segments);

/// <summary>One segment's open/closed status from /api/marketStatus.</summary>
public sealed record MarketSegmentStatus(
    string Market,
    string Status,
    string? TradeDate);

/// <summary>
/// Full marketStatus response. The exact field names were not independently re-verified in
/// the research pass behind this spec (§3.1 lists the endpoint but not a full response
/// sample) — inspect one live response before trusting this shape verbatim, same caution
/// the spec gives for the `filtered` key in §3.2.
/// </summary>
public sealed record MarketStatusResponse(IReadOnlyList<MarketSegmentStatus> MarketStates);

/// <summary>
/// The one seam this platform has to NSE's unofficial public endpoints (§3). Everything
/// about session priming, headers, Brotli handling, and resilience (retry/backoff/circuit
/// breaking) is an implementation detail behind this interface — callers just ask for data.
/// </summary>
public interface INseClient
{
    /// <summary>GET /api/option-chain-indices?symbol={symbol} (§3.1).</summary>
    Task<OptionChainResponse> GetIndexOptionChainAsync(string symbol, CancellationToken ct = default);

    /// <summary>GET /api/option-chain-equities?symbol={symbol} (§3.1).</summary>
    Task<OptionChainResponse> GetEquityOptionChainAsync(string symbol, CancellationToken ct = default);

    /// <summary>GET /api/holiday-master?type=trading (§3.1, §3.4).</summary>
    Task<HolidayMasterResponse> GetHolidayMasterAsync(CancellationToken ct = default);

    /// <summary>GET /api/marketStatus (§3.1).</summary>
    Task<MarketStatusResponse> GetMarketStatusAsync(CancellationToken ct = default);
}
