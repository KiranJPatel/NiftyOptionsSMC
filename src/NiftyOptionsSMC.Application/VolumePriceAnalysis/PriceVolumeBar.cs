namespace NiftyOptionsSMC.Application.VolumePriceAnalysis;

/// <summary>
/// One OHLCV bar. Volume Price Analysis reads three things off a bar together — its spread
/// (range), where the close falls within that spread, and its volume relative to recent
/// bars — so all three need to travel as one unit rather than as separate series.
/// </summary>
public readonly record struct PriceVolumeBar(DateTime Timestamp, double Open, double High, double Low, double Close, long Volume)
{
    public double Spread => High - Low;

    /// <summary>Where the close sits within [Low, High]: 0.0 = at the low, 1.0 = at the high. A
    /// zero-spread bar (Open==High==Low==Close) reports 0.5 by convention — there's no "position"
    /// to speak of, and 0.5 avoids that degenerate case reading as either a strong or weak close.</summary>
    public double ClosePosition => Spread <= 0 ? 0.5 : (Close - Low) / Spread;

    public bool IsUpBar => Close > Open;
    public bool IsDownBar => Close < Open;

    public void Validate()
    {
        if (High < Low)
            throw new ArgumentException($"High ({High}) cannot be less than Low ({Low}).");
        if (Open < Low || Open > High)
            throw new ArgumentException($"Open ({Open}) must fall within [Low, High] = [{Low}, {High}].");
        if (Close < Low || Close > High)
            throw new ArgumentException($"Close ({Close}) must fall within [Low, High] = [{Low}, {High}].");
        if (Volume < 0)
            throw new ArgumentException($"Volume cannot be negative; got {Volume}.");
    }
}

public enum SpreadClassification { UltraNarrow, Narrow, Average, Wide, UltraWide }

public enum VolumeClassification { UltraLow, Low, Average, High, UltraHigh }

public enum ClosePositionZone { Low, Middle, High }

/// <summary>
/// Every threshold Volume Price Analysis needs, none of them hardcoded into the classifier
/// itself — same anti-hardcoding rule <see cref="DecisionSupport.MarketBiasConfig"/> already
/// follows. Multiples are relative to a rolling average over <see cref="LookbackBars"/> prior
/// bars (Coulling's own descriptions of "high"/"low"/"wide"/"narrow" are qualitative — these
/// are one reasonable, commonly-used quantitative reading of that guidance, not a claim of a
/// single canonical threshold from the book itself).
/// </summary>
public sealed record VpaThresholds(
    double UltraHighVolumeMultiple = 2.0,
    double HighVolumeMultiple = 1.5,
    double LowVolumeMultiple = 0.7,
    double UltraLowVolumeMultiple = 0.4,
    double UltraWideSpreadMultiple = 2.0,
    double WideSpreadMultiple = 1.5,
    double NarrowSpreadMultiple = 0.6,
    double UltraNarrowSpreadMultiple = 0.3,
    /// <summary>A close within this fraction of either extreme counts as "near the high"/"near the low" (e.g. 0.25 = top/bottom quarter).</summary>
    double CloseNearExtremeFraction = 0.25,
    /// <summary>How many prior bars set the rolling average volume/spread a bar is judged against.</summary>
    int LookbackBars = 10)
{
    public void Validate()
    {
        if (UltraHighVolumeMultiple <= HighVolumeMultiple || HighVolumeMultiple <= 1.0)
            throw new ArgumentException("Expected UltraHighVolumeMultiple > HighVolumeMultiple > 1.0.");
        if (UltraLowVolumeMultiple >= LowVolumeMultiple || LowVolumeMultiple >= 1.0)
            throw new ArgumentException("Expected UltraLowVolumeMultiple < LowVolumeMultiple < 1.0.");
        if (UltraLowVolumeMultiple <= 0)
            throw new ArgumentOutOfRangeException(nameof(UltraLowVolumeMultiple), UltraLowVolumeMultiple, "Must be positive.");
        if (UltraWideSpreadMultiple <= WideSpreadMultiple || WideSpreadMultiple <= 1.0)
            throw new ArgumentException("Expected UltraWideSpreadMultiple > WideSpreadMultiple > 1.0.");
        if (UltraNarrowSpreadMultiple >= NarrowSpreadMultiple || NarrowSpreadMultiple >= 1.0)
            throw new ArgumentException("Expected UltraNarrowSpreadMultiple < NarrowSpreadMultiple < 1.0.");
        if (UltraNarrowSpreadMultiple <= 0)
            throw new ArgumentOutOfRangeException(nameof(UltraNarrowSpreadMultiple), UltraNarrowSpreadMultiple, "Must be positive.");
        if (CloseNearExtremeFraction is <= 0 or > 0.5)
            throw new ArgumentOutOfRangeException(nameof(CloseNearExtremeFraction), CloseNearExtremeFraction, "Must be in (0, 0.5].");
        if (LookbackBars < 1)
            throw new ArgumentOutOfRangeException(nameof(LookbackBars), LookbackBars, "Must be at least 1.");
    }
}
