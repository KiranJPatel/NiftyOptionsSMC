using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Persistence;

public static class MarketBiasConfigFactoryTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Persistence: MarketBiasConfigFactory (SignalDefinitions round-trip)");

        suite.Add("SeedDefaultsAsync populates every key with MarketBiasConfig's documented defaults", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);
            var defaults = new MarketBiasConfig();

            MarketBiasConfigFactory.SeedDefaultsAsync(provider).GetAwaiter().GetResult();

            double seededPcrWeight = provider.GetDoubleAsync(MarketBiasConfigFactory.PcrWeightKey).GetAwaiter().GetResult();
            Assert.AreEqual(defaults.PcrWeight, seededPcrWeight, tolerance: 1e-12);
        });

        suite.Add("SeedDefaultsAsync does not overwrite an operator-edited value", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);

            provider.SetAsync(MarketBiasConfigFactory.PcrWeightKey, "0.99").GetAwaiter().GetResult();
            MarketBiasConfigFactory.SeedDefaultsAsync(provider).GetAwaiter().GetResult();

            double value = provider.GetDoubleAsync(MarketBiasConfigFactory.PcrWeightKey).GetAwaiter().GetResult();
            Assert.AreEqual(0.99, value, tolerance: 1e-12, message: "seeding must not clobber an existing operator-set value");
        });

        suite.Add("FromSignalDefinitionsAsync on an empty table falls back to MarketBiasConfig's own defaults", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);
            var defaults = new MarketBiasConfig();

            var loaded = MarketBiasConfigFactory.FromSignalDefinitionsAsync(provider).GetAwaiter().GetResult();

            Assert.AreEqual(defaults.PcrWeight, loaded.PcrWeight, tolerance: 1e-12);
            Assert.AreEqual(defaults.NeutralBandHalfWidth, loaded.NeutralBandHalfWidth, tolerance: 1e-12);
        });

        suite.Add("FromSignalDefinitionsAsync picks up an operator-edited weight", () =>
        {
            using var db = new TempSqliteDatabase();
            var provider = new SignalDefinitionProvider(db.Factory);

            provider.SetAsync(MarketBiasConfigFactory.MaxPainWeightKey, "0.0").GetAwaiter().GetResult(); // operator disables the contested Max Pain heuristic
            var loaded = MarketBiasConfigFactory.FromSignalDefinitionsAsync(provider).GetAwaiter().GetResult();

            Assert.AreEqual(0.0, loaded.MaxPainWeight, tolerance: 1e-12);
        });

        return suite;
    }
}
