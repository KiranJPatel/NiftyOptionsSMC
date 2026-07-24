using System.Text.Json;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Infrastructure.Nse.Dto;

namespace NiftyOptionsSMC.Infrastructure.Nse;

/// <summary>
/// Pulled out of <see cref="NseClient"/> so the JSON-parsing/mapping logic can be exercised
/// directly against saved fixtures (§12 priority 3) without needing a live HTTP call or the
/// session/resilience machinery around it.
/// </summary>
public static class NseOptionChainMapper
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static OptionChainResponse ParseOptionChain(string json)
    {
        var dto = JsonSerializer.Deserialize<NseOptionChainResponseDto>(json, JsonOptions)
            ?? throw new InvalidOperationException("Option chain JSON deserialized to null.");
        return Map(dto);
    }

    public static OptionChainResponse Map(NseOptionChainResponseDto dto) =>
        new(new OptionChainRecords(
            dto.Records.ExpiryDates,
            dto.Records.UnderlyingValue,
            dto.Records.Timestamp,
            dto.Records.Data.Select(MapStrikeEntry).ToList()));

    private static OptionChainStrikeEntry MapStrikeEntry(NseStrikeEntryDto entry) =>
        new(entry.StrikePrice, entry.ExpiryDate, MapLeg(entry.CE), MapLeg(entry.PE));

    private static OptionLegData? MapLeg(NseOptionLegDto? leg) =>
        leg is null
            ? null
            : new OptionLegData(
                leg.OpenInterest, leg.ChangeInOpenInterest, leg.LastPrice, leg.ImpliedVolatility,
                leg.TotalTradedVolume, leg.BidQty, leg.BidPrice, leg.AskQty, leg.AskPrice);

    public static HolidayMasterResponse ParseHolidayMaster(string json)
    {
        var dto = JsonSerializer.Deserialize<Dictionary<string, List<NseHolidayEntryDto>>>(json, JsonOptions)
            ?? throw new InvalidOperationException("Holiday master JSON deserialized to null.");

        var segments = dto.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<HolidayEntry>)kvp.Value
                .Select(e => new HolidayEntry(e.SrNo, e.TradingDate, e.WeekDay, e.Description))
                .ToList());

        return new HolidayMasterResponse(segments);
    }

    public static MarketStatusResponse ParseMarketStatus(string json)
    {
        var dto = JsonSerializer.Deserialize<NseMarketStatusResponseDto>(json, JsonOptions)
            ?? throw new InvalidOperationException("Market status JSON deserialized to null.");

        var states = dto.MarketState
            .Select(s => new MarketSegmentStatus(s.Market, s.MarketStatus, s.TradeDate))
            .ToList();

        return new MarketStatusResponse(states);
    }
}
