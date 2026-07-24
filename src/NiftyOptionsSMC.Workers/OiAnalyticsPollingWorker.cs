using System.Runtime.CompilerServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Alerting;

// Lets the test project exercise one poll cycle directly (PollOnceAsync) against real,
// TempSqliteDatabase-backed repositories and a fake INseClient — the staleness-skip logic
// added in this file is important enough to verify with a real integration test, not just
// the manual full-stack smoke test this codebase otherwise relies on for the Worker.
[assembly: InternalsVisibleTo("NiftyOptionsSMC.Tests")]

namespace NiftyOptionsSMC.Workers;

/// <summary>Tunables for <see cref="OiAnalyticsPollingWorker"/>.</summary>
public sealed record OiAnalyticsPollingWorkerOptions
{
    /// <summary>
    /// Index symbols to poll. Deliberately index-only for this phase (NIFTY/BANKNIFTY) —
    /// stock-level chains use a different endpoint (GetEquityOptionChainAsync) and are left
    /// for a later phase per the build's own scope note.
    /// </summary>
    public IReadOnlyList<string> IndexSymbols { get; init; } = ["NIFTY", "BANKNIFTY"];

    /// <summary>
    /// Per-symbol polling cadence. §3.5 frames NSE's exchange-side throttle as a hard
    /// ceiling and the sustained safe interval as a *default*, not a constant — 60s is that
    /// default, overridable per deployment.
    /// </summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(60);

    public MarketBiasConfig BiasConfig { get; init; } = new();

    /// <summary>Continuously-compounded annual risk-free rate fed into Black-Scholes-Merton (§7.6). A deployment
    /// config value, not a market-data feed this build integrates — update it as real rates move.</summary>
    public double RiskFreeRate { get; init; } = 0.07;

    /// <summary>Continuous dividend yield fed into Black-Scholes-Merton (§7.6) — see BsmInputs' remarks on the
    /// spot-vs-forward pricing convention choice this represents.</summary>
    public double DividendYield { get; init; } = 0.012;

    /// <summary>How many strikes above/below the ATM reference strike feed the BuildUp factor's near-ATM window (§7.4).</summary>
    public int BuildUpWindowStrikes { get; init; } = 2;

    /// <summary>
    /// How many prior persisted bias readings (plus the current one) feed
    /// <see cref="Application.DecisionSupport.BiasTrendAnalyzer"/>'s lookback window. 5 poll
    /// cycles at the default 60s interval is a 4-minute lookback — short enough to be
    /// responsive, long enough to not just be reading tick noise.
    /// </summary>
    public int BiasTrendWindow { get; init; } = 5;

    public VpaThresholds VpaThresholds { get; init; } = new();

    /// <summary>How many synthetic bars (poll-to-poll intervals) feed the VPA bar series —
    /// needs to comfortably exceed VpaThresholds.LookbackBars so the classifier always has a
    /// real baseline. Default 20 bars at the default 60s poll interval is ~20 minutes.</summary>
    public int VpaBarWindow { get; init; } = 20;

    public void Validate()
    {
        if (IndexSymbols.Count == 0)
            throw new ArgumentException("At least one symbol must be configured.", nameof(IndexSymbols));
        if (IndexSymbols.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Symbol list cannot contain null/blank entries.", nameof(IndexSymbols));
        if (PollInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(PollInterval), PollInterval, "PollInterval must be positive.");
        if (RiskFreeRate is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(RiskFreeRate), RiskFreeRate, "RiskFreeRate should be a decimal in [0,1] (e.g. 0.07 for 7%).");
        if (DividendYield is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(DividendYield), DividendYield, "DividendYield should be a decimal in [0,1].");
        if (BuildUpWindowStrikes < 0)
            throw new ArgumentOutOfRangeException(nameof(BuildUpWindowStrikes), BuildUpWindowStrikes, "BuildUpWindowStrikes cannot be negative.");
        if (BiasTrendWindow < 2)
            throw new ArgumentOutOfRangeException(nameof(BiasTrendWindow), BiasTrendWindow, "BiasTrendWindow must be at least 2 to compare anything.");
        if (VpaBarWindow < 2)
            throw new ArgumentOutOfRangeException(nameof(VpaBarWindow), VpaBarWindow, "VpaBarWindow must be at least 2 to build any bars.");
        VpaThresholds.Validate();
        BiasConfig.Validate();
    }
}

/// <summary>
/// The live pipeline: NSE option chain -> persist snapshot+strikes -> Black-Scholes-Merton
/// Greeks -> Section 7 OI analytics (PCR, Max Pain, boundary/writer-exit signals) -> persist ->
/// real build-up classification against the prior persisted snapshot -> the composite bias ->
/// persist -> dispatch an alert if notable -> notify the dashboard. One independent polling
/// loop per symbol; a single symbol's poll failure is caught and logged, never allowed to
/// take down its own loop (next tick retries) or any other symbol's loop.
/// </summary>
public sealed class OiAnalyticsPollingWorker(
    INseClient nseClient,
    IReferenceDataRepository referenceDataRepository,
    IOptionChainRepository optionChainRepository,
    IGreeksRepository greeksRepository,
    IOiAnalyticsRepository oiAnalyticsRepository,
    IMarketBiasRepository marketBiasRepository,
    IVpaSignalRepository vpaSignalRepository,
    ISignalDefinitionProvider signalDefinitionProvider,
    AlertDispatcher alertDispatcher,
    IDashboardUpdateNotifier dashboardNotifier,
    OiAnalyticsPollingWorkerOptions options,
    ILogger<OiAnalyticsPollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        options.Validate();

        logger.LogInformation(
            "OiAnalyticsPollingWorker starting. Symbols: [{Symbols}], interval: {IntervalSeconds}s.",
            string.Join(", ", options.IndexSymbols), options.PollInterval.TotalSeconds);

        // Ensure every configured symbol has a Symbols row before any loop starts -- the rest
        // of the pipeline (snapshots, bias readings) all foreign-key against SymbolId.
        var symbolIds = new Dictionary<string, long>();
        foreach (var code in options.IndexSymbols)
        {
            long id = await referenceDataRepository.UpsertSymbolAsync(
                new Symbol { Code = code, SymbolType = SymbolType.Index, IsActive = true }, stoppingToken).ConfigureAwait(false);
            symbolIds[code] = id;
        }

        // Independent loop per symbol, staggered on startup so N symbols don't all hit NSE in
        // the same instant -- SlidingWindowRateLimiter inside NseClient protects the hard
        // ceiling regardless; this just avoids an unnecessary startup burst.
        var loops = options.IndexSymbols
            .Select((symbol, index) => RunSymbolLoopAsync(symbol, symbolIds[symbol], TimeSpan.FromSeconds(index * 2), stoppingToken))
            .ToArray();

        await Task.WhenAll(loops).ConfigureAwait(false);
    }

    private async Task RunSymbolLoopAsync(string symbol, long symbolId, TimeSpan initialDelay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(initialDelay, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.PollInterval);

        do
        {
            try
            {
                await PollOnceAsync(symbol, symbolId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A bad cycle for one symbol must never take down its own loop (or any other
                // symbol's) -- log it and let the next tick try again.
                logger.LogError(ex, "Poll cycle failed for {Symbol}; will retry next interval.", symbol);
            }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    internal async Task PollOnceAsync(string symbol, long symbolId, CancellationToken ct)
    {
        var chain = await nseClient.GetIndexOptionChainAsync(symbol, ct).ConfigureAwait(false);

        if (chain.Records.ExpiryDates.Count == 0 || chain.Records.Data.Count == 0)
        {
            logger.LogWarning("Empty option chain for {Symbol}; skipping this cycle.", symbol);
            return;
        }

        // NSE's un-filtered option-chain response mixes every listed expiry's strikes into
        // one `data` array -- the nearest expiry is index 0 of `expiryDates`.
        string nearestExpiryText = chain.Records.ExpiryDates[0];
        var expiryDate = DateOnly.ParseExact(nearestExpiryText, "dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture);

        var entriesForExpiry = chain.Records.Data.Where(d => d.ExpiryDate == nearestExpiryText).ToList();
        if (entriesForExpiry.Count == 0)
        {
            logger.LogWarning("No strikes found for {Symbol} nearest expiry {Expiry}; skipping.", symbol, nearestExpiryText);
            return;
        }

        double spot = chain.Records.UnderlyingValue;
        var capturedAt = DateTime.UtcNow;

        // Fetch the prior snapshot BEFORE inserting the new one -- this is what makes real
        // build-up classification (Section 7.4) possible, comparing this poll's price against
        // the last persisted one for the same strike+leg.
        var previousSnapshot = await optionChainRepository.GetLatestSnapshotAsync(symbolId, expiryDate, ct).ConfigureAwait(false);

        // NSE does not refresh its own data every second -- outside active market hours (or
        // simply between the exchange's own internal refresh ticks) two consecutive polls can
        // return byte-identical `records`, including this same `timestamp` string, even though
        // our own poll clock (capturedAt) always advances. Treating a replayed response as a
        // genuine new data point would corrupt Volume Price Analysis's volume-delta calculation
        // (a delta of 0 from "no new data" looks identical to a delta of 0 from "real,
        // low-activity trading" -- but they mean very different things) and could pollute the
        // build-up/bias history with duplicate, non-independent readings. Skip the rest of this
        // cycle entirely rather than risk a false signal from stale data.
        if (previousSnapshot is not null
            && !string.IsNullOrEmpty(previousSnapshot.NseReportedTimestamp)
            && previousSnapshot.NseReportedTimestamp == chain.Records.Timestamp)
        {
            logger.LogDebug(
                "{Symbol} NSE response unchanged since last poll (timestamp '{Timestamp}') -- skipping this cycle to avoid a false signal from stale data.",
                symbol, chain.Records.Timestamp);
            return;
        }

        var previousPricesByKey = (previousSnapshot?.StrikeRows ?? [])
            .ToDictionary(r => (r.StrikePrice, r.OptionType), r => r.LastPrice);

        var strikeEntities = new List<OptionChainStrikeRow>();
        var oiRows = new List<StrikeOiRow>();

        foreach (var entry in entriesForExpiry.OrderBy(e => e.StrikePrice))
        {
            if (entry.CE is { } ce)
                strikeEntities.Add(MapLeg(entry.StrikePrice, OptionType.CE, ce));
            if (entry.PE is { } pe)
                strikeEntities.Add(MapLeg(entry.StrikePrice, OptionType.PE, pe));

            oiRows.Add(new StrikeOiRow(
                Strike: entry.StrikePrice,
                CallOpenInterest: entry.CE?.OpenInterest ?? 0,
                CallOiChange: entry.CE?.ChangeInOpenInterest ?? 0,
                CallLastPrice: entry.CE?.LastPrice ?? 0,
                PutOpenInterest: entry.PE?.OpenInterest ?? 0,
                PutOiChange: entry.PE?.ChangeInOpenInterest ?? 0,
                PutLastPrice: entry.PE?.LastPrice ?? 0));
        }

        if (oiRows.Count == 0)
        {
            logger.LogWarning("No usable strike rows for {Symbol}; skipping.", symbol);
            return;
        }

        double pcr;
        try
        {
            pcr = PcrCalculator.Calculate(oiRows);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "PCR undefined for {Symbol} this cycle (zero total call OI); skipping.", symbol);
            return;
        }

        double maxPain = MaxPainCalculator.CalculateMaxPainStrike(oiRows);
        var oiBoundary = OiBoundaryCalculator.Calculate(oiRows, referenceStrike: spot);

        // --- Persist the snapshot + strike rows ---------------------------------------------
        var snapshotEntity = new OptionChainSnapshot
        {
            SymbolId = symbolId,
            ExpiryDate = expiryDate,
            CapturedAtUtc = capturedAt,
            UnderlyingValue = spot,
            NseReportedTimestamp = chain.Records.Timestamp,
        };
        snapshotEntity.StrikeRows.AddRange(strikeEntities);

        long snapshotId = await optionChainRepository.InsertSnapshotAsync(snapshotEntity, ct).ConfigureAwait(false);

        // --- Greeks (Section 7.6) -- computed in-house since NSE reports none ---------------
        double timeToExpiryYears = Math.Max((expiryDate.ToDateTime(TimeOnly.MinValue) - capturedAt).TotalDays, 0.5) / 365.0;
        var greeks = new List<ComputedGreek>();
        // Re-fetch to get real, DB-assigned StrikeRowIds for the rows we just inserted.
        var persistedRows = (await optionChainRepository.GetLatestSnapshotAsync(symbolId, expiryDate, ct).ConfigureAwait(false))?.StrikeRows ?? [];
        foreach (var row in persistedRows)
        {
            // NSE reports IV as a percentage; fall back to a coarse default only when IV is missing/zero.
            double iv = (row.ImpliedVolatility is > 0 ? row.ImpliedVolatility.Value : 15.0) / 100.0;
            try
            {
                var bsmInputs = new BsmInputs(spot, row.StrikePrice, timeToExpiryYears, options.RiskFreeRate, options.DividendYield, iv);
                var g = BlackScholesMerton.ComputeGreeks(bsmInputs, row.OptionType);
                greeks.Add(new ComputedGreek
                {
                    StrikeRowId = row.StrikeRowId,
                    Delta = g.Delta,
                    Gamma = g.Gamma,
                    Theta = g.Theta,
                    Vega = g.Vega,
                    ModelVersion = g.ModelVersion,
                    ComputedAtUtc = g.ComputedAtUtc,
                });
            }
            catch (ArgumentOutOfRangeException)
            {
                // A malformed single strike must not abort Greeks for the rest of the chain.
            }
        }

        if (greeks.Count > 0)
            await greeksRepository.InsertManyAsync(greeks, ct).ConfigureAwait(false);

        // --- OI analytics (Section 7) --------------------------------------------------------
        var oiAnalyticsEntity = new OiAnalyticsSnapshot
        {
            SnapshotId = snapshotId,
            Pcr = pcr,
            MaxPainStrike = maxPain,
            OiUpperBoundaryStrike = oiBoundary.OiUpperBoundaryStrike,
            OiUpperBoundaryOi = oiBoundary.OiUpperBoundaryOi,
            OiLowerBoundaryStrike = oiBoundary.OiLowerBoundaryStrike,
            OiLowerBoundaryOi = oiBoundary.OiLowerBoundaryOi,
            CallExits = oiBoundary.CallExits,
            PutExits = oiBoundary.PutExits,
            CallItm = oiBoundary.CallItm,
            PutItm = oiBoundary.PutItm,
        };
        await oiAnalyticsRepository.InsertAsync(oiAnalyticsEntity, ct).ConfigureAwait(false);

        // --- Real build-up classification against the prior snapshot (Section 7.4) ---------
        var nearAtmBuildUps = ComputeNearAtmBuildUps(oiRows, oiBoundary.ReferenceStrike, previousPricesByKey);
        bool haveBuildUpHistory = previousSnapshot is not null;

        // --- Volume Price Analysis (Coulling/Wyckoff) ---------------------------------------
        // Bars are built from this symbol's recent snapshot history regardless of expiry (see
        // GetRecentSnapshotsBySymbolAsync's remarks) — the just-inserted snapshot is included
        // automatically since it's already persisted by this point.
        VpaSignalResult? vpaSignal = null;
        try
        {
            var recentSnapshotsForBars = await optionChainRepository
                .GetRecentSnapshotsBySymbolAsync(symbolId, options.VpaBarWindow, ct)
                .ConfigureAwait(false);

            // Repository returns newest-first; BarAggregator needs oldest-first to build bars forward in time.
            var bars = BarAggregator.BuildBars(recentSnapshotsForBars.Reverse().ToList());

            if (bars.Count > 0)
            {
                var barsNewestFirst = bars.Reverse().ToList();
                vpaSignal = VolumePriceAnalyzer.Analyze(barsNewestFirst, options.VpaThresholds);

                if (vpaSignal.SignalType != VpaSignalType.None)
                {
                    var latestBar = barsNewestFirst[0];
                    await vpaSignalRepository.InsertAsync(new VpaSignal
                    {
                        SymbolId = symbolId,
                        SignalType = vpaSignal.SignalType,
                        Direction = vpaSignal.Direction,
                        Rationale = vpaSignal.Rationale,
                        BarTimestamp = latestBar.Timestamp,
                        Open = latestBar.Open,
                        High = latestBar.High,
                        Low = latestBar.Low,
                        Close = latestBar.Close,
                        Volume = latestBar.Volume,
                        DetectedAtUtc = capturedAt,
                    }, ct).ConfigureAwait(false);

                    logger.LogInformation("{Symbol} VPA signal: {SignalType} ({Direction}) — {Rationale}",
                        symbol, vpaSignal.SignalType, vpaSignal.Direction, vpaSignal.Rationale);
                }
            }
        }
        catch (Exception ex)
        {
            // VPA is one input among several — a failure here must never take down the rest
            // of the poll cycle (OI analytics/bias/alerting have already succeeded by this
            // point and should still be usable).
            logger.LogWarning(ex, "VPA computation failed for {Symbol} this cycle; continuing without it.", symbol);
        }

        // --- Composite bias (DecisionSupport) ------------------------------------------------
        // Re-read from SignalDefinitions every cycle rather than trusting options.BiasConfig
        // (the value resolved once at process startup) -- without this, editing a weight via
        // SignalDefinitions while the app is running would have zero effect until the next
        // restart, which quietly breaks the entire point of storing these as live, operator-
        // tunable data instead of compiled config (see MarketBiasConfigFactory's own remarks,
        // and docs/BUILD-NOTES.md / README.md's "editable... without a rebuild" claim -- that
        // claim is only true with this refresh in place). A local SQLite read is cheap enough
        // to do unconditionally every poll cycle; if it fails for any reason (a locked file,
        // say), fall back to options.BiasConfig rather than let a config-refresh hiccup abort
        // an otherwise-healthy poll cycle.
        MarketBiasConfig biasConfig;
        try
        {
            biasConfig = await MarketBiasConfigFactory.FromSignalDefinitionsAsync(signalDefinitionProvider, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to refresh bias config from SignalDefinitions for {Symbol} this cycle; using the last-known config instead.", symbol);
            biasConfig = options.BiasConfig;
        }

        var bias = MarketBiasCalculator.Calculate(
            pcr, maxPain, spot, oiBoundary,
            haveBuildUpHistory ? nearAtmBuildUps : [],
            biasConfig,
            vpaSignal);

        // Trend needs the PRIOR readings, so fetch before persisting this cycle's own —
        // otherwise "current" would appear twice in its own history window.
        var priorBiasHistory = await marketBiasRepository.GetRecentAsync(symbolId, options.BiasTrendWindow - 1, ct).ConfigureAwait(false);
        var scoresNewestFirst = new List<double> { bias.Score };
        scoresNewestFirst.AddRange(priorBiasHistory.Select(h => h.Score));
        var trend = BiasTrendAnalyzer.Analyze(scoresNewestFirst);

        await marketBiasRepository.InsertAsync(new MarketBiasSnapshot
        {
            SymbolId = symbolId,
            SnapshotId = snapshotId,
            Direction = bias.Direction.ToString(),
            Score = bias.Score,
            Confidence = bias.Confidence,
            Spot = spot,
            FactorsJson = System.Text.Json.JsonSerializer.Serialize(bias.Factors),
            CreatedAtUtc = capturedAt,
        }, ct).ConfigureAwait(false);

        logger.LogInformation(
            "{Symbol} [{Expiry}] spot={Spot:F1} PCR={Pcr:F3} MaxPain={MaxPain:F0} BuildUpHistory={HaveHistory} VPA={VpaSignal} => Bias={Direction} Score={Score:F3} Confidence={Confidence:F2} Trend={Trend} ({TrendRationale})",
            symbol, nearestExpiryText, spot, pcr, maxPain, haveBuildUpHistory, vpaSignal?.SignalType.ToString() ?? "n/a", bias.Direction, bias.Score, bias.Confidence, trend.Trend, trend.Rationale);

        // --- Alerting + dashboard push --------------------------------------------------------
        await alertDispatcher.DispatchIfNotableAsync(symbol, bias, trend, ct).ConfigureAwait(false);
        await dashboardNotifier.NotifySymbolUpdatedAsync(symbol).ConfigureAwait(false);
    }

    private List<BuildUpType> ComputeNearAtmBuildUps(
        IReadOnlyList<StrikeOiRow> currentRowsAscending,
        double referenceStrike,
        IReadOnlyDictionary<(double Strike, OptionType Type), double> previousPricesByKey)
    {
        if (previousPricesByKey.Count == 0)
            return [];

        int refIndex = currentRowsAscending
            .Select((row, idx) => (row, idx))
            .OrderBy(x => Math.Abs(x.row.Strike - referenceStrike))
            .First().idx;

        int lo = Math.Max(0, refIndex - options.BuildUpWindowStrikes);
        int hi = Math.Min(currentRowsAscending.Count - 1, refIndex + options.BuildUpWindowStrikes);

        var results = new List<BuildUpType>();
        for (int i = lo; i <= hi; i++)
        {
            var row = currentRowsAscending[i];

            if (previousPricesByKey.TryGetValue((row.Strike, OptionType.CE), out double prevCallPrice))
                results.Add(BuildUpClassifier.Classify(row.CallLastPrice - prevCallPrice, row.CallOiChange));

            if (previousPricesByKey.TryGetValue((row.Strike, OptionType.PE), out double prevPutPrice))
                results.Add(BuildUpClassifier.Classify(row.PutLastPrice - prevPutPrice, row.PutOiChange));
        }

        return results;
    }

    private static OptionChainStrikeRow MapLeg(double strike, OptionType type, OptionLegData leg) => new()
    {
        SnapshotId = 0, // placeholder -- OptionChainRepository.InsertSnapshotAsync binds the real, DB-generated SnapshotId itself.
        StrikePrice = strike,
        OptionType = type,
        OpenInterest = leg.OpenInterest,
        ChangeInOpenInterest = leg.ChangeInOpenInterest,
        LastPrice = leg.LastPrice,
        ImpliedVolatility = leg.ImpliedVolatility,
        TotalTradedVolume = leg.TotalTradedVolume,
        BidPrice = leg.BidPrice,
        BidQty = leg.BidQty,
        AskPrice = leg.AskPrice,
        AskQty = leg.AskQty,
    };
}
