using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Application.OiAnalytics;

/// <summary>One strike's aggregated OI/price data for a given snapshot (§7 input shape).</summary>
public sealed record StrikeOiRow(
    double Strike,
    long CallOpenInterest,
    long CallOiChange,
    double CallLastPrice,
    long PutOpenInterest,
    long PutOiChange,
    double PutLastPrice)
{
    /// <summary>
    /// Data-quality guard called by every calculator in this namespace before it does any
    /// arithmetic. Deliberately does NOT validate the *change* fields' sign (OI legitimately
    /// falls, so negative ΔOI is expected data, not a defect) — only strike/OI/price levels,
    /// which should never be negative in a real NSE response. Catching a malformed upstream
    /// row here, with a clear message naming the strike, is far cheaper to debug than letting
    /// it silently corrupt a PCR or Max Pain computation.
    /// </summary>
    public void Validate()
    {
        if (Strike <= 0)
            throw new ArgumentException($"Strike must be positive; got {Strike}.");
        if (CallOpenInterest < 0)
            throw new ArgumentException($"CallOpenInterest cannot be negative at strike {Strike}; got {CallOpenInterest}.");
        if (PutOpenInterest < 0)
            throw new ArgumentException($"PutOpenInterest cannot be negative at strike {Strike}; got {PutOpenInterest}.");
        if (CallLastPrice < 0)
            throw new ArgumentException($"CallLastPrice cannot be negative at strike {Strike}; got {CallLastPrice}.");
        if (PutLastPrice < 0)
            throw new ArgumentException($"PutLastPrice cannot be negative at strike {Strike}; got {PutLastPrice}.");
    }
}

/// <summary>
/// §7.1 Put-Call Ratio (source: VarunS2002 label-data documentation; standard market
/// convention). PCR = (Σ Put OI) / (Σ Call OI), computed across the strikes considered for
/// a given expiry. A rising PCR with heavier put OI conventionally reads as more put
/// *writing* (bullish lean, since index OI is writer-dominated) — not more put buying.
/// This interpretation direction is a documentation note for the UI, not part of the
/// arithmetic itself.
/// </summary>
public static class PcrCalculator
{
    public static double Calculate(IReadOnlyCollection<StrikeOiRow> strikes)
    {
        ArgumentNullException.ThrowIfNull(strikes);
        if (strikes.Count == 0)
            throw new ArgumentException("At least one strike is required to compute PCR.", nameof(strikes));

        foreach (var row in strikes)
            row.Validate();

        long totalPutOi = strikes.Sum(s => s.PutOpenInterest);
        long totalCallOi = strikes.Sum(s => s.CallOpenInterest);

        if (totalCallOi == 0)
            throw new InvalidOperationException("PCR is undefined when total call OI is zero.");

        return (double)totalPutOi / totalCallOi;
    }
}

/// <summary>
/// §7.4 Price/OI build-up matrix (standard market convention):
///   Up/Up = Long build-up, Up/Down = Short covering,
///   Down/Up = Short build-up, Down/Down = Long unwinding.
/// </summary>
public static class BuildUpClassifier
{
    /// <param name="priceChange">Change in last price over the comparison window.</param>
    /// <param name="oiChange">Change in open interest over the same window.</param>
    /// <param name="priceFlatEpsilon">
    /// Absolute price-change magnitude at or below this is treated as "not up" (falls into
    /// the Down bucket) to avoid classifying floating-point/tick noise as a directional move.
    /// Defaults to 0, i.e. any positive change counts as Up.
    /// </param>
    public static BuildUpType Classify(double priceChange, long oiChange, double priceFlatEpsilon = 0.0)
    {
        bool priceUp = priceChange > priceFlatEpsilon;
        bool oiUp = oiChange > 0;

        return (priceUp, oiUp) switch
        {
            (true, true) => BuildUpType.LongBuildUp,
            (true, false) => BuildUpType.ShortCovering,
            (false, true) => BuildUpType.ShortBuildUp,
            (false, false) => BuildUpType.LongUnwinding,
        };
    }
}
