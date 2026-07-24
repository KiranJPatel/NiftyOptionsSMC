using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Application.DecisionSupport;

/// <summary>
/// Closes the loop between <see cref="MarketBiasConfig"/>'s documented defaults and this
/// codebase's anti-hardcoding rule: once persistence lands, every weight/sensitivity this
/// calculator uses becomes an operator-editable row in SignalDefinitions instead of a
/// value baked into a deployed binary. Missing keys fall back to <see cref="MarketBiasConfig"/>'s
/// own defaults rather than throwing — a fresh install with an empty SignalDefinitions table
/// should still produce a usable (if unturned) bias reading, not an exception.
/// </summary>
public static class MarketBiasConfigFactory
{
    public const string PcrWeightKey = "Bias.Weight.Pcr";
    public const string PcrNeutralBaselineKey = "Bias.PcrNeutralBaseline";
    public const string PcrSensitivityKey = "Bias.Sensitivity.Pcr";
    public const string MaxPainWeightKey = "Bias.Weight.MaxPain";
    public const string MaxPainSensitivityPointsKey = "Bias.Sensitivity.MaxPainPoints";
    public const string OiBoundarySkewWeightKey = "Bias.Weight.OiBoundarySkew";
    public const string OiBoundarySensitivityKey = "Bias.Sensitivity.OiBoundary";
    public const string WriterExitWeightKey = "Bias.Weight.WriterExit";
    public const string BuildUpWeightKey = "Bias.Weight.BuildUp";
    public const string ItmContinuationWeightKey = "Bias.Weight.ItmContinuation";
    public const string VpaWeightKey = "Bias.Weight.Vpa";
    public const string NeutralBandHalfWidthKey = "Bias.NeutralBandHalfWidth";

    public static async Task<MarketBiasConfig> FromSignalDefinitionsAsync(ISignalDefinitionProvider provider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var fallback = new MarketBiasConfig();

        var config = new MarketBiasConfig(
            PcrWeight: await provider.TryGetDoubleAsync(PcrWeightKey, ct).ConfigureAwait(false) ?? fallback.PcrWeight,
            PcrNeutralBaseline: await provider.TryGetDoubleAsync(PcrNeutralBaselineKey, ct).ConfigureAwait(false) ?? fallback.PcrNeutralBaseline,
            PcrSensitivity: await provider.TryGetDoubleAsync(PcrSensitivityKey, ct).ConfigureAwait(false) ?? fallback.PcrSensitivity,
            MaxPainWeight: await provider.TryGetDoubleAsync(MaxPainWeightKey, ct).ConfigureAwait(false) ?? fallback.MaxPainWeight,
            MaxPainSensitivityPoints: await provider.TryGetDoubleAsync(MaxPainSensitivityPointsKey, ct).ConfigureAwait(false) ?? fallback.MaxPainSensitivityPoints,
            OiBoundarySkewWeight: await provider.TryGetDoubleAsync(OiBoundarySkewWeightKey, ct).ConfigureAwait(false) ?? fallback.OiBoundarySkewWeight,
            OiBoundarySensitivity: await provider.TryGetDoubleAsync(OiBoundarySensitivityKey, ct).ConfigureAwait(false) ?? fallback.OiBoundarySensitivity,
            WriterExitWeight: await provider.TryGetDoubleAsync(WriterExitWeightKey, ct).ConfigureAwait(false) ?? fallback.WriterExitWeight,
            BuildUpWeight: await provider.TryGetDoubleAsync(BuildUpWeightKey, ct).ConfigureAwait(false) ?? fallback.BuildUpWeight,
            ItmContinuationWeight: await provider.TryGetDoubleAsync(ItmContinuationWeightKey, ct).ConfigureAwait(false) ?? fallback.ItmContinuationWeight,
            VpaWeight: await provider.TryGetDoubleAsync(VpaWeightKey, ct).ConfigureAwait(false) ?? fallback.VpaWeight,
            NeutralBandHalfWidth: await provider.TryGetDoubleAsync(NeutralBandHalfWidthKey, ct).ConfigureAwait(false) ?? fallback.NeutralBandHalfWidth);

        // Fail loudly here rather than downstream in Calculate() — an operator who mistypes a
        // SignalDefinitions row should see the problem at the point the config was loaded.
        config.Validate();
        return config;
    }

    /// <summary>
    /// Seeds every key this factory reads with <see cref="MarketBiasConfig"/>'s documented
    /// defaults, skipping any key that already has a value — safe to call on every startup.
    /// Gives the operator a full, self-documenting set of rows to tune from immediately,
    /// instead of an empty table they'd have to know the key names for.
    /// </summary>
    public static async Task SeedDefaultsAsync(ISignalDefinitionProvider provider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var d = new MarketBiasConfig();

        await SeedIfMissingAsync(provider, PcrWeightKey, d.PcrWeight, "Weight of the PCR factor in the composite market-bias score (§7.1).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, PcrNeutralBaselineKey, d.PcrNeutralBaseline, "PCR value treated as neutral (no lean either way).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, PcrSensitivityKey, d.PcrSensitivity, "tanh normalization scale for the PCR factor — larger means PCR needs to move further from baseline to saturate.", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, MaxPainWeightKey, d.MaxPainWeight, "Weight of the Max Pain 'magnet' factor (§7.2) — set to 0 to disable this contested heuristic entirely.", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, MaxPainSensitivityPointsKey, d.MaxPainSensitivityPoints, "tanh normalization scale, in index points, for the Max Pain proximity factor.", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, OiBoundarySkewWeightKey, d.OiBoundarySkewWeight, "Weight of the Call/Put ΔOI boundary-skew factor (§7.3).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, OiBoundarySensitivityKey, d.OiBoundarySensitivity, "tanh normalization scale, in ΔOI contracts, for the OI boundary skew factor.", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, WriterExitWeightKey, d.WriterExitWeight, "Weight of the one-sided writer-exit factor (§7.3 CallExits/PutExits).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, BuildUpWeightKey, d.BuildUpWeight, "Weight of the near-ATM build-up-matrix aggregate factor (§7.4).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, ItmContinuationWeightKey, d.ItmContinuationWeight, "Weight of the extreme ITM continuation factor (§7.3 CallItm/PutItm).", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, VpaWeightKey, d.VpaWeight, "Weight of the Volume Price Analysis factor (Coulling/Wyckoff) — set to 0 to disable.", ct).ConfigureAwait(false);
        await SeedIfMissingAsync(provider, NeutralBandHalfWidthKey, d.NeutralBandHalfWidth, "Composite scores with |Score| at or below this are reported as Neutral rather than a weak Bullish/Bearish.", ct).ConfigureAwait(false);
    }

    private static async Task SeedIfMissingAsync(ISignalDefinitionProvider provider, string key, double defaultValue, string description, CancellationToken ct)
    {
        var existing = await provider.TryGetValueAsync(key, ct).ConfigureAwait(false);
        if (existing is null)
            await provider.SetAsync(key, defaultValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture), description, ct).ConfigureAwait(false);
    }
}
