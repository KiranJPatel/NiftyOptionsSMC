using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class PcrAndBuildUpTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("§7.1 PCR + §7.4 Build-Up Matrix");

        suite.Add("PCR: hand-computed 3-strike example", () =>
        {
            // Call OI: 100 + 200 + 300 = 600. Put OI: 400 + 300 + 200 = 900. PCR = 900/600 = 1.5.
            var strikes = new List<StrikeOiRow>
            {
                new(24700, CallOpenInterest: 100, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 400, PutOiChange: 0, PutLastPrice: 0),
                new(24800, CallOpenInterest: 200, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 300, PutOiChange: 0, PutLastPrice: 0),
                new(24900, CallOpenInterest: 300, CallOiChange: 0, CallLastPrice: 0, PutOpenInterest: 200, PutOiChange: 0, PutLastPrice: 0),
            };

            double pcr = PcrCalculator.Calculate(strikes);
            Assert.AreEqual(1.5, pcr, tolerance: 1e-9);
        });

        suite.Add("PCR: zero call OI is undefined, throws", () =>
        {
            var strikes = new List<StrikeOiRow> { new(100, 0, 0, 0, 500, 0, 0) };
            Assert.Throws<InvalidOperationException>(() => PcrCalculator.Calculate(strikes));
        });

        suite.Add("PCR: empty strike list throws", () =>
        {
            Assert.Throws<ArgumentException>(() => PcrCalculator.Calculate([]));
        });

        suite.Add("BuildUp: price up + OI up => Long build-up", () =>
        {
            Assert.AreEqual(BuildUpType.LongBuildUp, BuildUpClassifier.Classify(priceChange: 5.0, oiChange: 1000));
        });

        suite.Add("BuildUp: price up + OI down => Short covering", () =>
        {
            Assert.AreEqual(BuildUpType.ShortCovering, BuildUpClassifier.Classify(priceChange: 5.0, oiChange: -1000));
        });

        suite.Add("BuildUp: price down + OI up => Short build-up", () =>
        {
            Assert.AreEqual(BuildUpType.ShortBuildUp, BuildUpClassifier.Classify(priceChange: -5.0, oiChange: 1000));
        });

        suite.Add("BuildUp: price down + OI down => Long unwinding", () =>
        {
            Assert.AreEqual(BuildUpType.LongUnwinding, BuildUpClassifier.Classify(priceChange: -5.0, oiChange: -1000));
        });

        suite.Add("BuildUp: zero price change treated as Down bucket by convention", () =>
        {
            Assert.AreEqual(BuildUpType.ShortBuildUp, BuildUpClassifier.Classify(priceChange: 0.0, oiChange: 1000));
        });

        return suite;
    }
}
