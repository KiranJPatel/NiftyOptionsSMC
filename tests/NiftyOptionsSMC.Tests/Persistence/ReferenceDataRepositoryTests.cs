using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Domain.ValueObjects;
using NiftyOptionsSMC.Infrastructure.Persistence.Migrations;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class ReferenceDataRepositoryTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: Migration + ReferenceDataRepository");

        suite.Add("Schema migration is idempotent — running it twice does not throw", () =>
        {
            using var db = new TempSqliteDatabase();
            using var conn = db.Factory.Open();
            SchemaMigration.Apply(conn); // second application against the same already-migrated connection
        });

        suite.Add("UpsertSymbolAsync then GetSymbolByCodeAsync round-trips correctly", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);

            long id = repo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true })
                .GetAwaiter().GetResult();
            Assert.IsTrue(id > 0);

            var fetched = repo.GetSymbolByCodeAsync("NIFTY").GetAwaiter().GetResult();
            Assert.IsTrue(fetched is not null);
            Assert.AreEqual("NIFTY", fetched!.Code);
            Assert.AreEqual(SymbolType.Index, fetched.SymbolType);
            Assert.IsTrue(fetched.IsActive);
        });

        suite.Add("UpsertSymbolAsync on an existing code updates rather than duplicates", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);

            long id1 = repo.UpsertSymbolAsync(new Symbol { Code = "BANKNIFTY", SymbolType = SymbolType.Index, IsActive = true })
                .GetAwaiter().GetResult();
            long id2 = repo.UpsertSymbolAsync(new Symbol { Code = "BANKNIFTY", SymbolType = SymbolType.Index, IsActive = false })
                .GetAwaiter().GetResult();

            Assert.AreEqual(id1, id2, message: "same code must resolve to the same SymbolId");

            var active = repo.GetActiveSymbolsAsync().GetAwaiter().GetResult();
            Assert.IsFalse(active.Any(s => s.Code == "BANKNIFTY"), "should no longer be active after the upsert set IsActive=false");
        });

        suite.Add("GetActiveSymbolsAsync excludes inactive symbols", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);

            repo.UpsertSymbolAsync(new Symbol { Code = "ACTIVE1", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();
            repo.UpsertSymbolAsync(new Symbol { Code = "INACTIVE1", SymbolType = SymbolType.Index, IsActive = false }).GetAwaiter().GetResult();

            var active = repo.GetActiveSymbolsAsync().GetAwaiter().GetResult();
            Assert.IsTrue(active.Any(s => s.Code == "ACTIVE1"));
            Assert.IsFalse(active.Any(s => s.Code == "INACTIVE1"));
        });

        suite.Add("LotSize insert then history retrieval round-trips date-effective fields", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);
            long symbolId = repo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            repo.InsertLotSizeAsync(new LotSize(0, symbolId, 65, new DateOnly(2026, 1, 1), null, "NSE circular XYZ"))
                .GetAwaiter().GetResult();

            var history = repo.GetLotSizeHistoryAsync(symbolId).GetAwaiter().GetResult();
            Assert.AreEqual(1, history.Count);
            Assert.AreEqual(65, history[0].LotSizeValue);
            Assert.AreEqual(new DateOnly(2026, 1, 1), history[0].EffectiveFrom);
            Assert.IsTrue(history[0].EffectiveTo is null);
            Assert.AreEqual("NSE circular XYZ", history[0].SourceCircular);
        });

        suite.Add("ReplaceHolidaysAsync then IsHolidayAsync round-trips and is segment-specific", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);

            var holidays = new List<TradingHoliday>
            {
                new() { HolidayDate = new DateOnly(2026, 8, 15), Segment = "FO", Description = "Independence Day" },
            };
            repo.ReplaceHolidaysAsync("FO", holidays).GetAwaiter().GetResult();

            Assert.IsTrue(repo.IsHolidayAsync(new DateOnly(2026, 8, 15), "FO").GetAwaiter().GetResult());
            Assert.IsFalse(repo.IsHolidayAsync(new DateOnly(2026, 8, 15), "CM").GetAwaiter().GetResult(), "holiday was only replaced for the FO segment");
            Assert.IsFalse(repo.IsHolidayAsync(new DateOnly(2026, 8, 16), "FO").GetAwaiter().GetResult());
        });

        suite.Add("ReplaceHolidaysAsync fully replaces the segment's prior list, not appends", () =>
        {
            using var db = new TempSqliteDatabase();
            var repo = new ReferenceDataRepository(db.Factory);

            repo.ReplaceHolidaysAsync("FO", [new TradingHoliday { HolidayDate = new DateOnly(2026, 1, 26), Segment = "FO", Description = "Republic Day" }])
                .GetAwaiter().GetResult();
            repo.ReplaceHolidaysAsync("FO", [new TradingHoliday { HolidayDate = new DateOnly(2026, 8, 15), Segment = "FO", Description = "Independence Day" }])
                .GetAwaiter().GetResult();

            Assert.IsFalse(repo.IsHolidayAsync(new DateOnly(2026, 1, 26), "FO").GetAwaiter().GetResult(), "the first ReplaceHolidaysAsync call's data should be gone");
            Assert.IsTrue(repo.IsHolidayAsync(new DateOnly(2026, 8, 15), "FO").GetAwaiter().GetResult());
        });

        return suite;
    }
}
