using Microsoft.Extensions.Logging;
using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

/// <summary>
/// Concrete <see cref="IDashboardUpdateNotifier"/> — a plain in-process event. Registered as
/// a singleton so the one Worker instance and every connected Blazor Server circuit's
/// Dashboard component share the same event source.
/// </summary>
public sealed class DashboardUpdateNotifier(ILogger<DashboardUpdateNotifier> logger) : IDashboardUpdateNotifier
{
    public event Func<string, Task>? SymbolUpdated;

    public async Task NotifySymbolUpdatedAsync(string symbol)
    {
        var handler = SymbolUpdated;
        if (handler is null)
            return;

        // Every subscriber (each connected browser's Dashboard component) gets notified
        // independently — one subscriber throwing (e.g. a circuit that just disconnected)
        // must not stop the others from being notified.
        foreach (var subscriber in handler.GetInvocationList().Cast<Func<string, Task>>())
        {
            try
            {
                await subscriber(symbol).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "A dashboard update subscriber threw while handling an update for {Symbol}.", symbol);
            }
        }
    }
}
