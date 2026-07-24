using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.DecisionSupport;

public static class BiasTrendAnalyzerTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Decision Support: BiasTrendAnalyzer");

        suite.Add("Fewer than two points reports InsufficientHistory", () =>
        {
            Assert.AreEqual(BiasTrend.InsufficientHistory, BiasTrendAnalyzer.Analyze([]).Trend);
            Assert.AreEqual(BiasTrend.InsufficientHistory, BiasTrendAnalyzer.Analyze([0.5]).Trend);
        });

        suite.Add("Same-sign score growing in magnitude is Strengthening", () =>
        {
            var result = BiasTrendAnalyzer.Analyze([0.60, 0.55, 0.40, 0.30]); // newest first, oldest = 0.30
            Assert.AreEqual(BiasTrend.Strengthening, result.Trend);
            Assert.AreEqual(0.30, result.ScoreDelta, tolerance: 1e-9);
        });

        suite.Add("Same-sign score shrinking in magnitude is Weakening", () =>
        {
            var result = BiasTrendAnalyzer.Analyze([0.20, 0.35, 0.50, 0.60]); // oldest = 0.60, now 0.20
            Assert.AreEqual(BiasTrend.Weakening, result.Trend);
            Assert.AreEqual(-0.40, result.ScoreDelta, tolerance: 1e-9);
        });

        suite.Add("A sign flip is Reversing regardless of magnitude", () =>
        {
            var result = BiasTrendAnalyzer.Analyze([0.10, -0.60]); // oldest = -0.60 (bearish), now +0.10 (bullish)
            Assert.AreEqual(BiasTrend.Reversing, result.Trend);
        });

        suite.Add("A move within the steady band is Steady, not a weak Strengthening/Weakening", () =>
        {
            var result = BiasTrendAnalyzer.Analyze([0.42, 0.40], steadyBand: 0.05);
            Assert.AreEqual(BiasTrend.Steady, result.Trend);
        });

        suite.Add("Only the oldest and newest entries matter — intermediate history doesn't change the classification", () =>
        {
            var direct = BiasTrendAnalyzer.Analyze([0.60, 0.30]);
            var withNoise = BiasTrendAnalyzer.Analyze([0.60, 0.10, 0.90, -0.20, 0.30]);
            Assert.AreEqual(direct.Trend, withNoise.Trend);
            Assert.AreEqual(direct.ScoreDelta, withNoise.ScoreDelta, tolerance: 1e-9);
        });

        suite.Add("Negative steadyBand throws", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BiasTrendAnalyzer.Analyze([0.5, 0.4], steadyBand: -0.1));
        });

        return suite;
    }
}
