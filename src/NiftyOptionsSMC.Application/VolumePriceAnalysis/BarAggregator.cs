using NiftyOptionsSMC.Domain.Entities;

namespace NiftyOptionsSMC.Application.VolumePriceAnalysis;

/// <summary>
/// Builds <see cref="PriceVolumeBar"/>s from consecutive polled option-chain snapshots — this
/// is how the live pipeline feeds <see cref="VolumePriceAnalyzer"/> given what this platform
/// actually has (periodic REST snapshots, not a streaming candle feed). Two honest
/// limitations, stated plainly rather than glossed over:
///
/// 1. There is no true intra-interval high/low — only a spot reading at each poll. Each bar's
///    High/Low is therefore just Max/Min(Open, Close), which understates the real range
///    whenever price moved beyond the two endpoints and back within a polling interval.
///
/// 2. "Volume" here is the poll-to-poll *delta* in total option volume traded across every
///    strike in the chain, not the underlying index's own volume — an index has none, since
///    it isn't itself a traded instrument. This is a reasonable proxy for market participation
///    (more option activity generally coincides with more underlying activity) but it is not
///    literally what Coulling's book describes analyzing, which assumes one instrument's own
///    OHLCV. If a future build ingests real NIFTY futures OHLCV, that series should feed
///    <see cref="VolumePriceAnalyzer"/> directly instead of this aggregator.
/// </summary>
public static class BarAggregator
{
    public static IReadOnlyList<PriceVolumeBar> BuildBars(IReadOnlyList<OptionChainSnapshot> snapshotsOldestFirst)
    {
        ArgumentNullException.ThrowIfNull(snapshotsOldestFirst);

        if (snapshotsOldestFirst.Count < 2)
            return [];

        var bars = new List<PriceVolumeBar>(snapshotsOldestFirst.Count - 1);

        for (int i = 1; i < snapshotsOldestFirst.Count; i++)
        {
            var previous = snapshotsOldestFirst[i - 1];
            var current = snapshotsOldestFirst[i];

            double open = previous.UnderlyingValue;
            double close = current.UnderlyingValue;
            double high = Math.Max(open, close);
            double low = Math.Min(open, close);

            long previousVolume = previous.StrikeRows.Sum(r => r.TotalTradedVolume);
            long currentVolume = current.StrikeRows.Sum(r => r.TotalTradedVolume);

            // NSE's per-strike TotalTradedVolume is cumulative for the trading day, so this
            // delta should always be >= 0 — floor at 0 rather than go negative across a data
            // discontinuity (e.g. the exchange's own daily reset, or a symbol's OI/volume
            // counters reinitializing at a new session) instead of producing a nonsensical bar.
            long volume = Math.Max(0, currentVolume - previousVolume);

            bars.Add(new PriceVolumeBar(current.CapturedAtUtc, open, high, low, close, volume));
        }

        return bars;
    }
}
