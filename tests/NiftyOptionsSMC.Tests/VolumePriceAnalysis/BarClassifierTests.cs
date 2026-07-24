using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.VolumePriceAnalysis;

public static class BarClassifierTests
{
    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("VPA: BarClassifier");
        var thresholds = new VpaThresholds();

        suite.Add("Volume at 2x average classifies UltraHigh", () =>
            Assert.AreEqual(VolumeClassification.UltraHigh, BarClassifier.ClassifyVolume(2000, 1000, thresholds)));

        suite.Add("Volume at 1.5x average classifies High", () =>
            Assert.AreEqual(VolumeClassification.High, BarClassifier.ClassifyVolume(1500, 1000, thresholds)));

        suite.Add("Volume at 1.0x average classifies Average", () =>
            Assert.AreEqual(VolumeClassification.Average, BarClassifier.ClassifyVolume(1000, 1000, thresholds)));

        suite.Add("Volume at 0.7x average classifies Low", () =>
            Assert.AreEqual(VolumeClassification.Low, BarClassifier.ClassifyVolume(700, 1000, thresholds)));

        suite.Add("Volume at 0.4x average classifies UltraLow", () =>
            Assert.AreEqual(VolumeClassification.UltraLow, BarClassifier.ClassifyVolume(400, 1000, thresholds)));

        suite.Add("Zero average volume (no baseline yet) classifies Average rather than overclaiming", () =>
            Assert.AreEqual(VolumeClassification.Average, BarClassifier.ClassifyVolume(5000, 0, thresholds)));

        suite.Add("Negative volume throws", () =>
            Assert.Throws<ArgumentOutOfRangeException>(() => BarClassifier.ClassifyVolume(-1, 1000, thresholds)));

        suite.Add("Spread at 2x average classifies UltraWide", () =>
            Assert.AreEqual(SpreadClassification.UltraWide, BarClassifier.ClassifySpread(20, 10, thresholds)));

        suite.Add("Spread at 1.5x average classifies Wide", () =>
            Assert.AreEqual(SpreadClassification.Wide, BarClassifier.ClassifySpread(15, 10, thresholds)));

        suite.Add("Spread at 1.0x average classifies Average", () =>
            Assert.AreEqual(SpreadClassification.Average, BarClassifier.ClassifySpread(10, 10, thresholds)));

        suite.Add("Spread at 0.6x average classifies Narrow", () =>
            Assert.AreEqual(SpreadClassification.Narrow, BarClassifier.ClassifySpread(6, 10, thresholds)));

        suite.Add("Spread at 0.3x average classifies UltraNarrow", () =>
            Assert.AreEqual(SpreadClassification.UltraNarrow, BarClassifier.ClassifySpread(3, 10, thresholds)));

        suite.Add("Negative spread throws", () =>
            Assert.Throws<ArgumentOutOfRangeException>(() => BarClassifier.ClassifySpread(-1, 10, thresholds)));

        suite.Add("Close at the very top classifies High zone", () =>
        {
            var bar = new PriceVolumeBar(DateTime.UtcNow, 100, 110, 100, 110, 1000);
            Assert.AreEqual(ClosePositionZone.High, BarClassifier.ClassifyClosePosition(bar, thresholds));
        });

        suite.Add("Close at the very bottom classifies Low zone", () =>
        {
            var bar = new PriceVolumeBar(DateTime.UtcNow, 110, 110, 100, 100, 1000);
            Assert.AreEqual(ClosePositionZone.Low, BarClassifier.ClassifyClosePosition(bar, thresholds));
        });

        suite.Add("Close at the midpoint classifies Middle zone", () =>
        {
            var bar = new PriceVolumeBar(DateTime.UtcNow, 100, 110, 100, 105, 1000);
            Assert.AreEqual(ClosePositionZone.Middle, BarClassifier.ClassifyClosePosition(bar, thresholds));
        });

        suite.Add("A zero-spread bar reports ClosePosition 0.5 by convention", () =>
        {
            var bar = new PriceVolumeBar(DateTime.UtcNow, 100, 100, 100, 100, 1000);
            Assert.AreEqual(0.5, bar.ClosePosition, tolerance: 1e-9);
        });

        suite.Add("VpaThresholds.Validate rejects UltraHigh <= High", () =>
            Assert.Throws<ArgumentException>(() => new VpaThresholds(UltraHighVolumeMultiple: 1.2, HighVolumeMultiple: 1.5).Validate()));

        suite.Add("VpaThresholds.Validate rejects LookbackBars < 1", () =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new VpaThresholds(LookbackBars: 0).Validate()));

        suite.Add("VpaThresholds.Validate rejects CloseNearExtremeFraction outside (0, 0.5]", () =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new VpaThresholds(CloseNearExtremeFraction: 0.6).Validate()));

        suite.Add("PriceVolumeBar.Validate rejects High < Low", () =>
            Assert.Throws<ArgumentException>(() => new PriceVolumeBar(DateTime.UtcNow, 100, 90, 95, 92, 1000).Validate()));

        suite.Add("PriceVolumeBar.Validate rejects Close outside [Low, High]", () =>
            Assert.Throws<ArgumentException>(() => new PriceVolumeBar(DateTime.UtcNow, 100, 110, 100, 115, 1000).Validate()));

        suite.Add("PriceVolumeBar.Validate rejects negative volume", () =>
            Assert.Throws<ArgumentException>(() => new PriceVolumeBar(DateTime.UtcNow, 100, 110, 100, 105, -1).Validate()));

        return suite;
    }
}
