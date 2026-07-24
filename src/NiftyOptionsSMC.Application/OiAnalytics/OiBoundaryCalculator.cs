namespace NiftyOptionsSMC.Application.OiAnalytics;

/// <summary>Full result of the §7.3 boundary/writer-exit computation for one reference strike.</summary>
public sealed record OiBoundaryResult(
    double ReferenceStrike,
    long CallSum,
    long PutSum,
    long Difference,
    long CallBoundaryChange,
    long PutBoundaryChange,
    double OiUpperBoundaryStrike,
    long OiUpperBoundaryOi,
    double OiSecondUpperBoundaryStrike,
    long OiSecondUpperBoundaryOi,
    double OiLowerBoundaryStrike,
    long OiLowerBoundaryOi,
    double OiSecondLowerBoundaryStrike,
    long OiSecondLowerBoundaryOi,
    bool CallExits,
    bool PutExits,
    bool CallItm,
    bool PutItm);

/// <summary>
/// §7.3 OI boundary / writer-exit signals (source: VarunS2002 label-data documentation,
/// reproduced in original wording with strike-offset semantics preserved — including the
/// asymmetric far-strike offsets used by CallItm (4 strikes above reference) vs. PutItm
/// (2 strikes below reference). That asymmetry is in the source documentation itself, not
/// an implementation error here.
/// </summary>
public static class OiBoundaryCalculator
{
    /// <summary>Strikes above the reference used for the Call ITM far-strike check (§7.3).</summary>
    public const int CallItmFarStrikeOffset = 4;

    /// <summary>Strikes below the reference used for the Put ITM far-strike check (§7.3) — the mirror
    /// condition as literally stated in the source, not 4 strikes to match CallItm.</summary>
    public const int PutItmFarStrikeOffset = 2;

    /// <summary>Ratio threshold for the CallItm/PutItm "extreme continuation" conditions (§7.3).</summary>
    public const double ItmRatioThreshold = 1.5;

    /// <summary>
    /// Computes the boundary/exit signals relative to <paramref name="referenceStrike"/>.
    /// </summary>
    /// <param name="strikesAscending">All strikes for the snapshot's tracked range, sorted ascending by Strike.</param>
    /// <param name="referenceStrike">
    /// Typically the ATM strike (nearest to underlying value) — the spec does not mandate a
    /// specific choice of reference strike, only the offset arithmetic relative to whichever
    /// one is used, so callers decide (§7.3 does not name an ATM requirement explicitly, but
    /// ATM is the conventional choice for this kind of writer-exit reading).
    /// </param>
    public static OiBoundaryResult Calculate(IReadOnlyList<StrikeOiRow> strikesAscending, double referenceStrike)
    {
        ArgumentNullException.ThrowIfNull(strikesAscending);
        if (strikesAscending.Count == 0)
            throw new ArgumentException("At least one strike is required.", nameof(strikesAscending));

        foreach (var row in strikesAscending)
            row.Validate();

        for (int i = 1; i < strikesAscending.Count; i++)
        {
            if (strikesAscending[i].Strike <= strikesAscending[i - 1].Strike)
                throw new ArgumentException("Strikes must be strictly ascending.", nameof(strikesAscending));
        }

        int refIndex = strikesAscending
            .Select((row, idx) => (row, idx))
            .OrderBy(x => Math.Abs(x.row.Strike - referenceStrike))
            .First().idx;

        double actualReferenceStrike = strikesAscending[refIndex].Strike;

        // Call Sum: ΔOI at reference + next two strikes above it (call side).
        long callSum = SumInRange(strikesAscending, refIndex, refIndex + 2, r => r.CallOiChange);

        // Put Sum: ΔOI at reference + next two strikes below it (put side).
        long putSum = SumInRange(strikesAscending, refIndex - 2, refIndex, r => r.PutOiChange);

        long difference = callSum - putSum;

        // Call Boundary: ΔOI two strikes above the reference strike (call side).
        long callBoundaryChange = TryGet(strikesAscending, refIndex + 2)?.CallOiChange ?? 0;

        // Put Boundary: ΔOI at the reference strike itself (put side).
        long putBoundaryChange = strikesAscending[refIndex].PutOiChange;

        bool callExits = callSum < 0 || callBoundaryChange < 0;

        // Put Exits mirrors Call Exits' "OR" structure: a negative put-side sum/ΔOI reads as
        // put writers exiting (bearish lean), matching the exit-condition symmetry described
        // in §7.3 ("analogous exit logic for Put Exits").
        bool putExits = putSum < 0 || putBoundaryChange < 0;

        var (upper1, upper2) = TopTwoByOi(strikesAscending, r => r.CallOpenInterest);
        var (lower1, lower2) = TopTwoByOi(strikesAscending, r => r.PutOpenInterest);

        bool callItm = EvaluateFarStrikeItm(
            strikesAscending, refIndex + CallItmFarStrikeOffset,
            writingOi: r => r.PutOpenInterest, oppositeOi: r => r.CallOpenInterest,
            oiChange: r => r.CallOiChange);

        bool putItm = EvaluateFarStrikeItm(
            strikesAscending, refIndex - PutItmFarStrikeOffset,
            writingOi: r => r.CallOpenInterest, oppositeOi: r => r.PutOpenInterest,
            oiChange: r => r.PutOiChange);

        return new OiBoundaryResult(
            ReferenceStrike: actualReferenceStrike,
            CallSum: callSum,
            PutSum: putSum,
            Difference: difference,
            CallBoundaryChange: callBoundaryChange,
            PutBoundaryChange: putBoundaryChange,
            OiUpperBoundaryStrike: upper1?.Strike ?? actualReferenceStrike,
            OiUpperBoundaryOi: upper1?.CallOpenInterest ?? 0,
            OiSecondUpperBoundaryStrike: upper2?.Strike ?? actualReferenceStrike,
            OiSecondUpperBoundaryOi: upper2?.CallOpenInterest ?? 0,
            OiLowerBoundaryStrike: lower1?.Strike ?? actualReferenceStrike,
            OiLowerBoundaryOi: lower1?.PutOpenInterest ?? 0,
            OiSecondLowerBoundaryStrike: lower2?.Strike ?? actualReferenceStrike,
            OiSecondLowerBoundaryOi: lower2?.PutOpenInterest ?? 0,
            CallExits: callExits,
            PutExits: putExits,
            CallItm: callItm,
            PutItm: putItm);
    }

    private static long SumInRange(IReadOnlyList<StrikeOiRow> rows, int fromIndex, int toIndex, Func<StrikeOiRow, long> selector)
    {
        long sum = 0;
        for (int i = Math.Max(0, fromIndex); i <= Math.Min(rows.Count - 1, toIndex); i++)
            sum += selector(rows[i]);
        return sum;
    }

    private static StrikeOiRow? TryGet(IReadOnlyList<StrikeOiRow> rows, int index) =>
        index >= 0 && index < rows.Count ? rows[index] : null;

    private static (StrikeOiRow? First, StrikeOiRow? Second) TopTwoByOi(IReadOnlyList<StrikeOiRow> rows, Func<StrikeOiRow, long> selector)
    {
        var ordered = rows.OrderByDescending(selector).ToList();
        return (ordered.ElementAtOrDefault(0), ordered.ElementAtOrDefault(1));
    }

    /// <summary>
    /// Evaluates the "extreme continuation" condition at a far strike (§7.3): true when the
    /// writing-side OI to opposite-side OI ratio exceeds <see cref="ItmRatioThreshold"/> in
    /// absolute value, or when ΔOI on the opposite side at that far strike is negative
    /// (writers abandoning even far OTM strikes). Returns false when the far strike doesn't
    /// exist in the tracked range — the extreme condition can't be evaluated without it.
    /// </summary>
    private static bool EvaluateFarStrikeItm(
        IReadOnlyList<StrikeOiRow> rows,
        int farIndex,
        Func<StrikeOiRow, long> writingOi,
        Func<StrikeOiRow, long> oppositeOi,
        Func<StrikeOiRow, long> oiChange)
    {
        var far = TryGet(rows, farIndex);
        if (far is null)
            return false;

        long opposite = oppositeOi(far);
        if (opposite != 0)
        {
            double ratio = Math.Abs((double)writingOi(far) / opposite);
            if (ratio > ItmRatioThreshold)
                return true;
        }

        return oiChange(far) < 0;
    }
}
