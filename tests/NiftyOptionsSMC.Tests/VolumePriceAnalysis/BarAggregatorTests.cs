using NiftyOptionsSMC.Application.VolumePriceAnalysis;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.VolumePriceAnalysis;

public static class BarAggregatorTests
{
    private static OptionChainSnapshot Snapshot(DateTime capturedAt, double spot, params (double Strike, OptionType Type, long TotalVolume)[] rows)
    {
        var snapshot = new OptionChainSnapshot { SymbolId = 1, ExpiryDate = new DateOnly(2026, 7, 3), CapturedAtUtc = capturedAt, UnderlyingValue = spot };
        foreach (var (strike, type, volume) in rows)
        {
            snapshot.StrikeRows.Add(new OptionChainStrikeRow
            {
                SnapshotId = 0, StrikePrice = strike, OptionType = type,
                OpenInterest = 0, ChangeInOpenInterest = 0, LastPrice = 0, TotalTradedVolume = volume,
            });
        }
        return snapshot;
    }

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("VPA: BarAggregator");

        suite.Add("Fewer than two snapshots produces no bars", () =>
        {
            var bars = BarAggregator.BuildBars([Snapshot(DateTime.UtcNow, 24800, (24800, OptionType.CE, 100))]);
            Assert.AreEqual(0, bars.Count);
        });

        suite.Add("Two snapshots produce exactly one bar with Open/Close from spot and Volume from the total-volume delta", () =>
        {
            var t0 = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc);
            var t1 = t0.AddMinutes(1);

            var snapshots = new List<OptionChainSnapshot>
            {
                Snapshot(t0, 24800, (24800, OptionType.CE, 1000), (24800, OptionType.PE, 2000)),
                Snapshot(t1, 24810, (24800, OptionType.CE, 1300), (24800, OptionType.PE, 2400)),
            };

            var bars = BarAggregator.BuildBars(snapshots);

            Assert.AreEqual(1, bars.Count);
            Assert.AreEqual(24800.0, bars[0].Open, tolerance: 1e-9);
            Assert.AreEqual(24810.0, bars[0].Close, tolerance: 1e-9);
            Assert.AreEqual(24810.0, bars[0].High, tolerance: 1e-9, message: "High = Max(Open, Close) given no true intra-interval range is observable");
            Assert.AreEqual(24800.0, bars[0].Low, tolerance: 1e-9);
            Assert.AreEqual(700L, bars[0].Volume, message: "(1300-1000) + (2400-2000) = 300 + 400 = 700");
            Assert.AreEqual(t1, bars[0].Timestamp);
        });

        suite.Add("A down move sets High=Open and Low=Close", () =>
        {
            var t0 = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc);
            var snapshots = new List<OptionChainSnapshot>
            {
                Snapshot(t0, 24820, (24800, OptionType.CE, 1000)),
                Snapshot(t0.AddMinutes(1), 24805, (24800, OptionType.CE, 1100)),
            };

            var bars = BarAggregator.BuildBars(snapshots);
            Assert.AreEqual(24820.0, bars[0].High, tolerance: 1e-9);
            Assert.AreEqual(24805.0, bars[0].Low, tolerance: 1e-9);
        });

        suite.Add("N snapshots produce N-1 bars", () =>
        {
            var t0 = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc);
            var snapshots = Enumerable.Range(0, 6)
                .Select(i => Snapshot(t0.AddMinutes(i), 24800 + i, (24800, OptionType.CE, 1000 + i * 100)))
                .ToList();

            var bars = BarAggregator.BuildBars(snapshots);
            Assert.AreEqual(5, bars.Count);
        });

        suite.Add("A volume decrease (e.g. a daily counter reset) floors the bar's volume at 0, not negative", () =>
        {
            var t0 = new DateTime(2026, 7, 6, 9, 0, 0, DateTimeKind.Utc);
            var snapshots = new List<OptionChainSnapshot>
            {
                Snapshot(t0, 24800, (24800, OptionType.CE, 5000)),
                Snapshot(t0.AddMinutes(1), 24805, (24800, OptionType.CE, 100)), // volume counter appears to have reset
            };

            var bars = BarAggregator.BuildBars(snapshots);
            Assert.AreEqual(0L, bars[0].Volume);
        });

        suite.Add("Null snapshot list throws", () =>
        {
            Assert.Throws<ArgumentNullException>(() => BarAggregator.BuildBars(null!));
        });

        return suite;
    }
}
