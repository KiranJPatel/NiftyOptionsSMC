using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Application.DecisionSupport;

/// <summary>
/// A three-state read on where the OI-derived evidence leans, distinct from
/// <see cref="Domain.Enums.Direction"/> — that enum is for SMC structure events, which are
/// binary by construction (a BOS/CHoCH either breaks bullish or bearish). OI-derived
/// evidence is frequently mixed, and forcing it into a binary call would hide that instead of
/// surfacing it.
/// </summary>
public enum BiasDirection { Bullish, Neutral, Bearish }

/// <summary>
/// One factor's contribution to the composite score, kept alongside a plain-English
/// rationale. The point of this type existing at all is explainability: a person deciding
/// whether to act on <see cref="MarketBiasResult"/> should be able to see exactly which
/// pieces of evidence pushed which way and by how much, not just trust a single number.
/// </summary>
public sealed record BiasFactor(string Name, double Contribution, string Rationale);

/// <summary>
/// The composite output. <see cref="Score"/> is a weighted average of every factor's
/// contribution, each of which is bounded to [-1, 1] before weighting, so Score itself stays
/// within [-1, 1] regardless of how many factors are enabled or how the weights are split.
/// </summary>
public sealed record MarketBiasResult(
    BiasDirection Direction,
    double Score,
    double Confidence,
    IReadOnlyList<BiasFactor> Factors);

/// <summary>
/// Every weight and sensitivity is a named, documented, overridable field — nothing here is
/// a literal buried in <see cref="MarketBiasCalculator"/> itself, in keeping with this
/// codebase's anti-hardcoding rule (§6/§13: only LotSizes, ExpiryConventions, and
/// SignalDefinitions may hold tunable values). The intended wiring once persistence lands is
/// for a caller to build this record from <c>ISignalDefinitionProvider</c> keys
/// (<c>Bias.Weight.Pcr</c>, <c>Bias.Sensitivity.Pcr</c>, ...) rather than from these defaults
/// directly — the defaults exist so the calculator is usable and testable on its own today.
///
/// Sensitivities set the tanh normalization scale for each continuous factor — matching this
/// codebase's established preference for continuous, tanh-normalized scoring over binary
/// crossover thresholds (see the HMA-scoring rationale from the Node.js/C# scanner master
/// prompts this platform's author has used elsewhere). A larger sensitivity means that factor
/// needs a bigger raw move before it saturates toward ±1.
///
/// <see cref="TotalWeight"/> is whatever the seven weights below actually sum to — it does
/// NOT need to equal 1.0. <see cref="MarketBiasCalculator.Calculate"/> always divides by
/// TotalWeight, so the composite score stays correctly bounded to [-1, 1] regardless of how
/// the weights are split; VpaWeight was added on top of the original six without rebalancing
/// them down, specifically so any weight an operator has already tuned keeps its original
/// absolute meaning rather than silently shifting when a new factor is introduced.
/// </summary>
public sealed record MarketBiasConfig(
    double PcrWeight = 0.15,
    double PcrNeutralBaseline = 1.0,
    double PcrSensitivity = 0.30,
    double MaxPainWeight = 0.10,
    double MaxPainSensitivityPoints = 150.0,
    double OiBoundarySkewWeight = 0.20,
    double OiBoundarySensitivity = 5000.0,
    double WriterExitWeight = 0.15,
    double BuildUpWeight = 0.20,
    double ItmContinuationWeight = 0.20,
    double VpaWeight = 0.15,
    double NeutralBandHalfWidth = 0.10)
{
    public double TotalWeight =>
        PcrWeight + MaxPainWeight + OiBoundarySkewWeight + WriterExitWeight + BuildUpWeight + ItmContinuationWeight + VpaWeight;

    public void Validate()
    {
        if (PcrWeight < 0 || MaxPainWeight < 0 || OiBoundarySkewWeight < 0 || WriterExitWeight < 0 || BuildUpWeight < 0 || ItmContinuationWeight < 0 || VpaWeight < 0)
            throw new ArgumentException("Factor weights cannot be negative.");
        if (TotalWeight <= 0)
            throw new ArgumentException("At least one factor weight must be positive — a config with every weight at zero can't produce a score.");
        if (PcrSensitivity <= 0)
            throw new ArgumentOutOfRangeException(nameof(PcrSensitivity), PcrSensitivity, "PcrSensitivity must be positive.");
        if (MaxPainSensitivityPoints <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxPainSensitivityPoints), MaxPainSensitivityPoints, "MaxPainSensitivityPoints must be positive.");
        if (OiBoundarySensitivity <= 0)
            throw new ArgumentOutOfRangeException(nameof(OiBoundarySensitivity), OiBoundarySensitivity, "OiBoundarySensitivity must be positive.");
        if (NeutralBandHalfWidth is < 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(NeutralBandHalfWidth), NeutralBandHalfWidth, "NeutralBandHalfWidth must be in [0, 1).");
    }
}

/// <summary>
/// Synthesizes the individually-computed §7 primitives (PCR, Max Pain, the OI boundary/
/// writer-exit signals, the build-up matrix) plus Volume Price Analysis into one explainable
/// composite reading, so a human deciding what to do doesn't have to mentally combine six
/// separate numbers under time pressure. This is a technical aggregation of already-computed
/// indicators, not a trade recommendation — several inputs (the PCR-direction convention, the
/// Max Pain "magnet" effect) are genuinely debated heuristics in the options-analytics
/// literature, which is exactly why every one of them is independently weightable, down to
/// zero, rather than baked in as an assumption.
/// </summary>
public static class MarketBiasCalculator
{
    public static MarketBiasResult Calculate(
        double pcr,
        double maxPainStrike,
        double spot,
        OiAnalytics.OiBoundaryResult oiBoundary,
        IReadOnlyList<BuildUpType> nearAtmBuildUps,
        MarketBiasConfig config,
        VpaSignalResult? vpaSignal = null)
    {
        ArgumentNullException.ThrowIfNull(oiBoundary);
        ArgumentNullException.ThrowIfNull(nearAtmBuildUps);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        var factors = new List<BiasFactor>();

        // 1. PCR — documented convention: PCR above baseline reads as heavier put *writing*
        //    (bullish lean, since index OI is writer-dominated), below baseline the mirror.
        double pcrRaw = Math.Tanh((pcr - config.PcrNeutralBaseline) / config.PcrSensitivity);
        factors.Add(new BiasFactor(
            "PCR",
            pcrRaw * config.PcrWeight,
            $"PCR {pcr:F2} vs neutral baseline {config.PcrNeutralBaseline:F2} → {DescribeLean(pcrRaw)} " +
            "(heavier put OI read as put-writing support, per documented convention — see PcrCalculator remarks)"));

        // 2. Max Pain "magnet" proximity — a widely-cited heuristic, not a proven effect.
        //    Spot below Max Pain → mild upward pull toward it (bullish), and vice versa.
        double maxPainRaw = Math.Tanh((maxPainStrike - spot) / config.MaxPainSensitivityPoints);
        factors.Add(new BiasFactor(
            "MaxPainProximity",
            maxPainRaw * config.MaxPainWeight,
            $"Max Pain {maxPainStrike:F0} vs spot {spot:F0} ({maxPainStrike - spot:+0.0;-0.0} pts) → {DescribeLean(maxPainRaw)} " +
            "(max-pain magnet is a widely-cited heuristic with mixed empirical support — weight accordingly, or set to 0 to disable)"));

        // 3. OI boundary skew (§7.3: "strongly negative → bullish; strongly positive → bearish").
        double boundaryRaw = Math.Tanh(-oiBoundary.Difference / config.OiBoundarySensitivity);
        factors.Add(new BiasFactor(
            "OiBoundarySkew",
            boundaryRaw * config.OiBoundarySkewWeight,
            $"Call/Put ΔOI difference {oiBoundary.Difference} → {DescribeLean(boundaryRaw)}"));

        // 4. Writer-exit behavior (§7.3 CallExits/PutExits) — only counted when one-sided;
        //    both or neither exiting is not a directional signal by itself.
        double writerExitRaw = oiBoundary.CallExits && !oiBoundary.PutExits ? 1.0
                              : oiBoundary.PutExits && !oiBoundary.CallExits ? -1.0
                              : 0.0;
        factors.Add(new BiasFactor(
            "WriterExitBehavior",
            writerExitRaw * config.WriterExitWeight,
            writerExitRaw == 0.0
                ? $"CallExits={oiBoundary.CallExits}, PutExits={oiBoundary.PutExits} → no one-sided writer exit"
                : $"CallExits={oiBoundary.CallExits}, PutExits={oiBoundary.PutExits} → {DescribeLean(writerExitRaw)}"));

        // 5. Build-up aggregate across a near-ATM window (§7.4). Fresh directional build-up
        //    (Long/Short build-up) counts more than a covering move in the same net direction.
        double buildUpRaw = nearAtmBuildUps.Count == 0 ? 0.0 : nearAtmBuildUps.Average(ScoreBuildUp);
        factors.Add(new BiasFactor(
            "BuildUpAggregate",
            buildUpRaw * config.BuildUpWeight,
            nearAtmBuildUps.Count == 0
                ? "No near-ATM build-up data supplied → neutral"
                : $"{nearAtmBuildUps.Count} near-ATM strike(s) [{string.Join(", ", nearAtmBuildUps)}] → {DescribeLean(buildUpRaw)}"));

        // 6. ITM continuation flags (§7.3: explicit "extreme bullish/bearish continuation" signals).
        double itmRaw = oiBoundary.CallItm && !oiBoundary.PutItm ? 1.0
                      : oiBoundary.PutItm && !oiBoundary.CallItm ? -1.0
                      : 0.0;
        factors.Add(new BiasFactor(
            "ItmContinuation",
            itmRaw * config.ItmContinuationWeight,
            itmRaw == 0.0
                ? $"CallItm={oiBoundary.CallItm}, PutItm={oiBoundary.PutItm} → no one-sided extreme continuation signal"
                : $"CallItm={oiBoundary.CallItm}, PutItm={oiBoundary.PutItm} → {DescribeLean(itmRaw)} (extreme continuation)"));

        // 7. Volume Price Analysis (Coulling/Wyckoff) — the latest bar's classified pattern, if any.
        double vpaRaw = vpaSignal?.Direction switch
        {
            Direction.Bullish => 1.0,
            Direction.Bearish => -1.0,
            _ => 0.0,
        };
        factors.Add(new BiasFactor(
            "VolumePriceAnalysis",
            vpaRaw * config.VpaWeight,
            vpaSignal is null
                ? "No VPA bar data supplied → neutral"
                : vpaSignal.SignalType == Domain.Enums.VpaSignalType.None
                    ? "No distinctive VPA pattern on the latest bar → neutral"
                    : $"{vpaSignal.SignalType}: {vpaSignal.Rationale}"));

        double score = factors.Sum(f => f.Contribution) / config.TotalWeight;
        double confidence = Math.Clamp(Math.Abs(score), 0.0, 1.0);

        var direction = score > config.NeutralBandHalfWidth ? BiasDirection.Bullish
                      : score < -config.NeutralBandHalfWidth ? BiasDirection.Bearish
                      : BiasDirection.Neutral;

        return new MarketBiasResult(direction, score, confidence, factors);
    }

    private static double ScoreBuildUp(BuildUpType type) => type switch
    {
        BuildUpType.LongBuildUp => 1.0,
        BuildUpType.ShortCovering => 0.5,
        BuildUpType.ShortBuildUp => -1.0,
        BuildUpType.LongUnwinding => -0.5,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unrecognized build-up type."),
    };

    private static string DescribeLean(double signedValue) => signedValue switch
    {
        > 0.05 => "bullish lean",
        < -0.05 => "bearish lean",
        _ => "neutral",
    };
}
