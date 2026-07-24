using Microsoft.Extensions.Diagnostics.HealthChecks;
using NiftyOptionsSMC.Infrastructure.Resilience;

namespace NiftyOptionsSMC.Infrastructure.Nse;

/// <summary>
/// Reports the NSE integration's health from the circuit breaker's point of view:
/// <c>Closed</c> → Healthy, <c>HalfOpen</c> → Degraded (still recovering, trial in
/// progress), <c>Open</c> → Unhealthy (NSE calls are currently being short-circuited).
/// Register via <c>services.AddHealthChecks().AddCheck&lt;NseClientHealthCheck&gt;("nse")</c>.
/// </summary>
public sealed class NseClientHealthCheck(NseClient client) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var result = client.CircuitState switch
        {
            CircuitBreakerState.Closed => HealthCheckResult.Healthy("NSE circuit breaker closed; calls flowing normally."),
            CircuitBreakerState.HalfOpen => HealthCheckResult.Degraded("NSE circuit breaker half-open; a trial call is in progress after a prior outage."),
            CircuitBreakerState.Open => HealthCheckResult.Unhealthy("NSE circuit breaker open; calls are being short-circuited after repeated failures."),
            _ => HealthCheckResult.Unhealthy("NSE circuit breaker in an unrecognized state."),
        };

        return Task.FromResult(result);
    }
}
