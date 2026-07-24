using Microsoft.AspNetCore.SignalR;
using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

/// <summary>Strongly-typed client contract for <see cref="AlertsHub"/> — avoids "magic string" method names on the JS/.NET client side.</summary>
public interface IAlertsHubClient
{
    Task ReceiveAlert(AlertPayload payload);
}

/// <summary>
/// The §9 SignalR alert channel's server endpoint. Mapped in the Web project at
/// <c>/hubs/alerts</c>. Any client (this dashboard, a separate trading terminal, a mobile
/// app) can connect and receive pushed alerts — this hub itself carries no NSE/analytics
/// logic, it is purely a broadcast fan-out.
/// </summary>
public sealed class AlertsHub : Hub<IAlertsHubClient>;
