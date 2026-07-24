using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Application.VolumePriceAnalysis;

/// <summary>One classified VPA reading for a single bar.</summary>
/// <param name="SignalType">The pattern detected, or <see cref="VpaSignalType.None"/>.</param>
/// <param name="Direction">
/// The pattern's directional implication, or null when the pattern doesn't clearly imply one
/// (this can happen for <see cref="VpaSignalType.EffortVsResultDivergence"/> on a bar that's
/// neither clearly up nor down).
/// </param>
/// <param name="Rationale">Plain-English explanation, same explainability standard as <see cref="DecisionSupport.BiasFactor"/>.</param>
public sealed record VpaSignalResult(VpaSignalType SignalType, Direction? Direction, string Rationale);

/// <summary>
/// Volume Price Analysis, per Anna Coulling's "A Complete Guide to Volume Price Analysis" —
/// itself built on Richard Wyckoff's methodology (supply/demand, effort-vs-result, springs
/// and upthrusts) and Tom Williams' VSA terminology (No Demand/No Supply, stopping volume,
/// tests). This implements the well-established, publicly-documented core pattern set from
/// that literature; it is not a claim of verbatim reproduction of the book's exact wording,
/// and deliberately does not attempt full Wyckoff phase/background classification
/// (accumulation/markup/distribution/markdown) — that's a substantially larger, separate
/// piece of work than "one additional signal" calls for. Every pattern here is read from the
/// current bar plus a rolling lookback window, not the full trend context Coulling's book
/// stresses reading signals against — treat this as one input among several (see
/// DecisionSupport.MarketBiasCalculator), never in isolation.
/// </summary>
public static class VolumePriceAnalyzer
{
    /// <param name="barsNewestFirst">
    /// The bar to classify at index 0, followed by however much history is available (newest
    /// first). At least <see cref="VpaThresholds.LookbackBars"/> historical bars are used for
    /// the rolling volume/spread averages and the prior high/low a Spring/Upthrust is judged
    /// against — fewer is fine (uses whatever history exists), zero returns
    /// <see cref="VpaSignalType.None"/> rather than guessing.
    /// </param>
    public static VpaSignalResult Analyze(IReadOnlyList<PriceVolumeBar> barsNewestFirst, VpaThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(barsNewestFirst);
        ArgumentNullException.ThrowIfNull(thresholds);
        thresholds.Validate();

        if (barsNewestFirst.Count == 0)
            throw new ArgumentException("At least one bar (the current one) is required.", nameof(barsNewestFirst));

        var current = barsNewestFirst[0];
        current.Validate();

        var history = barsNewestFirst.Skip(1).Take(thresholds.LookbackBars).ToList();
        if (history.Count == 0)
            return new VpaSignalResult(VpaSignalType.None, null, "Not enough history yet to classify this bar against a baseline.");

        double avgVolume = BarClassifier.AverageVolume(history);
        double avgSpread = BarClassifier.AverageSpread(history);
        var volClass = BarClassifier.ClassifyVolume(current.Volume, avgVolume, thresholds);
        var spreadClass = BarClassifier.ClassifySpread(current.Spread, avgSpread, thresholds);
        var closeZone = BarClassifier.ClassifyClosePosition(current, thresholds);

        double priorHigh = history.Max(b => b.High);
        double priorLow = history.Min(b => b.Low);

        bool wideSpread = spreadClass is SpreadClassification.Wide or SpreadClassification.UltraWide;
        bool narrowSpread = spreadClass is SpreadClassification.Narrow or SpreadClassification.UltraNarrow;
        bool highVolume = volClass is VolumeClassification.High or VolumeClassification.UltraHigh;
        bool lowVolume = volClass is VolumeClassification.Low or VolumeClassification.UltraLow;

        // Precedence, most structurally specific first: a bar can technically satisfy more
        // than one of these definitions at once (e.g. a wide-spread high-volume bar that also
        // happens to pierce a prior high) — Upthrust/Spring's structural break of a prior
        // extreme is the most specific claim being made, so it's checked first.

        // Upthrust: pierces above the prior range's high, but closes back in the lower part of its own range — distribution.
        if (current.High > priorHigh && closeZone == ClosePositionZone.Low)
        {
            return new VpaSignalResult(VpaSignalType.Upthrust, Domain.Enums.Direction.Bearish,
                $"Price pushed above the recent high ({priorHigh:F1}) to {current.High:F1} but closed back near the bottom of its own range — an upthrust: the breakout attracted supply, not follow-through demand.");
        }

        // Spring: pierces below the prior range's low, but closes back in the upper part of its own range — accumulation.
        if (current.Low < priorLow && closeZone == ClosePositionZone.High)
        {
            return new VpaSignalResult(VpaSignalType.Spring, Domain.Enums.Direction.Bullish,
                $"Price pushed below the recent low ({priorLow:F1}) to {current.Low:F1} but closed back near the top of its own range — a spring: the breakdown found no real supply and buyers reclaimed the range.");
        }

        // Climaxes: wide/ultra-wide spread AND high/ultra-high volume together — extreme effort.
        if (wideSpread && highVolume && current.IsUpBar)
        {
            return new VpaSignalResult(VpaSignalType.BuyingClimax, Domain.Enums.Direction.Bearish,
                $"Wide-spread up move on {volClass} volume — effort has become extreme relative to the last {history.Count} bars; per Coulling this often marks a buying climax (exhaustion) rather than healthy continuation.");
        }
        if (wideSpread && highVolume && current.IsDownBar)
        {
            // Both Stopping Volume and Selling Climax are wide-spread, high-volume down bars —
            // the distinguishing factor is where the close lands. Recovering off the lows
            // shows buying absorbed the selling during the bar (Stopping Volume); closing at
            // the lows shows selling still dominated through the close (Selling Climax).
            if (closeZone != ClosePositionZone.Low)
            {
                return new VpaSignalResult(VpaSignalType.StoppingVolume, Domain.Enums.Direction.Bullish,
                    $"Wide-spread down move on {volClass} volume, but the close recovered well off the lows — buying stepped in to absorb the selling (stopping volume).");
            }

            return new VpaSignalResult(VpaSignalType.SellingClimax, Domain.Enums.Direction.Bullish,
                $"Wide-spread down move on {volClass} volume, closing at the lows — capitulation-style selling climax; per Coulling this often precedes a reaction higher once supply is exhausted.");
        }

        // Effort vs Result (Wyckoff's Law of Effort vs. Result): high volume producing only a
        // narrow spread — the market "worked hard" but barely moved, suggesting absorption.
        if (highVolume && narrowSpread)
        {
            Direction? direction = current.IsUpBar ? Domain.Enums.Direction.Bearish
                                  : current.IsDownBar ? Domain.Enums.Direction.Bullish
                                  : null;
            return new VpaSignalResult(VpaSignalType.EffortVsResultDivergence, direction,
                $"{volClass} volume produced only a {spreadClass} spread — effort without result, suggesting absorption per Wyckoff's Law of Effort vs. Result.");
        }

        // No Demand: narrow up bar on low volume — the rise has no real buying behind it.
        if (current.IsUpBar && narrowSpread && lowVolume)
        {
            return new VpaSignalResult(VpaSignalType.NoDemand, Domain.Enums.Direction.Bearish,
                $"Narrow-spread up move on {volClass} volume — no real buying interest behind the rise (No Demand).");
        }

        // No Supply: narrow down bar on low volume — the decline has no real selling behind it.
        if (current.IsDownBar && narrowSpread && lowVolume)
        {
            return new VpaSignalResult(VpaSignalType.NoSupply, Domain.Enums.Direction.Bullish,
                $"Narrow-spread down move on {volClass} volume — no real selling pressure behind the decline (No Supply).");
        }

        // Test: a narrow, low-volume probe at/through the recent low that closes off the
        // bottom — a successful low-volume test confirming supply has dried up. (Classic VSA
        // "test" is specifically a test of support/for supply; there's no equally canonical
        // mirror-image "test of resistance" in the source literature, so this stays one-sided
        // rather than inventing a symmetric pattern the methodology doesn't clearly define.)
        if (current.Low <= priorLow && narrowSpread && lowVolume && closeZone != ClosePositionZone.Low)
        {
            return new VpaSignalResult(VpaSignalType.Test, Domain.Enums.Direction.Bullish,
                $"Narrow-spread, {volClass}-volume probe at/through the recent low ({priorLow:F1}) that closed off the bottom — a successful test, per Coulling a sign supply has dried up.");
        }

        return new VpaSignalResult(VpaSignalType.None, null, "No distinctive VPA pattern on this bar.");
    }
}
