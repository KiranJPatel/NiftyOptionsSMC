using System.Text.Json.Serialization;

namespace NiftyOptionsSMC.Infrastructure.Nse.Dto;

/// <summary>
/// Raw wire shape of one CE/PE leg (§3.2). NSE's own casing is inconsistent —
/// <c>changeinOpenInterest</c> has a lowercase "in", and <c>bidprice</c> is fully
/// lowercase while its sibling <c>askPrice</c> is properly camelCased. Both are called out
/// explicitly via <see cref="JsonPropertyNameAttribute"/> so the quirk is documented in
/// code, not just tribal knowledge — even though System.Text.Json's case-insensitive
/// matching (configured on the shared options) would tolerate it either way.
/// </summary>
public sealed class NseOptionLegDto
{
    [JsonPropertyName("openInterest")]
    public long OpenInterest { get; set; }

    [JsonPropertyName("changeinOpenInterest")]
    public long ChangeInOpenInterest { get; set; }

    [JsonPropertyName("lastPrice")]
    public double LastPrice { get; set; }

    [JsonPropertyName("impliedVolatility")]
    public double? ImpliedVolatility { get; set; }

    [JsonPropertyName("totalTradedVolume")]
    public long TotalTradedVolume { get; set; }

    [JsonPropertyName("bidQty")]
    public long? BidQty { get; set; }

    [JsonPropertyName("bidprice")]
    public double? BidPrice { get; set; }

    [JsonPropertyName("askQty")]
    public long? AskQty { get; set; }

    [JsonPropertyName("askPrice")]
    public double? AskPrice { get; set; }
}

/// <summary>Raw wire shape of one strike x expiry entry within records.data (§3.2).</summary>
public sealed class NseStrikeEntryDto
{
    [JsonPropertyName("strikePrice")]
    public double StrikePrice { get; set; }

    [JsonPropertyName("expiryDate")]
    public string ExpiryDate { get; set; } = string.Empty;

    [JsonPropertyName("CE")]
    public NseOptionLegDto? CE { get; set; }

    [JsonPropertyName("PE")]
    public NseOptionLegDto? PE { get; set; }
}

/// <summary>Raw wire shape of the `records` object (§3.2).</summary>
public sealed class NseRecordsDto
{
    [JsonPropertyName("expiryDates")]
    public List<string> ExpiryDates { get; set; } = [];

    [JsonPropertyName("underlyingValue")]
    public double UnderlyingValue { get; set; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public List<NseStrikeEntryDto> Data { get; set; } = [];
}

/// <summary>
/// Full raw response from /api/option-chain-indices or /api/option-chain-equities (§3.2).
/// Deliberately does not model the sibling `filtered` key — its exact field names were not
/// independently re-verified in the research pass behind this spec, so it is ignored on
/// deserialization (System.Text.Json ignores unknown properties by default) rather than
/// guessed at.
/// </summary>
public sealed class NseOptionChainResponseDto
{
    [JsonPropertyName("records")]
    public NseRecordsDto Records { get; set; } = new();
}

/// <summary>One entry in a segment's holiday list from /api/holiday-master (§3.4).</summary>
public sealed class NseHolidayEntryDto
{
    [JsonPropertyName("Sr_no")]
    public int SrNo { get; set; }

    [JsonPropertyName("tradingDate")]
    public string TradingDate { get; set; } = string.Empty;

    [JsonPropertyName("weekDay")]
    public string WeekDay { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}
