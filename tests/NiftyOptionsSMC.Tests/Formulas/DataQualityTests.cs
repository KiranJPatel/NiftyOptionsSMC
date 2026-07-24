using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Formulas;

public static class DataQualityTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Data-Quality Guards (StrikeOiRow.Validate)");

        suite.Add("Negative CallOpenInterest throws from PcrCalculator", () =>
        {
            var strikes = new List<StrikeOiRow> { new(24800, -1, 0, 100, 500, 0, 90) };
            Assert.Throws<ArgumentException>(() => PcrCalculator.Calculate(strikes));
        });

        suite.Add("Negative PutOpenInterest throws from MaxPainCalculator", () =>
        {
            var strikes = new List<StrikeOiRow> { new(24800, 500, 0, 100, -1, 0, 90) };
            Assert.Throws<ArgumentException>(() => MaxPainCalculator.CalculateMaxPainStrike(strikes));
        });

        suite.Add("Non-positive strike throws from OiBoundaryCalculator", () =>
        {
            var strikes = new List<StrikeOiRow> { new(0, 500, 0, 100, 500, 0, 90) };
            Assert.Throws<ArgumentException>(() => OiBoundaryCalculator.Calculate(strikes, 0));
        });

        suite.Add("Negative last price throws", () =>
        {
            var strikes = new List<StrikeOiRow> { new(24800, 500, 0, -1, 500, 0, 90) };
            Assert.Throws<ArgumentException>(() => PcrCalculator.Calculate(strikes));
        });

        suite.Add("Negative ΔOI (a change field, not a level) is valid data and does not throw", () =>
        {
            // OI legitimately decreases session-to-session — only the level fields are guarded.
            var strikes = new List<StrikeOiRow> { new(24800, 500, -200, 100, 500, -300, 90) };
            double pcr = PcrCalculator.Calculate(strikes); // should not throw
            Assert.AreEqual(1.0, pcr, tolerance: 1e-9);
        });

        return suite;
    }
}
