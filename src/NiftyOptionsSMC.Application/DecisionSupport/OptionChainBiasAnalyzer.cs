using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Application.DecisionSupport;

/// <summary>
/// Full result of analyzing one expiry of one option chain: the raw per-strike rows used,
/// every §7 primitive computed from them, and the composite bias reading built on top.
/// <see cref="BuildUpDataIncluded"/> is deliberately surfaced rather than left implicit —
/// when build-up history isn't available yet (no persisted prior snapshot to diff against),
/// the bias calculation still runs, but a consumer needs to know that factor was skipped
/// entirely rather than mistake a genuine neutral read for one built on incomplete evidence.
/// </summary>
public sealed record OiSnapshotAnalysis(
    string ExpiryDate,
    double UnderlyingValue,
    IReadOnlyList<StrikeOiRow> Strikes,
    double Pcr,
    double MaxPainStrike,
    OiBoundaryResult OiBoundary,
    MarketBiasResult Bias,
    bool BuildUpDataIncluded);

/// <summary>
/// Stitches the NSE client's raw response (<see cref="OptionChainResponse"/>), the §7 OI
/// analytics primitives, and <see cref="MarketBiasCalculator"/> into a single call — this is
/// the "informed decision" pipeline end to end, from wire format to an explainable composite
/// reading. Deliberately takes an already-fetched <see cref="OptionChainResponse"/> rather
/// than an <see cref="INseClient"/> itself, so it stays synchronous, pure, and trivially
/// testable against fixtures — fetching is the caller's job.
/// </summary>
public static class OptionChainBiasAnalyzer
{
    /// <param name="chain">A parsed NSE option-chain response (from <see cref="INseClient"/> or a fixture).</param>
    /// <param name="expiryDate">Which expiry within the chain to analyze — NSE returns every expiry's strikes in one response.</param>
    /// <param name="config">Bias-scoring weights/sensitivities.</param>
    /// <param name="nearAtmBuildUps">
    /// Optional build-up classifications for the near-ATM window (§7.4), if a prior snapshot
    /// is available to diff against. Pass <c>null</c> (not an empty list) when no prior
    /// snapshot exists yet — that's what sets <see cref="OiSnapshotAnalysis.BuildUpDataIncluded"/>
    /// to <c>false</c> so the gap is visible to whoever reads the result, rather than silently
    /// scoring that factor as a genuine "neutral."
    /// </param>
    public static OiSnapshotAnalysis Analyze(
        OptionChainResponse chain,
        string expiryDate,
        MarketBiasConfig config,
        IReadOnlyList<BuildUpType>? nearAtmBuildUps = null)
    {
        ArgumentNullException.ThrowIfNull(chain);
        if (string.IsNullOrWhiteSpace(expiryDate))
            throw new ArgumentException("Expiry date cannot be null or whitespace.", nameof(expiryDate));
        ArgumentNullException.ThrowIfNull(config);

        var entriesForExpiry = chain.Records.Data.Where(d => d.ExpiryDate == expiryDate).ToList();
        if (entriesForExpiry.Count == 0)
        {
            var available = string.Join(", ", chain.Records.Data.Select(d => d.ExpiryDate).Distinct());
            throw new ArgumentException(
                $"No strikes found for expiry '{expiryDate}'. Expiries present in this chain: [{available}].",
                nameof(expiryDate));
        }

        var rows = entriesForExpiry
            .Select(MapToStrikeRow)
            .OrderBy(r => r.Strike)
            .ToList();

        double spot = chain.Records.UnderlyingValue;

        double pcr = PcrCalculator.Calculate(rows);
        double maxPain = MaxPainCalculator.CalculateMaxPainStrike(rows);
        var oiBoundary = OiBoundaryCalculator.Calculate(rows, referenceStrike: spot);

        var buildUps = nearAtmBuildUps ?? [];
        var bias = MarketBiasCalculator.Calculate(pcr, maxPain, spot, oiBoundary, buildUps, config);

        return new OiSnapshotAnalysis(expiryDate, spot, rows, pcr, maxPain, oiBoundary, bias, nearAtmBuildUps is not null);
    }

    private static StrikeOiRow MapToStrikeRow(OptionChainStrikeEntry entry) => new(
        Strike: entry.StrikePrice,
        CallOpenInterest: entry.CE?.OpenInterest ?? 0,
        CallOiChange: entry.CE?.ChangeInOpenInterest ?? 0,
        CallLastPrice: entry.CE?.LastPrice ?? 0,
        PutOpenInterest: entry.PE?.OpenInterest ?? 0,
        PutOiChange: entry.PE?.ChangeInOpenInterest ?? 0,
        PutLastPrice: entry.PE?.LastPrice ?? 0);
}
