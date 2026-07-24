using NiftyOptionsSMC.Infrastructure.Nse;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.NseFixtures;

/// <summary>
/// §12 priority 3: "real historical response payloads saved to disk and replayed; CI never
/// calls the live NSE endpoint." This sandbox additionally has no network path to
/// nseindia.com at all (see /docs/BUILD-NOTES.md) — these fixture tests are how the
/// JSON-parsing/mapping layer gets verified here regardless of that constraint. An opt-in
/// live-fetch smoke test (§12 priority 4) still belongs in the real deployment environment.
/// </summary>
public static class NseFixtureTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§12.3 NSE Fixture Deserialization");

        suite.Add("Parses the saved option-chain fixture into the correct shape", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            string json = File.ReadAllText(path);

            var response = NseOptionChainMapper.ParseOptionChain(json);

            Assert.AreEqual(2, response.Records.ExpiryDates.Count);
            Assert.AreEqual(24818.4, response.Records.UnderlyingValue, tolerance: 1e-9);
            Assert.AreEqual(3, response.Records.Data.Count);
        });

        suite.Add("Correctly maps NSE's inconsistent field casing (changeinOpenInterest, bidprice)", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            string json = File.ReadAllText(path);
            var response = NseOptionChainMapper.ParseOptionChain(json);

            var strike24800 = response.Records.Data.Single(d => d.StrikePrice == 24800);

            Assert.AreEqual(45210L, strike24800.CE!.ChangeInOpenInterest, message: "changeinOpenInterest (lowercase 'in') must map correctly");
            Assert.AreEqual(141.9, strike24800.CE!.BidPrice!.Value, tolerance: 1e-9, message: "bidprice (all lowercase) must map correctly");
            Assert.AreEqual(142.8, strike24800.CE!.AskPrice!.Value, tolerance: 1e-9, message: "askPrice (normal camelCase) must map correctly");
        });

        suite.Add("A strike with a null PE leg maps to a null OptionLegData, not a throw", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            string json = File.ReadAllText(path);
            var response = NseOptionChainMapper.ParseOptionChain(json);

            var deepOtm = response.Records.Data.Single(d => d.StrikePrice == 26000);
            Assert.IsTrue(deepOtm.PE is null);
            Assert.IsTrue(deepOtm.CE is not null);
        });

        suite.Add("A zero impliedVolatility on an illiquid strike is preserved, not coerced to null", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            string json = File.ReadAllText(path);
            var response = NseOptionChainMapper.ParseOptionChain(json);

            var deepOtm = response.Records.Data.Single(d => d.StrikePrice == 26000);
            Assert.AreEqual(0.0, deepOtm.CE!.ImpliedVolatility!.Value, tolerance: 1e-9,
                message: "§7.6: IV of exactly 0 is the documented illiquid-strike signal that should trigger the fallback solver upstream");
        });

        return suite;
    }
}
