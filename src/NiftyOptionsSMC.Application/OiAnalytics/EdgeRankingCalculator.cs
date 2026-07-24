using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Application.OiAnalytics;

/// <summary>One strike's theoretical-vs-market edge (§7.5).</summary>
public sealed record EdgeRankedStrike(
    double Strike,
    OptionType OptionType,
    double TheoreticalPrice,
    double MarketLastPrice,
    double Edge);

/// <summary>
/// §7.5 Best-strike "edge" ranking (source: Soumya44444/NIFTY-Options-Analyzer — the one
/// piece of that repo's math worth keeping, though its own OI/IV inputs were synthetic).
///
/// Edge(strike) = TheoreticalPrice(strike) − MarketLastPrice(strike)
///
/// Ranked by |Edge| descending as a starting point for surfacing where the market price and
/// a model price diverge most. This feeds the theoretical-pricing side of §7.6, not the OI
/// side — it says nothing about which direction is "cheap" vs "rich" beyond the sign of Edge.
/// </summary>
public static class EdgeRankingCalculator
{
    public static IReadOnlyList<EdgeRankedStrike> RankByEdge(
        IEnumerable<(double Strike, OptionType OptionType, double TheoreticalPrice, double MarketLastPrice)> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        return inputs
            .Select(i => new EdgeRankedStrike(i.Strike, i.OptionType, i.TheoreticalPrice, i.MarketLastPrice, i.TheoreticalPrice - i.MarketLastPrice))
            .OrderByDescending(x => Math.Abs(x.Edge))
            .ToList();
    }
}
