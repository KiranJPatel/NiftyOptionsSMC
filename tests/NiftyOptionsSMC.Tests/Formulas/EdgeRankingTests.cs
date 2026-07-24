using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class EdgeRankingTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§7.5 Edge Ranking");

        suite.Add("Ranks by |Edge| descending, sign preserved", () =>
        {
            var inputs = new (double Strike, OptionType OptionType, double TheoreticalPrice, double MarketLastPrice)[]
            {
                (24800, OptionType.CE, 142.0, 140.0),   // Edge = +2   (theoretical rich vs market)
                (24900, OptionType.CE, 100.0, 108.0),   // Edge = -8   (market rich vs theoretical)
                (25000, OptionType.CE, 70.0, 70.5),     // Edge = -0.5
            };

            var ranked = EdgeRankingCalculator.RankByEdge(inputs);

            Assert.AreEqual(3, ranked.Count);
            Assert.AreEqual(24900.0, ranked[0].Strike, tolerance: 1e-9, message: "largest |edge| first");
            Assert.AreEqual(-8.0, ranked[0].Edge, tolerance: 1e-9);
            Assert.AreEqual(24800.0, ranked[1].Strike, tolerance: 1e-9);
            Assert.AreEqual(2.0, ranked[1].Edge, tolerance: 1e-9);
            Assert.AreEqual(25000.0, ranked[2].Strike, tolerance: 1e-9, message: "smallest |edge| last");
            Assert.AreEqual(-0.5, ranked[2].Edge, tolerance: 1e-9);
        });

        return suite;
    }
}
