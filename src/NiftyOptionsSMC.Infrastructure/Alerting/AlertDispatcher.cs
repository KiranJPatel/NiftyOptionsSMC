using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Application.DecisionSupport;
using NiftyOptionsSMC.Domain.Entities;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

/// <summary>When to bother alerting at all — an alert on every poll cycle (every 60s) would be
/// noise, not signal, so only a sufficiently confident, non-neutral bias reading fires one.</summary>
public sealed record AlertThresholds
{
    /// <summary>Minimum |Score|-derived confidence required to fire an alert (see MarketBiasResult.Confidence).</summary>
    public double MinConfidenceToAlert { get; init; } = 0.5;

    /// <summary>
    /// Minimum time between two alerts for the same symbol *in the same direction* — without
    /// this, a bias that stays Bullish for an hour would fire a near-identical alert on every
    /// single poll cycle (every 60s by default), which is spam, not signal. A direction
    /// *change* (Bullish -> Bearish) always bypasses the cooldown, since that's exactly the
    /// kind of change worth interrupting for regardless of how recently the last alert fired.
    /// </summary>
    public TimeSpan CooldownPeriod { get; init; } = TimeSpan.FromMinutes(15);

    public void Validate()
    {
        if (MinConfidenceToAlert is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(nameof(MinConfidenceToAlert), MinConfidenceToAlert, "MinConfidenceToAlert must be in [0, 1].");
        if (CooldownPeriod < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(CooldownPeriod), CooldownPeriod, "CooldownPeriod cannot be negative.");
    }
}

/// <summary>
/// Turns a <see cref="MarketBiasResult"/> into an <see cref="AlertPayload"/> and fans it out
/// to every registered <see cref="IAlertChannel"/> — each channel is independently
/// try/caught, so one channel failing (a network blip to Telegram, say) never blocks the
/// others, and every send attempt (success or failure) is persisted via
/// <see cref="IAlertRepository"/> for an audit trail. Applies per-symbol direction-aware
/// cooldown (see <see cref="AlertThresholds.CooldownPeriod"/>) before any of that, so a
/// sustained reading doesn't spam every channel on every poll cycle.
/// </summary>
public sealed class AlertDispatcher(
    IEnumerable<IAlertChannel> channels,
    IAlertRepository alertRepository,
    AlertThresholds thresholds,
    ILogger<AlertDispatcher> logger,
    TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    // Singleton-lifetime, in-memory, per-symbol — deliberately not persisted: losing this on
    // a restart just means the first poll cycle after a restart can re-alert immediately,
    // which is the safe direction to fail in (a missed regime change is worse than one extra
    // alert).
    private readonly ConcurrentDictionary<string, (BiasDirection Direction, DateTimeOffset FiredAtUtc)> _lastFired = new();

    /// <summary>Evaluates whether this bias reading is worth alerting on, and if so, dispatches it. Always safe to call every poll cycle.</summary>
    /// <param name="trend">
    /// Optional momentum context (see <see cref="BiasTrendAnalyzer"/>) — folded into the
    /// alert's facts/summary when supplied, so a human reading the alert sees not just "why"
    /// (the factor rationale) but "is this building or fading" without having to check the
    /// dashboard separately. Purely additive to the payload; does not affect whether an alert
    /// fires (that's still confidence + cooldown, tested independently of this).
    /// </param>
    public async Task DispatchIfNotableAsync(string symbol, MarketBiasResult bias, BiasTrendResult? trend = null, CancellationToken ct = default)
    {
        if (bias.Direction == BiasDirection.Neutral)
            return;

        if (bias.Confidence < thresholds.MinConfidenceToAlert)
            return;

        var now = _timeProvider.GetUtcNow();

        if (_lastFired.TryGetValue(symbol, out var last) && last.Direction == bias.Direction)
        {
            var elapsed = now - last.FiredAtUtc;
            if (elapsed < thresholds.CooldownPeriod)
            {
                logger.LogDebug(
                    "Suppressing repeat {Direction} alert for {Symbol}: {Remaining} left on cooldown.",
                    bias.Direction, symbol, thresholds.CooldownPeriod - elapsed);
                return;
            }
        }

        _lastFired[symbol] = (bias.Direction, now);

        var payload = BuildPayload(symbol, bias, trend);
        var payloadJson = JsonSerializer.Serialize(payload, JsonOptions);

        foreach (var channel in channels)
        {
            string ackStatus = "Sent";
            try
            {
                await channel.SendAsync(payload, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ackStatus = "Failed";
                logger.LogError(ex, "Alert channel {Channel} failed to send for {Symbol}.", channel.Channel, symbol);
            }

            try
            {
                await alertRepository.InsertAsync(new Alert
                {
                    Channel = channel.Channel,
                    Payload = payloadJson,
                    SentAtUtc = now.UtcDateTime,
                    AckStatus = ackStatus,
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failure to persist the audit row must never mask (or be masked by) the
                // send attempt itself — log both independently.
                logger.LogError(ex, "Failed to persist alert audit row for {Symbol} on channel {Channel}.", symbol, channel.Channel);
            }
        }
    }

    private AlertPayload BuildPayload(string symbol, MarketBiasResult bias, BiasTrendResult? trend)
    {
        var facts = new Dictionary<string, string>
        {
            ["Score"] = bias.Score.ToString("F3"),
            ["Confidence"] = bias.Confidence.ToString("F2"),
        };

        foreach (var factor in bias.Factors)
            facts[factor.Name] = $"{factor.Contribution:F3} ({factor.Rationale})";

        string trendSuffix = "";
        if (trend is not null && trend.Trend != BiasTrend.InsufficientHistory)
        {
            facts["Trend"] = $"{trend.Trend} ({trend.Rationale})";
            trendSuffix = $" — {trend.Trend}";
        }

        string summary = $"{symbol}: composite bias {bias.Direction} (score {bias.Score:F2}, confidence {bias.Confidence:F2}){trendSuffix}";

        // OiOnly is the honest tier today — this dispatcher only ever sees output from the OI
        // analytics + DecisionSupport pipeline; SMC/Confluence tiers require §15 phases 4–5.
        return new AlertPayload(symbol, SignalTier.OiOnly, summary, facts, _timeProvider.GetUtcNow().UtcDateTime);
    }
}
