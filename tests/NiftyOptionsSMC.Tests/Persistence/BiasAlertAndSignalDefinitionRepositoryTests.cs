using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class BiasAlertAndSignalDefinitionRepositoryTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: MarketBias + Alert + SignalDefinition Repositories");

        suite.Add("MarketBiasRepository InsertAsync then GetLatestAsync round-trips", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var biasRepo = new MarketBiasRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            long snapshotId1 = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3),
                CapturedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), UnderlyingValue = 24700,
            }).GetAwaiter().GetResult();
            long snapshotId2 = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot
            {
                SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3),
                CapturedAtUtc = new DateTime(2026, 7, 6, 10, 0, 0, DateTimeKind.Utc), UnderlyingValue = 24818.4,
            }).GetAwaiter().GetResult();

            biasRepo.InsertAsync(new MarketBiasSnapshot
            {
                SymbolId = symbolId, SnapshotId = snapshotId1, Direction = "Bullish", Score = 0.42, Confidence = 0.42,
                Spot = 24700, FactorsJson = "[]", CreatedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc),
            }).GetAwaiter().GetResult();
            biasRepo.InsertAsync(new MarketBiasSnapshot
            {
                SymbolId = symbolId, SnapshotId = snapshotId2, Direction = "Bearish", Score = -0.30, Confidence = 0.30,
                Spot = 24818.4, FactorsJson = "[]", CreatedAtUtc = new DateTime(2026, 7, 6, 10, 0, 0, DateTimeKind.Utc),
            }).GetAwaiter().GetResult();

            var latest = biasRepo.GetLatestAsync(symbolId).GetAwaiter().GetResult();
            Assert.IsTrue(latest is not null);
            Assert.AreEqual("Bearish", latest!.Direction, message: "the later-timestamped row should win");
            Assert.AreEqual(-0.30, latest.Score, tolerance: 1e-9);

            var recent = biasRepo.GetRecentAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count);
        });

        suite.Add("AlertRepository InsertAsync then GetRecentAsync round-trips and orders newest-first", () =>
        {
            using var db = new TempSqliteDatabase();
            var alertRepo = new AlertRepository(db.Factory);

            alertRepo.InsertAsync(new Alert
            {
                Channel = AlertChannel.SignalR, Payload = "{\"a\":1}",
                SentAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), AckStatus = "Sent",
            }).GetAwaiter().GetResult();
            alertRepo.InsertAsync(new Alert
            {
                Channel = AlertChannel.TelegramWebhook, Payload = "{\"b\":2}",
                SentAtUtc = new DateTime(2026, 7, 6, 10, 0, 0, DateTimeKind.Utc), AckStatus = "Failed",
            }).GetAwaiter().GetResult();

            var recent = alertRepo.GetRecentAsync(10).GetAwaiter().GetResult();
            Assert.AreEqual(2, recent.Count);
            Assert.AreEqual(AlertChannel.TelegramWebhook, recent[0].Channel, message: "newest first");
            Assert.AreEqual("Failed", recent[0].AckStatus);
        });

        suite.Add("SignalDefinitionProvider SetAsync/GetValueAsync/GetDoubleAsync round-trip", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);

            provider.SetAsync("Bias.Weight.Pcr", "0.25", "test description").GetAwaiter().GetResult();

            Assert.AreEqual("0.25", provider.GetValueAsync("Bias.Weight.Pcr").GetAwaiter().GetResult());
            Assert.AreEqual(0.25, provider.GetDoubleAsync("Bias.Weight.Pcr").GetAwaiter().GetResult(), tolerance: 1e-9);
        });

        suite.Add("SignalDefinitionProvider SetAsync on an existing key updates the value (upsert, not duplicate)", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);

            provider.SetAsync("Bias.Weight.Pcr", "0.15").GetAwaiter().GetResult();
            provider.SetAsync("Bias.Weight.Pcr", "0.30").GetAwaiter().GetResult();

            Assert.AreEqual(0.30, provider.GetDoubleAsync("Bias.Weight.Pcr").GetAwaiter().GetResult(), tolerance: 1e-9);
        });

        suite.Add("GetValueAsync on a missing key throws; TryGetValueAsync returns null", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);

            Assert.Throws<KeyNotFoundException>(() => provider.GetValueAsync("Does.Not.Exist").GetAwaiter().GetResult());
            Assert.IsTrue(provider.TryGetValueAsync("Does.Not.Exist").GetAwaiter().GetResult() is null);
        });

        suite.Add("GetRecentWithSpotAsync reads each reading's own denormalized Spot, oldest first", () =>
        {
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var biasRepo = new MarketBiasRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            long snap1 = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3), CapturedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), UnderlyingValue = 24800 }).GetAwaiter().GetResult();
            long snap2 = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3), CapturedAtUtc = new DateTime(2026, 7, 6, 9, 1, 0, DateTimeKind.Utc), UnderlyingValue = 24820 }).GetAwaiter().GetResult();

            biasRepo.InsertAsync(new MarketBiasSnapshot { SymbolId = symbolId, SnapshotId = snap1, Direction = "Bullish", Score = 0.5, Confidence = 0.5, Spot = 24800, FactorsJson = "[]", CreatedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc) }).GetAwaiter().GetResult();
            biasRepo.InsertAsync(new MarketBiasSnapshot { SymbolId = symbolId, SnapshotId = snap2, Direction = "Neutral", Score = 0.0, Confidence = 0.0, Spot = 24820, FactorsJson = "[]", CreatedAtUtc = new DateTime(2026, 7, 6, 9, 1, 0, DateTimeKind.Utc) }).GetAwaiter().GetResult();

            var points = biasRepo.GetRecentWithSpotAsync(symbolId, 10).GetAwaiter().GetResult();

            Assert.AreEqual(2, points.Count);
            Assert.AreEqual("Bullish", points[0].Direction, message: "oldest first");
            Assert.AreEqual(24800.0, points[0].Spot, tolerance: 1e-9);
            Assert.AreEqual("Neutral", points[1].Direction);
            Assert.AreEqual(24820.0, points[1].Spot, tolerance: 1e-9);
        });

        suite.Add("GetRecentWithSpotAsync still returns correct history after its source OptionChainSnapshot row is deleted", () =>
        {
            // This is the entire point of denormalizing Spot: DataRetentionService prunes old
            // OptionChainSnapshots rows, but MarketBiasSnapshots (and the accuracy/trend
            // features built on GetRecentWithSpotAsync) must keep working with full history
            // regardless. Deleting the parent row directly here (rather than going through
            // DataRetentionService) isolates exactly this guarantee.
            using var db = new TempSqliteDatabase();
            var refRepo = new ReferenceDataRepository(db.Factory);
            var chainRepo = new OptionChainRepository(db.Factory);
            var biasRepo = new MarketBiasRepository(db.Factory);
            long symbolId = refRepo.UpsertSymbolAsync(new Symbol { Code = "NIFTY", SymbolType = SymbolType.Index, IsActive = true }).GetAwaiter().GetResult();

            long snap1 = chainRepo.InsertSnapshotAsync(new OptionChainSnapshot { SymbolId = symbolId, ExpiryDate = new DateOnly(2026, 7, 3), CapturedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc), UnderlyingValue = 24800 }).GetAwaiter().GetResult();
            biasRepo.InsertAsync(new MarketBiasSnapshot { SymbolId = symbolId, SnapshotId = snap1, Direction = "Bullish", Score = 0.5, Confidence = 0.5, Spot = 24800, FactorsJson = "[]", CreatedAtUtc = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc) }).GetAwaiter().GetResult();

            using (var conn = db.Factory.Open())
            using (var cmd = conn.CreateCommand("DELETE FROM OptionChainSnapshots WHERE SnapshotId = @Id;"))
            {
                cmd.BindInt64("@Id", snap1);
                cmd.ExecuteNonQuery(); // must NOT throw an FK-violation error -- proves the constraint was genuinely relaxed
            }

            var points = biasRepo.GetRecentWithSpotAsync(symbolId, 10).GetAwaiter().GetResult();
            Assert.AreEqual(1, points.Count, "the bias reading must survive deletion of its source snapshot");
            Assert.AreEqual(24800.0, points[0].Spot, tolerance: 1e-9, message: "Spot must still be correct, read from MarketBiasSnapshots' own column, not a now-gone join");
        });

        return suite;
    }
}
