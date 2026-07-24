namespace NiftyOptionsSMC.Application.DecisionSupport;

/// <summary>One historical (timestamp, bias direction, spot price) observation to evaluate against future spot movement.</summary>
public readonly record struct BiasReadingPoint(DateTime Timestamp, BiasDirection Direction, double Spot);

/// <summary>
/// Tunables for <see cref="SignalAccuracyCalculator"/>. Both are named, documented, and
/// overridable — same anti-hardcoding rule as everywhere else in this codebase.
/// </summary>
public sealed record SignalAccuracyConfig(
    /// <summary>How many readings ahead (i.e. how many later poll cycles) to look for the "did it move the predicted way" check.</summary>
    int LookaheadSteps = 5,
    /// <summary>The underlying must move by at least this many points in a direction for the move to count as a real
    /// hit/miss, rather than noise. 0 means any nonzero move in the predicted direction counts as a hit.</summary>
    double MinMovePoints = 0.0)
{
    public void Validate()
    {
        if (LookaheadSteps < 1)
            throw new ArgumentOutOfRangeException(nameof(LookaheadSteps), LookaheadSteps, "LookaheadSteps must be at least 1.");
        if (MinMovePoints < 0)
            throw new ArgumentOutOfRangeException(nameof(MinMovePoints), MinMovePoints, "MinMovePoints cannot be negative.");
    }
}

/// <param name="TotalEvaluated">
/// How many non-Neutral readings had enough subsequent history to actually be checked. Always
/// surfaced alongside <see cref="HitRate"/> — a hit rate computed from very few observations
/// is not a reliable statistic, and a consumer of this result needs to see the sample size to
/// judge that for themselves rather than trusting a bare percentage.
/// </param>
/// <param name="Hits">Readings where the underlying subsequently moved in the predicted direction by at least <see cref="SignalAccuracyConfig.MinMovePoints"/>.</param>
/// <param name="Misses">Readings where it moved the other way (or didn't move enough) — <c>TotalEvaluated - Hits</c>.</param>
/// <param name="HitRate">Hits / TotalEvaluated, or null when TotalEvaluated is 0 (nothing to compute a rate from).</param>
public sealed record SignalAccuracyResult(int TotalEvaluated, int Hits, int Misses, double? HitRate)
{
    /// <summary>
    /// A plain-English caveat about sample size, meant to travel with the result wherever it's
    /// displayed — this is exactly the kind of number that misleads badly when read without
    /// its sample size (e.g. "100% accurate" from a single lucky observation).
    /// </summary>
    public string SampleSizeCaveat => TotalEvaluated switch
    {
        0 => "No evaluable history yet.",
        < 10 => $"Only {TotalEvaluated} observation(s) — too few to draw a reliable conclusion from.",
        < 30 => $"{TotalEvaluated} observations — a modest sample; treat the hit rate as a rough indication, not a settled statistic.",
        _ => $"{TotalEvaluated} observations.",
    };
}

/// <summary>
/// Evaluates this platform's own historical composite bias readings (see
/// <see cref="MarketBiasCalculator"/>) against what the underlying actually did afterward —
/// a retrospective accuracy check, not a predictive model. This is deliberately the *only*
/// place in this codebase that looks backward from a signal to an outcome; everything else
/// (PCR, Max Pain, VPA, the bias score itself) is a forward-looking technical reading. Purely
/// a track-record report: "how has this indicator's directional call fared recently," not
/// investment advice, and not a guarantee of future performance — stated explicitly because a
/// bare hit-rate percentage very easily reads as more authoritative than it is.
/// </summary>
public static class SignalAccuracyCalculator
{
    /// <param name="readingsChronological">
    /// Oldest first. Each point needs <see cref="SignalAccuracyConfig.LookaheadSteps"/> further
    /// points after it to be evaluable — the trailing <c>LookaheadSteps</c> entries in the
    /// list can never be evaluated (no future to check yet) and are silently excluded from
    /// <see cref="SignalAccuracyResult.TotalEvaluated"/>, not counted as misses.
    /// </param>
    public static SignalAccuracyResult Evaluate(IReadOnlyList<BiasReadingPoint> readingsChronological, SignalAccuracyConfig config)
    {
        ArgumentNullException.ThrowIfNull(readingsChronological);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        int hits = 0;
        int total = 0;

        for (int i = 0; i + config.LookaheadSteps < readingsChronological.Count; i++)
        {
            var current = readingsChronological[i];
            if (current.Direction == BiasDirection.Neutral)
                continue; // Neutral makes no directional claim, so there's nothing to score it against.

            var future = readingsChronological[i + config.LookaheadSteps];
            double move = future.Spot - current.Spot;

            bool isHit = current.Direction == BiasDirection.Bullish
                ? move > config.MinMovePoints
                : move < -config.MinMovePoints;

            total++;
            if (isHit)
                hits++;
        }

        double? hitRate = total == 0 ? null : (double)hits / total;
        return new SignalAccuracyResult(total, hits, total - hits, hitRate);
    }
}
