using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Application.OiAnalytics;
using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.DecisionSupport;

public static class MarketBiasCalculatorTests
{
    private static OiBoundaryResult NeutralBoundary(long difference = 0, bool callExits = false, bool putExits = false, bool callItm = false, bool putItm = false) =>
        new(
            ReferenceStrike: 24800,
            CallSum: 0,
            PutSum: 0,
            Difference: difference,
            CallBoundaryChange: 0,
            PutBoundaryChange: 0,
            OiUpperBoundaryStrike: 25000, OiUpperBoundaryOi: 1000,
            OiSecondUpperBoundaryStrike: 25100, OiSecondUpperBoundaryOi: 900,
            OiLowerBoundaryStrike: 24600, OiLowerBoundaryOi: 1000,
            OiSecondLowerBoundaryStrike: 24500, OiSecondLowerBoundaryOi: 900,
            CallExits: callExits, PutExits: putExits, CallItm: callItm, PutItm: putItm);

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Decision Support: MarketBiasCalculator");

        suite.Add("Fully neutral inputs produce Score=0 and Direction=Neutral", () =>
        {
            var config = new MarketBiasConfig();
            var result = MarketBiasCalculator.Calculate(
                pcr: config.PcrNeutralBaseline,
                maxPainStrike: 24800,
                spot: 24800,
                oiBoundary: NeutralBoundary(),
                nearAtmBuildUps: [],
                config: config);

            Assert.AreEqual(0.0, result.Score, tolerance: 1e-9);
            Assert.AreEqual(BiasDirection.Neutral, result.Direction);
            Assert.AreEqual(0.0, result.Confidence, tolerance: 1e-9);
            Assert.AreEqual(7, result.Factors.Count);
        });

        suite.Add("All-bullish inputs produce a positive score and Bullish direction", () =>
        {
            var config = new MarketBiasConfig();
            var result = MarketBiasCalculator.Calculate(
                pcr: 1.6,
                maxPainStrike: 25100,
                spot: 24800,
                oiBoundary: NeutralBoundary(difference: -8000, callExits: true, putExits: false, callItm: true, putItm: false),
                nearAtmBuildUps: [BuildUpType.LongBuildUp, BuildUpType.LongBuildUp, BuildUpType.ShortCovering],
                config: config);

            Assert.IsTrue(result.Score > 0.3, $"expected strongly positive score, got {result.Score}");
            Assert.AreEqual(BiasDirection.Bullish, result.Direction);
            foreach (var f in result.Factors)
                Assert.IsTrue(f.Contribution >= 0, $"expected non-negative contribution from {f.Name}, got {f.Contribution}");
        });

        suite.Add("All-bearish inputs produce a negative score and Bearish direction", () =>
        {
            var config = new MarketBiasConfig();
            var result = MarketBiasCalculator.Calculate(
                pcr: 0.5,
                maxPainStrike: 24500,
                spot: 24800,
                oiBoundary: NeutralBoundary(difference: 8000, callExits: false, putExits: true, callItm: false, putItm: true),
                nearAtmBuildUps: [BuildUpType.ShortBuildUp, BuildUpType.ShortBuildUp, BuildUpType.LongUnwinding],
                config: config);

            Assert.IsTrue(result.Score < -0.3, $"expected strongly negative score, got {result.Score}");
            Assert.AreEqual(BiasDirection.Bearish, result.Direction);
            foreach (var f in result.Factors)
                Assert.IsTrue(f.Contribution <= 0, $"expected non-positive contribution from {f.Name}, got {f.Contribution}");
        });

        suite.Add("Isolated PCR factor matches exact tanh formula when it's the only enabled weight", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 1.0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0,
                PcrNeutralBaseline: 1.0, PcrSensitivity: 0.30);

            var result = MarketBiasCalculator.Calculate(
                pcr: 1.3, maxPainStrike: 24800, spot: 24800, oiBoundary: NeutralBoundary(), nearAtmBuildUps: [], config: config);

            double expected = Math.Tanh((1.3 - 1.0) / 0.30); // = tanh(1.0) ≈ 0.7615941...
            Assert.AreEqual(expected, result.Score, tolerance: 1e-9);
        });

        suite.Add("Isolated Max Pain factor matches exact tanh formula when it's the only enabled weight", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 1.0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0,
                MaxPainSensitivityPoints: 150.0);

            var result = MarketBiasCalculator.Calculate(
                pcr: 1.0, maxPainStrike: 25000, spot: 24800, oiBoundary: NeutralBoundary(), nearAtmBuildUps: [], config: config);

            double expected = Math.Tanh((25000.0 - 24800.0) / 150.0);
            Assert.AreEqual(expected, result.Score, tolerance: 1e-9);
        });

        suite.Add("Zero-weighting a factor removes its influence entirely", () =>
        {
            var config = new MarketBiasConfig(PcrWeight: 0);
            var lowPcr = MarketBiasCalculator.Calculate(0.3, 24800, 24800, NeutralBoundary(), [], config);
            var highPcr = MarketBiasCalculator.Calculate(3.0, 24800, 24800, NeutralBoundary(), [], config);

            Assert.AreEqual(lowPcr.Score, highPcr.Score, tolerance: 1e-12, message: "PCR swings should not move the score when PcrWeight=0");
        });

        suite.Add("One-sided writer exit contributes; both-or-neither does not", () =>
        {
            var config = new MarketBiasConfig(PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0, WriterExitWeight: 1.0);

            var oneSided = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(callExits: true, putExits: false), [], config);
            var bothExiting = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(callExits: true, putExits: true), [], config);
            var neitherExiting = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(callExits: false, putExits: false), [], config);

            Assert.AreEqual(1.0, oneSided.Score, tolerance: 1e-9);
            Assert.AreEqual(0.0, bothExiting.Score, tolerance: 1e-9);
            Assert.AreEqual(0.0, neitherExiting.Score, tolerance: 1e-9);
        });

        suite.Add("A score inside the neutral band resolves to Neutral, not a weak Bullish/Bearish", () =>
        {
            // Isolate PCR only, pick a pcr that produces a raw value just inside the band.
            var isolated = new MarketBiasConfig(
                PcrWeight: 1.0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0,
                NeutralBandHalfWidth: 0.10, PcrSensitivity: 0.30);

            // tanh(x) = 0.05 => x = atanh(0.05) ≈ 0.05004; pick pcr so raw is ~0.05 (inside band).
            double x = 0.5 * Math.Log((1 + 0.05) / (1 - 0.05));
            double pcr = isolated.PcrNeutralBaseline + x * isolated.PcrSensitivity;

            var result = MarketBiasCalculator.Calculate(pcr, 24800, 24800, NeutralBoundary(), [], isolated);
            Assert.IsTrue(Math.Abs(result.Score) < isolated.NeutralBandHalfWidth);
            Assert.AreEqual(BiasDirection.Neutral, result.Direction);
        });

        suite.Add("Config validation: all-zero weights throws", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0,
                BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 0, NeutralBandHalfWidth: 0.10);
            Assert.Throws<ArgumentException>(config.Validate);
        });

        suite.Add("Config validation: negative weight throws", () =>
        {
            var config = new MarketBiasConfig(PcrWeight: -0.1);
            Assert.Throws<ArgumentException>(config.Validate);
        });

        suite.Add("Config validation: non-positive sensitivity throws", () =>
        {
            var config = new MarketBiasConfig(PcrSensitivity: 0);
            Assert.Throws<ArgumentOutOfRangeException>(config.Validate);
        });

        suite.Add("Config validation: NeutralBandHalfWidth out of [0,1) throws", () =>
        {
            var config = new MarketBiasConfig(NeutralBandHalfWidth: 1.0);
            Assert.Throws<ArgumentOutOfRangeException>(config.Validate);
        });

        suite.Add("Score is always bounded within [-1, 1] regardless of extreme inputs", () =>
        {
            var config = new MarketBiasConfig();
            var result = MarketBiasCalculator.Calculate(
                pcr: 100.0,
                maxPainStrike: 999999,
                spot: 1,
                oiBoundary: NeutralBoundary(difference: long.MinValue / 2, callExits: true, putExits: false, callItm: true, putItm: false),
                nearAtmBuildUps: [BuildUpType.LongBuildUp, BuildUpType.LongBuildUp],
                config: config);

            Assert.IsTrue(result.Score is >= -1.0 and <= 1.0, $"score {result.Score} escaped [-1,1]");
        });

        suite.Add("Isolated VPA factor contributes exactly +VpaWeight on a Bullish signal", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 1.0);

            var vpaSignal = new VpaSignalResult(VpaSignalType.Spring, Direction.Bullish, "test spring");
            var result = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(), [], config, vpaSignal);

            Assert.AreEqual(1.0, result.Score, tolerance: 1e-9);
            Assert.AreEqual(BiasDirection.Bullish, result.Direction);
        });

        suite.Add("Isolated VPA factor contributes exactly -VpaWeight on a Bearish signal", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 1.0);

            var vpaSignal = new VpaSignalResult(VpaSignalType.Upthrust, Direction.Bearish, "test upthrust");
            var result = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(), [], config, vpaSignal);

            Assert.AreEqual(-1.0, result.Score, tolerance: 1e-9);
            Assert.AreEqual(BiasDirection.Bearish, result.Direction);
        });

        suite.Add("A null VPA signal (not yet available) contributes 0, not an error", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 1.0);

            var result = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(), [], config, vpaSignal: null);

            Assert.AreEqual(0.0, result.Score, tolerance: 1e-9);
            var vpaFactor = result.Factors.Single(f => f.Name == "VolumePriceAnalysis");
            Assert.AreEqual(0.0, vpaFactor.Contribution, tolerance: 1e-9);
        });

        suite.Add("A VpaSignalType.None signal contributes 0", () =>
        {
            var config = new MarketBiasConfig(
                PcrWeight: 0, MaxPainWeight: 0, OiBoundarySkewWeight: 0, WriterExitWeight: 0, BuildUpWeight: 0, ItmContinuationWeight: 0, VpaWeight: 1.0);

            var vpaSignal = new VpaSignalResult(VpaSignalType.None, null, "nothing notable");
            var result = MarketBiasCalculator.Calculate(1.0, 24800, 24800, NeutralBoundary(), [], config, vpaSignal);

            Assert.AreEqual(0.0, result.Score, tolerance: 1e-9);
        });

        return suite;
    }
}
