using Microsoft.Extensions.Logging.Abstractions;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Persistence;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class DataRetentionServiceTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: DataRetentionService");

        suite.Add("Enabled=false runs no deletions at all", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            chainRepo.InsertSnapshotAsync(new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2020, 1, 1),
                CapturedAtUtc = new DateTime(2020, 1, 1, 9, 0, 0, DateTimeKind.Utc), UnderlyingValue = 10000,
            }).GetAwaiter().GetResult();

            var options = new DataRetentionOptions { Enabled = false, Interval = TimeSpan.FromMilliseconds(50), RetentionDays = 1 };
            var service = new DataRetentionService(db.Factory, options, NullLogger<DataRetentionService>.Instance);

            service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            Thread.Sleep(200);
            service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

            var remaining = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, remaining.Count, "a disabled service must not delete anything, however old");
        });

        suite.Add("Deletes snapshots (and their child rows) older than the cutoff, keeps recent ones", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var greeksRepo = new GreeksRepository(db.Factory);
            var oiRepo = new OiAnalyticsRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            var oldSnapshot = new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2020, 1, 1),
                CapturedAtUtc = DateTime.UtcNow.AddDays(-100), UnderlyingValue = 10000,
            };
            oldSnapshot.StrikeRows.Add(new OptionChainStrikeRow
            {
                SnapshotId = 0, StrikePrice = 10000, OptionType = OptionType.CE,
                OpenInterest = 100, ChangeInOpenInterest = 0, LastPrice = 50, TotalTradedVolume = 500,
            });
            long oldSnapshotId = chainRepo.InsertSnapshotAsync(oldSnapshot).GetAwaiter().GetResult();
            var oldRow = chainRepo.GetByIdAsync(oldSnapshotId).GetAwaiter().GetResult()!.StrikeRows[0];
            greeksRepo.InsertManyAsync([new ComputedGreek { StrikeRowId = oldRow.StrikeRowId, Delta = 0.5, Gamma = 0.01, Theta = -1, Vega = 2, ModelVersion = "BSM-1.0", ComputedAtUtc = DateTime.UtcNow.AddDays(-100) }]).GetAwaiter().GetResult();
            oiRepo.InsertAsync(new OiAnalyticsSnapshot
            {
                SnapshotId = oldSnapshotId, Pcr = 1.0, MaxPainStrike = 10000,
                OiUpperBoundaryStrike = 10100, OiUpperBoundaryOi = 100, OiLowerBoundaryStrike = 9900, OiLowerBoundaryOi = 100,
                CallExits = false, PutExits = false, CallItm = false, PutItm = false,
            }).GetAwaiter().GetResult();

            long recentSnapshotId = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3),
                CapturedAtUtc = DateTime.UtcNow.AddHours(-1), UnderlyingValue = 24800,
            }).GetAwaiter().GetResult();

            var options = new DataRetentionOptions { Enabled = true, Interval = TimeSpan.FromMilliseconds(50), RetentionDays = 30 };
            var service = new DataRetentionService(db.Factory, options, NullLogger<DataRetentionService>.Instance);

            service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            Thread.Sleep(250);
            service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

            var remaining = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, remaining.Count, "only the recent snapshot should survive");
            Assert.AreEqual(recentSnapshotId, remaining[0].SnapshotId);

            var oldGreeks = greeksRepo.GetForSnapshotAsync(oldSnapshotId).GetAwaiter().GetResult();
            Assert.AreEqual(0, oldGreeks.Count, "Greeks for the pruned snapshot must be gone too");

            var oldOi = oiRepo.GetForSnapshotAsync(oldSnapshotId).GetAwaiter().GetResult();
            Assert.IsTrue(oldOi is null, "OI analytics for the pruned snapshot must be gone too");
        });

        suite.Add("MarketBiasSnapshots, VpaSignals, and Alerts all survive pruning of their old parent snapshot", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var biasRepo = new MarketBiasRepository(db.Factory);
            var vpaRepo = new VpaSignalRepository(db.Factory);
            var alertRepo = new AlertRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            long oldSnapshotId = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2020, 1, 1),
                CapturedAtUtc = DateTime.UtcNow.AddDays(-100), UnderlyingValue = 10000,
            }).GetAwaiter().GetResult();

            biasRepo.InsertAsync(new MarketBiasSnapshot
            {
                SymbolId = symbolId, SnapshotId = oldSnapshotId, Direction = "Bullish", Score = 0.5, Confidence = 0.5,
                Spot = 10000, FactorsJson = "[]", CreatedAtUtc = DateTime.UtcNow.AddDays(-100),
            }).GetAwaiter().GetResult();

            vpaRepo.InsertAsync(new VpaSignal
            {
                SymbolId = symbolId, SignalType = VpaSignalType.Spring, Direction = Direction.Bullish,
                Rationale = "old spring", BarTimestamp = DateTime.UtcNow.AddDays(-100),
                Open = 10000, High = 10010, Low = 9990, Close = 10005, Volume = 500,
                DetectedAtUtc = DateTime.UtcNow.AddDays(-100),
            }).GetAwaiter().GetResult();

            alertRepo.InsertAsync(new Alert { Channel = AlertChannel.SignalR, Payload = "{}", SentAtUtc = DateTime.UtcNow.AddDays(-100), AckStatus = "Sent" }).GetAwaiter().GetResult();

            var options = new DataRetentionOptions { Enabled = true, Interval = TimeSpan.FromMilliseconds(50), RetentionDays = 30 };
            var service = new DataRetentionService(db.Factory, options, NullLogger<DataRetentionService>.Instance);

            service.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            Thread.Sleep(200);
            service.StopAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsTrue(biasRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult() is not null, "MarketBiasSnapshots must survive pruning of its old parent snapshot");
            Assert.IsTrue(vpaRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult() is not null, "VpaSignals must survive (it never referenced OptionChainSnapshots)");
            Assert.AreEqual(1, alertRepo.GetRecentAsync(10).GetAwaiter().GetResult().Count, "Alerts must survive (it never referenced OptionChainSnapshots)");

            var oldSnapshotStillThere = chainRepo.GetByIdAsync(oldSnapshotId).GetAwaiter().GetResult();
            Assert.IsTrue(oldSnapshotStillThere is null, "the raw snapshot itself should actually be gone -- otherwise this test isn't proving anything");
        });

        suite.Add("Negative RetentionDays throws on validation", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DataRetentionOptions { RetentionDays = 0 }.Validate());
        });

        return suite;
    }
}
