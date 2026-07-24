using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.VolumePriceAnalysis;

public static class VolumePriceAnalyzerTests
{
    // Ten flat, uniform baseline bars: spread=10, volume=1000. Gives clean, easy-to-reason-about
    // averages (avgSpread=10, avgVolume=1000) and a known prior range (priorHigh=24810, priorLow=24800)
    // for every pattern test to build its "current" bar against.
    private static List<PriceVolumeBar> BaselineHistory()
    {
        var bars = new List<PriceVolumeBar>();
        var t = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 10; i++)
            bars.Add(new PriceVolumeBar(t.AddMinutes(i), 24805, 24810, 24800, 24805, 1000));
        return bars;
    }

    private static List<PriceVolumeBar> WithCurrent(PriceVolumeBar current) =>
        new List<PriceVolumeBar> { current }.Concat(BaselineHistory()).ToList();

    private static readonly VpaThresholds Thresholds = new();

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("VPA: VolumePriceAnalyzer signal patterns");

        suite.Add("No history yet returns None with an honest rationale", () =>
        {
            var current = new PriceVolumeBar(DateTime.UtcNow, 24800, 24810, 24800, 24805, 1000);
            var result = VolumePriceAnalyzer.Analyze([current], Thresholds);
            Assert.AreEqual(VpaSignalType.None, result.SignalType);
        });

        suite.Add("A perfectly average bar (matches baseline) returns None", () =>
        {
            var current = new PriceVolumeBar(DateTime.UtcNow, 24805, 24810, 24800, 24805, 1000);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.None, result.SignalType);
        });

        suite.Add("No Demand: narrow-spread up bar on low volume => Bearish", () =>
        {
            // spread=4 (0.4x avg -> Narrow), volume=500 (0.5x avg -> Low), up bar.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24800, 24804, 24800, 24803, 500);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.NoDemand, result.SignalType);
            Assert.AreEqual(Direction.Bearish, result.Direction);
        });

        suite.Add("No Supply: narrow-spread down bar on low volume => Bullish", () =>
        {
            // spread=4 (Narrow), volume=500 (Low), down bar, low not below prior low.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24804, 24804, 24800, 24801, 500);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.NoSupply, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("Stopping Volume: wide-spread, high-volume down bar closing off the lows => Bullish", () =>
        {
            // spread=16 (1.6x -> Wide), volume=1600 (1.6x -> High), down bar, close in the middle (not Low zone).
            var current = new PriceVolumeBar(DateTime.UtcNow, 24806, 24806, 24790, 24795, 1600);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.StoppingVolume, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("Selling Climax: wide-spread, high-volume down bar closing at the lows => Bullish", () =>
        {
            // Same wide/high setup as Stopping Volume, but closes right at the bottom.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24806, 24806, 24790, 24791, 1600);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.SellingClimax, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("Buying Climax: wide-spread, high-volume up bar => Bearish", () =>
        {
            // spread=16 (Wide), volume=1600 (High), up bar closing near the high.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24800, 24816, 24800, 24814, 1600);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.BuyingClimax, result.SignalType);
            Assert.AreEqual(Direction.Bearish, result.Direction);
        });

        suite.Add("Upthrust: pierces the prior high but closes back near the bottom => Bearish", () =>
        {
            // priorHigh=24810; this bar's High=24815 pierces it, but the close lands near the low.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24814, 24815, 24805, 24806, 1000);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.Upthrust, result.SignalType);
            Assert.AreEqual(Direction.Bearish, result.Direction);
        });

        suite.Add("Spring: pierces the prior low but closes back near the top => Bullish", () =>
        {
            // priorLow=24800; this bar's Low=24795 pierces it, but the close lands near the high.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24796, 24805, 24795, 24804, 1000);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.Spring, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("Effort vs Result: high volume, narrow spread, up bar => Bearish (absorption)", () =>
        {
            // spread=4 (Narrow), volume=1600 (High) -- lots of effort, little result.
            var current = new PriceVolumeBar(DateTime.UtcNow, 24800, 24804, 24800, 24802, 1600);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.EffortVsResultDivergence, result.SignalType);
            Assert.AreEqual(Direction.Bearish, result.Direction);
        });

        suite.Add("Effort vs Result: high volume, narrow spread, down bar => Bullish (absorption)", () =>
        {
            var current = new PriceVolumeBar(DateTime.UtcNow, 24804, 24804, 24800, 24802, 1600);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.EffortVsResultDivergence, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("Test: narrow, low-volume probe at the prior low that closes off the bottom => Bullish", () =>
        {
            // Flat bar (Open==Close, so neither IsUpBar nor IsDownBar) so it can't be mistaken
            // for No Demand/No Supply -- Low pierces priorLow(24800), narrow spread, low
            // volume, closes in the middle (not the Low zone).
            var current = new PriceVolumeBar(DateTime.UtcNow, 24800.5, 24802, 24798, 24800.5, 500);
            var result = VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds);
            Assert.AreEqual(VpaSignalType.Test, result.SignalType);
            Assert.AreEqual(Direction.Bullish, result.Direction);
        });

        suite.Add("An invalid bar (High < Low) throws before any classification happens", () =>
        {
            var current = new PriceVolumeBar(DateTime.UtcNow, 100, 90, 95, 92, 1000);
            Assert.Throws<ArgumentException>(() => VolumePriceAnalyzer.Analyze(WithCurrent(current), Thresholds));
        });

        suite.Add("Empty bar list throws", () =>
        {
            Assert.Throws<ArgumentException>(() => VolumePriceAnalyzer.Analyze([], Thresholds));
        });

        return suite;
    }
}
