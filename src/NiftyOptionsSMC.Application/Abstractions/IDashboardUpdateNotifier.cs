namespace NiftyOptionsSMC.Application.Abstractions;

/// <summary>
/// Lets the polling Worker tell the Blazor Server dashboard "new data is available for this
/// symbol" without either one depending on the other directly, and without needing a
/// separate SignalR client connection from within the same process — a Blazor Server
/// component is already server-side code running on a live circuit, so a plain in-process
/// event is the correct, idiomatic way to push it a refresh (see
/// Infrastructure.Alerting.DashboardUpdateNotifier for the concrete implementation, and
/// Infrastructure.Alerting.SignalRAlertChannel for the separate, genuinely-external-facing
/// SignalR hub used for the §9 alert channel).
/// </summary>
public interface IDashboardUpdateNotifier
{
    /// <summary>Raised after a symbol's poll cycle successfully persists new data.</summary>
    event Func<string, Task>? SymbolUpdated;

    Task NotifySymbolUpdatedAsync(string symbol);
}
