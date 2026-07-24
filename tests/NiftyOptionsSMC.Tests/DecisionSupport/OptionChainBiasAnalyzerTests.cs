using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Infrastructure.Nse;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.DecisionSupport;

/// <summary>
/// The capstone test for this session's work: proves the full pipeline — raw NSE wire JSON
/// → <see cref="NseOptionChainMapper"/> → the §7 OI analytics primitives →
/// <see cref="MarketBiasCalculator"/> — runs end to end against a realistic fixture without
/// throwing, and that its outputs are internally consistent with each other.
/// </summary>
public static class OptionChainBiasAnalyzerTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("End-to-End: NSE JSON -> OI Analytics -> Bias");

        suite.Add("Full pipeline runs against the saved fixture and produces a self-consistent PCR", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            var chain = NseOptionChainMapper.ParseOptionChain(File.ReadAllText(path));

            var analysis = OptionChainBiasAnalyzer.Analyze(chain, "03-Jul-2026", new MarketBiasConfig());

            // Cross-check PCR against the same three strikes' OI figures from the fixture,
            // computed independently here rather than against a separately hand-typed
            // decimal (which would just be re-testing my own arithmetic).
            double expectedPcr = (987654.0 + 723456.0 + 0.0) / (654321.0 + 812345.0 + 1200.0);
            Assert.AreEqual(expectedPcr, analysis.Pcr, tolerance: 1e-9);
        });

        suite.Add("Max Pain resolves to one of the strikes actually present in the fixture", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            var chain = NseOptionChainMapper.ParseOptionChain(File.ReadAllText(path));

            var analysis = OptionChainBiasAnalyzer.Analyze(chain, "03-Jul-2026", new MarketBiasConfig());

            Assert.IsTrue(analysis.MaxPainStrike is 24700 or 24800 or 26000,
                $"Max Pain {analysis.MaxPainStrike} was not one of the fixture's three strikes");
        });

        suite.Add("BuildUpDataIncluded is false when no prior-snapshot build-ups are supplied", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            var chain = NseOptionChainMapper.ParseOptionChain(File.ReadAllText(path));

            var analysis = OptionChainBiasAnalyzer.Analyze(chain, "03-Jul-2026", new MarketBiasConfig());

            Assert.IsFalse(analysis.BuildUpDataIncluded,
                "with nearAtmBuildUps left null, the analysis should flag that this evidence was unavailable, not silently treat it as neutral");

            var buildUpFactor = analysis.Bias.Factors.Single(f => f.Name == "BuildUpAggregate");
            Assert.AreEqual(0.0, buildUpFactor.Contribution, tolerance: 1e-9);
        });

        suite.Add("An unknown expiry date throws with a clear, actionable message", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            var chain = NseOptionChainMapper.ParseOptionChain(File.ReadAllText(path));

            Assert.Throws<ArgumentException>(() =>
                OptionChainBiasAnalyzer.Analyze(chain, "31-Dec-2099", new MarketBiasConfig()));
        });

        suite.Add("The bias Direction is always a defined enum value (no silent NaN/undefined states)", () =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Nse.IntegrationFixtures", "sample_option_chain_nifty.json");
            var chain = NseOptionChainMapper.ParseOptionChain(File.ReadAllText(path));

            var analysis = OptionChainBiasAnalyzer.Analyze(chain, "03-Jul-2026", new MarketBiasConfig());

            Assert.IsTrue(Enum.IsDefined(analysis.Bias.Direction));
            Assert.IsFalse(double.IsNaN(analysis.Bias.Score));
            Assert.IsTrue(analysis.Bias.Score is >= -1.0 and <= 1.0);
        });

        return suite;
    }
}
