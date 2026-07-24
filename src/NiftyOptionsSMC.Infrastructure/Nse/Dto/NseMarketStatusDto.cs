using System.Text.Json.Serialization;

namespace NiftyOptionsSMC.Infrastructure.Nse.Dto;

/// <summary>
/// Raw wire shape of one entry in /api/marketStatus's `marketState` array. §3.1 lists the
/// endpoint but the spec's research pass did not include a verified full response sample
/// for it (unlike the option-chain endpoints in §3.2) — this shape is a best-effort model
/// based on widely-documented community usage of this exact NSE endpoint. Inspect one live
/// response and adjust before depending on this in production, same caution the spec gives
/// for the `filtered` key on the option-chain endpoints.
/// </summary>
public sealed class NseMarketStateDto
{
    [JsonPropertyName("market")]
    public string Market { get; set; } = string.Empty;

    [JsonPropertyName("marketStatus")]
    public string MarketStatus { get; set; } = string.Empty;

    [JsonPropertyName("tradeDate")]
    public string? TradeDate { get; set; }
}

public sealed class NseMarketStatusResponseDto
{
    [JsonPropertyName("marketState")]
    public List<NseMarketStateDto> MarketState { get; set; } = [];
}
