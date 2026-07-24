namespace NiftyOptionsSMC.Application.OiAnalytics;

/// <summary>
/// §7.2 Max Pain (standard market convention — not implemented by any of the three
/// reference repos behind this spec, so no repo attribution is claimed).
///
/// For each candidate strike K, Payout(K) = Σ CE_OI(strike) × max(K − strike, 0)
///                                          + Σ PE_OI(strike) × max(strike − K, 0)
///
/// Max Pain is the strike K that minimizes Payout(K) — the level at which option buyers
/// collectively lose the most and writers collectively lose the least.
/// </summary>
public static class MaxPainCalculator
{
    /// <summary>
    /// Candidate strikes are the strikes actually present in the chain (the spec does not
    /// call for interpolating strikes that don't exist in the data).
    /// </summary>
    public static double CalculateMaxPainStrike(IReadOnlyList<StrikeOiRow> strikes)
    {
        var result = CalculatePayoutCurve(strikes);
        return result.MinBy(p => p.Payout).Strike;
    }

    /// <summary>
    /// Exposes the full payout curve (one point per candidate strike) so callers/tests can
    /// verify the minimization, not just trust the argmin.
    /// </summary>
    public static IReadOnlyList<(double Strike, double Payout)> CalculatePayoutCurve(IReadOnlyList<StrikeOiRow> strikes)
    {
        ArgumentNullException.ThrowIfNull(strikes);
        if (strikes.Count == 0)
            throw new ArgumentException("At least one strike is required to compute Max Pain.", nameof(strikes));

        foreach (var row in strikes)
            row.Validate();

        var curve = new List<(double Strike, double Payout)>(strikes.Count);

        foreach (var candidate in strikes)
        {
            double payout = 0;
            foreach (var row in strikes)
            {
                payout += row.CallOpenInterest * Math.Max(candidate.Strike - row.Strike, 0);
                payout += row.PutOpenInterest * Math.Max(row.Strike - candidate.Strike, 0);
            }

            curve.Add((candidate.Strike, payout));
        }

        return curve;
    }
}
