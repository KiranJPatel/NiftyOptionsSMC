using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.DecisionSupport;

public static class SignalAccuracyCalculatorTests
{
    private static BiasReadingPoint Point(int minute, BiasDirection direction, double spot) =>
        new(new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc).AddMinutes(minute), direction, spot);

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Decision Support: SignalAccuracyCalculator");

        suite.Add("A Bullish call followed by a genuine rise counts as a hit", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bullish, 24800),
                Point(1, BiasDirection.Neutral, 24805),
                Point(2, BiasDirection.Neutral, 24810),
                Point(3, BiasDirection.Neutral, 24815),
                Point(4, BiasDirection.Neutral, 24820),
                Point(5, BiasDirection.Neutral, 24830), // 5 steps after index 0: 24830 > 24800
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 5));

            Assert.AreEqual(1, result.TotalEvaluated);
            Assert.AreEqual(1, result.Hits);
            Assert.AreEqual(0, result.Misses);
            Assert.AreEqual(1.0, result.HitRate!.Value, tolerance: 1e-9);
        });

        suite.Add("A Bullish call followed by a fall counts as a miss", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bullish, 24800),
                Point(1, BiasDirection.Neutral, 24795),
                Point(2, BiasDirection.Neutral, 24790),
                Point(3, BiasDirection.Neutral, 24785),
                Point(4, BiasDirection.Neutral, 24780),
                Point(5, BiasDirection.Neutral, 24770), // fell
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 5));

            Assert.AreEqual(1, result.TotalEvaluated);
            Assert.AreEqual(0, result.Hits);
            Assert.AreEqual(1, result.Misses);
            Assert.AreEqual(0.0, result.HitRate!.Value, tolerance: 1e-9);
        });

        suite.Add("A Bearish call followed by a fall counts as a hit (mirror of Bullish)", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bearish, 24800),
                Point(1, BiasDirection.Neutral, 0), Point(2, BiasDirection.Neutral, 0), Point(3, BiasDirection.Neutral, 0),
                Point(4, BiasDirection.Neutral, 24790), // 1 step lookahead
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 4));

            Assert.AreEqual(1, result.Hits);
        });

        suite.Add("Neutral readings are never evaluated (not counted as hit or miss)", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Neutral, 24800),
                Point(1, BiasDirection.Neutral, 24800), Point(2, BiasDirection.Neutral, 24800),
                Point(3, BiasDirection.Neutral, 24900), // even though price moved a lot, Neutral made no claim
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 3));

            Assert.AreEqual(0, result.TotalEvaluated);
            Assert.IsTrue(result.HitRate is null, "hit rate should be null, not 0, when nothing was evaluated");
        });

        suite.Add("Readings too close to the end of history (no future point yet) are excluded, not scored as misses", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bullish, 24800),
                Point(1, BiasDirection.Bullish, 24810), // needs index 1+5=6, but list only has 2 entries
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 5));

            Assert.AreEqual(0, result.TotalEvaluated);
        });

        suite.Add("MinMovePoints filters out a technically-correct-direction but negligible move", () =>
        {
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bullish, 24800.0),
                Point(1, BiasDirection.Neutral, 24800.05), // moved up, but only by 0.05
            };

            var strict = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 1, MinMovePoints: 1.0));
            var lenient = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 1, MinMovePoints: 0.0));

            Assert.AreEqual(0, strict.Hits, "a 0.05-point move should not count as a hit when MinMovePoints=1.0");
            Assert.AreEqual(1, lenient.Hits, "any positive move counts when MinMovePoints=0");
        });

        suite.Add("Mixed hits and misses compute the correct hit rate", () =>
        {
            // Two evaluable Bullish calls: one hit (rises), one miss (falls). Rate should be exactly 0.5.
            var readings = new List<BiasReadingPoint>
            {
                Point(0, BiasDirection.Bullish, 100),
                Point(1, BiasDirection.Bullish, 100),
                Point(2, BiasDirection.Neutral, 110), // future for index 0: rose -> hit
                Point(3, BiasDirection.Neutral, 90),  // future for index 1: fell -> miss
            };

            var result = SignalAccuracyCalculator.Evaluate(readings, new SignalAccuracyConfig(LookaheadSteps: 2));

            Assert.AreEqual(2, result.TotalEvaluated);
            Assert.AreEqual(1, result.Hits);
            Assert.AreEqual(1, result.Misses);
            Assert.AreEqual(0.5, result.HitRate!.Value, tolerance: 1e-9);
        });

        suite.Add("SampleSizeCaveat reflects the evaluated count at each threshold", () =>
        {
            Assert.AreEqual("No evaluable history yet.", new SignalAccuracyResult(0, 0, 0, null).SampleSizeCaveat);
            Assert.IsTrue(new SignalAccuracyResult(5, 3, 2, 0.6).SampleSizeCaveat.Contains("too few"));
            Assert.IsTrue(new SignalAccuracyResult(20, 12, 8, 0.6).SampleSizeCaveat.Contains("modest sample"));
            Assert.IsTrue(new SignalAccuracyResult(50, 30, 20, 0.6).SampleSizeCaveat == "50 observations.");
        });

        suite.Add("Config validation: LookaheadSteps < 1 throws", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SignalAccuracyConfig(LookaheadSteps: 0).Validate());
        });

        suite.Add("Config validation: negative MinMovePoints throws", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SignalAccuracyConfig(MinMovePoints: -1).Validate());
        });

        suite.Add("Empty reading list evaluates to zero, not an error", () =>
        {
            var result = SignalAccuracyCalculator.Evaluate([], new SignalAccuracyConfig());
            Assert.AreEqual(0, result.TotalEvaluated);
            Assert.IsTrue(result.HitRate is null);
        });

        return suite;
    }
}
