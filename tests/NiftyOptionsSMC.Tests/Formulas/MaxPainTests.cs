using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class MaxPainTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§7.2 Max Pain");

        // Symmetric 3-strike fixture, hand-computed:
        //   Strike 100: CallOI=10, PutOI=0
        //   Strike 200: CallOI=5,  PutOI=5
        //   Strike 300: CallOI=0,  PutOI=10
        //
        // Payout(100) = [CE10*max(100-100,0) + CE5*max(100-200,0) + CE0*max(100-300,0)]
        //             + [PE0*max(100-100,0) + PE5*max(200-100,0) + PE10*max(300-100,0)]
        //             = [0 + 0 + 0] + [0 + 500 + 2000] = 2500
        // Payout(200) = [10*100 + 5*0 + 0*0] + [0*0 + 5*0 + 10*100] = 1000 + 1000 = 2000
        // Payout(300) = [10*200 + 5*100 + 0*0] + [0 + 0 + 0]        = 2500 + 0    = 2500
        // => minimized at K=200.
        static List<StrikeOiRow> SymmetricFixture() =>
        [
            new(100, CallOpenInterest: 10, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 0, PutOiChange: 0, PutLastPrice: 0),
            new(200, CallOpenInterest: 5, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 5, PutOiChange: 0, PutLastPrice: 0),
            new(300, CallOpenInterest: 0, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 10, PutOiChange: 0, PutLastPrice: 0),
        ];

        suite.Add("Max Pain: symmetric 3-strike example resolves to middle strike", () =>
        {
            double maxPain = MaxPainCalculator.CalculateMaxPainStrike(SymmetricFixture());
            Assert.AreEqual(200.0, maxPain, tolerance: 1e-9);
        });

        suite.Add("Max Pain: full payout curve matches hand-computed values", () =>
        {
            var curve = MaxPainCalculator.CalculatePayoutCurve(SymmetricFixture())
                .OrderBy(p => p.Strike)
                .ToList();

            Assert.AreEqual(3, curve.Count);
            Assert.AreEqual(2500.0, curve[0].Payout, tolerance: 1e-9, message: "Payout(100)");
            Assert.AreEqual(2000.0, curve[1].Payout, tolerance: 1e-9, message: "Payout(200)");
            Assert.AreEqual(2500.0, curve[2].Payout, tolerance: 1e-9, message: "Payout(300)");
        });

        suite.Add("Max Pain: empty strike list throws", () =>
        {
            Assert.Throws<ArgumentException>(() => MaxPainCalculator.CalculateMaxPainStrike([]));
        });

        return suite;
    }
}
