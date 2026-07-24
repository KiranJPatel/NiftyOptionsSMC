using Microsoft.Extensions.Logging.Abstractions;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Domain.Enums;
using NiftyOptionsSMC.Infrastructure.Alerting;
using NiftyOptionsSMC.Infrastructure.Persistence.Repositories;
using NiftyOptionsSMC.Tests.Persistence;
using NiftyOptionsSMC.Tests.TestFramework;

namespace NiftyOptionsSMC.Tests.Alerting;

/// <summary>Records every call; can be made to throw to test that one channel's failure doesn't block another's.</summary>
internal sealed class FakeAlertChannel(AlertChannel channel, bool throwOnSend = false) : IAlertChannel
{
    public AlertChannel Channel => channel;
    public List<AlertPayload> Sent { get; } = [];

    public Task SendAsync(AlertPayload payload, CancellationToken ct = default)
    {
        if (throwOnSend)
            throw new InvalidOperationException("simulated channel failure");

        Sent.Add(payload);
        return Task.CompletedTask;
    }
}

public static class AlertDispatcherTests
{
    private static MarketBiasResult MakeBias(BiasDirection direction, double score, double confidence) =>
        new(direction, score, confidence, [new BiasFactor("Test", score, "synthetic test factor")]);

    public static TestSuite BuildSuite()
    {
        var suite = new TestSuite("Alerting: AlertDispatcher");

        suite.Add("Neutral direction never dispatches, regardless of confidence", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var dispatcher = new AlertDispatcher([channel], new AlertRepository(db.Factory), new AlertThresholds(), NullLogger<AlertDispatcher>.Instance);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Neutral, 0.05, 0.9)).GetAwaiter().GetResult();

            Assert.AreEqual(0, channel.Sent.Count);
        });

        suite.Add("Below-threshold confidence does not dispatch", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5 };
            var dispatcher = new AlertDispatcher([channel], new AlertRepository(db.Factory), thresholds, NullLogger<AlertDispatcher>.Instance);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.2, 0.2)).GetAwaiter().GetResult();

            Assert.AreEqual(0, channel.Sent.Count);
        });

        suite.Add("A notable bullish reading above threshold dispatches and persists an audit row", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var alertRepo = new AlertRepository(db.Factory);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5 };
            var dispatcher = new AlertDispatcher([channel], alertRepo, thresholds, NullLogger<AlertDispatcher>.Instance);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();

            Assert.AreEqual(1, channel.Sent.Count);
            Assert.AreEqual("NIFTY", channel.Sent[0].Symbol);
            Assert.AreEqual(SignalTier.OiOnly, channel.Sent[0].Tier);

            var persisted = alertRepo.GetRecentAsync(10).GetAwaiter().GetResult();
            Assert.AreEqual(1, persisted.Count);
            Assert.AreEqual("Sent", persisted[0].AckStatus);
            Assert.AreEqual(AlertChannel.SignalR, persisted[0].Channel);
        });

        suite.Add("One channel throwing does not prevent another channel from sending, and both are recorded", () =>
        {
            using var db = new TempSqliteDatabase();
            var goodChannel = new FakeAlertChannel(AlertChannel.SignalR);
            var badChannel = new FakeAlertChannel(AlertChannel.TelegramWebhook, throwOnSend: true);
            var alertRepo = new AlertRepository(db.Factory);
            var dispatcher = new AlertDispatcher([badChannel, goodChannel], alertRepo, new AlertThresholds { MinConfidenceToAlert = 0.5 }, NullLogger<AlertDispatcher>.Instance);

            dispatcher.DispatchIfNotableAsync("BANKNIFTY", MakeBias(BiasDirection.Bearish, -0.8, 0.8)).GetAwaiter().GetResult();

            Assert.AreEqual(1, goodChannel.Sent.Count, "the working channel must still receive the alert");

            var persisted = alertRepo.GetRecentAsync(10).GetAwaiter().GetResult();
            Assert.AreEqual(2, persisted.Count, "both channels' outcomes (success and failure) get an audit row");
            Assert.IsTrue(persisted.Any(a => a.Channel == AlertChannel.SignalR && a.AckStatus == "Sent"));
            Assert.IsTrue(persisted.Any(a => a.Channel == AlertChannel.TelegramWebhook && a.AckStatus == "Failed"));
        });

        suite.Add("A second identical-direction alert within the cooldown window is suppressed", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var alertRepo = new AlertRepository(db.Factory);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5, CooldownPeriod = TimeSpan.FromMinutes(15) };
            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero));
            var dispatcher = new AlertDispatcher([channel], alertRepo, thresholds, NullLogger<AlertDispatcher>.Instance, fakeTime);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();
            fakeTime.Advance(TimeSpan.FromMinutes(5)); // still within the 15-minute cooldown
            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.72, 0.72)).GetAwaiter().GetResult();

            Assert.AreEqual(1, channel.Sent.Count, "the second same-direction alert inside the cooldown window must be suppressed");
        });

        suite.Add("An identical-direction alert after the cooldown elapses fires again", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var alertRepo = new AlertRepository(db.Factory);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5, CooldownPeriod = TimeSpan.FromMinutes(15) };
            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero));
            var dispatcher = new AlertDispatcher([channel], alertRepo, thresholds, NullLogger<AlertDispatcher>.Instance, fakeTime);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();
            fakeTime.Advance(TimeSpan.FromMinutes(16)); // cooldown has elapsed
            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.72, 0.72)).GetAwaiter().GetResult();

            Assert.AreEqual(2, channel.Sent.Count);
        });

        suite.Add("A direction change bypasses the cooldown entirely", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var alertRepo = new AlertRepository(db.Factory);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5, CooldownPeriod = TimeSpan.FromMinutes(15) };
            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero));
            var dispatcher = new AlertDispatcher([channel], alertRepo, thresholds, NullLogger<AlertDispatcher>.Instance, fakeTime);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();
            fakeTime.Advance(TimeSpan.FromSeconds(30)); // well within cooldown, but direction is about to flip
            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bearish, -0.7, 0.7)).GetAwaiter().GetResult();

            Assert.AreEqual(2, channel.Sent.Count, "a regime change must never be suppressed by cooldown");
        });

        suite.Add("Cooldown is tracked independently per symbol", () =>
        {
            using var db = new TempSqliteDatabase();
            var channel = new FakeAlertChannel(AlertChannel.SignalR);
            var alertRepo = new AlertRepository(db.Factory);
            var thresholds = new AlertThresholds { MinConfidenceToAlert = 0.5, CooldownPeriod = TimeSpan.FromMinutes(15) };
            var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero));
            var dispatcher = new AlertDispatcher([channel], alertRepo, thresholds, NullLogger<AlertDispatcher>.Instance, fakeTime);

            dispatcher.DispatchIfNotableAsync("NIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();
            dispatcher.DispatchIfNotableAsync("BANKNIFTY", MakeBias(BiasDirection.Bullish, 0.7, 0.7)).GetAwaiter().GetResult();

            Assert.AreEqual(2, channel.Sent.Count, "NIFTY's cooldown must not suppress BANKNIFTY's alert");
        });

        return suite;
    }
}
