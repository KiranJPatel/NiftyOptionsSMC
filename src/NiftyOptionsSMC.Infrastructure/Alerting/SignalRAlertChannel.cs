using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;
using NiftyOptionsSMC.Domain.Enums;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

/// <summary>Broadcasts every alert to all clients connected to <see cref="AlertsHub"/>.</summary>
public sealed class SignalRAlertChannel(IHubContext<AlertsHub, IAlertsHubClient> hubContext, ILogger<SignalRAlertChannel> logger) : IAlertChannel
{
    public AlertChannel Channel => AlertChannel.SignalR;

    public async Task SendAsync(AlertPayload payload, CancellationToken ct = default)
    {
        await hubContext.Clients.All.ReceiveAlert(payload).WaitAsync(ct).ConfigureAwait(false);
        logger.LogInformation("Alert broadcast via SignalR: {Symbol} [{Tier}] {Summary}", payload.Symbol, payload.Tier, payload.Summary);
    }
}
