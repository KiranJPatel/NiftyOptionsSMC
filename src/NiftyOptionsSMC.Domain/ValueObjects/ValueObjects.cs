using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Domain.ValueObjects;

/// <summary>
/// Date-effective lot size for a symbol (§3.6). Never a literal in code — always looked
/// up from the LotSizes table for a specific as-of date, because NSE revises lot sizes
/// periodically (and different contract tenors of the same index can be on different
/// revision timelines).
/// </summary>
public sealed record LotSize(
    long LotSizeId,
    long SymbolId,
    int LotSizeValue,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string? SourceCircular)
{
    /// <summary>True if this lot size row is the one in force on <paramref name="asOf"/>.</summary>
    public bool IsEffectiveOn(DateOnly asOf) =>
        asOf >= EffectiveFrom && (EffectiveTo is null || asOf <= EffectiveTo.Value);
}

/// <summary>
/// Date-effective expiry-weekday convention for a symbol + contract tenor (§3.7). NSE has
/// changed this weekday exchange-wide before (Thursday → Tuesday, effective Sep 2025) and
/// individual indices have had their weekly contracts discontinued outright — so this is
/// versioned exactly like lot size, and "next Thursday"/"next Tuesday" must never be
/// hardcoded anywhere that computes an expiry date.
/// </summary>
public sealed record ExpiryConvention(
    long ExpiryConventionId,
    long SymbolId,
    ContractType ContractType,
    DayOfWeek ExpiryWeekday,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string? SourceCircular)
{
    public bool IsEffectiveOn(DateOnly asOf) =>
        asOf >= EffectiveFrom && (EffectiveTo is null || asOf <= EffectiveTo.Value);
}

/// <summary>
/// Option Greeks, always computed in-house (§3.2 / §7.6) since NSE's own option-chain
/// endpoint reports implied volatility and OI/price/volume only — never delta, gamma,
/// theta, or vega.
/// </summary>
public sealed record Greeks(
    double Delta,
    double Gamma,
    double Theta,
    double Vega,
    string ModelVersion,
    DateTime ComputedAtUtc);
