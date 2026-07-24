namespace NiftyOptionsSMC.Application.VolumePriceAnalysis;

/// <summary>
/// Classifies a single bar's volume, spread, and close position relative to a rolling
/// lookback window — the three primitive readings every Volume Price Analysis pattern in
/// <see cref="VolumePriceAnalyzer"/> is built from.
/// </summary>
public static class BarClassifier
{
    public static VolumeClassification ClassifyVolume(long volume, double averageVolume, VpaThresholds thresholds)
    {
        if (volume < 0)
            throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume cannot be negative.");

        // No baseline yet (e.g. the very first bar in a fresh series) — don't overclaim an
        // extreme reading against an average of zero/nothing.
        if (averageVolume <= 0)
            return VolumeClassification.Average;

        double ratio = volume / averageVolume;
        return ratio switch
        {
            _ when ratio >= thresholds.UltraHighVolumeMultiple => VolumeClassification.UltraHigh,
            _ when ratio >= thresholds.HighVolumeMultiple => VolumeClassification.High,
            _ when ratio <= thresholds.UltraLowVolumeMultiple => VolumeClassification.UltraLow,
            _ when ratio <= thresholds.LowVolumeMultiple => VolumeClassification.Low,
            _ => VolumeClassification.Average,
        };
    }

    public static SpreadClassification ClassifySpread(double spread, double averageSpread, VpaThresholds thresholds)
    {
        if (spread < 0)
            throw new ArgumentOutOfRangeException(nameof(spread), spread, "Spread cannot be negative.");

        if (averageSpread <= 0)
            return SpreadClassification.Average;

        double ratio = spread / averageSpread;
        return ratio switch
        {
            _ when ratio >= thresholds.UltraWideSpreadMultiple => SpreadClassification.UltraWide,
            _ when ratio >= thresholds.WideSpreadMultiple => SpreadClassification.Wide,
            _ when ratio <= thresholds.UltraNarrowSpreadMultiple => SpreadClassification.UltraNarrow,
            _ when ratio <= thresholds.NarrowSpreadMultiple => SpreadClassification.Narrow,
            _ => SpreadClassification.Average,
        };
    }

    public static ClosePositionZone ClassifyClosePosition(PriceVolumeBar bar, VpaThresholds thresholds)
    {
        double position = bar.ClosePosition;
        if (position >= 1.0 - thresholds.CloseNearExtremeFraction)
            return ClosePositionZone.High;
        if (position <= thresholds.CloseNearExtremeFraction)
            return ClosePositionZone.Low;
        return ClosePositionZone.Middle;
    }

    /// <summary>Simple average volume across the supplied bars — the baseline every volume classification is judged against.</summary>
    public static double AverageVolume(IReadOnlyList<PriceVolumeBar> bars) =>
        bars.Count == 0 ? 0.0 : bars.Average(b => (double)b.Volume);

    /// <summary>Simple average spread across the supplied bars — the baseline every spread classification is judged against.</summary>
    public static double AverageSpread(IReadOnlyList<PriceVolumeBar> bars) =>
        bars.Count == 0 ? 0.0 : bars.Average(b => b.Spread);
}
