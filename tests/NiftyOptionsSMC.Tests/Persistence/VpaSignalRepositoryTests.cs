using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class VpaSignalRepositoryTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: VpaSignalRepository + GetRecentSnapshotsBySymbolAsync");

        suite.Add("InsertAsync then GetLatestAsync round-trips including a null Direction", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var vpaRepo = new VpaSignalRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            vpaRepo.InsertAsync(new VpaSignal
            {
                SymbolId = symbolId, SignalType = VpaSignalType.EffortVsResultDivergence, Direction = null,
                Rationale = "ambiguous direction test", BarTimestamp = DateTime.UtcNow,
                Open = 24800, High = 24810, Low = 24795, Close = 24802, Volume = 1600,
                DetectedAtUtc = DateTime.UtcNow,
            }).GetAwaiter().GetResult();

            var latest = vpaRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult();
            Assert.IsTrue(latest is not null);
            Assert.AreEqual(VpaSignalType.EffortVsResultDivergence, latest!.SignalType);
            Assert.IsTrue(latest.Direction is null);
        });

        suite.Add("InsertAsync round-trips a non-null Direction", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var vpaRepo = new VpaSignalRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            vpaRepo.InsertAsync(new VpaSignal
            {
                SymbolId = symbolId, SignalType = VpaSignalType.Spring, Direction = Direction.Bullish,
                Rationale = "spring test", BarTimestamp = DateTime.UtcNow,
                Open = 24796, High = 24805, Low = 24795, Close = 24804, Volume = 1000,
                DetectedAtUtc = DateTime.UtcNow,
            }).GetAwaiter().GetResult();

            var latest = vpaRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult();
            Assert.AreEqual(Direction.Bullish, latest!.Direction);
            Assert.AreEqual(24805.0, latest.High, tolerance: 1e-9);
        });

        suite.Add("GetRecentAsync orders newest-first and respects the count limit", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var vpaRepo = new VpaSignalRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            for (int i = 0; i < 3; i++)
            {
                vpaRepo.InsertAsync(new VpaSignal
                {
                    SymbolId = symbolId, SignalType = VpaSignalType.NoDemand, Direction = Direction.Bearish,
                    Rationale = $"signal {i}", BarTimestamp = DateTime.UtcNow,
                    Open = 100, High = 101, Low = 99, Close = 100.5, Volume = 500,
                    DetectedAtUtc = new DateTime(2026, 7, 6, 9, i, 0, DateTimeKind.Utc),
                }).GetAwaiter().GetResult();
            }

            var recent = vpaRepo.GetRecentAsync(symbolId, 2).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count);
            Assert.AreEqual("signal 2", recent[0].Rationale, message: "newest first");
        });

        suite.Add("GetRecentSnapshotsBySymbolAsync ignores expiry and returns newest-first across all expiries", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            // Two different expiries (simulating a rollover mid-series) — the method should
            // still return every snapshot for the symbol, in capture order.
            chainRepo.InsertSnapshotAsync(new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3), CapturedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), UnderlyingValue = 24800 }).GetAwaiter().GetResult();
            chainRepo.InsertSnapshotAsync(new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 10), CapturedAtUtc = new DateTime(2026, 7, 6, 9, 1, 0, DateTimeKind.Utc), UnderlyingValue = 24810 }).GetAwaiter().GetResult();

            var recent = chainRepo.GetRecentSnapshotsBySymbolAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count);
            Assert.AreEqual(24810.0, recent[0].UnderlyingValue, tolerance: 1e-9, message: "newest first, regardless of expiry");
        });

        return suite;
    }
}
