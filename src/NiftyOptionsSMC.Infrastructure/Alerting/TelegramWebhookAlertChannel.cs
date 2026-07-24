using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

/// <summary>Tunables for <see cref="TelegramWebhookAlertChannel"/>. Left unconfigured by default —
/// a hedge-fund deployment's bot token/chat id are deployment secrets, never a code default.</summary>
public sealed record TelegramAlertChannelOptions
{
    public string? BotToken { get; init; }
    public string? ChatId { get; init; }

    /// <summary>True once both a bot token and chat id are configured — unconfigured is a valid, silent no-op state, not an error.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(ChatId);
}

/// <summary>
/// The §9 Telegram alert channel. Telegram's actual "send a message" API isn't a generic
/// webhook — it's a POST to <c>https://api.telegram.org/bot&lt;token&gt;/sendMessage</c> with
/// the target chat id in the body — so that's exactly what this does, using only
/// <see cref="System.Net.Http.Json"/> (in-box, no NuGet needed). Silently no-ops when
/// unconfigured (§9's channel list is meant to be "safe to enable via config, not code" —
/// a fund that doesn't use Telegram shouldn't need to touch this class at all).
/// </summary>
public sealed class TelegramWebhookAlertChannel(
    HttpClient httpClient,
    TelegramAlertChannelOptions options,
    ILogger<TelegramWebhookAlertChannel> logger) : IAlertChannel
{
    public AlertChannel Channel => AlertChannel.TelegramWebhook;

    public async Task SendAsync(AlertPayload payload, CancellationToken ct = default)
    {
        if (!options.IsConfigured)
        {
            logger.LogDebug("Telegram alert channel not configured (missing BotToken/ChatId); skipping send for {Symbol}.", payload.Symbol);
            return;
        }

        string url = $"https://api.telegram.org/bot{options.BotToken}/sendMessage";
        var body = new { chat_id = options.ChatId, text = FormatMessage(payload) };

        using var response = await httpClient.PostAsJsonAsync(url, body, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string responseBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            logger.LogWarning(
                "Telegram alert send failed for {Symbol} ({StatusCode}): {Body}",
                payload.Symbol, (int)response.StatusCode, responseBody);
        }
    }

    private static string FormatMessage(AlertPayload payload)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{payload.Symbol} — {payload.Tier}");
        sb.AppendLine(payload.Summary);
        foreach (var (key, value) in payload.Facts)
            sb.AppendLine($"• {key}: {value}");
        sb.Append(payload.FiredAtUtc.ToString("u"));
        return sb.ToString();
    }
}
