namespace NiftyOptionsSMC.Application.DecisionSupport;

/// <summary>
/// Whether conviction is building, fading, reversing, or holding steady — a second-order
/// read on top of a single <see cref="MarketBiasResult"/> that a snapshot-in-isolation can
/// never show. "Bullish, and getting more so" is a materially different situation from
/// "Bullish, but fading" even though both are the same <see cref="BiasDirection"/> right now.
/// </summary>
public enum BiasTrend
{
    /// <summary>Not enough history yet (fewer than two points supplied) to say anything.</summary>
    InsufficientHistory,

    /// <summary>Same direction as before, |score| has grown beyond the steady-band.</summary>
    Strengthening,

    /// <summary>Same direction as before, |score| has shrunk beyond the steady-band.</summary>
    Weakening,

    /// <summary>The score's sign flipped over the window — the regime itself changed, not just its strength.</summary>
    Reversing,

    /// <summary>Score moved by less than the steady-band either way — no material change.</summary>
    Steady,
}

/// <param name="Trend">The classification.</param>
/// <param name="ScoreDelta">Current score minus the oldest score in the supplied window (signed).</param>
/// <param name="Rationale">Plain-English explanation, same explainability standard as <see cref="BiasFactor"/>.</param>
public sealed record BiasTrendResult(BiasTrend Trend, double ScoreDelta, string Rationale);

/// <summary>
/// Compares the current composite score against an earlier one from the same symbol's
/// persisted history (see <c>IMarketBiasRepository.GetRecentAsync</c>) to classify momentum.
/// A pure function over plain doubles — deliberately decoupled from
/// <c>Domain.Entities.MarketBiasSnapshot</c> so it stays trivially unit-testable and doesn't
/// pull a persistence dependency into the Application layer's pure-calculator style.
/// </summary>
public static class BiasTrendAnalyzer
{
    /// <param name="scoresNewestFirst">
    /// At least the current score followed by however much history is available, newest
    /// first. The *oldest* entry in this list is the comparison point — callers control the
    /// lookback window simply by how many entries they pass in (e.g. the last 5 poll cycles).
    /// </param>
    /// <param name="steadyBand">
    /// |ScoreDelta| at or below this is reported as <see cref="BiasTrend.Steady"/> rather than
    /// a weak Strengthening/Weakening — avoids reading noise as momentum, the same rationale
    /// <see cref="MarketBiasConfig.NeutralBandHalfWidth"/> uses for the score itself.
    /// </param>
    public static BiasTrendResult Analyze(IReadOnlyList<double> scoresNewestFirst, double steadyBand = 0.05)
    {
        ArgumentNullException.ThrowIfNull(scoresNewestFirst);
        if (steadyBand < 0)
            throw new ArgumentOutOfRangeException(nameof(steadyBand), steadyBand, "steadyBand cannot be negative.");

        if (scoresNewestFirst.Count < 2)
            return new BiasTrendResult(BiasTrend.InsufficientHistory, 0.0, "Not enough history yet to assess a trend.");

        double current = scoresNewestFirst[0];
        double reference = scoresNewestFirst[^1];
        double delta = current - reference;

        bool signFlip = Math.Sign(current) != 0 && Math.Sign(reference) != 0 && Math.Sign(current) != Math.Sign(reference);
        if (signFlip)
        {
            return new BiasTrendResult(BiasTrend.Reversing, delta,
                $"Score flipped sign over the window: {reference:F2} -> {current:F2}.");
        }

        if (Math.Abs(delta) <= steadyBand)
        {
            return new BiasTrendResult(BiasTrend.Steady, delta,
                $"Score moved only {delta:+0.00;-0.00} over the window ({reference:F2} -> {current:F2}) — no material change.");
        }

        bool strengthening = Math.Abs(current) > Math.Abs(reference);
        return strengthening
            ? new BiasTrendResult(BiasTrend.Strengthening, delta,
                $"Conviction increasing: |score| moved from {Math.Abs(reference):F2} to {Math.Abs(current):F2}.")
            : new BiasTrendResult(BiasTrend.Weakening, delta,
                $"Conviction fading: |score| moved from {Math.Abs(reference):F2} to {Math.Abs(current):F2}.");
    }
}
