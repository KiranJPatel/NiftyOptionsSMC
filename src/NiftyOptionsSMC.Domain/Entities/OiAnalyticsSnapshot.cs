namespace NiftyOptionsSMC.Domain.Entities;

/// <summary>
/// Persisted Greeks for one strike row, always computed in-house via Black-Scholes-Merton
/// (§7.6) — never sourced from NSE, which reports none.
/// </summary>
public sealed class ComputedGreek
{
    public long ComputedGreekId { get; set; }
    public required long StrikeRowId { get; set; }
    public required double Delta { get; set; }
    public required double Gamma { get; set; }
    public required double Theta { get; set; }
    public required double Vega { get; set; }
    public required string ModelVersion { get; set; }   // e.g. 'BSM-1.0'
    public required DateTime ComputedAtUtc { get; set; }
}

/// <summary>
/// Derived per-snapshot OI analytics (§7): PCR, Max Pain, OI boundaries, and the writer-exit
/// / ITM continuation flags from §7.3.
/// </summary>
public sealed class OiAnalyticsSnapshot
{
    public long OiAnalyticsId { get; set; }
    public required long SnapshotId { get; set; }
    public required double Pcr { get; set; }
    public required double MaxPainStrike { get; set; }

    public required double OiUpperBoundaryStrike { get; set; }
    public required long OiUpperBoundaryOi { get; set; }
    public required double OiLowerBoundaryStrike { get; set; }
    public required long OiLowerBoundaryOi { get; set; }

    public required bool CallExits { get; set; }
    public required bool PutExits { get; set; }
    public required bool CallItm { get; set; }
    public required bool PutItm { get; set; }
}
