using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class OptionChainAndAnalyticsRepositoryTests
{
    private static OptionChainSnapshot BuildSnapshot(long symbolId, DateOnly expiry, DateTime capturedAt, double spot, string nseTimestamp = "06-Jul-2026 10:00:00")
    {
        var snapshot = new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = expiry, CapturedAtUtc = capturedAt, UnderlyingValue = spot, NseReportedTimestamp = nseTimestamp };
        snapshot.StrikeRows.Add(new OptionChainStrikeRow
        {
            SnapshotId = 0, StrikePrice = 24800, OptionType = OptionType.CE,
            OpenInterest = 812345, ChangeInOpenInterest = 45210, LastPrice = 142.35,
            ImpliedVolatility = 13.42, TotalTradedVolume = 2210394,
            BidPrice = 141.9, BidQty = 300, AskPrice = 142.8, AskQty = 450,
        });
        snapshot.StrikeRows.Add(new OptionChainStrikeRow
        {
            SnapshotId = 0, StrikePrice = 24800, OptionType = OptionType.PE,
            OpenInterest = 723456, ChangeInOpenInterest = -8000, LastPrice = 128.75,
            ImpliedVolatility = 13.55, TotalTradedVolume = 1980123,
            BidPrice = 128.2, BidQty = 280, AskPrice = 129.1, AskQty = 320,
        });
        return snapshot;
    }

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: OptionChain + Greeks + OiAnalytics Repositories");

        suite.Add("InsertSnapshotAsync then GetByIdAsync round-trips snapshot and strike rows", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);

            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();
            var expiry = new DateOnly(2026, 7, 3);
            var capturedAt = new DateTime(2026, 7, 6, 10, 0, 0, DateTimeKind.Utc);

            long snapshotId = chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, expiry, capturedAt, 24818.4)).GetAwaiter().GetResult();
            Assert.IsTrue(snapshotId > 0);

            var fetched = chainRepo.GetByIdAsync(snapshotId).GetAwaiter().GetResult();
            Assert.IsTrue(fetched is not null);
            Assert.AreEqual(symbolId, fetched!.SymbolId);
            Assert.AreEqual(expiry, fetched.ExpiryDate);
            Assert.AreEqual(24818.4, fetched.UnderlyingValue, tolerance: 1e-9);
            Assert.AreEqual("06-Jul-2026 10:00:00", fetched.NseReportedTimestamp);
            Assert.AreEqual(2, fetched.StrikeRows.Count);

            var ceRow = fetched.StrikeRows.Single(r => r.OptionType == OptionType.CE);
            Assert.AreEqual(812345L, ceRow.OpenInterest);
            Assert.AreEqual(45210L, ceRow.ChangeInOpenInterest);
            Assert.AreEqual(142.35, ceRow.LastPrice, tolerance: 1e-9);
            Assert.AreEqual(13.42, ceRow.ImpliedVolatility!.Value, tolerance: 1e-9);
            Assert.AreEqual(300L, ceRow.BidQty!.Value);
        });

        suite.Add("GetLatestSnapshotAsync returns the most recently captured snapshot for the symbol+expiry", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();
            var expiry = new DateOnly(2026, 7, 3);

            chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, expiry, new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), 24700)).GetAwaiter().GetResult();
            long latestId = chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, expiry, new DateTime(2026, 7, 6, 10, 0, 0, DateTimeKind.Utc), 24818.4)).GetAwaiter().GetResult();

            var latest = chainRepo.GetLatestSnapshotAsync(symbolId, expiry).GetAwaiter().GetResult();
            Assert.IsTrue(latest is not null);
            Assert.AreEqual(latestId, latest!.SnapshotId);
            Assert.AreEqual(24818.4, latest.UnderlyingValue, tolerance: 1e-9);
        });

        suite.Add("GetRecentSnapshotsAsync returns newest-first and respects the count limit", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();
            var expiry = new DateOnly(2026, 7, 3);

            for (int i = 0; i < 5; i++)
                chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, expiry, new DateTime(2026, 7, 6, 9, i, 0, DateTimeKind.Utc), 24700 + i)).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsAsync(symbolId, expiry, count: 3).GetAwaiter().GetResult();
            Assert.AreEqual(3, recent.Count);
            Assert.AreEqual(24704.0, recent[0].UnderlyingValue, tolerance: 1e-9, message: "newest first");
            Assert.AreEqual(24703.0, recent[1].UnderlyingValue, tolerance: 1e-9);
            Assert.AreEqual(24702.0, recent[2].UnderlyingValue, tolerance: 1e-9);
        });

        suite.Add("GreeksRepository InsertManyAsync then GetForSnapshotAsync round-trips", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var greeksRepo = new GreeksRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            long snapshotId = chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, new DateOnly(2026, 7, 3), DateTime.UtcNow, 24818.4)).GetAwaiter().GetResult();
            var persisted = chainRepo.GetByIdAsync(snapshotId).GetAwaiter().GetResult()!;
            var ceRow = persisted.StrikeRows.Single(r => r.OptionType == OptionType.CE);

            greeksRepo.InsertManyAsync([new ComputedGreek
            {
                StrikeRowId = ceRow.StrikeRowId, Delta = 0.55, Gamma = 0.001, Theta = -12.3, Vega = 18.7,
                ModelVersion = "BSM-1.0", ComputedAtUtc = DateTime.UtcNow,
            }]).GetAwaiter().GetResult();

            var fetched = greeksRepo.GetForSnapshotAsync(snapshotId).GetAwaiter().GetResult();
            Assert.AreEqual(1, fetched.Count);
            Assert.AreEqual(0.55, fetched[0].Delta, tolerance: 1e-9);
            Assert.AreEqual("BSM-1.0", fetched[0].ModelVersion);
        });

        suite.Add("OiAnalyticsRepository InsertAsync then GetForSnapshotAsync and GetRecentAsync round-trip", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var oiRepo = new OiAnalyticsRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();
            long snapshotId = chainRepo.InsertSnapshotAsync(BuildSnapshot(symbolId, new DateOnly(2026, 7, 3), DateTime.UtcNow, 24818.4)).GetAwaiter().GetResult();

            oiRepo.InsertAsync(new OiAnalyticsSnapshot
            {
                SnapshotId = snapshotId, Pcr = 1.166, MaxPainStrike = 24800,
                OiUpperBoundaryStrike = 25000, OiUpperBoundaryOi = 900000,
                OiLowerBoundaryStrike = 24600, OiLowerBoundaryOi = 850000,
                CallExits = true, PutExits = false, CallItm = false, PutItm = true,
            }).GetAwaiter().GetResult();

            var bySnapshot = oiRepo.GetForSnapshotAsync(snapshotId).GetAwaiter().GetResult();
            Assert.IsTrue(bySnapshot is not null);
            Assert.AreEqual(1.166, bySnapshot!.Pcr, tolerance: 1e-9);
            Assert.IsTrue(bySnapshot.CallExits);
            Assert.IsTrue(bySnapshot.PutItm);

            var recent = oiRepo.GetRecentAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, recent.Count);
        });

        return suite;
    }
}
