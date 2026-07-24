using Microsoft.Extensions.Logging.Abstractions;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Alerting;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.Persistence;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Workers;

public static class OiAnalyticsPollingWorkerStalenessTests
{
    private static OptionChainResponse BuildChainResponse(string nseTimestamp, double underlyingValue, long callOi = 800000, long putOi = 700000, long callVolume = 2000000, long putVolume = 1900000)
    {
        var ce = new OptionLegData(callOi, 1000, 140.0, 13.5, callVolume, 300, 139.5, 450, 140.5);
        var pe = new OptionLegData(putOi, -500, 128.0, 13.6, putVolume, 280, 127.5, 320, 128.5);
        var entry = new OptionChainStrikeEntry(24800, "03-Jul-2026", ce, pe);
        var records = new OptionChainRecords(["03-Jul-2026"], underlyingValue, nseTimestamp, [entry]);
        return new OptionChainResponse(records);
    }

    private static NiftyOptionsSMC.Workers.OiAnalyticsPollingWorker BuildWorker(
        TempSqliteDatabase db,
        FakeNseClient nseClient,
        NiftyOptionsSMC.Workers.OiAnalyticsPollingWorkerOptions? options = null)
    {
        var referenceDataRepo = new ReferenceDataRepository(db.Factory);
        var optionChainRepo = new OptionChainRepository(db.Factory);
        var greeksRepo = new GreeksRepository(db.Factory);
        var oiAnalyticsRepo = new OiAnalyticsRepository(db.Factory);
        var marketBiasRepo = new MarketBiasRepository(db.Factory);
        var vpaSignalRepo = new VpaSignalRepository(db.Factory);
        var alertRepo = new AlertRepository(db.Factory);
        var signalDefinitionProvider = new SignalDefinitionProvider(db.Factory);

        var dispatcher = new AlertDispatcher([], alertRepo, new AlertThresholds(), NullLogger<AlertDispatcher>.Instance);
        var notifier = new DashboardUpdateNotifier(NullLogger<DashboardUpdateNotifier>.Instance);

        return new NiftyOptionsSMC.Workers.OiAnalyticsPollingWorker(
            nseClient, referenceDataRepo, optionChainRepo, greeksRepo, oiAnalyticsRepo,
            marketBiasRepo, vpaSignalRepo, signalDefinitionProvider, dispatcher, notifier,
            options ?? new NiftyOptionsSMC.Workers.OiAnalyticsPollingWorkerOptions(),
            NullLogger<NiftyOptionsSMC.Workers.OiAnalyticsPollingWorker>.Instance);
    }

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Workers: OiAnalyticsPollingWorker staleness detection (integration)");

        suite.Add("A fresh NSE response (different timestamp) is persisted as a new snapshot", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();
            var worker = BuildWorker(db, nseClient);
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:15:00", 24800);
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:16:00", 24810); // genuinely new timestamp
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count, "two genuinely distinct NSE timestamps should produce two persisted snapshots");
        });

        suite.Add("A repeated NSE response (identical timestamp) is NOT persisted as a second snapshot", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();
            var worker = BuildWorker(db, nseClient);
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            var staleResponse = BuildChainResponse("06-Jul-2026 09:15:00", 24800);
            nseClient.NextIndexResponse = staleResponse;
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            // Same NSE-reported timestamp on the second poll -- simulates NSE returning a
            // cached/unrefreshed response (e.g. outside market hours).
            nseClient.NextIndexResponse = staleResponse;
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, recent.Count, "a replayed identical NSE timestamp must not create a second, misleading snapshot");
        });

        suite.Add("The first-ever poll (no prior snapshot) always persists, regardless of timestamp", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();
            var worker = BuildWorker(db, nseClient);
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:15:00", 24800);
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, recent.Count);
        });

        suite.Add("A persisted snapshot's NseReportedTimestamp matches what the fake NSE client returned", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();
            var worker = BuildWorker(db, nseClient);
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:15:00", 24800);
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var latest = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 1).GetAwaiter().GetResult().Single();
            Assert.AreEqual("06-Jul-2026 09:15:00", latest.NseReportedTimestamp);
        });

        suite.Add("Three polls (fresh, stale-repeat, fresh again) persist exactly two snapshots", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();
            var worker = BuildWorker(db, nseClient);
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            var t1 = BuildChainResponse("06-Jul-2026 09:15:00", 24800);
            nseClient.NextIndexResponse = t1;
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = t1; // repeated / stale
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:16:00", 24815); // genuinely fresh again
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count);
        });

        suite.Add("Editing SignalDefinitions between two poll cycles changes the second cycle's bias score without a restart", () =>
        {
            using var db = new TempSqliteDatabase();
            var nseClient = new FakeNseClient();

            // Isolate every factor except PCR so the score is fully attributable to the one
            // weight this test edits mid-run.
            var isolatedConfig = new NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfig(
                PcrWeight: 1.0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0,
                BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0);
            var workerOptions = new NiftyOptionsSMC.Workers.OiAnalyticsPollingWorkerOptions { BiasConfig = isolatedConfig };
            var worker = BuildWorker(db, nseClient, workerOptions);

            var refRepo = new ReferenceDataRepository(db.Factory);
            var biasRepo = new MarketBiasRepository(db.Factory);
            var signalDefinitionProvider = new SignalDefinitionProvider(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            // Seed SignalDefinitions with the SAME isolated config the worker was constructed
            // with (using the factory's own key constants, not hand-typed strings, so this
            // test can't silently drift out of sync with a future key rename), so the very
            // first poll's live-refresh doesn't change behavior out from under this test
            // before it even starts editing anything.
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.PcrWeightKey, "1.0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.MaxPainWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.OiBoundarySkewWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.WriterExitWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.BuildUpWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.ItmContinuationWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.VpaWeightKey, "0").GetAwaiter().GetResult();
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.PcrNeutralBaselineKey, "1.0").GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:15:00", 24800, callOi: 800000, putOi: 800000); // PCR = 1.0 -> matches neutral baseline
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var firstReading = biasRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult()!;

            // Now edit the PCR neutral baseline live, mid-run, via the exact same mechanism an
            // operator would use (a direct SignalDefinitions update) -- no restart, no new
            // worker instance, no re-registration in DI.
            signalDefinitionProvider.SetAsync(NiftyOptionsSMC.Application.DecisionSupport.MarketBiasConfigFactory.PcrNeutralBaselineKey, "2.0").GetAwaiter().GetResult();

            nseClient.NextIndexResponse = BuildChainResponse("06-Jul-2026 09:16:00", 24800, callOi: 800000, putOi: 800000); // same PCR=1.0, but baseline moved
            worker.PollOnceAsync("NIFTY", symbolId, CancellationToken.None).GetAwaiter().GetResult();

            var secondReading = biasRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult()!;

            Assert.AreEqual(0.0, firstReading.Score, tolerance: 1e-6, message: "PCR=1.0 against baseline=1.0 should score exactly neutral");
            Assert.IsTrue(secondReading.Score < -0.1,
                $"after moving the neutral baseline live to 2.0, the same PCR=1.0 reading should now score bearish (PCR is now well below the new baseline), got {secondReading.Score}");
        });

        return suite;
    }
}
